using System.Data;
using NUnit.Framework;
using Transformations.Dapper;

namespace Transformations.Dapper.Tests;

[TestFixture]
public class SqlParameterBridgeBoundaryTests
{
    private sealed class IndexedPoco
    {
        public string Name => "Alice";
        public string this[int index] => index.ToString();
    }

    [TestCase(false)]
    [TestCase(true)]
    public void MapsNamesIgnoringCaseAndSkipsIndexers(bool generic)
    {
        var value = new IndexedPoco();
        var mappings = new Dictionary<string, SqlDbType> { ["name"] = SqlDbType.NVarChar };
        var result = generic
            ? SqlParameterBridge.ToSqlParameters<IndexedPoco>(value, mappings)
            : SqlParameterBridge.ToSqlParameters((object)value, mappings);
        Assert.That(result, Has.Count.EqualTo(1));
        Assert.That(result[0].ParameterName, Is.EqualTo("@Name"));
        Assert.That(result[0].SqlDbType, Is.EqualTo(SqlDbType.NVarChar));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void ConflictingCaseVariantsAreRejected(bool generic)
    {
        var value = new IndexedPoco();
        var mappings = new Dictionary<string, SqlDbType> { ["name"] = SqlDbType.VarChar, ["Name"] = SqlDbType.NVarChar };
        Assert.Throws<ArgumentException>(() =>
        {
            if (generic) SqlParameterBridge.ToSqlParameters<IndexedPoco>(value, mappings);
            else SqlParameterBridge.ToSqlParameters((object)value, mappings);
        });
    }
}
