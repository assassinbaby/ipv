namespace FinalStation.Domain;

/// <summary>A work shift. A shift whose End is earlier than its Start runs through midnight (for example 22:00 to 06:00).</summary>
public sealed record Shift(string Name, TimeOnly Start, TimeOnly End);

/// <summary>The shift a moment belongs to, and the DATE that shift started on (a night shift after midnight belongs to the day before).</summary>
public readonly record struct ShiftInfo(string Name, DateOnly Date);

public static class ShiftResolver
{
    public const string Unassigned = "Unassigned";

    /// <summary>Finds the shift for a local time. Returns <see cref="Unassigned"/> (dated with the calendar day) when no shift covers it.</summary>
    public static ShiftInfo Resolve(IReadOnlyList<Shift> shifts, DateTime localTime)
    {
        var date = DateOnly.FromDateTime(localTime);
        var time = TimeOnly.FromDateTime(localTime);

        foreach (var shift in shifts)
        {
            if (shift.Start < shift.End)
            {
                if (time >= shift.Start && time < shift.End)
                    return new ShiftInfo(shift.Name, date);
            }
            else
            {
                // Through midnight (or a full 24-hour shift when Start == End).
                if (time >= shift.Start)
                    return new ShiftInfo(shift.Name, date);
                if (time < shift.End || shift.Start == shift.End)
                    return new ShiftInfo(shift.Name, date.AddDays(-1));
            }
        }

        return new ShiftInfo(Unassigned, date);
    }
}
