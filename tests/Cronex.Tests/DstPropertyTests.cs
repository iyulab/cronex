using System.Globalization;
using Shouldly;
using Xunit;

namespace Cronex.Tests;

/// <summary>
/// What must hold for every expression around a clock change: the next occurrence is later than the
/// time asked about, and where the question is asked from does not change which occurrences exist.
/// </summary>
public class DstPropertyTests
{
    private static readonly string[] Expressions =
    [
        "0 * * * *", "30 * * * *", "*/30 * * * *", "*/7 * * * *", "0 */2 * * *", "15,45 * * * *",
        "0 2 * * *", "30 2 * * *", "15,45 2 * * *", "0 1 * * *", "30 1 * * *", "15,45 1,2,3 * * *",
        "*/15 1-3 * * *", "0 0 * * *", "30 0 * * *", "59 23 * * *", "*/20 0 * * *", "0 2 * * SUN", "20 */10 * * * *", "0 0 1 1 *",
    ];

    // zone, a UTC day on which its clock changes
    public static TheoryData<string, string> Transitions => new()
    {
        { "America/New_York", "2027-03-14" }, { "America/New_York", "2027-11-07" },
        { "Europe/Berlin", "2027-03-28" }, { "Europe/Berlin", "2027-10-31" },
        { "Europe/London", "2027-03-28" }, { "Europe/London", "2027-10-31" },
        { "Australia/Lord_Howe", "2027-10-02" }, { "Australia/Lord_Howe", "2027-04-03" }, // half an hour
        { "America/Santiago", "2027-09-05" }, { "America/Santiago", "2027-04-04" }, // at midnight
        { "Asia/Seoul", "2027-03-14" }, // no change at all
    };

    [Theory]
    [MemberData(nameof(Transitions))]
    public void NextOccurrence_IsAlwaysLaterThanTheTimeAskedAbout(string zone, string day)
    {
        var start = Day(day).AddDays(-1);
        foreach (var body in Expressions)
        {
            var expr = CronexExpression.Parse($"TZ={zone} {body}");
            for (var from = start; from < start.AddDays(3); from = from.AddMinutes(5))
            {
                var next = expr.GetNextOccurrence(from);
                next.ShouldNotBeNull();
                next.Value.ShouldBeGreaterThan(from, $"{zone} '{body}' asked at {from:O}");
            }
        }
    }

    [Theory]
    [MemberData(nameof(Transitions))]
    public void NextOccurrence_IsTheSameOccurrence_WhereverTheQuestionStarts(string zone, string day)
    {
        var start = Day(day).AddDays(-1);
        var end = start.AddDays(3);
        foreach (var body in Expressions)
        {
            var expr = CronexExpression.Parse($"TZ={zone} {body}");
            var all = new List<DateTimeOffset>();
            foreach (var occurrence in expr.Enumerate(start, 5_000))
            {
                all.Add(occurrence);
                if (occurrence >= end)
                    break;
            }

            all.Zip(all.Skip(1)).ShouldAllBe(p => p.First < p.Second, $"{zone} '{body}' does not move forward");

            var index = 0;
            for (var from = start; from < end; from = from.AddMinutes(5))
            {
                while (all[index] <= from)
                    index++;
                expr.GetNextOccurrence(from).ShouldBe(all[index], $"{zone} '{body}' asked at {from:O}");
            }
        }
    }

    private static DateTimeOffset Day(string day) =>
        new(DateTime.ParseExact(day, "yyyy-MM-dd", CultureInfo.InvariantCulture), TimeSpan.Zero);
}
