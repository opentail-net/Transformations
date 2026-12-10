using NUnit.Framework;

namespace Transformations.Mapping.Tests
{
    /// <summary>
    /// Immutable and read-only collection targets and sources: the generator's output must compile with no warnings, and
    /// every other collection type must still be reported as TXMAP002 with nothing emitted for it.
    /// </summary>
    [TestFixture]
    public class MappingGeneratorImmutableCompileTests
    {
        private const string Prelude = """
            using Transformations.Mapping;
            public class Inner { public int Id { get; set; } public string Name { get; set; } = ""; }
            public class InnerDto { public int Id { get; set; } public string Name { get; set; } = ""; }
            """;

        private static CompileResult CompileMember(string sourceType, string targetType)
            => GeneratorHarness.Compile(Prelude + $$"""

                public class Dto { public {{targetType}} Value { get; set; } = default!; }
                [MapTo<Dto>]
                public partial class Source { public {{sourceType}} Value { get; set; } = default!; }
                """);

        private static void AssertCompilesCleanly(CompileResult result)
        {
            Assert.That(result.DiagnosticIds, Does.Not.Contain("CS8785"), "the generator itself failed");
            Assert.That(result.Errors, Is.Empty, string.Join(System.Environment.NewLine, result.Errors.Select(e => $"{e.Id} {e.GetMessage()}"))
                + System.Environment.NewLine + result.Generated);
            Assert.That(result.GeneratedWarnings, Is.Empty, string.Join(System.Environment.NewLine, result.GeneratedWarnings.Select(e => $"{e.Id} {e.GetMessage()}"))
                + System.Environment.NewLine + result.Generated);
        }

        // ── Supported targets and sources ────────────────────────────────────

        [TestCase("System.Collections.Generic.List<Inner>", "System.Collections.Immutable.ImmutableArray<InnerDto>")]
        [TestCase("System.Collections.Generic.List<int>", "System.Collections.Immutable.ImmutableArray<long>")]
        [TestCase("System.Collections.Generic.List<Inner>", "System.Collections.Immutable.ImmutableList<InnerDto>")]
        [TestCase("System.Collections.Generic.List<Inner>", "System.Collections.Immutable.ImmutableHashSet<InnerDto>")]
        [TestCase("System.Collections.Generic.List<int>", "System.Collections.Immutable.ImmutableHashSet<long>")]
        [TestCase("System.Collections.Generic.Dictionary<string, Inner>", "System.Collections.Immutable.ImmutableDictionary<string, InnerDto>")]
        [TestCase("System.Collections.Generic.Dictionary<string, int>", "System.Collections.Immutable.ImmutableDictionary<string, long>")]
        [TestCase("System.Collections.Generic.Dictionary<string, Inner>", "System.Collections.Generic.Dictionary<string, InnerDto>")]
        [TestCase("System.Collections.Generic.List<Inner>", "System.Collections.Generic.IReadOnlyList<InnerDto>")]
        [TestCase("System.Collections.Generic.List<Inner>", "System.Collections.Generic.IReadOnlyCollection<InnerDto>")]
        [TestCase("System.Collections.Generic.List<int>", "System.Collections.Generic.IReadOnlySet<long>")]
        [TestCase("System.Collections.Generic.List<Inner>?", "System.Collections.Immutable.ImmutableArray<InnerDto>")]
        [TestCase("System.Collections.Immutable.ImmutableArray<Inner>", "System.Collections.Generic.List<InnerDto>")]
        [TestCase("System.Collections.Immutable.ImmutableArray<Inner>", "InnerDto[]")]
        [TestCase("System.Collections.Immutable.ImmutableArray<Inner>", "System.Collections.Generic.HashSet<InnerDto>")]
        [TestCase("System.Collections.Immutable.ImmutableArray<Inner>", "System.Collections.Generic.IEnumerable<InnerDto>")]
        [TestCase("System.Collections.Immutable.ImmutableArray<Inner>", "System.Collections.Generic.IReadOnlyList<InnerDto>")]
        [TestCase("System.Collections.Immutable.ImmutableArray<Inner>", "System.Collections.Immutable.ImmutableList<InnerDto>")]
        [TestCase("System.Collections.Immutable.ImmutableArray<Inner>", "System.Collections.Immutable.ImmutableArray<InnerDto>")]
        [TestCase("System.Collections.Immutable.ImmutableArray<int>", "System.Collections.Immutable.ImmutableArray<long>")]
        [TestCase("System.Collections.Immutable.ImmutableArray<int>", "System.Collections.Generic.HashSet<long>")]
        [TestCase("System.Collections.Immutable.ImmutableArray<Inner>", "System.Collections.Immutable.ImmutableArray<Inner>")]
        [TestCase("System.Collections.Immutable.ImmutableArray<Inner>?", "System.Collections.Generic.List<InnerDto>")]
        [TestCase("System.Collections.Immutable.ImmutableArray<Inner>?", "System.Collections.Immutable.ImmutableArray<InnerDto>")]
        [TestCase("System.Collections.Immutable.ImmutableArray<string?>", "System.Collections.Immutable.ImmutableList<string>")]
        [TestCase("System.Collections.Immutable.ImmutableArray<System.Collections.Generic.KeyValuePair<string, Inner>>", "System.Collections.Immutable.ImmutableDictionary<string, InnerDto>")]
        [TestCase("System.Collections.Immutable.ImmutableArray<System.Collections.Generic.KeyValuePair<string, Inner>>", "System.Collections.Generic.Dictionary<string, InnerDto>")]
        [TestCase("System.Collections.Immutable.ImmutableList<Inner>", "System.Collections.Immutable.ImmutableArray<InnerDto>")]
        [TestCase("System.Collections.Immutable.ImmutableHashSet<int>", "System.Collections.Generic.HashSet<long>")]
        [TestCase("System.Collections.Immutable.ImmutableDictionary<string, Inner>", "System.Collections.Generic.Dictionary<string, InnerDto>")]
        public void SupportedPairs_CompileWithoutWarnings_AndAreMapped(string sourceType, string targetType)
        {
            var result = CompileMember(sourceType, targetType);

            AssertCompilesCleanly(result);
            Assert.That(result.DiagnosticIds, Does.Not.Contain("TXMAP002"));
            Assert.That(result.Generated, Does.Contain("@Value = "));
        }

