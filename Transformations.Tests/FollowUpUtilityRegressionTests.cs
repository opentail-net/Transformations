using System;
using System.Collections;
using System.Collections.Generic;
using System.Data;
using NUnit.Framework;

namespace Transformations.Tests;

[TestFixture]
public class FollowUpUtilityRegressionTests
{
    [TestCase("javascript:alert(1)", false)]
    [TestCase("JaVaScRiPt:alert(1)", false)]
    [TestCase("data:text/html,hello", false)]
    [TestCase("file:///etc/passwd", false)]
    [TestCase("vbscript:msgbox(1)", false)]
    [TestCase("//example.com/path", false)]
    [TestCase("/\\example.com", false)]
    [TestCase(" javaScript:alert(1)", false)]
    [TestCase("java\tscript:alert(1)", false)]
    [TestCase("https://example.com/path?a=1&b=2", true)]
    [TestCase("http://example.com", true)]
    [TestCase("/account/profile", true)]
    [TestCase("../profile", true)]
    [TestCase("?page=2", true)]
    [TestCase("#section", true)]
    [TestCase("relative", true)]
    public void BootstrapLinks_ValidateBothOverloads(string url, bool allowed)
    {
        var table = new DataTable();
        table.Columns.Add("Name");
        table.Columns.Add("Url");
        table.Rows.Add("<label>", url);
        var tableHtml = table.ConvertToBootstrapOptionList("Name", "Url");
        var tupleHtml = new[] { ("<label>", url) }.ToBootstrapOptionList();
        Assert.That(tableHtml, Is.EqualTo(tupleHtml));
        Assert.That(tableHtml.Contains("<a "), Is.EqualTo(allowed));
        if (allowed) Assert.That(tableHtml, Does.Contain("&lt;label&gt;"));
    }

    [TestCase(TimeSpanHelper.OutputFormat.VerboseTotalTime)]
    [TestCase(TimeSpanHelper.OutputFormat.ShorthandTotalTime)]
    [TestCase(TimeSpanHelper.OutputFormat.VerboseTime)]
    [TestCase(TimeSpanHelper.OutputFormat.ShorthandTime)]
    [TestCase(TimeSpanHelper.OutputFormat.hhmm)]
    [TestCase(TimeSpanHelper.OutputFormat.hhmmss)]
    public void DurationFormatting_PreservesSignAndHandlesMinimum(TimeSpanHelper.OutputFormat format)
    {
        var duration = TimeSpan.FromHours(2);
        Assert.That((-duration).ToReadableTimeString(format), Is.EqualTo("-" + duration.ToReadableTimeString(format)));
        Assert.That(TimeSpan.MinValue.ToReadableTimeString(format),
            Is.EqualTo("-" + TimeSpan.MaxValue.ToReadableTimeString(format)));
    }

    [Test]
    public void DurationFormatting_NegativeHoursUsesHours()
    {
        Assert.That(TimeSpan.FromHours(-2).ToReadableTimeString(), Is.EqualTo("-02h:00m:00s:000ms"));
        Assert.That(TimeSpan.FromHours(-2).ToReadableTimeString((TimeSpanHelper.OutputFormat)999),
            Is.EqualTo("Unknown format."));
    }

    [Test]
    public void DateDiff_AllIntervalsCountBoundariesOrCompletedUnits()
    {
        var start = new DateTime(2022, 12, 31, 23, 59, 59, 999).AddTicks(9999);
        var end = start.AddTicks(1);
        foreach (DateHelper.DateInterval interval in Enum.GetValues<DateHelper.DateInterval>())
        {
            Assert.That(start.DateDiff(interval, end, false), Is.EqualTo(1), interval.ToString());
            Assert.That(end.DateDiff(interval, start, false), Is.EqualTo(-1), interval.ToString());
            Assert.That(start.DateDiff(interval, end), Is.Zero, interval.ToString());
            Assert.That(end.DateDiff(interval, start, true), Is.Zero, interval.ToString());
        }
    }

    [Test]
    public void DateDiff_CompletedCalendarIntervalsClampToMonthEnd()
    {
        var january = new DateTime(2023, 1, 31);
        var february = new DateTime(2023, 2, 28);
        Assert.That(january.DateDiff(DateHelper.DateInterval.Month, february), Is.EqualTo(1));
        Assert.That(february.DateDiff(DateHelper.DateInterval.Month, january), Is.EqualTo(-1));
        Assert.That(new DateTime(2024, 2, 29).DateDiff(DateHelper.DateInterval.Year, new DateTime(2025, 2, 28)), Is.EqualTo(1));
        Assert.That(new DateTime(2024, 3, 31).DateDiff(DateHelper.DateInterval.Quarter, new DateTime(2024, 4, 1), false), Is.EqualTo(1));
        Assert.That(new DateTime(2024, 3, 31).DateDiff(DateHelper.DateInterval.Quarter, new DateTime(2024, 4, 1)), Is.Zero);
        Assert.Throws<ArgumentOutOfRangeException>(() => january.DateDiff((DateHelper.DateInterval)999, february));
    }

    [Test]
    public void CollectionJoining_PreservesLeadingEmptyValuesAndSkipsNulls()
    {
        var values = new string?[] { "", null, "A", "" };
        Assert.That(CollectionConvertor.ConvertToString<string?>(values, ","), Is.EqualTo(",A,"));
        Assert.That(CollectionConvertor.ConvertToString(new object?[] { "", null, "A", "" }, ","), Is.EqualTo(",A,"));
        Assert.That(CollectionConvertor.ConvertToString((IList)new ArrayList(values), ","), Is.EqualTo(",A,"));
    }
}
