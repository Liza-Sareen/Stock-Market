namespace StockScanner.Api.Models;

// Users table from your diagram (Name is a string; it was FLOAT in the sketch).
public class AppUser
{
    public Guid UserId { get; set; }
    public string AccountName { get; set; } = "";
    public string PassHash { get; set; } = "";
    public string Name { get; set; } = "";
}

// Stocks table from your diagram, plus High/Low/Close so the full OHLC is stored.
public class StockRecord
{
    public Guid StockId { get; set; }
    public Guid UserId { get; set; }
    public string Symbol { get; set; } = "";
    public string StockName { get; set; } = "";

    public double TodayOpeningPrice { get; set; }
    public double High { get; set; }
    public double Low { get; set; }
    public double Close { get; set; }              // live price during market hours, final close after 3:30 PM
    public double LastDayClosingPrice { get; set; }
    public double GapPercent { get; set; }
    public double SixMonthHigh { get; set; }        // x: highest price in the prior 6 months
    public bool IsSixMonthRecord { get; set; }      // y > x, where y = Close

    public string DayOfRecord { get; set; } = "";  // e.g. "Friday"
    public DateOnly TradingDate { get; set; }
    public DateTime TimeOfRecord { get; set; }     // UTC time when we saved it
    public bool IsSelected { get; set; }
}
