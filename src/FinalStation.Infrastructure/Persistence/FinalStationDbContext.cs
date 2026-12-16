using FinalStation.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace FinalStation.Infrastructure.Persistence;

public sealed class FinalStationDbContext : DbContext
{
    // SQLite returns dates without a kind; everything stored here is UTC.
    private static readonly ValueConverter<DateTime, DateTime> UtcConverter =
        new(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));

    public FinalStationDbContext(DbContextOptions<FinalStationDbContext> options) : base(options) { }

    public DbSet<ScanRecord> Scans => Set<ScanRecord>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ScanRecord>(e =>
        {
            e.ToTable("Scans");
            e.HasKey(x => x.Id);
            e.Property(x => x.PartNumber).IsRequired().HasMaxLength(64);
            e.Property(x => x.PartCode).IsRequired().HasMaxLength(32);
            e.Property(x => x.ShiftName).IsRequired().HasMaxLength(64);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.VerifiedBy).HasMaxLength(128);
            e.Property(x => x.ScannedAtUtc).HasConversion(UtcConverter);
            e.Property(x => x.VerifiedAtUtc).HasConversion(UtcConverter);

            e.HasIndex(x => x.PartNumber);
            e.HasIndex(x => x.ScannedAtUtc);
            e.HasIndex(x => new { x.ShiftDate, x.ShiftName });

            e.OwnsMany(x => x.Checks, c =>
            {
                c.ToTable("ScanStationChecks");
                c.WithOwner().HasForeignKey("ScanId");
                c.Property<long>("Id").ValueGeneratedOnAdd();
                c.HasKey("Id");
                c.Property(x => x.Station).IsRequired().HasMaxLength(64);
                c.Property(x => x.Outcome).HasConversion<string>().HasMaxLength(16);
                c.Property(x => x.File).HasMaxLength(512);
                c.Property(x => x.FileCreatedUtc).HasConversion(UtcConverter);
            });
        });
    }
}
