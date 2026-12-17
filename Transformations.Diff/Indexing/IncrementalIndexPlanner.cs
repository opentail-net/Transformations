using System.Security.Cryptography;
using System.Text;

namespace Transformations.Diff.Indexing;

/// <summary>A stable chunk identity and fingerprints of its content and metadata.</summary>
/// <param name="Id">Caller-assigned identity that survives moves.</param>
/// <param name="ContentHash">SHA-256 of the content, in hexadecimal.</param>
/// <param name="MetadataHash">Optional SHA-256 of canonical metadata.</param>
public sealed record IndexChunk(string Id, string ContentHash, string? MetadataHash = null)
{
    /// <summary>Creates a chunk fingerprint from UTF-8 text and optional canonical metadata.</summary>
    public static IndexChunk Create(string id, string content, string? canonicalMetadata = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(id);
        ArgumentNullException.ThrowIfNull(content);
        return new(id, Hash(content), canonicalMetadata is null ? null : Hash(canonicalMetadata));
    }

    private static string Hash(string text) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
}

/// <summary>A document's ordered chunk inventory.</summary>
/// <param name="DocumentId">Stable document identity.</param>
/// <param name="Revision">Source revision used for concurrency checks by the caller.</param>
/// <param name="PipelineVersion">Fingerprint of the chunking and embedding configuration.</param>
/// <param name="IsComplete">Whether the inventory is authoritative and complete.</param>
/// <param name="Chunks">Chunks in document order.</param>
public sealed record IndexSnapshot(string DocumentId, string Revision, string PipelineVersion,
    bool IsComplete, IReadOnlyList<IndexChunk> Chunks);

/// <summary>Work proposed for a chunk.</summary>
public enum IndexActionKind
{
    /// <summary>Index and embed a new chunk.</summary>
    Add,
    /// <summary>Replace the embedding because content or the pipeline changed.</summary>
    Reembed,
    /// <summary>Update metadata or position without re-embedding.</summary>
    UpdateMetadata,
    /// <summary>Remove an obsolete chunk.</summary>
    Delete,
    /// <summary>Keep the existing chunk and embedding.</summary>
    Retain
}

/// <summary>A proposed action. The chunk is from the new snapshot, or the old one for deletion.</summary>
/// <param name="Kind">The action.</param>
/// <param name="Chunk">The chunk identity and fingerprints.</param>
/// <param name="OldIndex">Old zero-based position, if present.</param>
/// <param name="NewIndex">New zero-based position, if present.</param>
public sealed record IndexAction(IndexActionKind Kind, IndexChunk Chunk, int? OldIndex, int? NewIndex);

/// <summary>A side-effect-free plan. An incomplete inventory yields no actions.</summary>
public sealed class IndexPlan
{
    internal IndexPlan(IndexSnapshot? before, IndexSnapshot after, List<IndexAction> actions, bool canApply)
    {
        DocumentId = after.DocumentId;
        ExpectedRevision = before?.Revision;
        ExpectedPipelineVersion = before?.PipelineVersion;
        TargetRevision = after.Revision;
        TargetPipelineVersion = after.PipelineVersion;
        Actions = actions.AsReadOnly();
        CanApply = canApply;
    }

    /// <summary>Document to which this plan applies.</summary>
    public string DocumentId { get; }
    /// <summary>Expected current source revision, or null for a new document.</summary>
    public string? ExpectedRevision { get; }
    /// <summary>Expected current pipeline version, or null for a new document.</summary>
    public string? ExpectedPipelineVersion { get; }
    /// <summary>Target source revision.</summary>
    public string TargetRevision { get; }
    /// <summary>Target pipeline version.</summary>
    public string TargetPipelineVersion { get; }
    /// <summary>Actions in new document order, followed by deletions in old order.</summary>
    public IReadOnlyList<IndexAction> Actions { get; }
    /// <summary>False when either inventory is incomplete.</summary>
    public bool CanApply { get; }
}

/// <summary>Plans incremental indexing without writing to a store or calling an embedding service.</summary>
public static class IncrementalIndexPlanner
{
    /// <summary>Compares complete inventories using caller-supplied stable chunk identities.</summary>
    public static IndexPlan Plan(IndexSnapshot? before, IndexSnapshot after)
    {
        ArgumentNullException.ThrowIfNull(after);
        var next = Validate(after);
        var old = before is null ? new Dictionary<string, (IndexChunk Chunk, int Index)>(StringComparer.Ordinal) : Validate(before);
        if (before is not null && !string.Equals(before.DocumentId, after.DocumentId, StringComparison.Ordinal))
            throw new ArgumentException("Snapshots must have the same document identity.", nameof(after));

        var actions = new List<IndexAction>();
        if (!after.IsComplete || (before is not null && !before.IsComplete))
            return new(before, after, actions, false);

        bool pipelineChanged = before is not null && before.PipelineVersion != after.PipelineVersion;
        for (int i = 0; i < after.Chunks.Count; i++)
        {
            var chunk = after.Chunks[i];
            if (!old.TryGetValue(chunk.Id, out var previous))
                actions.Add(new(IndexActionKind.Add, chunk, null, i));
            else if (pipelineChanged || !SameHash(previous.Chunk.ContentHash, chunk.ContentHash))
                actions.Add(new(IndexActionKind.Reembed, chunk, previous.Index, i));
            else if (previous.Index != i || !SameHash(previous.Chunk.MetadataHash, chunk.MetadataHash))
                actions.Add(new(IndexActionKind.UpdateMetadata, chunk, previous.Index, i));
            else
                actions.Add(new(IndexActionKind.Retain, chunk, previous.Index, i));
        }
        if (before is not null)
            for (int i = 0; i < before.Chunks.Count; i++)
            {
                var chunk = before.Chunks[i];
                if (!next.ContainsKey(chunk.Id)) actions.Add(new(IndexActionKind.Delete, chunk, i, null));
            }
        return new(before, after, actions, true);
    }

    private static bool SameHash(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static Dictionary<string, (IndexChunk Chunk, int Index)> Validate(IndexSnapshot snapshot)
    {
        ArgumentException.ThrowIfNullOrEmpty(snapshot.DocumentId);
        ArgumentException.ThrowIfNullOrEmpty(snapshot.Revision);
        ArgumentException.ThrowIfNullOrEmpty(snapshot.PipelineVersion);
        ArgumentNullException.ThrowIfNull(snapshot.Chunks);
        var result = new Dictionary<string, (IndexChunk, int)>(StringComparer.Ordinal);
        for (int i = 0; i < snapshot.Chunks.Count; i++)
        {
            var chunk = snapshot.Chunks[i];
            ArgumentNullException.ThrowIfNull(chunk);
            ArgumentException.ThrowIfNullOrEmpty(chunk.Id);
            if (!IsHash(chunk.ContentHash) || (chunk.MetadataHash is not null && !IsHash(chunk.MetadataHash)))
                throw new ArgumentException("Chunk fingerprints must be hexadecimal SHA-256 values.", nameof(snapshot));
            if (!result.TryAdd(chunk.Id, (chunk, i)))
                throw new ArgumentException("Duplicate chunk identity: " + chunk.Id, nameof(snapshot));
        }
        return result;
    }

    private static bool IsHash(string? value) => value is { Length: 64 } && value.All(Uri.IsHexDigit);
}
