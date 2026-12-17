using NUnit.Framework;
using Transformations.Diff.SqlSchema;

namespace Transformations.Tests;

[TestFixture]
public sealed class SqlSchemaDiffTests
{
    private static readonly SqlTableName Customer = new("dbo", "Customer");
    private static SqlColumn Col(string name, string type, bool nullable = false, int? length = null) =>
        new(name, new(type, length), nullable);

    private static SqlSchema Schema(params SqlTable[] tables) => new("sqlserver", tables);

    [Test]
    public void ReportsColumnChangesAndClassifiesCapacityAndNullability()
    {
        var before = Schema(new SqlTable(Customer, [Col("Id", "int"), Col("Name", "varchar", true, 100),
            Col("Email", "nvarchar", true, 200), Col("Old", "int")]));
        var after = Schema(new SqlTable(Customer, [Col("Id", "int"), Col("Name", "varchar", false, 200),
            Col("Email", "nvarchar", true, 100), Col("Phone", "varchar", true, 30)]));
        var result = SqlSchemaDiff.Compare(before, after);
        Assert.That(result.IsComplete, Is.True);
        Assert.That(result.Changes.Select(c => (c.Path, c.Impact)), Is.EquivalentTo(new[]
        {
            ("/tables/dbo/Customer/columns/Name/type", SqlChangeImpact.Compatible),
            ("/tables/dbo/Customer/columns/Name/nullable", SqlChangeImpact.Breaking),
            ("/tables/dbo/Customer/columns/Email/type", SqlChangeImpact.PotentialDataLoss),
            ("/tables/dbo/Customer/columns/Old", SqlChangeImpact.PotentialDataLoss),
            ("/tables/dbo/Customer/columns/Phone", SqlChangeImpact.Compatible)
        }));
    }

    [Test]
    public void DetectsKeysForeignKeysAndIndexesByNameAndColumnOrder()
    {
        var parent = new SqlTable(Customer, [Col("Id", "int"), Col("Tenant", "int")])
            { Keys = [new("PK", ["Id", "Tenant"], true)] };
        var childName = new SqlTableName("dbo", "Order");
        var child = new SqlTable(childName, [Col("Id", "int"), Col("Tenant", "int")])
        {
            ForeignKeys = [new("FK", ["Id", "Tenant"], Customer, ["Id", "Tenant"])],
            Indexes = [new("IX", ["Id"])]
        };
        var changedParent = parent with { Keys = [new("PK", ["Tenant", "Id"], true)] };
        var changedChild = child with { Indexes = [new("IX", ["Tenant"], true)], ForeignKeys = [] };
        var result = SqlSchemaDiff.Compare(Schema(parent, child), Schema(changedChild, changedParent));
        Assert.That(result.Changes.Select(c => c.Path), Is.EquivalentTo(new[]
            { "/tables/dbo/Customer/keys/PK", "/tables/dbo/Order/foreignKeys/FK", "/tables/dbo/Order/indexes/IX" }));
        Assert.That(result.Changes.Single(c => c.Path.EndsWith("/IX")).Impact, Is.EqualTo(SqlChangeImpact.Breaking));
    }

    [Test]
    public void HandlesDecimalsDefaultsAndUnboundedLengths()
    {
        var before = Schema(new SqlTable(Customer, [
            new("Amount", new("decimal", Precision: 10, Scale: 2), false, "0"),
            Col("Text", "varchar", true, 50)]));
        var after = Schema(new SqlTable(Customer, [
            new("Amount", new("decimal", Precision: 12, Scale: 4), false, "1"),
            Col("Text", "varchar", true, -1)]));
        var changes = SqlSchemaDiff.Compare(before, after).Changes;
        Assert.That(changes.Count(c => c.Impact == SqlChangeImpact.Compatible), Is.EqualTo(2));
        Assert.That(changes.Single(c => c.Path.EndsWith("/default")).Impact, Is.EqualTo(SqlChangeImpact.Review));
        var narrower = Schema(new SqlTable(Customer, [new("Amount", new("decimal", Precision: 10, Scale: 4), false, "0"), Col("Text", "varchar", true, 50)]));
        Assert.That(SqlSchemaDiff.Compare(before, narrower).Changes.Single().Impact, Is.EqualTo(SqlChangeImpact.PotentialDataLoss));
    }

    [Test]
    public void ValidatesSnapshotsAndReportsLimitsAndDifferentDialects()
    {
        var table = new SqlTable(new("s/~", "t"), [Col("Id", "int")]);
        Assert.Throws<ArgumentException>(() => SqlSchemaDiff.Compare(Schema(table, table), Schema()));
        Assert.Throws<ArgumentException>(() => SqlSchemaDiff.Compare(Schema(table with { Keys = [new("PK", ["missing"], true)] }), Schema()));
        Assert.Throws<ArgumentException>(() => SqlSchemaDiff.Compare(Schema(table with
            { ForeignKeys = [new("FK", ["Id"], Customer, ["Id"])] }), Schema()));
        var result = SqlSchemaDiff.Compare(Schema(), Schema(table), 0);
        Assert.That(result.IsComplete, Is.False);
        Assert.That(SqlSchemaDiff.Compare(Schema(), Schema(table)).Changes.Single().Path, Is.EqualTo("/tables/s~1~0/t"));
        Assert.That(SqlSchemaDiff.Compare(Schema(table), new("postgresql", [table])).Changes.Single().Impact,
            Is.EqualTo(SqlChangeImpact.Unknown));
    }

    [Test]
    public void FlagsRequiredColumnsAndUnknownTypeConversions()
    {
        var before = Schema(new SqlTable(Customer, [Col("Id", "int")]));
        var after = Schema(new SqlTable(Customer, [Col("Id", "uuid"), Col("Required", "int")]));
        var changes = SqlSchemaDiff.Compare(before, after).Changes;
        Assert.That(changes.Single(c => c.Path.EndsWith("/type")).Impact, Is.EqualTo(SqlChangeImpact.Unknown));
        Assert.That(changes.Single(c => c.Path.EndsWith("/Required")).Impact, Is.EqualTo(SqlChangeImpact.Breaking));
    }
}