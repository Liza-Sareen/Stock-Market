using Microsoft.EntityFrameworkCore;
using StockScanner.Api.Data;
using StockScanner.Api.Jobs;
using StockScanner.Api.Models;
using StockScanner.Api.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();

builder.Services.AddDbContext<AppDbContext>(o =>
    o.UseNpgsql(builder.Configuration.GetConnectionString("Default")));

// Free market data (no key). Swap this line to use another provider (e.g. Angel One SmartAPI).
builder.Services.AddHttpClient<IMarketDataProvider, YahooFinanceProvider>(c =>
{
    c.Timeout = TimeSpan.FromSeconds(20);
    c.DefaultRequestHeaders.UserAgent.ParseAdd(
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0 Safari/537.36");
});

// Full list of NSE-listed stocks (official NSE csv).
builder.Services.AddHttpClient<NseUniverseProvider>(c =>
{
    c.Timeout = TimeSpan.FromSeconds(30);
    c.DefaultRequestHeaders.UserAgent.ParseAdd(
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0 Safari/537.36");
});

builder.Services.AddScoped<StockScanService>();
builder.Services.AddHostedService<DailyScanWorker>();

builder.Services.AddCors(o => o.AddPolicy("ui", p =>
    p.WithOrigins("http://localhost:4200").AllowAnyHeader().AllowAnyMethod()));

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    db.Database.EnsureCreated();

    // EnsureCreated never alters existing tables, so add newer columns by hand (safe to run repeatedly).
    db.Database.ExecuteSqlRaw("ALTER TABLE \"Stocks\" ADD COLUMN IF NOT EXISTS \"SixMonthHigh\" double precision NOT NULL DEFAULT 0");
    db.Database.ExecuteSqlRaw("ALTER TABLE \"Stocks\" ADD COLUMN IF NOT EXISTS \"IsSixMonthRecord\" boolean NOT NULL DEFAULT false");

    if (!db.Users.Any())
    {
        db.Users.Add(new AppUser
        {
            UserId = Guid.NewGuid(),
            AccountName = "default",
            PassHash = "",
            Name = "Default User"
        });
        db.SaveChanges();
    }
}

app.UseCors("ui");
app.MapControllers();
app.Run();
