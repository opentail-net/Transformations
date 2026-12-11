using System.Collections.Concurrent;
using NUnit.Framework;
using Transformations.Audio.Resampler;
using Transformations.Audio.Resampler.Experimental;

namespace Transformations.Audio.Tests.Resampler;

[TestFixture]
[NonParallelizable]
public sealed class AlternativeResamplerGuardTests
{
    private static float[] Sine(int frames, int rate, double hz)
        => Enumerable.Range(0, frames).Select(i => (float)Math.Sin(2 * Math.PI * hz * i / rate)).ToArray();

    [Test]
    public void Bounded_cache_shares_values_while_under_budget()
    {
        var cache = new BoundedKernelCache<int, double[]>(100);
        int builds = 0;

        double[] first = cache.GetOrAdd(1, k => { builds++; return new double[] { k }; }, 10, null);
        double[] second = cache.GetOrAdd(1, k => { builds++; return new double[] { k }; }, 10, null);

        Assert.That(second, Is.SameAs(first));
        Assert.That(builds, Is.EqualTo(1));
        Assert.That(cache.CachedTaps, Is.EqualTo(10));
    }

    [Test]
    public void Bounded_cache_past_budget_uses_the_per_call_cache()
    {
        var cache = new BoundedKernelCache<int, double[]>(10);
        cache.GetOrAdd(1, k => new double[] { k }, 10, null);
        var callCache = new ConcurrentDictionary<int, double[]>();

        double[] first = cache.GetOrAdd(2, k => new double[] { k }, 10, callCache);
        double[] second = cache.GetOrAdd(2, k => new double[] { k }, 10, callCache);

        Assert.That(second, Is.SameAs(first));
        Assert.That(callCache.Count, Is.EqualTo(1));
        Assert.That(cache.CachedTaps, Is.EqualTo(10));
    }

    [Test]
    public void Bounded_cache_past_budget_with_no_per_call_cache_builds_fresh_values()
    {
        var cache = new BoundedKernelCache<int, double[]>(10);
        cache.GetOrAdd(1, k => new double[] { k }, 10, null);

        double[] first = cache.GetOrAdd(2, k => new double[] { k }, 10, null);
        double[] second = cache.GetOrAdd(2, k => new double[] { k }, 10, null);

        Assert.That(second, Is.Not.SameAs(first));
        Assert.That(second, Is.EqualTo(new double[] { 2 }));
        Assert.That(cache.CachedTaps, Is.EqualTo(10));
    }

    [Test]
    public void Bounded_cache_gives_different_per_call_values_to_different_calls()
    {
        var cache = new BoundedKernelCache<int, double[]>(0);
        var callA = new ConcurrentDictionary<int, double[]>();
        var callB = new ConcurrentDictionary<int, double[]>();

        double[] fromA = cache.GetOrAdd(7, k => new double[] { k }, 5, callA);
        double[] fromB = cache.GetOrAdd(7, k => new double[] { k }, 5, callB);

        Assert.That(fromB, Is.Not.SameAs(fromA));
        Assert.That(cache.CachedTaps, Is.EqualTo(0));
    }

    [Test]
    public void Bounded_cache_clear_resets_the_counter_and_the_entries()
    {
        var cache = new BoundedKernelCache<int, double[]>(100);
        double[] before = cache.GetOrAdd(1, k => new double[] { k }, 10, null);

        cache.Clear();

        Assert.That(cache.CachedTaps, Is.EqualTo(0));
        double[] after = cache.GetOrAdd(1, k => new double[] { k }, 10, null);
        Assert.That(after, Is.Not.SameAs(before));
        Assert.That(cache.CachedTaps, Is.EqualTo(10));
    }

    [Test]
    public void Bounded_cache_counts_taps_and_builds_once_under_concurrent_misses()
    {
        var cache = new BoundedKernelCache<int, double[]>(1000);
        int builds = 0;

        Parallel.For(0, 512, _ => cache.GetOrAdd(42, k =>
        {
            Interlocked.Increment(ref builds);
            return new double[] { k };
        }, 7, null));

        Assert.That(cache.CachedTaps, Is.EqualTo(7));
        Assert.That(builds, Is.EqualTo(1));
    }

    [TestCase(0)]
    [TestCase(-1)]
    [TestCase(1025)]
    public void Nuttall_rejects_half_width_outside_range(int halfWidth)
    {
        var ex = Assert.Throws<ArgumentOutOfRangeException>(() =>
            NuttallSinc.Resample(new float[480], 48000, 44100, 1, halfWidth, 0.96));

        Assert.That(ex!.ParamName, Is.EqualTo("halfWidth"));
    }

