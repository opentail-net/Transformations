using NUnit.Framework;
using Transformations.Audio.Resampler;
using Transformations.Audio.Resampler.Experimental;

namespace Transformations.Audio.Tests.Resampler;

[TestFixture]
[NonParallelizable]
public sealed class LanczosNormalizedSincGuardTests
{
    private static float[] Sine(int frames, int rate, double hz)
        => Enumerable.Range(0, frames).Select(i => (float)Math.Sin(2 * Math.PI * hz * i / rate)).ToArray();

    private static float[] ResampleByName(string name, float[] input, int inRate, int outRate, int channels) => name switch
    {
        "NormalizedSinc" => NormalizedSinc.Resample(input, inRate, outRate, channels),
        "Lanczos" => Lanczos.Resample(input, inRate, outRate, channels, 3),
        _ => throw new ArgumentOutOfRangeException(nameof(name), name, "Unknown resampler."),
    };

    [TestCase(0)]
    [TestCase(-1)]
    [TestCase(1025)]
    public void NormalizedSinc_rejects_kernel_half_width_outside_range(int kernelHalfWidth)
    {
        var ex = Assert.Throws<ArgumentOutOfRangeException>(() =>
            NormalizedSinc.Resample(new float[480], 48000, 44100, 1, kernelHalfWidth));

        Assert.That(ex!.ParamName, Is.EqualTo("kernelHalfWidth"));
    }

    [TestCase(1)]
    [TestCase(1024)]
    public void NormalizedSinc_accepts_kernel_half_width_bounds(int kernelHalfWidth)
    {
        float[] output = NormalizedSinc.Resample(Sine(480, 48000, 1000), 48000, 44100, 1, kernelHalfWidth);

        Assert.That(output.Length, Is.EqualTo((int)Math.Round(480 * 44100.0 / 48000.0)));
        Assert.That(output.All(float.IsFinite), Is.True);
    }

    [TestCase(0)]
    [TestCase(-1)]
    [TestCase(1025)]
    public void Lanczos_rejects_a_outside_range(int a)
    {
        var ex = Assert.Throws<ArgumentOutOfRangeException>(() =>
            Lanczos.Resample(new float[480], 48000, 44100, 1, a));

        Assert.That(ex!.ParamName, Is.EqualTo("a"));
    }

    [TestCase(1)]
    [TestCase(1024)]
    public void Lanczos_accepts_a_bounds(int a)
    {
        float[] output = Lanczos.Resample(Sine(480, 48000, 1000), 48000, 44100, 1, a);

        Assert.That(output.Length, Is.EqualTo((int)Math.Floor(480 / (48000.0 / 44100.0))));
        Assert.That(output.All(float.IsFinite), Is.True);
    }

    [TestCase("NormalizedSinc")]
    [TestCase("Lanczos")]
    public void Output_too_large_for_one_array_throws_argument_exception(string name)
    {
        // Two stereo frames at a 2147483647:1 upsample is about 4.3e9 frames, past Array.MaxLength. The guard must reject it before any allocation.
        Assert.Throws<ArgumentException>(() => ResampleByName(name, new float[4], 1, int.MaxValue, 2));
    }

    [Test]
    public void NormalizedSinc_shared_kernel_cache_stays_within_budget()
    {
        float[] input = Sine(48000, 48000, 440);

        try
        {
            // 44,101 distinct kernels x 512 taps is about 22.6M taps, far over the 4M shared budget.
            NormalizedSinc.ClearKernelCacheForTests();
            float[] first = NormalizedSinc.Resample(input, 48000, 44101, 1, (int)ResampleQuality.BestQuality);
            long taps = NormalizedSinc.CachedKernelTaps;

            // The budget was reached, and the shared cache did not grow past it (plus one in-flight kernel per worker).
            Assert.That(taps, Is.GreaterThanOrEqualTo(NormalizedSinc.MaxCachedKernelTaps));
            Assert.That(taps, Is.LessThanOrEqualTo(NormalizedSinc.MaxCachedKernelTaps + Environment.ProcessorCount * 512L * 4));

            // Warm (partly shared, partly per-call) and cleared runs must produce identical output.
            float[] warm = NormalizedSinc.Resample(input, 48000, 44101, 1, (int)ResampleQuality.BestQuality);
            NormalizedSinc.ClearKernelCacheForTests();
            float[] cold = NormalizedSinc.Resample(input, 48000, 44101, 1, (int)ResampleQuality.BestQuality);

            Assert.That(warm, Is.EqualTo(first));
            Assert.That(cold, Is.EqualTo(first));
        }
        finally
        {
            NormalizedSinc.ClearKernelCacheForTests();
        }
    }

    [Test]
    public void Lanczos_shared_kernel_cache_stays_within_budget()
    {
        // a=1024 on 48000 -> 44101 gives effectiveA 1024 (2049 taps per kernel). 3,674 distinct offsets is about
        // 7.5M taps, past the 4M shared budget, while the input stays small.
        const int maxKernelTaps = 2 * 1024 + 1;
        float[] input = Sine(4000, 48000, 440);

        try
        {
            Lanczos.ClearKernelCacheForTests();
            float[] first = Lanczos.Resample(input, 48000, 44101, 1, 1024);
            long taps = Lanczos.CachedKernelTaps;

            Assert.That(taps, Is.GreaterThanOrEqualTo(Lanczos.MaxCachedKernelTaps));
            Assert.That(taps, Is.LessThanOrEqualTo(Lanczos.MaxCachedKernelTaps + Environment.ProcessorCount * 4L * maxKernelTaps));

            float[] warm = Lanczos.Resample(input, 48000, 44101, 1, 1024);
            Lanczos.ClearKernelCacheForTests();
            float[] cold = Lanczos.Resample(input, 48000, 44101, 1, 1024);

            Assert.That(warm, Is.EqualTo(first));
            Assert.That(cold, Is.EqualTo(first));
        }
        finally
        {
            Lanczos.ClearKernelCacheForTests();
        }
    }

    [Test]
    public void Lanczos_extreme_downsample_caps_kernel_and_returns_expected_length()
    {
        try
        {
            // 48000 -> 10 is a 4800:1 ratio. Uncapped, a=3 would give effectiveA 14,400 (28,801 taps per kernel).
            // The cap keeps it at 2 * 1024 + 1 taps, and the single offset is counted exactly once.
            Lanczos.ClearKernelCacheForTests();
            float[] output = Lanczos.Resample(new float[48000], 48000, 10, 1, 3);

            Assert.That(output.Length, Is.EqualTo(10));
            Assert.That(Lanczos.CachedKernelTaps, Is.EqualTo(2L * 1024 + 1));
        }
        finally
        {
            Lanczos.ClearKernelCacheForTests();
        }
    }
}
