using FinalStation.Domain;

namespace FinalStation.Tests;

public class VerificationRulesTests
{
    private static StationCheck C(StationOutcome o) => new("S", o);

    [Fact]
    public void All_stations_pass_is_ok() =>
        Assert.Equal(FinalStatus.Ok, VerificationRules.DecideFirstScan(new[] { C(StationOutcome.Pass), C(StationOutcome.Pass) }));

    [Fact]
    public void One_fail_is_ng() =>
        Assert.Equal(FinalStatus.Ng, VerificationRules.DecideFirstScan(new[] { C(StationOutcome.Pass), C(StationOutcome.Fail) }));

    [Fact]
    public void One_missing_record_is_ng() =>
        Assert.Equal(FinalStatus.Ng, VerificationRules.DecideFirstScan(new[] { C(StationOutcome.Pass), C(StationOutcome.NoRecord) }));

    [Fact]
    public void No_stations_is_ng() =>
        Assert.Equal(FinalStatus.Ng, VerificationRules.DecideFirstScan(Array.Empty<StationCheck>()));
}

public class ShiftResolverTests
{
    private static readonly Shift[] Shifts =
    {
        new("Shift 1", new TimeOnly(6, 0), new TimeOnly(14, 0)),
        new("Shift 2", new TimeOnly(14, 0), new TimeOnly(22, 0)),
        new("Shift 3", new TimeOnly(22, 0), new TimeOnly(6, 0)),
    };

    [Theory]
    [InlineData(6, 0, "Shift 1")]
    [InlineData(13, 59, "Shift 1")]
    [InlineData(14, 0, "Shift 2")]
    [InlineData(21, 59, "Shift 2")]
    [InlineData(22, 0, "Shift 3")]
    public void Finds_the_shift(int hour, int minute, string expected) =>
        Assert.Equal(expected, ShiftResolver.Resolve(Shifts, new DateTime(2026, 12, 14, hour, minute, 0)).Name);

    [Fact]
    public void Night_shift_before_midnight_belongs_to_the_same_day()
    {
        var info = ShiftResolver.Resolve(Shifts, new DateTime(2026, 12, 14, 23, 30, 0));
        Assert.Equal("Shift 3", info.Name);
        Assert.Equal(new DateOnly(2026, 12, 14), info.Date);
    }

    [Fact]
    public void Night_shift_after_midnight_belongs_to_the_day_before()
    {
        var info = ShiftResolver.Resolve(Shifts, new DateTime(2026, 12, 15, 2, 0, 0));
        Assert.Equal("Shift 3", info.Name);
        Assert.Equal(new DateOnly(2026, 12, 14), info.Date);
    }

    [Fact]
    public void No_matching_shift_is_unassigned()
    {
        var info = ShiftResolver.Resolve(Array.Empty<Shift>(), new DateTime(2026, 12, 14, 10, 0, 0));
        Assert.Equal(ShiftResolver.Unassigned, info.Name);
        Assert.Equal(new DateOnly(2026, 12, 14), info.Date);
    }
}

public class PartNumberTests
{
    [Theory]
    [InlineData("  123478903\r\n", "123478903")]
    [InlineData("﻿123", "123")]
    [InlineData("", "")]
    [InlineData(null, "")]
    public void Normalizes_the_ends(string? raw, string expected) => Assert.Equal(expected, PartNumber.Normalize(raw));

    [Fact]
    public void Keeps_the_inside_and_case() => Assert.Equal("ab 12", PartNumber.Normalize(" ab 12 "));
}
