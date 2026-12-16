using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace FinalStation.Infrastructure.Persistence;

/// <summary>Used only by the "dotnet ef" tool to create migrations. Not used by the application.</summary>
public sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<FinalStationDbContext>
{
    public FinalStationDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<FinalStationDbContext>()
            .UseSqlite("Data Source=design-time.db")
            .Options;
        return new FinalStationDbContext(options);
    }
}
