import { Component, computed, inject, signal } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { DecimalPipe, DatePipe } from '@angular/common';

// Change this if your backend runs on a different port.
const API_BASE = 'http://localhost:5080';

export interface StockRecord {
  stockId: string;
  userId: string;
  symbol: string;
  stockName: string;
  todayOpeningPrice: number;
  high: number;
  low: number;
  close: number;
  lastDayClosingPrice: number;
  gapPercent: number;
  sixMonthHigh: number;
  isSixMonthRecord: boolean;
  dayOfRecord: string;
  tradingDate: string;
  timeOfRecord: string;
  isSelected: boolean;
}

export interface ScanResult {
  universe: number;
  fetched: number;
  failed: number;
  rows: StockRecord[];
}

@Component({
  imports: [DecimalPipe,DatePipe],
  selector: 'app-root',
  styleUrl: './app.css',
  templateUrl: './app.html',
})
export class App {
  private readonly http = inject(HttpClient);

  protected readonly stocks = signal<StockRecord[]>([]);
  protected readonly summary = signal<{ universe: number; fetched: number; failed: number } | null>(null);
  protected readonly loading = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly view = signal<'gap' | 'sixmr'>('gap');
  protected readonly selectedOnly = signal(true);
  protected readonly search = signal('');

  protected readonly visible = computed(() => {
    const q = this.search().trim().toLowerCase();
    return this.stocks().filter(s =>
      (this.view() === 'sixmr' ? s.isSixMonthRecord : (!this.selectedOnly() || s.isSelected)) &&
      (!q || s.symbol.toLowerCase().includes(q) || s.stockName.toLowerCase().includes(q))
    );
  });
  protected readonly sixMonthCount = computed(() => this.stocks().filter(s => s.isSixMonthRecord).length);
  protected readonly totalCount = computed(() => this.stocks().length);
  protected readonly selectedCount = computed(() => this.stocks().filter(s => s.isSelected).length);
  protected readonly tradingDate = computed(() => this.stocks()[0]?.tradingDate ?? null);
  protected readonly fetchedAt = computed(() => this.stocks()[0]?.timeOfRecord ?? null);

  /** Navbar button: calls the backend, which calls the market-data API and saves to DB. */
  protected getAllStocks(): void {
    this.loading.set(true);
    this.error.set(null);
    this.http.post<ScanResult>(`${API_BASE}/api/stocks/fetch`, {}).subscribe({
      next: res => {
        this.stocks.set(res.rows);
        this.summary.set({ universe: res.universe, fetched: res.fetched, failed: res.failed });
        this.loading.set(false);
      },
      error: err => {
        this.error.set(err?.error?.message ?? 'Could not fetch stocks. Is the backend running?');
        this.loading.set(false);
      },
    });
  }

  /** Loads whatever is already saved in the DB (no external API call). */
  protected loadSaved(): void {
    this.loading.set(true);
    this.error.set(null);
    this.http.get<StockRecord[]>(`${API_BASE}/api/stocks`).subscribe({
      next: data => {
        this.stocks.set(data);
        this.summary.set(null);
        this.loading.set(false);
      },
      error: () => {
        this.error.set('Could not load saved data. Is the backend running?');
        this.loading.set(false);
      },
    });
  }

  protected breakoutPercent(s: StockRecord): number {
    return s.sixMonthHigh > 0 ? (s.close - s.sixMonthHigh) / s.sixMonthHigh * 100 : 0;
  }

  protected showGap(): void { this.view.set('gap'); }
  protected showSixMonth(): void { this.view.set('sixmr'); }

    /** Downloads the rows currently shown in the table (respects tab, search and "Selected only"). */
  protected exportCsv(): void {
    const rows = this.visible();
    if (rows.length === 0) return;

    const text = (v: string) => `"${v.replace(/"/g, '""')}"`;
    const num = (v: number) => v.toFixed(2);

    let header: string[];
    let lines: string[][];
    let name: string;

    if (this.view() === 'sixmr') {
      name = '6MR-stocks';
      header = ['Symbol', 'Name', 'Date', 'Close', '6M High', 'Above High %'];
      lines = rows.map(s => [text(s.symbol), text(s.stockName), s.tradingDate,
        num(s.close), num(s.sixMonthHigh), num(this.breakoutPercent(s))]);
    } else {
      name = this.selectedOnly() ? 'selected-stocks' : 'all-stocks';
      header = ['Symbol', 'Name', 'Date', 'Open', 'High', 'Low', 'Close', 'Prev Close', 'Gap %', 'Selected'];
      lines = rows.map(s => [text(s.symbol), text(s.stockName), s.tradingDate,
        num(s.todayOpeningPrice), num(s.high), num(s.low), num(s.close),
        num(s.lastDayClosingPrice), num(s.gapPercent), s.isSelected ? 'Yes' : 'No']);
    }

    // BOM so Excel opens it as UTF-8.
    const csv = '\uFEFF' + [header, ...lines].map(r => r.join(',')).join('\r\n');
    const url = URL.createObjectURL(new Blob([csv], { type: 'text/csv;charset=utf-8;' }));
    const a = document.createElement('a');
    a.href = url;
    a.download = `${name}_${this.tradingDate() ?? 'export'}.csv`;
    a.click();
    URL.revokeObjectURL(url);
  }
  
  protected onSearch(ev: Event): void {
    this.search.set((ev.target as HTMLInputElement).value);
  }

  protected toggleSelectedOnly(ev: Event): void {
    this.selectedOnly.set((ev.target as HTMLInputElement).checked);
  }

  constructor() {
    this.loadSaved();
  }
}
