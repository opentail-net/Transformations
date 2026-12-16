namespace Transformations
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Security.Cryptography;
    using System.Text;

    /// <summary>Deterministic provenance record for a dataset, document or packet.</summary>
    /// <remarks>Unknown values stay null and are rendered as "unknown" in the canonical hash input;
    /// they are never silently converted to zero, empty text or a guessed date.</remarks>
    public sealed record ProvenanceManifest(
        string ContentSha256,
        string? Source,
        DateTimeOffset? RetrievedUtc,
        DateOnly? KnownFrom,
        string? DefinitionVersion,
        long? RowCount,
        string? SchemaSha256,
        string ManifestSha256)
    {
        /// <summary>Creates a manifest from exact content bytes.</summary>
        public static ProvenanceManifest Create(
            ReadOnlySpan<byte> content,
            string? source = null,
            DateTimeOffset? retrievedUtc = null,
            DateOnly? knownFrom = null,
            string? definitionVersion = null,
            long? rowCount = null,
            IEnumerable<string>? schemaColumns = null)
        {
            if (rowCount < 0) throw new ArgumentOutOfRangeException(nameof(rowCount));
            string contentHash = Hash(content);
            string? schemaHash = schemaColumns is null ? null : Hash(Encoding.UTF8.GetBytes(string.Join("\n", schemaColumns)));
            string canonical = string.Join("\n", new[]
            {
                "content=" + contentHash,
                "source=" + (source ?? "unknown"),
                "retrieved_utc=" + (retrievedUtc?.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture) ?? "unknown"),
                "known_from=" + (knownFrom?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "unknown"),
                "definition_version=" + (definitionVersion ?? "unknown"),
                "row_count=" + (rowCount?.ToString(CultureInfo.InvariantCulture) ?? "unknown"),
                "schema=" + (schemaHash ?? "unknown"),
            });
            return new ProvenanceManifest(contentHash, source, retrievedUtc?.ToUniversalTime(), knownFrom,
                definitionVersion, rowCount, schemaHash, Hash(Encoding.UTF8.GetBytes(canonical)));
        }

        /// <summary>Creates a manifest from UTF-8 text without newline normalisation.</summary>
        public static ProvenanceManifest CreateText(string content, string? source = null,
            DateTimeOffset? retrievedUtc = null, DateOnly? knownFrom = null,
            string? definitionVersion = null, long? rowCount = null,
            IEnumerable<string>? schemaColumns = null)
        {
            ArgumentNullException.ThrowIfNull(content);
            return Create(Encoding.UTF8.GetBytes(content), source, retrievedUtc, knownFrom,
                definitionVersion, rowCount, schemaColumns);
        }

        /// <summary>Returns true only when the exact bytes still match the recorded content hash.</summary>
        public bool VerifyContent(ReadOnlySpan<byte> content) =>
            string.Equals(ContentSha256, Hash(content), StringComparison.Ordinal);

        private static string Hash(ReadOnlySpan<byte> bytes) =>
            Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    }
}