        [TestCase("System.Collections.Generic.IReadOnlyCollection<Inner>", "System.Collections.Generic.IReadOnlyCollection<InnerDto>")]
        [TestCase("System.Collections.Generic.IReadOnlySet<int>", "System.Collections.Generic.IReadOnlySet<long>")]
        public void ReadOnlyTargetsAlreadySupported_StillCompile(string sourceType, string targetType)
        {
            var result = CompileMember(sourceType, targetType);

            AssertCompilesCleanly(result);
            Assert.That(result.DiagnosticIds, Does.Not.Contain("TXMAP002"));
        }

        // ── Unsupported targets keep reporting TXMAP002 ──────────────────────

        [TestCase("System.Collections.Generic.List<Inner>", "System.Collections.Immutable.IImmutableList<InnerDto>")]
        [TestCase("System.Collections.Generic.List<Inner>", "System.Collections.Immutable.IImmutableSet<InnerDto>")]
        [TestCase("System.Collections.Generic.Dictionary<string, Inner>", "System.Collections.Immutable.IImmutableDictionary<string, InnerDto>")]
        [TestCase("System.Collections.Generic.List<Inner>", "System.Collections.Immutable.ImmutableSortedSet<InnerDto>")]
        [TestCase("System.Collections.Generic.List<Inner>", "System.Collections.Immutable.ImmutableQueue<InnerDto>")]
        [TestCase("System.Collections.Generic.List<Inner>", "System.Collections.ObjectModel.Collection<InnerDto>")]
        [TestCase("System.Collections.Immutable.ImmutableArray<Inner>", "System.Collections.Generic.Dictionary<string, InnerDto>")]
        [TestCase("System.Collections.Immutable.ImmutableArray<Inner>", "System.Collections.Immutable.ImmutableDictionary<string, InnerDto>")]
        [TestCase("System.Collections.Immutable.ImmutableArray<Inner>", "System.Collections.Immutable.ImmutableSortedSet<InnerDto>")]
        [TestCase("System.Collections.Generic.List<System.DateTime>", "System.Collections.Immutable.ImmutableArray<int>")]
        [TestCase("System.Collections.Immutable.ImmutableArray<string>", "System.Collections.Immutable.ImmutableArray<System.TimeSpan>")]
        public void UnsupportedCollectionTargets_AreReported_AndNothingIsEmittedForThem(string sourceType, string targetType)
        {
            var result = CompileMember(sourceType, targetType);

            AssertCompilesCleanly(result);
            Assert.That(result.DiagnosticIds, Does.Contain("TXMAP002"));
            Assert.That(result.Generated, Does.Not.Contain("@Value = "));
        }

        // ── ProjectTo ────────────────────────────────────────────────────────

        [Test]
        public void ImmutableTargets_AreRuntimeOnlyInProjectTo_WhichThrowsNamingTheMember()
        {
            var result = GeneratorHarness.Compile(Prelude + """

                public class Dto { public System.Collections.Immutable.ImmutableArray<InnerDto> Items { get; set; } }
                [MapTo<Dto>]
                public partial class Source { public System.Collections.Generic.List<Inner> Items { get; set; } = new(); }
                """);

            AssertCompilesCleanly(result);
            Assert.That(result.Generated, Does.Contain("throw new global::System.NotSupportedException"));
            Assert.That(result.Generated, Does.Contain("runtime-only mapping: Items"));
        }
    }
}
