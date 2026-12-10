using System.Collections.Immutable;
using NUnit.Framework;

namespace Transformations.Mapping.Tests.ImmutableCollections
{
    /// <summary>
    /// Runs the generated code for ImmutableArray, ImmutableList, ImmutableHashSet, ImmutableDictionary and the read-only
    /// targets (models in ImmutableCollectionModels.cs). A default ImmutableArray is uninitialised: it reads as null.
    /// </summary>
    [TestFixture]
    public class MappingGeneratorImmutableCollectionTests
    {
        private static List<Item> Items(int count) => Enumerable.Range(1, count).Select(i => new Item { Id = i, Name = "n" + i }).ToList();

        private static ImmutableSource SourceWith(int count) => new ImmutableSource
        {
            Packed = Items(count),
            Listed = Items(count),
            Ids = Enumerable.Range(1, count).ToList(),
            ByKey = Items(count).ToDictionary(i => "k" + i.Id),
            ReadOnlyItems = Items(count).ToArray(),
            ReadOnlyCollected = Items(count),
            ReadOnlyIds = Enumerable.Range(1, count).ToArray(),
        };

        // ── Targets ──────────────────────────────────────────────────────────

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(3)]
        public void ListToImmutableArray_MapsEveryItemInOrder(int count)
        {
            var dto = SourceWith(count).ToImmutableTargetDto();

            Assert.That(dto.Packed.IsDefault, Is.False);
            Assert.That(dto.Packed.Select(i => i.Id), Is.EqualTo(Enumerable.Range(1, count).ToArray()));
            Assert.That(dto.Packed.Select(i => i.Name), Is.EqualTo(Enumerable.Range(1, count).Select(i => "n" + i).ToArray()));
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(3)]
        public void ListToImmutableList_MapsEveryItemInOrder(int count)
        {
            var dto = SourceWith(count).ToImmutableTargetDto();

            Assert.That(dto.Listed, Is.Not.Null);
            Assert.That(dto.Listed!.Select(i => i.Id), Is.EqualTo(Enumerable.Range(1, count).ToArray()));
        }

        [Test]
        public void ListToImmutableHashSet_DropsDuplicates()
        {
            var source = new ImmutableSource { Ids = new List<int> { 1, 2, 2, 3 } };

            var dto = source.ToImmutableTargetDto();

            Assert.That(dto.Ids, Is.Not.Null);
            Assert.That(dto.Ids!.OrderBy(v => v), Is.EqualTo(new long[] { 1, 2, 3 }));
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(3)]
        public void ListToImmutableDictionary_MapsEveryValue(int count)
        {
            var dto = SourceWith(count).ToImmutableTargetDto();

            Assert.That(dto.ByKey, Is.Not.Null);
            Assert.That(dto.ByKey!.Count, Is.EqualTo(count));
            for (int i = 1; i <= count; i++)
            {
                Assert.That(dto.ByKey["k" + i].Name, Is.EqualTo("n" + i));
            }
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(3)]
        public void ReadOnlyTargets_MapEveryItem(int count)
        {
            var dto = SourceWith(count).ToImmutableTargetDto();

            Assert.That(dto.ReadOnlyItems!.Select(i => i.Id), Is.EqualTo(Enumerable.Range(1, count).ToArray()));
            Assert.That(dto.ReadOnlyCollected!.Select(i => i.Id), Is.EqualTo(Enumerable.Range(1, count).ToArray()));
            Assert.That(dto.ReadOnlyIds!.OrderBy(v => v), Is.EqualTo(Enumerable.Range(1, count).Select(i => (long)i).ToArray()));
        }

        [Test]
        public void NullCollections_StayNull_AndAnUninitialisedImmutableArrayTargetStaysDefault()
        {
            var dto = new ImmutableSource().ToImmutableTargetDto();

            Assert.That(dto.Packed.IsDefault, Is.True);
            Assert.That(dto.Listed, Is.Null);
            Assert.That(dto.Ids, Is.Null);
            Assert.That(dto.ByKey, Is.Null);
            Assert.That(dto.ReadOnlyItems, Is.Null);
            Assert.That(dto.ReadOnlyCollected, Is.Null);
            Assert.That(dto.ReadOnlyIds, Is.Null);
        }

        [Test]
        public void NullElement_InAnImmutableArray_StaysNull()
        {
            var dto = new ImmutableSource { Packed = new List<Item> { null! } }.ToImmutableTargetDto();

            Assert.That(dto.Packed.Length, Is.EqualTo(1));
            Assert.That(dto.Packed[0], Is.Null);
        }

