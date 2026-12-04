using System.Text;

namespace StockScanner.Api.Services;

public record Instrument(string Symbol, string Name);

/// <summary>
/// Loads every listed NSE equity from NSE's official EQUITY_L.csv (free, no key).
/// The last successful download is cached next to the app (nse_symbols.csv) and used if NSE is unreachable.
/// If neither works, falls back to Scanner:FallbackSymbols from appsettings.json.
/// </summary>
public class NseUniverseProvider
{
    private const string Url = "https://nsearchives.nseindia.com/content/equities/EQUITY_L.csv";

    private readonly HttpClient _http;
    private readonly IConfiguration _config;
    private readonly ILogger<NseUniverseProvider> _log;

    public NseUniverseProvider(HttpClient http, IConfiguration config, ILogger<NseUniverseProvider> log)
    {
        _http = http;
        _config = config;
        _log = log;
    }

    public async Task<List<Instrument>> GetInstrumentsAsync(CancellationToken ct)
    {
        var cachePath = Path.Combine(AppContext.BaseDirectory, "nse_symbols.csv");
        string? csv = null;

        try
        {
            csv = await _http.GetStringAsync(Url, ct);
            await File.WriteAllTextAsync(cachePath, csv, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogWarning(ex, "Could not download NSE symbol list, trying cache");
            if (File.Exists(cachePath)) csv = await File.ReadAllTextAsync(cachePath, ct);
        }

        var list = csv != null ? Parse(csv) : new List<Instrument>();

        if (list.Count == 0)
        {
            _log.LogWarning("Using FallbackSymbols from appsettings.json");
            var fallback = _config.GetSection("Scanner:FallbackSymbols").Get<string[]>() ?? Array.Empty<string>();
            list = fallback.Select(s => new Instrument(s, s)).ToList();
        }

        _log.LogInformation("Universe: {Count} symbols", list.Count);
        return list;
    }

    private List<Instrument> Parse(string csv)
    {
        var allowedSeries = _config.GetSection("Scanner:Series").Get<string[]>() ?? new[] { "EQ" };
        var lines = csv.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var result = new List<Instrument>();
        if (lines.Length < 2) return result;

        var header = SplitCsv(lines[0].TrimEnd('\r')).Select(h => h.Trim().ToUpperInvariant()).ToList();
        int iSymbol = header.IndexOf("SYMBOL");
        int iName = header.IndexOf("NAME OF COMPANY");
        int iSeries = header.IndexOf("SERIES");
        if (iSymbol < 0 || iSeries < 0) return result;

        for (int i = 1; i < lines.Length; i++)
        {
            var cols = SplitCsv(lines[i].TrimEnd('\r'));
            if (cols.Count <= Math.Max(iSymbol, iSeries)) continue;

            var series = cols[iSeries].Trim();
            if (!allowedSeries.Contains(series)) continue;

            var symbol = cols[iSymbol].Trim();
            if (symbol.Length == 0) continue;

            var name = iName >= 0 && iName < cols.Count ? cols[iName].Trim() : symbol;
            result.Add(new Instrument(symbol, name.Length == 0 ? symbol : name));
        }

        return result;
    }

    private static List<string> SplitCsv(string line)
    {
        var cols = new List<string>();
        var sb = new StringBuilder();
        bool inQuotes = false;

        foreach (var ch in line)
        {
            if (ch == '"') inQuotes = !inQuotes;
            else if (ch == ',' && !inQuotes) { cols.Add(sb.ToString()); sb.Clear(); }
            else sb.Append(ch);
        }

        cols.Add(sb.ToString());
        return cols;
    }
}
