using System.Data;
using NUnit.Framework;
using Transformations.Diff;

namespace Transformations.Tests;

[TestFixture]
public sealed class RecordDiffTests
{
    private static DataTable Table(params (string Name, Type Type)[] columns)
    {
        var table = new DataTable();
        foreach (var (name, type) in columns) table.Columns.Add(name, type);
        return table;
    }

    [Test]
    public void MatchesCompositeKeysAndReportsChangedColumnsWithoutValuesByDefault()
    {
        var before = Table(("Tenant", typeof(string)), ("Id", typeof(int)), ("Name", typeof(string)), ("Stamp", typeof(int)));
        before.Rows.Add("a", 1, "old", 1);
        before.Rows.Add("a", 2, "removed", 1);
        before.Rows.Add("b", 1, "same", 1);
        var after = Table(("Stamp", typeof(int)), ("Name", typeof(string)), ("Id", typeof(int)), ("Tenant", typeof(string)));
        after.Rows.Add(2, "same", 1, "b");
        after.Rows.Add(2, "new", 1, "a");
        after.Rows.Add(2, "added", 3, "a");

        var result = RecordDiff.Compare(before, after, ["Tenant", "Id"], new() { IgnoreColumns = ["Stamp"] });

        Assert.That(result.IsComplete, Is.True);
        Assert.That(result.Changes.Select(c => c.Kind), Is.EqualTo(new[]
            { RecordChangeKind.Modified, RecordChangeKind.Removed, RecordChangeKind.Added }));
        Assert.That(result.Changes[0].Key, Is.EqualTo(new object[] { "a", 1 }));
        Assert.That(result.Changes[0].Fields, Is.EqualTo(new[] { new RecordFieldChange("Name", null, null) }));
        Assert.That(result.Changes[1].Fields, Is.Empty);
        Assert.That(result.Changes[2].Key, Is.EqualTo(new object[] { "a", 3 }));
        Assert.That(before.Rows[0]["Name"], Is.EqualTo("old"));
    }

    [Test]
    public void ComparesDatabaseNullAndBinaryValuesByContentAndCopiesReportedBytes()
    {
        var before = Table(("Id", typeof(byte[])), ("Data", typeof(byte[])), ("Note", typeof(string)));
        var after = before.Clone();
        byte[] oldBytes = [1, 2];
        byte[] newBytes = [1, 3];
        before.Rows.Add(new byte[] { 9 }, oldBytes, DBNull.Value);
        after.Rows.Add(new byte[] { 9 }, newBytes, "value");
        var result = RecordDiff.Compare(before, after, ["Id"], new() { IncludeValues = true });

        var fields = result.Changes.Single().Fields;
        Assert.That(fields.Select(f => f.Column), Is.EqualTo(new[] { "Data", "Note" }));
        Assert.That(fields[0].Before, Is.EqualTo(new byte[] { 1, 2 }));
        Assert.That(fields[0].After, Is.EqualTo(new byte[] { 1, 3 }));
        Assert.That(fields[1].Before, Is.Null);
        Assert.That(fields[1].After, Is.EqualTo("value"));
        oldBytes[0] = 8;
        newBytes[0] = 8;
        Assert.That(fields[0].Before, Is.EqualTo(new byte[] { 1, 2 }));
        Assert.That(fields[0].After, Is.EqualTo(new byte[] { 1, 3 }));

        after.Rows[0]["Data"] = new byte[] { 8, 2 };
        after.Rows[0]["Note"] = DBNull.Value;
        Assert.That(RecordDiff.Compare(before, after, ["Id"]).Changes, Is.Empty);
    }

