using Microsoft.EntityFrameworkCore;
using StockScanner.Api.Models;

namespace StockScanner.Api.Data;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<StockRecord> Stocks => Set<StockRecord>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<AppUser>().HasKey(u => u.UserId);
        b.Entity<StockRecord>().HasKey(s => s.StockId);
        // One row per user + symbol + trading day, so re-fetching the same day updates instead of duplicating.
        b.Entity<StockRecord>().HasIndex(s => new { s.UserId, s.Symbol, s.TradingDate }).IsUnique();
    }
}