        // ── Reverse factories ────────────────────────────────────────────────

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(3)]
        public void ImmutableArray_ReadBack_IntoAListOfNestedObjects(int count)
        {
            var back = ImmutableSource.FromImmutableTargetDto(SourceWith(count).ToImmutableTargetDto());

            Assert.That(back.Packed, Is.Not.Null);
            Assert.That(back.Packed!.Select(i => i.Id), Is.EqualTo(Enumerable.Range(1, count).ToArray()));
            Assert.That(back.Packed!.Select(i => i.Name), Is.EqualTo(Enumerable.Range(1, count).Select(i => "n" + i).ToArray()));
        }

        [Test]
        public void DefaultImmutableArray_ReadBack_AsNull()
        {
            var dto = new ImmutableTargetDto { Packed = default, ReadOnlyItems = null };

            var back = ImmutableSource.FromImmutableTargetDto(dto);

            Assert.That(back.Packed, Is.Null);
            Assert.That(back.ReadOnlyItems, Is.Null);
        }

        // ── Sources ──────────────────────────────────────────────────────────

        [Test]
        public void DefaultImmutableArraySource_MapsEveryCollectionToNull()
        {
            var dto = new ImmutableArraySource().ToListedDto();

            Assert.That(dto.Items, Is.Null);
            Assert.That(dto.ArrayItems, Is.Null);
            Assert.That(dto.Numbers, Is.Null);
            Assert.That(dto.Listed, Is.Null);
            Assert.That(dto.Lazy, Is.Null);
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(3)]
        public void ImmutableArraySource_MapsEveryItem(int count)
        {
            var source = new ImmutableArraySource
            {
                Items = ImmutableArray.CreateRange(Items(count)),
                ArrayItems = ImmutableArray.CreateRange(Items(count)),
                Numbers = ImmutableArray.CreateRange(Enumerable.Range(1, count).Select(i => (long)i)),
                Listed = ImmutableList.CreateRange(Items(count)),
                Lazy = ImmutableArray.CreateRange(Items(count)),
            };

            var dto = source.ToListedDto();

            Assert.That(dto.Items!.Select(i => i.Id), Is.EqualTo(Enumerable.Range(1, count).ToArray()));
            Assert.That(dto.ArrayItems!.Select(i => i.Name), Is.EqualTo(Enumerable.Range(1, count).Select(i => "n" + i).ToArray()));
            Assert.That(dto.Numbers, Is.EqualTo(Enumerable.Range(1, count).Select(i => (long)i).ToArray()));
            Assert.That(dto.Listed!.Select(i => i.Id), Is.EqualTo(Enumerable.Range(1, count).ToArray()));
            Assert.That(dto.Lazy!.Select(i => i.Id), Is.EqualTo(Enumerable.Range(1, count).ToArray()));
        }

        [Test]
        public void NullableImmutableArraySource_NoValue_MapsToNull_AndAValueIsRead()
        {
            var empty = new NullableImmutableArraySource().ToListedDto();

            Assert.That(empty.Items, Is.Null);
            Assert.That(empty.Numbers, Is.Null);

            var source = new NullableImmutableArraySource { Items = ImmutableArray.Create(new Item { Id = 7 }), Numbers = ImmutableArray.Create(4L) };
            var dto = source.ToListedDto();

            Assert.That(dto.Items!.Single().Id, Is.EqualTo(7));
            Assert.That(dto.Numbers, Is.EqualTo(new long[] { 4 }));
        }

        // ── Projection ───────────────────────────────────────────────────────

        [Test]
        public void ImmutableTarget_IsNotProjectable_AndNamesTheMember()
        {
            var ex = Assert.Throws<NotSupportedException>(() => new[] { new ImmutableProjectionSource() }.AsQueryable().ProjectToImmutableProjectionDto());

            Assert.That(ex!.Message, Does.Contain("Packed"));
            Assert.That(ex.Message, Does.Not.Contain("ArrayItems"));
        }

        [Test]
        public void ImmutableArraySource_IsNotProjectable_AndNamesTheMember()
        {
            var ex = Assert.Throws<NotSupportedException>(() => new[] { new ImmutableArraySource() }.AsQueryable().ProjectToListedDto());

            // "Items" as a whole member name: "ArrayItems" also ends with it, so the match needs the list punctuation.
            Assert.That(ex!.Message, Does.Match(@"(: |, )Items[,.]"));
        }
    }
}
