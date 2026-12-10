using System.Collections.Generic;
using System.Collections.Immutable;
using Transformations.Mapping;

namespace Transformations.Mapping.Tests.ImmutableCollections
{
    // Models for MappingGeneratorImmutableCollectionTests. The generator runs on this project, so these exercise the
    // immutable and read-only collection targets in the code it really emits, in both directions.

    public class ItemDto
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
    }

    [MapTo<ItemDto>]
    public partial class Item
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
    }

    /// <summary>Forward target: one of each immutable and read-only collection the generator builds.</summary>
    public class ImmutableTargetDto
    {
        public ImmutableArray<ItemDto> Packed { get; set; }
        public ImmutableList<ItemDto>? Listed { get; set; }
        public ImmutableHashSet<long>? Ids { get; set; }
        public ImmutableDictionary<string, ItemDto>? ByKey { get; set; }
        public IReadOnlyList<ItemDto>? ReadOnlyItems { get; set; }
        public IReadOnlyCollection<ItemDto>? ReadOnlyCollected { get; set; }
        public IReadOnlySet<long>? ReadOnlyIds { get; set; }
    }

    [MapTo<ImmutableTargetDto>]
    public partial class ImmutableSource
    {
        public List<Item>? Packed { get; set; }
        public List<Item>? Listed { get; set; }
        public List<int>? Ids { get; set; }
        public Dictionary<string, Item>? ByKey { get; set; }
        public Item[]? ReadOnlyItems { get; set; }
        public List<Item>? ReadOnlyCollected { get; set; }
        public int[]? ReadOnlyIds { get; set; }
    }

    /// <summary>Target of an ImmutableArray source: the collections an immutable array can be read into.</summary>
    public class ListedDto
    {
        public List<ItemDto>? Items { get; set; }
        public ItemDto[]? ArrayItems { get; set; }
        public List<long>? Numbers { get; set; }
        public List<ItemDto>? Listed { get; set; }
        public IEnumerable<ItemDto>? Lazy { get; set; }
    }

    /// <summary>Source with ImmutableArray members. A property never assigned holds the default value, which is uninitialised.</summary>
    [MapTo<ListedDto>]
    public partial class ImmutableArraySource
    {
        public ImmutableArray<Item> Items { get; set; }
        public ImmutableArray<Item> ArrayItems { get; set; }
        public ImmutableArray<long> Numbers { get; set; }
        public ImmutableList<Item>? Listed { get; set; }
        public ImmutableArray<Item> Lazy { get; set; }
    }

    /// <summary>Source with a nullable ImmutableArray (a Nullable of a struct), mapped to a list.</summary>
    [MapTo<ListedDto>]
    public partial class NullableImmutableArraySource
    {
        public ImmutableArray<Item>? Items { get; set; }
        public ImmutableArray<Item>? ArrayItems { get; set; }
        public ImmutableArray<long>? Numbers { get; set; }
        public ImmutableList<Item>? Listed { get; set; }
        public ImmutableArray<Item>? Lazy { get; set; }
    }

    /// <summary>Forward target for a projection: every member an immutable collection would make runtime-only.</summary>
    public class ImmutableProjectionDto
    {
        public ImmutableArray<ItemDto> Packed { get; set; }
        public ItemDto[] ArrayItems { get; set; } = System.Array.Empty<ItemDto>();
    }

    [MapTo<ImmutableProjectionDto>]
    public partial class ImmutableProjectionSource
    {
        public List<Item> Packed { get; set; } = new List<Item>();
        public Item[] ArrayItems { get; set; } = System.Array.Empty<Item>();
    }
}
