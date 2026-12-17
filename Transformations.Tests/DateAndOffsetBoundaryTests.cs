using System.Data;
using NUnit.Framework;

namespace Transformations.Tests;

[TestFixture]
public class DateAndOffsetBoundaryTests
{
    [TestCase(0, TimeSpan.TicksPerDay)]
    [TestCase(1, TimeSpan.TicksPerHour)]
    [TestCase(2, TimeSpan.TicksPerMillisecond)]
    [TestCase(3, TimeSpan.TicksPerMinute)]
    [TestCase(4, TimeSpan.TicksPerSecond)]
    public void SafeAddition_ClampsAtBothBoundaries(int unit, long ticksPerUnit)
    {
        DateTime Add(DateTime date, double amount) => unit switch
        {
            0 => date.AddDaysSafely(amount),
            1 => date.AddHoursSafely(amount),
            2 => date.AddMillisecondsSafely(amount),
            3 => date.AddMinutesSafely(amount),
            _ => date.AddSecondsSafely(amount)
        };
        double amount = 200d / ticksPerUnit;
        Assert.That(Add(DateTime.MaxValue.AddTicks(-100), amount), Is.EqualTo(DateTime.MaxValue));
        Assert.That(Add(DateTime.MinValue.AddTicks(100), -amount), Is.EqualTo(DateTime.MinValue));
        Assert.That(Add(DateTime.UnixEpoch, double.PositiveInfinity), Is.EqualTo(DateTime.MaxValue));
        Assert.That(Add(DateTime.UnixEpoch, double.NegativeInfinity), Is.EqualTo(DateTime.MinValue));
        Assert.Throws<ArgumentOutOfRangeException>(() => Add(DateTime.UnixEpoch, double.NaN));
    }

    [TestCase(2023, 1, 31, 2023, 2, 28, DateHelper.DateInterval.Month, 1)]
    [TestCase(2023, 1, 31, 2023, 4, 30, DateHelper.DateInterval.Quarter, 1)]
    [TestCase(2024, 2, 29, 2025, 2, 28, DateHelper.DateInterval.Year, 1)]
    [TestCase(2023, 1, 31, 2023, 2, 27, DateHelper.DateInterval.Month, 0)]
    public void CompletedIntervals_RespectCalendarClamping(int y1, int m1, int d1, int y2, int m2, int d2,
        DateHelper.DateInterval interval, int expected)
    {
        var start = new DateTime(y1, m1, d1);
        var end = new DateTime(y2, m2, d2);
        Assert.That(start.DateDiff(interval, end), Is.EqualTo(expected));
        Assert.That(end.DateDiff(interval, start), Is.EqualTo(-expected));
    }

    [Test]
    public void NullableOffset_PreservesNativeOffsetAndNull()
    {
        var offset = new DateTimeOffset(2025, 3, 4, 5, 6, 7, TimeSpan.FromHours(5.5));
        using var table = new DataTable();
        table.Columns.Add("Offset", typeof(DateTimeOffset));
        table.Rows.Add(offset);
        table.Rows.Add(DBNull.Value);
        using var reader = table.CreateDataReader();
        Assert.That(reader.Read(), Is.True);
        DateTimeOffset? actual = reader.GetNullableDateTimeOffset("Offset");
        Assert.That(actual, Is.Not.Null);
        Assert.That(actual!.Value.Offset, Is.EqualTo(offset.Offset));
        Assert.That(actual.Value, Is.EqualTo(offset));
        Assert.That(reader.Read(), Is.True);
        Assert.That(reader.GetNullableDateTimeOffset("Offset"), Is.Null);
    }
}
