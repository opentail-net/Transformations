using NUnit.Framework;
using Transformations.Mapping;

namespace Transformations.Mapping.Tests.Features;

[MapTo<OptionalNameDto>]
public partial class OptionalNameSource
{
    public string Name { get; set; } = "";
}

public sealed class OptionalNameDto(string name = "default")
{
    public string Name { get; } = name;
}

[MapTo<OptionalMultiDto>]
public partial class OptionalMultiSource
{
    public string Name { get; set; } = "";
}

public sealed class OptionalMultiDto(string name = "default", string label = "fallback")
{
    public string Name { get; } = name;
    public string Label { get; } = label;
}

[MapTo<OptionalReverseDto>]
public partial class OptionalReverseSource(string name = "default", string label = "fallback")
{
    public string Name { get; } = name;
    public string Label { get; } = label;
}

public sealed class OptionalReverseDto
{
    public string Name { get; set; } = "";
}

[MapTo<OptionalReverseDto>]
public partial class OptionalSingleReverseSource(string name = "default")
{
    public string Name { get; } = name;
}

[TestFixture]
public class OptionalConstructorMappingTests
{
    [Test]
    public void SingleOptionalParameter_BindsGetOnlyPropertyInMappingAndProjection()
    {
        var source = new OptionalNameSource { Name = "Ada" };
        Assert.That(source.ToOptionalNameDto().Name, Is.EqualTo("Ada"));
        Assert.That(new[] { source }.AsQueryable().ProjectToOptionalNameDto().Single().Name, Is.EqualTo("Ada"));
    }

    [Test]
    public void MultipleOptionalParameters_BindAvailableMembersAndUseDefaults()
    {
        var source = new OptionalMultiSource { Name = "Ada" };
        var mapped = source.ToOptionalMultiDto();
        var projected = new[] { source }.AsQueryable().ProjectToOptionalMultiDto().Single();
        Assert.That((mapped.Name, mapped.Label), Is.EqualTo(("Ada", "fallback")));
        Assert.That((projected.Name, projected.Label), Is.EqualTo(("Ada", "fallback")));
    }

    [Test]
    public void ReverseFactory_BindsOptionalConstructorAndUsesDefaults()
    {
        var result = OptionalReverseSource.FromOptionalReverseDto(new OptionalReverseDto { Name = "Ada" });
        Assert.That((result.Name, result.Label), Is.EqualTo(("Ada", "fallback")));
        var single = OptionalSingleReverseSource.FromOptionalReverseDto(new OptionalReverseDto { Name = "Ada" });
        Assert.That(single.Name, Is.EqualTo("Ada"));
    }
}
