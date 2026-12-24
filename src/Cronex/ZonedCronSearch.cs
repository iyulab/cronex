namespace Cronex;

/// <summary>
/// Finds the next occurrence of a cron schedule on the clock of a time zone, across clock changes.
/// </summary>
/// <remarks>
/// The search works on instants, never on a local time alone, so its result is always later than the
/// time it started from. Around a clock change there are two clocks, the one before and the one after:
/// <list type="bullet">
/// <item>Clock moves ahead: the old clock keeps running for the length of the gap, which places what
/// the gap would have held at its shifted time (02:30 becomes 03:30). The new clock starts at the
/// change, and an instant both clocks name is one occurrence.</item>
/// <item>Clock moves back: an interval schedule runs on both clocks, so it fires through the repeated
/// period twice. A fixed-time schedule skips the repeat.</item>
/// </list>
/// </remarks>
internal static class ZonedCronSearch
{
    // Longer than any offset change (a zone that crosses the date line moves by 24 hours) and shorter
    // than the distance between two changes.
    private static readonly TimeSpan Reach = TimeSpan.FromHours(25);

    private static readonly TimeSpan Step = TimeSpan.FromSeconds(1);

    private readonly record struct ClockChange(DateTime At, TimeSpan Before, TimeSpan After)
    {
        public bool MovesAhead => After > Before;

        /// <summary>End of the period in which the two clocks disagree about what is gone or repeated.</summary>
        public DateTime Settled => At + (After - Before).Duration();
    }

    public static DateTimeOffset? Next(CronSchedule schedule, DateTimeOffset from, TimeZoneInfo zone)
    {
        var cursor = from.UtcDateTime; // exclusive
        DateTime? carried = null; // from the old clock, still running through a gap

        if (FindChange(zone, Subtract(cursor, Reach), cursor) is { } last && cursor < last.Settled)
        {
            if (last.MovesAhead)
                carried = NextOnOldClock(schedule, cursor, last);
            else if (!IsInterval(schedule))
                cursor = last.Settled - Step;
        }

        var offset = zone.GetUtcOffset(cursor);
        var scanFrom = cursor;

        while (true)
        {
            if (schedule.Next(cursor + offset) is not { } local)
                return ToZone(carried, zone);

            var candidate = DateTime.SpecifyKind(local - offset, DateTimeKind.Utc);
            var horizon = Earlier(candidate, scanFrom + Reach);

            if (FindChange(zone, scanFrom, horizon) is { } change)
            {
                if (change.MovesAhead)
                    carried = NextOnOldClock(schedule, cursor, change);
                else if (candidate < change.At)
                    return ToZone(Earlier(candidate, carried), zone);

                // Continue on the new clock; the cursor is exclusive, hence one step back.
                cursor = change.MovesAhead || IsInterval(schedule) ? change.At - Step : change.Settled - Step;
                scanFrom = cursor < change.At ? change.At : cursor;
                offset = change.After;
                continue;
            }

            if (candidate <= horizon)
                return ToZone(Earlier(candidate, carried), zone);

            // Nothing matches between here and the candidate, so go to just before it and look at the
            // offset that applies there.
            var near = candidate - Reach;
            cursor = near > horizon ? near : horizon;
            scanFrom = cursor;
            offset = zone.GetUtcOffset(cursor);
        }
    }

    /// <summary>
    /// Whether the schedule recurs by an interval rather than at fixed times: its second, minute or
    /// hour field contains a wildcard, a range or a step.
    /// </summary>
    private static bool IsInterval(CronSchedule schedule) =>
        Repeats(schedule.Second) || Repeats(schedule.Minute) || Repeats(schedule.Hour);

    private static bool Repeats(CronField field) =>
        field.Entries.Any(entry => entry.Kind != CronFieldEntryKind.Value);

    private static DateTime? NextOnOldClock(CronSchedule schedule, DateTime cursor, ClockChange change)
    {
        if (schedule.Next(cursor + change.Before) is not { } local)
            return null;

        var candidate = DateTime.SpecifyKind(local - change.Before, DateTimeKind.Utc);
        return candidate < change.Settled ? candidate : null;
    }

    /// <summary>Finds the change of offset in (<paramref name="after"/>, <paramref name="until"/>].</summary>
    private static ClockChange? FindChange(TimeZoneInfo zone, DateTime after, DateTime until)
    {
        var before = zone.GetUtcOffset(after);
        var changed = zone.GetUtcOffset(until);
        if (before == changed)
            return null;

        while (until.Ticks - after.Ticks > 1)
        {
            var middle = new DateTime(after.Ticks + ((until.Ticks - after.Ticks) / 2), DateTimeKind.Utc);
            if (zone.GetUtcOffset(middle) == before)
                after = middle;
            else
                until = middle;
        }

        return new ClockChange(until, before, changed);
    }

    private static DateTime Subtract(DateTime value, TimeSpan span) =>
        value.Ticks > span.Ticks ? value - span : DateTime.SpecifyKind(DateTime.MinValue, DateTimeKind.Utc);

    private static DateTime Earlier(DateTime value, DateTime? other) =>
        other is { } o && o < value ? o : value;

    private static DateTimeOffset? ToZone(DateTime? utc, TimeZoneInfo zone) =>
        utc is { } instant ? TimeZoneInfo.ConvertTime(new DateTimeOffset(instant), zone) : null;
}
