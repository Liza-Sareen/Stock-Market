using System.Text.Json;

namespace StockScanner.Api.Services;

public record Quote(
    string Symbol,
    DateOnly TradingDate,
    double Open,
    double High,
    double Low,
    double Close,
    double PreviousClose,
    double? SixMonthHigh);   // highest High of the prior ~6 months (today excluded); null if the stock has too little history

public interface IMarketDataProvider
{
    Task<Quote?> GetQuoteAsync(string symbol, CancellationToken ct);
}

/// <summary>
/// Free, no API key. Uses Yahoo Finance's public chart endpoint (unofficial, ~15 min delayed for NSE).
/// Returns the latest daily candle plus the previous day's close.
/// During market hours the latest candle is TODAY's running OHLC; on weekends/holidays/before the open
/// it is the last trading day's OHLC.
/// To switch to Angel One SmartAPI later, implement IMarketDataProvider and swap the registration in Program.cs.
/// </summary>
public class YahooFinanceProvider : IMarketDataProvider
{
    private static int _failLogs;
    private readonly HttpClient _http;
    private readonly ILogger<YahooFinanceProvider> _log;

    public YahooFinanceProvider(HttpClient http, ILogger<YahooFinanceProvider> log)
    {
        _http = http;
        _log = log;
    }

    public async Task<Quote?> GetQuoteAsync(string symbol, CancellationToken ct)
    {
        var yahooSymbol = Uri.EscapeDataString(symbol + ".NS");
        var url = $"https://query1.finance.yahoo.com/v8/finance/chart/{yahooSymbol}?range=6mo&interval=1d";

        try
        {
            // Retry a couple of times if Yahoo rate-limits us (429), which can happen when scanning ~2000 stocks.
            HttpResponseMessage? resp = null;
            for (int attempt = 1; attempt <= 3; attempt++)
            {
                resp?.Dispose();
                resp = await _http.GetAsync(url, ct);
                if ((int)resp.StatusCode != 429) break;
                await Task.Delay(1000 * attempt, ct);
            }

            using var response = resp!;
            if (!response.IsSuccessStatusCode)
            {
                if (Interlocked.Increment(ref _failLogs) <= 10)
                    _log.LogWarning("Yahoo returned {Status} for {Symbol}", (int)response.StatusCode, symbol);
                return null;
            }

            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);

            var result = doc.RootElement.GetProperty("chart").GetProperty("result")[0];
            var timestamps = result.GetProperty("timestamp");
            var q = result.GetProperty("indicators").GetProperty("quote")[0];
            var opens = q.GetProperty("open");
            var highs = q.GetProperty("high");
            var lows = q.GetProperty("low");
            var closes = q.GetProperty("close");

            // Keep only candles that have full data (Yahoo sometimes returns nulls).
            var candles = new List<(DateOnly Date, double O, double H, double L, double C)>();
            for (int i = 0; i < timestamps.GetArrayLength(); i++)
            {
                if (opens[i].ValueKind != JsonValueKind.Number ||
                    highs[i].ValueKind != JsonValueKind.Number ||
                    lows[i].ValueKind != JsonValueKind.Number ||
                    closes[i].ValueKind != JsonValueKind.Number)
                    continue;

                var istTime = DateTimeOffset.FromUnixTimeSeconds(timestamps[i].GetInt64()).UtcDateTime.AddHours(5.5);
                candles.Add((DateOnly.FromDateTime(istTime),
                    opens[i].GetDouble(), highs[i].GetDouble(), lows[i].GetDouble(), closes[i].GetDouble()));
            }

            if (candles.Count < 2) return null;

            var today = candles[^1];
            var prev = candles[^2];

            // x = highest price in the previous 6 months (today's candle excluded).
            // Skip stocks listed too recently to have ~6 months of data (about 123 trading days in 6 months).
            double? sixMonthHigh = candles.Count >= 100
                ? candles.Take(candles.Count - 1).Max(c => c.H)
                : null;

            return new Quote(symbol, today.Date, today.O, today.H, today.L, today.C, prev.C, sixMonthHigh);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogWarning(ex, "Failed to fetch quote for {Symbol}", symbol);
            return null;
        }
    }
}