    [TestCase(double.NaN)]
    [TestCase(0.0)]
    [TestCase(-0.5)]
    [TestCase(1.5)]
    public void Nuttall_rejects_rolloff_outside_range(double rolloff)
    {
        var ex = Assert.Throws<ArgumentOutOfRangeException>(() =>
            NuttallSinc.Resample(new float[480], 48000, 44100, 1, 48, rolloff));

        Assert.That(ex!.ParamName, Is.EqualTo("rolloff"));
    }

    [TestCase(0)]
    [TestCase(-1)]
    [TestCase(1025)]
    public void NormalizedNuttall_rejects_half_width_outside_range(int halfWidth)
    {
        var ex = Assert.Throws<ArgumentOutOfRangeException>(() =>
            NormalizedNuttallSinc.Resample(new float[480], 48000, 44100, 1, halfWidth, 0.96));

        Assert.That(ex!.ParamName, Is.EqualTo("halfWidth"));
    }

    [TestCase(double.NaN)]
    [TestCase(0.0)]
    [TestCase(-0.5)]
    [TestCase(1.5)]
    public void NormalizedNuttall_rejects_rolloff_outside_range(double rolloff)
    {
        var ex = Assert.Throws<ArgumentOutOfRangeException>(() =>
            NormalizedNuttallSinc.Resample(new float[480], 48000, 44100, 1, 48, rolloff));

        Assert.That(ex!.ParamName, Is.EqualTo("rolloff"));
    }

    [TestCase(0)]
    [TestCase(-1)]
    [TestCase(1025)]
    public void Farrow_rejects_half_width_outside_range(int halfWidth)
    {
        var ex = Assert.Throws<ArgumentOutOfRangeException>(() =>
            FarrowResampler.Resample(new float[480], 48000, 44100, 1, halfWidth, 0.95, 9.0));

        Assert.That(ex!.ParamName, Is.EqualTo("halfWidth"));
    }

    [TestCase(double.NaN)]
    [TestCase(0.0)]
    [TestCase(-0.5)]
    [TestCase(1.5)]
    public void Farrow_rejects_rolloff_outside_range(double rolloff)
    {
        var ex = Assert.Throws<ArgumentOutOfRangeException>(() =>
            FarrowResampler.Resample(new float[480], 48000, 44100, 1, 24, rolloff, 9.0));

        Assert.That(ex!.ParamName, Is.EqualTo("rolloff"));
    }

    [TestCase(double.NaN)]
    [TestCase(double.PositiveInfinity)]
    [TestCase(-1.0)]
    [TestCase(51.0)]
    public void Farrow_rejects_beta_outside_range(double beta)
    {
        var ex = Assert.Throws<ArgumentOutOfRangeException>(() =>
            FarrowResampler.Resample(new float[480], 48000, 44100, 1, 24, 0.95, beta));

        Assert.That(ex!.ParamName, Is.EqualTo("beta"));
    }

    [TestCase(0)]
    [TestCase(65)]
    public void Lagrange_rejects_order_outside_range(int order)
    {
        var ex = Assert.Throws<ArgumentOutOfRangeException>(() =>
            LagrangeFractionalDelay.Resample(new float[480], 48000, 44100, 1, order, 0.95, 32));

        Assert.That(ex!.ParamName, Is.EqualTo("order"));
    }

    [TestCase(double.NaN)]
    [TestCase(0.0)]
    [TestCase(-0.5)]
    [TestCase(1.5)]
    public void Lagrange_rejects_low_pass_rolloff_outside_range(double rolloff)
    {
        var ex = Assert.Throws<ArgumentOutOfRangeException>(() =>
            LagrangeFractionalDelay.Resample(new float[480], 48000, 44100, 1, 4, rolloff, 32));

        Assert.That(ex!.ParamName, Is.EqualTo("lowPassRolloff"));
    }

    [TestCase(0)]
    [TestCase(-1)]
    [TestCase(1025)]
    public void Lagrange_rejects_low_pass_half_width_outside_range(int halfWidth)
    {
        var ex = Assert.Throws<ArgumentOutOfRangeException>(() =>
            LagrangeFractionalDelay.Resample(new float[480], 48000, 44100, 1, 4, 0.95, halfWidth));

        Assert.That(ex!.ParamName, Is.EqualTo("lowPassHalfWidth"));
    }

