namespace Transformations
{
    using System;
    using System.Collections.Generic;
    using System.Linq;

    /// <summary>A declared sensitivity/secondary analysis. Undeclared sensitivities are flagged, never hidden.</summary>
    public sealed record DenominatorSensitivity(string Name, int Cells, bool Declared);

    /// <summary>Machine-counted denominator for a declared experiment table.</summary>
    public sealed record DenominatorResult(
        bool IsValid,
        long PrimaryCells,
        long DeclaredSensitivityCells,
        long TotalClaimedCells,
        IReadOnlyList<string> Issues,
        IReadOnlyList<string> UncountedSensitivities);

    /// <summary>Counts entrants × horizons × splits from declared names, so every tried cell is visible.</summary>
    public static class DenominatorCounter
    {
        /// <summary>Counts declared cells and flags undeclared sensitivities.</summary>
        public static DenominatorResult Count(
            IEnumerable<string> entrants,
            IEnumerable<string> horizons,
            IEnumerable<string> splits,
            IEnumerable<DenominatorSensitivity>? sensitivities = null)
        {
            ArgumentNullException.ThrowIfNull(entrants);
            ArgumentNullException.ThrowIfNull(horizons);
            ArgumentNullException.ThrowIfNull(splits);
            var issues = new List<string>();
            long e = CountNames(entrants, "entrant", issues);
            long h = CountNames(horizons, "horizon", issues);
            long s = CountNames(splits, "split", issues);
            long primary = checked(e * h * s);
            long declared = 0;
            var uncounted = new List<string>();
            foreach (DenominatorSensitivity sensitivity in sensitivities ?? Enumerable.Empty<DenominatorSensitivity>())
            {
                if (string.IsNullOrWhiteSpace(sensitivity.Name)) issues.Add("sensitivity with blank name");
                if (sensitivity.Cells < 0) issues.Add($"sensitivity '{sensitivity.Name}' has negative cells");
                else if (sensitivity.Declared) declared = checked(declared + sensitivity.Cells);
                else uncounted.Add(sensitivity.Name);
            }
            if (uncounted.Count > 0)
                issues.Add("uncounted sensitivities must be declared before claiming: " + string.Join(", ", uncounted));
            return new DenominatorResult(issues.Count == 0, primary, declared,
                checked(primary + declared), issues, uncounted);
        }

        private static long CountNames(IEnumerable<string> names, string kind, List<string> issues)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (string name in names)
            {
                if (string.IsNullOrWhiteSpace(name)) issues.Add($"{kind} with blank name");
                else if (!seen.Add(name)) issues.Add($"duplicate {kind} '{name}'");
            }
            if (seen.Count == 0) issues.Add($"no {kind}s declared");
            return seen.Count;
        }
    }
}
