using FinalStation.Application;
using FinalStation.Domain;
using Microsoft.EntityFrameworkCore;

namespace FinalStation.Infrastructure.Persistence;

/// <summary>The permanent scan records, in the SQLite database.</summary>
public sealed class EfScanRepository : IScanRepository
{
    private readonly IDbContextFactory<FinalStationDbContext> _factory;

    public EfScanRepository(IDbContextFactory<FinalStationDbContext> factory) => _factory = factory;

    public async Task AddAsync(ScanRecord record, CancellationToken cancellationToken = default)
    {
        await using var db = await _factory.CreateDbContextAsync(cancellationToken);
        db.Scans.Add(record);
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<ScanRecord?> FindLatestAsync(string partNumber, CancellationToken cancellationToken = default)
    {
        await using var db = await _factory.CreateDbContextAsync(cancellationToken);
        return await db.Scans.AsNoTracking()
            .Where(x => x.PartNumber == partNumber)
            .OrderByDescending(x => x.Id)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<ScanRecord>> GetRecentAsync(int count, CancellationToken cancellationToken = default)
    {
        await using var db = await _factory.CreateDbContextAsync(cancellationToken);
        return await db.Scans.AsNoTracking()
            .OrderByDescending(x => x.Id)
            .Take(Math.Max(1, count))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<ScanRecord>> QueryAsync(ScanQuery query, CancellationToken cancellationToken = default)
    {
        await using var db = await _factory.CreateDbContextAsync(cancellationToken);
        IQueryable<ScanRecord> items = db.Scans.AsNoTracking();

        if (query.FromUtc is { } from) items = items.Where(x => x.ScannedAtUtc >= from);
        if (query.ToUtc is { } to) items = items.Where(x => x.ScannedAtUtc < to);
        if (!string.IsNullOrWhiteSpace(query.ShiftName)) items = items.Where(x => x.ShiftName == query.ShiftName);
        if (!string.IsNullOrWhiteSpace(query.PartCode)) items = items.Where(x => x.PartCode == query.PartCode);
        if (query.Status is { } status) items = items.Where(x => x.Status == status);
        if (!string.IsNullOrWhiteSpace(query.PartNumberContains))
            items = items.Where(x => x.PartNumber.Contains(query.PartNumberContains));

        return await items
            .OrderByDescending(x => x.Id)
            .Take(Math.Max(1, query.Limit))
            .ToListAsync(cancellationToken);
    }

    public async Task<ShiftTotals> GetShiftTotalsAsync(DateOnly shiftDate, string shiftName, CancellationToken cancellationToken = default)
    {
        await using var db = await _factory.CreateDbContextAsync(cancellationToken);
        var counts = await db.Scans.AsNoTracking()
            .Where(x => x.ShiftDate == shiftDate && x.ShiftName == shiftName)
            .GroupBy(x => x.Status)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .ToListAsync(cancellationToken);

        int Of(FinalStatus s) => counts.FirstOrDefault(c => c.Status == s)?.Count ?? 0;
        return new ShiftTotals(Of(FinalStatus.Ok), Of(FinalStatus.Ng), Of(FinalStatus.OkVerified));
    }
}