    [TestCase(0)]
    [TestCase(-1)]
    [TestCase(1025)]
    public void Julius_rejects_zeros_outside_range(int zeros)
    {
        var ex = Assert.Throws<ArgumentOutOfRangeException>(() =>
            JuliusSinc.Resample(new float[480], 48000, 44100, 1, zeros, 0.945));

        Assert.That(ex!.ParamName, Is.EqualTo("zeros"));
    }

    [TestCase(double.NaN)]
    [TestCase(0.0)]
    [TestCase(-0.5)]
    [TestCase(1.5)]
    public void Julius_rejects_rolloff_outside_range(double rolloff)
    {
        var ex = Assert.Throws<ArgumentOutOfRangeException>(() =>
            JuliusSinc.Resample(new float[480], 48000, 44100, 1, 24, rolloff));

        Assert.That(ex!.ParamName, Is.EqualTo("rolloff"));
    }

    private static float[] ResampleHugeUpsample(string name) => name switch
    {
        "Nuttall" => NuttallSinc.Resample(new float[4], 1, int.MaxValue, 2),
        "NormalizedNuttall" => NormalizedNuttallSinc.Resample(new float[4], 1, int.MaxValue, 2),
        "Farrow" => FarrowResampler.Resample(new float[4], 1, int.MaxValue, 2),
        "Lagrange" => LagrangeFractionalDelay.Resample(new float[4], 1, int.MaxValue, 2),
        "Julius" => JuliusSinc.Resample(new float[4], 1, int.MaxValue, 2),
        _ => throw new ArgumentOutOfRangeException(nameof(name), name, "Unknown resampler."),
    };

    [TestCase("Nuttall")]
    [TestCase("NormalizedNuttall")]
    [TestCase("Farrow")]
    [TestCase("Lagrange")]
    [TestCase("Julius")]
    public void Huge_upsample_is_rejected_before_any_allocation(string name)
    {
        // Two stereo frames at a 2147483647:1 upsample is about 4.3e9 frames, past Array.MaxLength.
        Assert.Throws<ArgumentException>(() => ResampleHugeUpsample(name));
    }

    [TestCase(44100, 48000)]
    [TestCase(48000, 44100)]
    [TestCase(8000, 44100)]
    [TestCase(16000, 48000)]
    [TestCase(96000, 44100)]
    [TestCase(22050, 44100)]
    public void Julius_accepts_common_rate_pairs(int inRate, int outRate)
    {
        const int frames = 1000;

        float[] output = JuliusSinc.Resample(Sine(frames, inRate, 440), inRate, outRate, 1);

        Assert.That(output.Length, Is.EqualTo((int)Math.Floor(frames * (double)outRate / inRate)));
        Assert.That(output.All(float.IsFinite), Is.True);
    }

    [Test]
    public void Julius_rejects_a_kernel_bank_over_budget_for_a_coprime_pair()
    {
        // 48000 -> 44101 reduces to 48000:44101, a bank of about 2.1e9 taps. It must fail fast, not allocate.
        Assert.Throws<ArgumentException>(() => JuliusSinc.Resample(new float[480], 48000, 44101, 1));
    }

    [Test]
    public void Nuttall_shared_kernel_cache_stays_within_budget_and_warm_matches_cold()
    {
        float[] input = Sine(48000, 48000, 440);

        try
        {
            // 44,101 distinct fractions x 512 taps is about 22.6M taps, far over the 4M shared budget.
            NuttallSinc.ClearKernelCacheForTests();
            float[] first = NuttallSinc.Resample(input, 48000, 44101, 1, 256, 0.96);
            long taps = NuttallSinc.CachedKernelTaps;

            Assert.That(taps, Is.GreaterThanOrEqualTo(NuttallSinc.MaxCachedKernelTaps));
            Assert.That(taps, Is.LessThanOrEqualTo(NuttallSinc.MaxCachedKernelTaps + Environment.ProcessorCount * 512L * 4));

            float[] warm = NuttallSinc.Resample(input, 48000, 44101, 1, 256, 0.96);
            NuttallSinc.ClearKernelCacheForTests();
            float[] cold = NuttallSinc.Resample(input, 48000, 44101, 1, 256, 0.96);

            // Keys are quantized to 1e-6, so a kernel can come from a neighbouring fraction: allow float-level noise.
            Assert.That(warm, Is.EqualTo(first).Within(1e-6f));
            Assert.That(cold, Is.EqualTo(first).Within(1e-6f));
        }
        finally
        {
            NuttallSinc.ClearKernelCacheForTests();
        }
    }
}
