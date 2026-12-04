using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using StockScanner.Api.Data;
using StockScanner.Api.Models;

namespace StockScanner.Api.Services;

public record ScanResult(int Universe, int Fetched, int Failed, List<StockRecord> Rows);

/// <summary>Your CallAngel() equivalent: load all NSE stocks -> call API -> apply filter -> store in DB.</summary>
public class StockScanService
{
    // Prevents two scans (button spam + scheduler) running at the same time.
    private static readonly SemaphoreSlim Gate = new(1, 1);

    private readonly AppDbContext _db;
    private readonly IMarketDataProvider _provider;
    private readonly NseUniverseProvider _universe;
    private readonly IConfiguration _config;
    private readonly ILogger<StockScanService> _log;

    public StockScanService(
        AppDbContext db,
        IMarketDataProvider provider,
        NseUniverseProvider universe,
        IConfiguration config,
        ILogger<StockScanService> log)
    {
        _db = db;
        _provider = provider;
        _universe = universe;
        _config = config;
        _log = log;
    }

    public async Task<ScanResult> RunScanAsync(CancellationToken ct)
    {
        await Gate.WaitAsync(ct);
        try
        {
            var instruments = await _universe.GetInstrumentsAsync(ct);
            var minGap = _config.GetValue<double>("Scanner:MinGapPercent", 2.0);
            var maxParallel = _config.GetValue<int>("Scanner:MaxParallel", 8);

            var user = await _db.Users.OrderBy(u => u.AccountName).FirstAsync(ct);
            var now = DateTime.UtcNow;

            // 1) Fetch all quotes in parallel (DbContext is not thread-safe, so no DB access in here).
            var quotes = new ConcurrentBag<(Instrument Inst, Quote Q)>();
            await FetchAsync(instruments, maxParallel, 0, quotes, ct);
            _log.LogInformation("First pass: got {Got} of {Total} symbols", quotes.Count, instruments.Count);

            // Second pass: retry the failures slowly (usually the API rate-limiting us).
            var got = quotes.Select(x => x.Inst.Symbol).ToHashSet();
            var failed = instruments.Where(i => !got.Contains(i.Symbol)).ToList();
            if (failed.Count > 0)
            {
                await Task.Delay(3000, ct);
                await FetchAsync(failed, 2, 300, quotes, ct);
                _log.LogInformation("Second pass: now {Got} of {Total} symbols", quotes.Count, instruments.Count);
            }

            if (quotes.IsEmpty)
                return new ScanResult(instruments.Count, 0, instruments.Count, new List<StockRecord>());

            // 2) Upsert into DB.
            var oldestDate = quotes.Min(x => x.Q.TradingDate);
            var existing = await _db.Stocks
                .Where(s => s.UserId == user.UserId && s.TradingDate >= oldestDate)
                .ToListAsync(ct);
            var map = existing.ToDictionary(s => (s.Symbol, s.TradingDate));

            foreach (var (inst, q) in quotes)
            {
                // Rule 1: today's open must be at least 2% above yesterday's close.
                var gapPercent = q.PreviousClose > 0
                    ? (q.Open - q.PreviousClose) / q.PreviousClose * 100.0
                    : 0.0;

                if (!map.TryGetValue((inst.Symbol, q.TradingDate), out var row))
                {
                    row = new StockRecord
                    {
                        StockId = Guid.NewGuid(),
                        UserId = user.UserId,
                        Symbol = inst.Symbol,
                        TradingDate = q.TradingDate
                    };
                    _db.Stocks.Add(row);
                    map[(inst.Symbol, q.TradingDate)] = row;
                }

                row.StockName = inst.Name;
                row.TodayOpeningPrice = q.Open;
                row.High = q.High;
                row.Low = q.Low;
                row.Close = q.Close;
                row.LastDayClosingPrice = q.PreviousClose;
                row.GapPercent = Math.Round(gapPercent, 2);
                row.IsSelected = gapPercent >= minGap;
                row.SixMonthHigh = q.SixMonthHigh ?? 0;
                // 6 MR: close (y) is above the highest price of the last 6 months (x).
                row.IsSixMonthRecord = q.SixMonthHigh.HasValue && q.Close > q.SixMonthHigh.Value;
                row.DayOfRecord = q.TradingDate.DayOfWeek.ToString();
                row.TimeOfRecord = now;
            }

            await _db.SaveChangesAsync(ct);
            var rows = await GetLatestAsync(false, false, ct);
            return new ScanResult(instruments.Count, quotes.Count, instruments.Count - quotes.Count, rows);
        }
        finally
        {
            Gate.Release();
        }
    }

    private async Task FetchAsync(
        IEnumerable<Instrument> items,
        int parallel,
        int delayMs,
        ConcurrentBag<(Instrument Inst, Quote Q)> sink,
        CancellationToken ct)
    {
        await Parallel.ForEachAsync(
            items,
            new ParallelOptions { MaxDegreeOfParallelism = parallel, CancellationToken = ct },
            async (inst, token) =>
            {
                var q = await _provider.GetQuoteAsync(inst.Symbol, token);
                if (q != null) sink.Add((inst, q));
                if (delayMs > 0) await Task.Delay(delayMs, token);
            });
    }

    /// <summary>Rows for the most recent trading day stored in the DB.</summary>
    public async Task<List<StockRecord>> GetLatestAsync(bool selectedOnly, bool sixMonthOnly, CancellationToken ct)
    {
        var query = _db.Stocks.Where(s => s.TradingDate == _db.Stocks.Where(x => x.UserId == s.UserId && x.Symbol == s.Symbol)
                  .Max(x => x.TradingDate));
        if (selectedOnly) query = query.Where(s => s.IsSelected);
        if (sixMonthOnly) query = query.Where(s => s.IsSixMonthRecord);

        return await query.OrderByDescending(s => s.GapPercent).ToListAsync(ct);
    }
}
