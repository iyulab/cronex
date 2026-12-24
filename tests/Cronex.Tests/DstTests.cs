using Shouldly;
using Xunit;

namespace Cronex.Tests;

/// <summary>
/// DST spring-forward and fall-back tests.
/// Uses US Eastern Time for testing.
/// </summary>
public class DstTests
{
    private static TimeZoneInfo GetEasternTz()
    {
        // Try IANA first (Linux), then Windows ID
        try { return TimeZoneInfo.FindSystemTimeZoneById("America/New_York"); }
        catch (TimeZoneNotFoundException)
        {
            return TimeZoneInfo.FindSystemTimeZoneById("Eastern Standard Time");
        }
    }

    private static string GetEasternTzId()
    {
        try
        {
            TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
            return "America/New_York";
        }
        catch (TimeZoneNotFoundException)
        {
            return "Eastern Standard Time";
        }
    }

    [Fact]
    public void Next_SpringForward_SkipsInvalidTime()
    {
        // America/New_York: 2026-03-08 02:00 → 03:00 (spring-forward)
        var tzId = GetEasternTzId();
        var expr = CronexExpression.Parse($"TZ={tzId} 30 2 * * *");
        // From before the gap
        var from = new DateTimeOffset(2026, 3, 8, 0, 0, 0, TimeSpan.FromHours(-5));
        var next = expr.GetNextOccurrence(from);

        // 02:30 doesn't exist — should skip to next valid occurrence
        next.ShouldNotBeNull();

        // The result should NOT be UTC 07:30 (which would be invalid 02:30 EST)
        // It should be the next valid 02:30 (March 9th or later)
        var tz = GetEasternTz();
        var localTime = TimeZoneInfo.ConvertTime(next!.Value, tz);
        tz.IsInvalidTime(localTime.DateTime).ShouldBeFalse(
            $"Result {next.Value} converts to invalid local time {localTime}");
    }

    [Fact]
    public void Next_FallBack_FiresOncePerDay()
    {
        // America/New_York: 2026-11-01 02:00 → 01:00 (fall-back)
        var tzId = GetEasternTzId();
        var expr = CronexExpression.Parse($"TZ={tzId} 30 1 * * *");
        // From before fall-back
        var from = new DateTimeOffset(2026, 11, 1, 0, 0, 0, TimeSpan.FromHours(-4));
        var occurrences = expr.Enumerate(from, 2).ToList();

        occurrences.Count.ShouldBe(2);
        // 01:30 exists twice (EDT and EST), but should fire only once per day
        var gap = occurrences[1] - occurrences[0];
        gap.TotalHours.ShouldBeGreaterThan(23);
    }

    [Fact]
    public void ResolveLocalTime_NormalTime_ReturnsCorrectOffset()
    {
        var tzId = GetEasternTzId();
        var expr = CronexExpression.Parse($"TZ={tzId} 0 12 * * *");
        // July 1st 2026 — EDT (UTC-4)
        var from = new DateTimeOffset(2026, 7, 1, 0, 0, 0, TimeSpan.FromHours(-4));
        var next = expr.GetNextOccurrence(from);

        next.ShouldNotBeNull();
        var tz = GetEasternTz();
        var local = TimeZoneInfo.ConvertTime(next!.Value, tz);
        local.Hour.ShouldBe(12);
    }

    [Fact]
    public void Next_WithTimezone_RespectsTimezone()
    {
        var tzId = GetEasternTzId();
        var expr = CronexExpression.Parse($"TZ={tzId} 0 9 * * MON");
        // From Monday midnight UTC
        var from = new DateTimeOffset(2026, 1, 5, 0, 0, 0, TimeSpan.Zero);
        var next = expr.GetNextOccurrence(from);

        next.ShouldNotBeNull();
        var tz = GetEasternTz();
        var local = TimeZoneInfo.ConvertTime(next!.Value, tz);
        local.Hour.ShouldBe(9);
        local.DayOfWeek.ShouldBe(DayOfWeek.Monday);
    }

