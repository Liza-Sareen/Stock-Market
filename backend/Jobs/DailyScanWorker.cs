using StockScanner.Api.Services;

namespace StockScanner.Api.Jobs;

/// <summary>
/// Runs the scan once per trading day (Mon-Fri) at the configured IST time (default 09:15).
/// Yahoo's feed can lag a minute or two after the open, so if today's candle isn't there yet it retries
/// every minute (up to 5 times). On NSE holidays no candle appears and it simply gives up for that day.
/// </summary>
public class DailyScanWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IConfiguration _config;
    private readonly ILogger<DailyScanWorker> _log;

    public DailyScanWorker(IServiceScopeFactory scopeFactory, IConfiguration config, ILogger<DailyScanWorker> log)
    {
        _scopeFactory = scopeFactory;
        _config = config;
        _log = log;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var ist = GetIstZone();
        var scanTime = TimeOnly.Parse(_config["Scanner:ScanTimeIst"] ?? "09:15");

        while (!stoppingToken.IsCancellationRequested)
        {
            var nowIst = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, ist);
            var next = nowIst.Date + scanTime.ToTimeSpan();
            if (next <= nowIst) next = next.AddDays(1);
            while (next.DayOfWeek == DayOfWeek.Saturday || next.DayOfWeek == DayOfWeek.Sunday)
                next = next.AddDays(1);

            _log.LogInformation("Next scan at {Next} IST", next);

            try
            {
                await Task.Delay(next - nowIst, stoppingToken);
                await RunWithRetryAsync(DateOnly.FromDateTime(next), stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                _log.LogError(ex, "Scheduled scan failed");
                await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
            }
        }
    }

    private async Task RunWithRetryAsync(DateOnly tradingDay, CancellationToken ct)
    {
        for (int attempt = 1; attempt <= 5; attempt++)
        {
            using var scope = _scopeFactory.CreateScope();
            var service = scope.ServiceProvider.GetRequiredService<StockScanService>();
            var rows = (await service.RunScanAsync(ct)).Rows;

            if (rows.Any(r => r.TradingDate == tradingDay))
            {
                _log.LogInformation("Scan for {Day} saved ({Count} rows)", tradingDay, rows.Count);
                return;
            }

            _log.LogWarning("No candle for {Day} yet (attempt {Attempt}/5)", tradingDay, attempt);
            await Task.Delay(TimeSpan.FromMinutes(1), ct);
        }
    }

    private static TimeZoneInfo GetIstZone()
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById("Asia/Kolkata"); }
        catch (TimeZoneNotFoundException) { return TimeZoneInfo.FindSystemTimeZoneById("India Standard Time"); }
    }
}