    [Test]
    public void UsesOrdinalStringsAndIgnoresRowReordering()
    {
        var before = Table(("Id", typeof(string)), ("Value", typeof(string)));
        var after = before.Clone();
        before.Rows.Add("A", "x");
        before.Rows.Add("a", "y");
        after.Rows.Add("a", "y");
        after.Rows.Add("A", "X");
        var result = RecordDiff.Compare(before, after, ["Id"]);
        Assert.That(result.Changes.Single().Key, Is.EqualTo(new object[] { "A" }));
        Assert.That(result.Changes.Single().Fields.Single().Column, Is.EqualTo("Value"));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void RejectsDuplicateKeysInEitherSnapshot(bool duplicateBefore)
    {
        var one = Table(("Id", typeof(int)));
        var two = one.Clone();
        one.Rows.Add(1);
        two.Rows.Add(1);
        two.Rows.Add(1);
        Assert.Throws<ArgumentException>(() => RecordDiff.Compare(duplicateBefore ? two : one,
            duplicateBefore ? one : two, ["Id"]));
    }

    [Test]
    public void RejectsNullKeysPendingEditsAndDeletedRows()
    {
        var before = Table(("Id", typeof(int)));
        var after = before.Clone();
        before.Rows.Add(DBNull.Value);
        Assert.Throws<ArgumentException>(() => RecordDiff.Compare(before, after, ["Id"]));
        before.Rows[0]["Id"] = 1;
        before.AcceptChanges();
        before.Rows[0].BeginEdit();
        Assert.Throws<ArgumentException>(() => RecordDiff.Compare(before, after, ["Id"]));
        before.Rows[0].CancelEdit();
        before.Rows[0].Delete();
        Assert.Throws<ArgumentException>(() => RecordDiff.Compare(before, after, ["Id"]));
    }

    [Test]
    public void ValidatesSchemaKeysAndPolicies()
    {
        var before = Table(("Id", typeof(int)), ("Name", typeof(string)));
        var after = Table(("Id", typeof(long)), ("Name", typeof(string)));
        Assert.Throws<ArgumentException>(() => RecordDiff.Compare(before, after, ["Id"]));
        after = before.Clone();
        Assert.Throws<ArgumentException>(() => RecordDiff.Compare(before, after, []));
        Assert.Throws<ArgumentException>(() => RecordDiff.Compare(before, after, ["id"]));
        Assert.Throws<ArgumentException>(() => RecordDiff.Compare(before, after, ["Id", "Id"]));
        Assert.Throws<ArgumentException>(() => RecordDiff.Compare(before, after, ["Id"], new() { IgnoreColumns = ["Id"] }));
        Assert.Throws<ArgumentException>(() => RecordDiff.Compare(before, after, ["Id"], new() { IgnoreColumns = ["Missing"] }));
        Assert.Throws<ArgumentOutOfRangeException>(() => RecordDiff.Compare(before, after, ["Id"], new() { MaxChanges = -1 }));
        var unsupported = Table(("Id", typeof(object)));
        Assert.Throws<ArgumentException>(() => RecordDiff.Compare(unsupported, unsupported, ["Id"]));
    }

    [Test]
    public void EnforcesInputAndOutputLimits()
    {
        var before = Table(("Id", typeof(int)));
        var after = before.Clone();
        after.Rows.Add(1);
        after.Rows.Add(2);
        Assert.Throws<ArgumentException>(() => RecordDiff.Compare(before, after, ["Id"], new() { MaxRows = 1 }));
        var wide = Table(("Id", typeof(int)), ("Name", typeof(string)));
        Assert.Throws<ArgumentException>(() => RecordDiff.Compare(wide, wide, ["Id"], new() { MaxColumns = 1 }));
        var limited = RecordDiff.Compare(before, after, ["Id"], new() { MaxChanges = 1 });
        Assert.That(limited.IsComplete, Is.False);
        Assert.That(limited.Changes.Count, Is.EqualTo(1));
        Assert.That(RecordDiff.Compare(before, after, ["Id"], new() { MaxChanges = 2 }).IsComplete, Is.True);
        Assert.That(RecordDiff.Compare(before, before, ["Id"], new() { MaxChanges = 0 }).IsComplete, Is.True);
    }
}