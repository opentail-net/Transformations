using NAudio.Wave;
using NUnit.Framework;
using Transformations.Audio.Resampler;
using Transformations.Audio.Resampler.Experimental;

namespace Transformations.Audio.Tests.Resampler;

[TestFixture]
public sealed class ResamplerGuardTests
{
    private static IAudioResampler CreateResampler(string name) => name switch
    {
        "Linear" => new LinearResampler(),
        "Spline" => new SplineResampler(),
        "Sinc" => ResamplerFactory.Create(ResampleAlgorithm.Sinc),
        "Cubic" => new CubicResampler(),
        "NearestNeighbor" => new PureNearestNeighborResampler(),
        _ => throw new ArgumentOutOfRangeException(nameof(name), name, "Unknown resampler."),
    };

    private static float[] Sine(int frames, int rate, double hz)
        => Enumerable.Range(0, frames).Select(i => (float)Math.Sin(2 * Math.PI * hz * i / rate)).ToArray();

    [TestCase("Linear")]
    [TestCase("Spline")]
    [TestCase("Sinc")]
    [TestCase("Cubic")]
    [TestCase("NearestNeighbor")]
    public void Channel_mismatch_throws_argument_exception(string name)
    {
        var resampler = CreateResampler(name);
        var inFormat = WaveFormat.CreateIeeeFloatWaveFormat(48000, 2);
        var outFormat = WaveFormat.CreateIeeeFloatWaveFormat(44100, 1);

        var ex = Assert.Throws<ArgumentException>(() => resampler.Resample(new float[96], inFormat, outFormat));

        Assert.That(ex!.ParamName, Is.EqualTo("outFormat"));
    }

    [TestCase("Linear")]
    [TestCase("Spline")]
    [TestCase("Sinc")]
    [TestCase("Cubic")]
    [TestCase("NearestNeighbor")]
    public void Matching_channels_return_stereo_output(string name)
    {
        var resampler = CreateResampler(name);
        var inFormat = WaveFormat.CreateIeeeFloatWaveFormat(48000, 2);
        var outFormat = WaveFormat.CreateIeeeFloatWaveFormat(44100, 2);

        float[] output = resampler.Resample(Interleave(Sine(48, 48000, 1000)), inFormat, outFormat);

        Assert.That(output.Length, Is.GreaterThan(0));
        Assert.That(output.Length % 2, Is.EqualTo(0));
    }

    [TestCase("Linear")]
    [TestCase("Spline")]
    [TestCase("Sinc")]
    [TestCase("Cubic")]
    [TestCase("NearestNeighbor")]
    public void Null_formats_throw_argument_null_exception(string name)
    {
        var resampler = CreateResampler(name);
        var format = WaveFormat.CreateIeeeFloatWaveFormat(48000, 1);
        float[] input = new float[96];

        Assert.Throws<ArgumentNullException>(() => resampler.Resample(input, null!, format));
        Assert.Throws<ArgumentNullException>(() => resampler.Resample(input, format, null!));
    }

    [TestCase(0)]
    [TestCase(-1)]
    [TestCase(1025)]
    public void Sinc_rejects_kernel_half_width_outside_range(int kernelHalfWidth)
    {
        var ex = Assert.Throws<ArgumentOutOfRangeException>(() =>
            Sinc.Resample(new float[480], 48000, 44100, 1, kernelHalfWidth: kernelHalfWidth));

        Assert.That(ex!.ParamName, Is.EqualTo("kernelHalfWidth"));
    }

    [TestCase(1)]
    [TestCase(1024)]
    public void Sinc_accepts_kernel_half_width_bounds(int kernelHalfWidth)
    {
        float[] output = Sinc.Resample(Sine(480, 48000, 1000), 48000, 44100, 1, kernelHalfWidth: kernelHalfWidth);

        Assert.That(output.Length, Is.EqualTo((int)Math.Round(480 * 44100.0 / 48000.0)));
        Assert.That(output.All(float.IsFinite), Is.True);
    }

    [TestCase("Linear")]
    [TestCase("Spline")]
    [TestCase("Sinc")]
    [TestCase("Cubic")]
    [TestCase("NearestNeighbor")]
    public void Extreme_rate_ratio_throws_argument_exception(string name)
    {
        var resampler = CreateResampler(name);

        Assert.Throws<ArgumentException>(() => resampler.Resample(new float[4], 1, int.MaxValue, 2));
    }

    [Test]
    public void Kernel_cache_stays_within_budget_and_per_call_kernels_match_cached_output()
    {
        float[] input = Sine(48000, 48000, 440);

        try
        {
            // 44,101 distinct kernels x 512 taps is about 22.6M taps, far over the 4M shared budget.
            KernelResamplerBase.ClearKernelCacheForTests();
            float[] first = Sinc.Resample(input, 48000, 44101, 1, ResampleQuality.BestQuality);
            long taps = KernelResamplerBase.CachedKernelTaps;

            // Small slack for racing factories: at most one in-flight kernel per processor.
            Assert.That(taps, Is.LessThanOrEqualTo(KernelResamplerBase.MaxCachedKernelTaps + Environment.ProcessorCount * 512L * 4));

            KernelResamplerBase.ClearKernelCacheForTests();
            float[] second = Sinc.Resample(input, 48000, 44101, 1, ResampleQuality.BestQuality);

            Assert.That(second, Is.EqualTo(first));
        }
        finally
        {
            KernelResamplerBase.ClearKernelCacheForTests();
        }
    }

    private static float[] Interleave(float[] mono)
    {
        float[] stereo = new float[mono.Length * 2];
        for (int i = 0; i < mono.Length; i++)
        {
            stereo[i * 2] = mono[i];
            stereo[i * 2 + 1] = mono[i];
        }

        return stereo;
    }
}