    // Every occurrence in a window around the change, written as the zone's own clock shows it.
    [Theory]
    // Clock moves ahead: 02:00 -> 03:00.
    [InlineData("America/New_York", "0 * * * *", "2027-03-14T06:00Z", "2027-03-14T09:00Z", "03:00-04 04:00-04 05:00-04")]
    [InlineData("America/New_York", "*/30 * * * *", "2027-03-14T06:00Z", "2027-03-14T08:00Z", "01:30-05 03:00-04 03:30-04 04:00-04")]
    [InlineData("America/New_York", "30 2 * * *", "2027-03-14T05:00Z", "2027-03-15T12:00Z", "03:30-04 02:30-04")]
    [InlineData("America/New_York", "30 2,3 * * *", "2027-03-14T05:00Z", "2027-03-14T12:00Z", "03:30-04")]
    [InlineData("America/New_York", "0 */2 * * *", "2027-03-14T05:00Z", "2027-03-14T10:00Z", "03:00-04 04:00-04 06:00-04")]
    [InlineData("Europe/Berlin", "0 * * * *", "2027-03-27T23:30Z", "2027-03-28T02:00Z", "01:00+01 03:00+02 04:00+02")]
    [InlineData("America/Santiago", "0 0 * * *", "2027-09-05T03:00Z", "2027-09-06T12:00Z", "01:00-03 00:00-03")]
    [InlineData("Australia/Lord_Howe", "*/30 * * * *", "2027-10-02T14:30Z", "2027-10-02T16:00Z", "01:30+10:30 02:30+11 03:00+11")]
    // Clock moves back: 02:00 -> 01:00.
    [InlineData("America/New_York", "*/30 * * * *", "2027-11-07T04:30Z", "2027-11-07T07:00Z", "01:00-04 01:30-04 01:00-05 01:30-05 02:00-05")]
    [InlineData("America/New_York", "30 * * * *", "2027-11-07T05:00Z", "2027-11-07T08:00Z", "01:30-04 01:30-05 02:30-05")]
    [InlineData("America/New_York", "30 1 * * *", "2027-11-07T05:00Z", "2027-11-08T12:00Z", "01:30-04 01:30-05")] // the second is the next day
    [InlineData("America/New_York", "15,45 1,2 * * *", "2027-11-07T05:00Z", "2027-11-07T12:00Z", "01:15-04 01:45-04 02:15-05 02:45-05")]
    [InlineData("America/Santiago", "0 0 * * *", "2027-04-04T02:30Z", "2027-04-05T12:00Z", "00:00-04 00:00-04")]
    public void Occurrences_AroundAClockChange(string zone, string body, string from, string until, string expected)
    {
        var expr = CronexExpression.Parse($"TZ={zone} {body}");
        var end = Instant(until);

        var actual = expr.Enumerate(Instant(from), 100).TakeWhile(o => o <= end).Select(Show);

        string.Join(' ', actual).ShouldBe(expected);
    }

    [Theory]
    [InlineData("30 1 * * *", "01:30-05 11-08")] // the first pass already ran it
    [InlineData("30 * * * *", "01:30-05 11-07")]
    public void NextOccurrence_AskedInsideTheRepeatedHour(string body, string expected)
    {
        var next = CronexExpression.Parse($"TZ=America/New_York {body}")
            .GetNextOccurrence(Instant("2027-11-07T06:10Z")); // 01:10, second pass

        next.ShouldNotBeNull();
        $"{Show(next.Value)} {next.Value:MM-dd}".ShouldBe(expected);
    }

    private static DateTimeOffset Instant(string text) =>
        DateTimeOffset.Parse(text, System.Globalization.CultureInfo.InvariantCulture);

    private static string Show(DateTimeOffset value) =>
        value.ToString(value.Offset.Minutes == 0 ? "HH:mmzz" : "HH:mmzzz", System.Globalization.CultureInfo.InvariantCulture);
}
