namespace Transformations
{
    using System;
    using System.Collections.Generic;

    /// <summary>Point-in-time evidence for one fact. Period-end is never treated as knowledge.</summary>
    public sealed record PointInTimeFact(
        DateOnly? PeriodEnd = null,
        DateOnly? AnnouncedOn = null,
        DateOnly? FiledOn = null,
        DateOnly? RetrievedOn = null,
        DateOnly? VintageOn = null,
        bool IsRestatement = false);

    /// <summary>Guard verdict. KnownFrom is null when evidence is insufficient; unknown is not zero/default.</summary>
    public sealed record PointInTimeResult(
        bool Allowed,
        DateOnly? KnownFrom,
        int? FilingLagDays,
        IReadOnlyList<string> Issues);

    /// <summary>
    /// Refuses future knowledge, period-end-as-knowledge and restatements/vintages that were not
    /// available on the decision date.
    /// </summary>
    public static class PointInTimeGuard
    {
        /// <summary>Evaluates whether a fact was knowable on the decision date.</summary>
        public static PointInTimeResult Evaluate(DateOnly decisionDate, PointInTimeFact fact)
        {
            ArgumentNullException.ThrowIfNull(fact);
            var issues = new List<string>();
            DateOnly? knownFrom = Earliest(fact.AnnouncedOn, fact.FiledOn);
            int? lag = fact.PeriodEnd is { } period && fact.FiledOn is { } filed
                ? filed.DayNumber - period.DayNumber : null;
            if (lag < 0) issues.Add("filed date is before period end");
            if (knownFrom is null)
                issues.Add("known-from unknown: announcement or filing evidence required; period end is not knowledge");
            else if (knownFrom > decisionDate)
                issues.Add($"future knowledge refused: known from {knownFrom:yyyy-MM-dd}, decision {decisionDate:yyyy-MM-dd}");
            if (fact.VintageOn is { } vintage && vintage > decisionDate)
                issues.Add(fact.IsRestatement
                    ? "restatement vintage was not available on decision date"
                    : "vintage was not available on decision date");
            if (fact.RetrievedOn is { } retrieved && knownFrom is { } known && retrieved < known)
                issues.Add("retrieved date is before known-from evidence");
            return new PointInTimeResult(issues.Count == 0, knownFrom, lag, issues);
        }

        private static DateOnly? Earliest(DateOnly? a, DateOnly? b) =>
            a is null ? b : b is null ? a : a < b ? a : b;
    }
}
