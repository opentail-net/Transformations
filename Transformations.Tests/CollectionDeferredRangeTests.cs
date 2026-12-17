using System.Linq;
using NUnit.Framework;

namespace Transformations.Tests;

[TestFixture]
public class CollectionDeferredRangeTests
{
    [Test]
    public void AddRange_SnapshotsDeferredSourceBeforeMutatingDestination()
    {
        var values = new List<int> { 1, 2, 3 };
        CollectionHelper.AddRange(values, values.Where(x => x < 3));
        Assert.That(values, Is.EqualTo(new[] { 1, 2, 3, 1, 2 }));
    }
}
