namespace Transformations
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Linq;
    using System.Security.Cryptography;
    using System.Text;

    /// <summary>Deterministic provenance record for a dataset, document or packet.</summary>
    /// <remarks>New manifests use version 2 fingerprints. Unknown values remain null.</remarks>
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
        /// <summary>Fingerprint encoding version. Older serialized manifests default to version 1.</summary>
        public int FingerprintVersion { get; init; } = 1;

        private static readonly UTF8Encoding StrictUtf8 = new(false, true);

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
            string? schemaHash = schemaColumns is null ? null :
                HashFields(new[] { "Transformations.Schema.v2" }.Concat(schemaColumns));
            var utc = retrievedUtc?.ToUniversalTime();
            string manifestHash = HashFields(new[]
            {
                "Transformations.Manifest.v2", contentHash, source,
                utc?.ToString("O", CultureInfo.InvariantCulture),
                knownFrom?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                definitionVersion, rowCount?.ToString(CultureInfo.InvariantCulture), schemaHash
            });
            return new ProvenanceManifest(contentHash, source, utc, knownFrom,
                definitionVersion, rowCount, schemaHash, manifestHash) { FingerprintVersion = 2 };
        }

        /// <summary>Creates a manifest from UTF-8 text without newline normalisation.</summary>
        public static ProvenanceManifest CreateText(string content, string? source = null,
            DateTimeOffset? retrievedUtc = null, DateOnly? knownFrom = null,
            string? definitionVersion = null, long? rowCount = null,
            IEnumerable<string>? schemaColumns = null)
        {
            ArgumentNullException.ThrowIfNull(content);
            return Create(StrictUtf8.GetBytes(content), source, retrievedUtc, knownFrom,
                definitionVersion, rowCount, schemaColumns);
        }

        /// <summary>Returns true only when the exact bytes still match the content hash.</summary>
        public bool VerifyContent(ReadOnlySpan<byte> content) =>
            string.Equals(ContentSha256, Hash(content), StringComparison.Ordinal);

        // Each field is a little-endian byte length followed by strict UTF-8.
        // A length of -1 denotes null. Domain tags separate schema and manifest hashes.
        private static string HashFields(IEnumerable<string?> fields)
        {
            using var stream = new MemoryStream();
            using (var writer = new BinaryWriter(stream, StrictUtf8, leaveOpen: true))
            {
                foreach (string? field in fields)
                {
                    if (field is null) { writer.Write(-1); continue; }
                    byte[] bytes = StrictUtf8.GetBytes(field);
                    writer.Write(bytes.Length);
                    writer.Write(bytes);
                }
            }
            return Hash(stream.ToArray());
        }

        private static string Hash(ReadOnlySpan<byte> bytes) =>
            Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    }
}
