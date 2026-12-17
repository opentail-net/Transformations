using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace Transformations.Tests;

[TestFixture]
public class LegacyUtilityBoundaryTests
{
    [TestCase("256")]
    [TestCase("999")]
    public void ByteConversion_OverflowReturnsDefault(string text)
    {
        Assert.That(BasicTypeConverter.ConvertTo<byte>(text), Is.Zero);
    }

    [Test]
    public void IntegerConversions_RespectBounds()
    {
        Assert.That(BasicTypeConverter.ConvertTo<short>("32768"), Is.Zero);
        Assert.That(BasicTypeConverter.ConvertTo<ushort>("65536"), Is.Zero);
        Assert.That(BasicTypeConverter.ConvertTo<int>("2147483648"), Is.Zero);
        Assert.That(BasicTypeConverter.ConvertTo<uint>("4294967296"), Is.Zero);
        Assert.That(BasicTypeConverter.ConvertTo<long>("9223372036854775808"), Is.Zero);
        Assert.That(BasicTypeConverter.ConvertTo<ulong>("18446744073709551616"), Is.Zero);
        Assert.That(BasicTypeConverter.ConvertTo<sbyte>("128"), Is.Zero);
        Assert.That(BasicTypeConverter.ConvertTo<int>("-2147483648"), Is.EqualTo(int.MinValue));
        Assert.That(BasicTypeConverter.ConvertTo<uint>("4294967295"), Is.EqualTo(uint.MaxValue));
        Assert.That(BasicTypeConverter.ConvertTo<ulong>("18446744073709551615"), Is.EqualTo(ulong.MaxValue));
    }

    [Test]
    public void MonthHelpers_RejectInvalidDayOfWeek()
    {
        var date = new DateTime(2026, 12, 17);
        Assert.Throws<ArgumentOutOfRangeException>(() => DateHelper.FirstOfMonth(date, (DayOfWeek)99));
        Assert.Throws<ArgumentOutOfRangeException>(() => DateHelper.LastOfMonth(date, (DayOfWeek)99));
    }

    [Test]
    public void SetTime_ClampsWithoutTickOverflow()
    {
        var date = new DateTime(2026, 12, 17);
        Assert.That(DateHelper.SetTime(date, TimeSpan.MaxValue), Is.EqualTo(DateTime.MaxValue));
        Assert.That(DateHelper.SetTime(date, TimeSpan.MinValue), Is.EqualTo(DateTime.MinValue));
    }

    [Test]
    public void AddRange_AllowsCollectionAsItsOwnSource()
    {
        var values = new List<int> { 1, 2 };
        CollectionHelper.AddRange<int>(values, (IEnumerable<int>)values);
        Assert.That(values, Is.EqualTo(new[] { 1, 2, 1, 2 }));
    }
}