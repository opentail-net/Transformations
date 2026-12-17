using System.Collections.Generic;
using System.IO;
using System.Linq;
using System;
using System.Data;
using NUnit.Framework;
using Transformations;

namespace Transformations.Tests;

[TestFixture]
public class DataAndUrlConversionBoundaryTests
{
    public class NullableRecord
    {
        public int? OptionalValue { get; set; }
    }

    public class SampleRecord
    {
        public int Value { get; set; } = -1;
    }

    [Test]
    public void DataTable_NullInFirstRowDoesNotRemoveNullableColumn()
    {
        using var table = new DataTable();
        table.Columns.Add("OptionalValue", typeof(int));
        table.Rows.Add(DBNull.Value);
        table.Rows.Add(42);
        table.Rows.Add(73);
        var result = table.ConvertToList<NullableRecord>(typeTestAndCorrection: true);
        Assert.That(result.ConvertAll(x => x.OptionalValue), Is.EqualTo(new int?[] { null, 42, 73 }));
    }

    [Test]
    public void DataTable_TypeSamplingIncludesLastRow()
    {
        using var table = new DataTable();
        table.Columns.Add("Value", typeof(string));
        table.Rows.Add("42");
        table.Rows.Add("invalid");
        var result = table.ConvertToList<SampleRecord>(typeTestAndCorrection: true);
        Assert.That(result[0].Value, Is.EqualTo(-1));
    }

    [Test]
    public void UnsignedSqlParameters_PreserveMaximumValuesAndMatchNullableOverloads()
    {
        var small = ushort.MaxValue.ToSqlParameter("@small");
        var medium = uint.MaxValue.ToSqlParameter("@medium");
        var large = ulong.MaxValue.ToSqlParameter("@large");
        Assert.That(small.SqlDbType, Is.EqualTo(SqlDbType.Int));
        Assert.That(small.Value, Is.EqualTo((int)ushort.MaxValue));
        Assert.That(medium.SqlDbType, Is.EqualTo(SqlDbType.BigInt));
        Assert.That(medium.Value, Is.EqualTo((long)uint.MaxValue));
        Assert.That(large.SqlDbType, Is.EqualTo(SqlDbType.Decimal));
        Assert.That(large.Value, Is.EqualTo((decimal)ulong.MaxValue));
        Assert.That(large.Precision, Is.EqualTo(20));
        Assert.That(large.Scale, Is.Zero);
        Assert.That(((ushort?)ushort.MaxValue).ToSqlParameter("@small").Value, Is.EqualTo(small.Value));
        Assert.That(((uint?)uint.MaxValue).ToSqlParameter("@medium").Value, Is.EqualTo(medium.Value));
        Assert.That(((ulong?)ulong.MaxValue).ToSqlParameter("@large").Value, Is.EqualTo(large.Value));
        Assert.That(((ulong?)null).ToSqlParameter("@null").Value, Is.EqualTo(DBNull.Value));
    }

    [TestCase("https://api.example.com/users?active=true", "https://api.example.com/users/42?active=true")]
    [TestCase("https://api.example.com/users#details", "https://api.example.com/users/42#details")]
    [TestCase("/users/?x=a%2Fb#section", "/users/42?x=a%2Fb#section")]
    [TestCase("https://api.example.com?x=1", "https://api.example.com/42?x=1")]
    public void AppendUrlSegment_PreservesQueryAndFragment(string input, string expected)
        => Assert.That(input.AppendUrlSegment("42"), Is.EqualTo(expected));

    [Test]
    public void GuidConvertTo_ReturnsUppercaseStringAndPreservesNull()
    {
        Guid value = Guid.Parse("abcdef01-2345-6789-abcd-ef0123456789");
        Guid? present = value;
        Guid? missing = null;
        Assert.That(value.ConvertTo(), Is.EqualTo("ABCDEF01-2345-6789-ABCD-EF0123456789"));
        Assert.That(present.ConvertTo(), Is.EqualTo(value.ConvertTo()));
        Assert.That(missing.ConvertTo(), Is.Null);
    }
    [Test]
    public void SqlParameters_UseUnicodeAndSinglePrecisionDefaults()
    {
        var character = '界'.ToSqlParameter("@character");
        var nullableCharacter = ((char?)'界').ToSqlParameter("@character");
        var number = 1.25f.ToSqlParameter("@number");
        Assert.That(character.SqlDbType, Is.EqualTo(SqlDbType.NChar));
        Assert.That(character.Size, Is.EqualTo(1));
        Assert.That(character.Value, Is.EqualTo("界"));
        Assert.That(nullableCharacter.Value, Is.EqualTo(character.Value));
        Assert.That(((char?)null).ToSqlParameter("@null").Value, Is.EqualTo(DBNull.Value));
        Assert.That(number.SqlDbType, Is.EqualTo(SqlDbType.Real));
        Assert.That(number.Value, Is.EqualTo(1.25f));
        Assert.That(((float?)1.25f).ToSqlParameter("@number").SqlDbType, Is.EqualTo(number.SqlDbType));
    }

    [Test]
    public void UrlSegments_EscapeReservedCharactersWithoutChangingSuffix()
    {
        Assert.That("https://example.com/users?active=true#top".AppendUrlSegment("a?b#c", "two words"),
            Is.EqualTo("https://example.com/users/a%3Fb%23c/two%20words?active=true#top"));
    }

    [Test]
    public void AddRangeUnique_SnapshotsDeferredSource()
    {
        var values = new List<int> { 1, 2, 3 };
        int added = values.AddRangeUnique(values.Select(x => x + 10));
        Assert.That(added, Is.EqualTo(3));
        Assert.That(values, Is.EqualTo(new[] { 1, 2, 3, 11, 12, 13 }));
    }

    [Test]
    public void CopyToMemory_AllocatesForRemainingBytes()
    {
        using var source = new SparseTailStream();
        using var copy = source.CopyToMemory();
        Assert.That(copy.ToArray(), Is.EqualTo(new byte[] { 1, 2, 3 }));
        Assert.That(copy.Position, Is.Zero);
        Assert.That(copy.Capacity, Is.LessThanOrEqualTo(1024));
    }

    private sealed class SparseTailStream : Stream
    {
        private long position = 4_999_997;
        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => 5_000_000;
        public override long Position { get => position; set => position = value; }
        public override int Read(byte[] buffer, int offset, int count)
        {
            int n = (int)Math.Min(count, Math.Max(0, Length - position));
            for (int i = 0; i < n; i++) buffer[offset + i] = (byte)(position++ - 4_999_996);
            return n;
        }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

}
