using Microsoft.AspNetCore.Mvc;
using StockScanner.Api.Models;
using StockScanner.Api.Services;

namespace StockScanner.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class StocksController : ControllerBase
{
    private readonly StockScanService _scan;

    public StocksController(StockScanService scan) => _scan = scan;

    /// <summary>Saved data from the DB (no external API call).</summary>
    [HttpGet]
    public async Task<ActionResult<List<StockRecord>>> Get(
        [FromQuery] bool selectedOnly, [FromQuery] bool sixMonthOnly, CancellationToken ct)
        => await _scan.GetLatestAsync(selectedOnly, sixMonthOnly, ct);

    /// <summary>"Get All Stocks" button: calls the market-data API now, saves to DB, returns the rows.</summary>
    [HttpPost("fetch")]
    public async Task<ActionResult<ScanResult>> Fetch(CancellationToken ct)
    {
        var result = await _scan.RunScanAsync(ct);
        if (result.Fetched == 0)
            return StatusCode(502, new { message = $"Market data API returned nothing for {result.Universe} stocks. Check internet access or try again later." });
        return result;
    }
}
