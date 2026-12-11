using System.Collections.Concurrent;

namespace Transformations.Audio.Resampler;

/// <summary>
/// Static kernel cache with a shared tap budget, used by the resamplers that keep kernels in a static field.
/// </summary>
/// <remarks>
/// Static caches never evict, so every distinct key (rate pair, cutoff, fraction) would keep its kernels for the
/// life of the process. Entries are stored only while the budget (in taps, i.e. doubles) has room. Past the budget,
/// a value is built per call: it goes into the caller's per-call cache when one is given, and is freed with that
/// call. The factory is deterministic for a key, so the output is identical either way; only reuse across calls
/// changes.
/// </remarks>
/// <typeparam name="TKey">The cache key type.</typeparam>
/// <typeparam name="TValue">The cached kernel type.</typeparam>
internal sealed class BoundedKernelCache<TKey, TValue>
    where TKey : notnull
    where TValue : class
{
    private readonly ConcurrentDictionary<TKey, Lazy<TValue>> entries = new();
    private long cachedTaps;

    /// <summary>
    /// Creates an empty cache.
    /// </summary>
    /// <param name="maxTaps">The tap budget shared by all entries of this cache.</param>
    public BoundedKernelCache(long maxTaps)
    {
        MaxTaps = maxTaps;
    }

    /// <summary>Gets the tap budget (doubles) for this cache.</summary>
    public long MaxTaps { get; }

    /// <summary>Gets the taps currently accounted for in this cache.</summary>
    public long CachedTaps => Interlocked.Read(ref cachedTaps);

    /// <summary>Empties the cache and resets its tap counter.</summary>
    public void Clear()
    {
        entries.Clear();
        Interlocked.Exchange(ref cachedTaps, 0);
    }

    /// <summary>
    /// Returns the value for <paramref name="key"/>, building it with <paramref name="factory"/> when it is not cached.
    /// </summary>
    /// <param name="key">The cache key.</param>
    /// <param name="factory">Builds the value for a key. It must be deterministic for that key.</param>
    /// <param name="taps">The taps the value occupies. They are counted against the budget only when the value is stored.</param>
    /// <param name="callCache">The caller's per-call cache, used once the budget is spent. <see langword="null"/> builds a fresh value.</param>
    /// <returns>The cached value, or a value built for this call.</returns>
    public TValue GetOrAdd(TKey key, Func<TKey, TValue> factory, long taps, ConcurrentDictionary<TKey, TValue>? callCache)
    {
        if (entries.TryGetValue(key, out var shared))
            return shared.Value;

        if (Interlocked.Read(ref cachedTaps) < MaxTaps)
        {
            var created = new Lazy<TValue>(() => factory(key), LazyThreadSafetyMode.ExecutionAndPublication);

            // Only the thread whose TryAdd wins counts its taps, so the counter stays exact under races.
            if (entries.TryAdd(key, created))
            {
                Interlocked.Add(ref cachedTaps, taps);
                return created.Value;
            }

            if (entries.TryGetValue(key, out shared))
                return shared.Value;

            // Removed by a concurrent Clear: fall through to the per-call path.
        }

        return callCache is null ? factory(key) : callCache.GetOrAdd(key, factory);
    }
}
