using System.Collections.Concurrent;

namespace Transformations.Audio.Resampler;

/// <summary>
/// Nuttall-windowed sinc resampler with kernels normalized once when cached.
/// </summary>
public static class NormalizedNuttallSinc
{
    private const int DefaultHalfWidth = 48;
    private const double DefaultRolloff = 0.96;

    private static readonly BoundedKernelCache<KernelKey, double[]> KernelCache = new(ResampleGuard.MaxCachedKernelTaps);

    // The tap budget and the test hooks are shared by all static kernel caches (see BoundedKernelCache).
    internal const long MaxCachedKernelTaps = ResampleGuard.MaxCachedKernelTaps;

    /// <summary>Taps currently accounted for in the shared kernel cache (test hook).</summary>
    internal static long CachedKernelTaps => KernelCache.CachedTaps;

    /// <summary>Empties the shared kernel cache and resets its budget counter (test hook).</summary>
    internal static void ClearKernelCacheForTests() => KernelCache.Clear();

    /// <summary>
    /// Resamples the given interleaved audio data using a normalized Nuttall-windowed sinc filter with default settings.
    /// </summary>
    public static float[] Resample(float[] inputData, int inRate, int outRate, int channels)
        => Resample(inputData, inRate, outRate, channels, DefaultHalfWidth, DefaultRolloff);

    /// <summary>
    /// Resamples the given interleaved audio data using a normalized Nuttall-windowed sinc filter with custom settings.
    /// </summary>
    /// <param name="inputData">Interleaved audio samples.</param>
    /// <param name="inRate">Input sample rate (Hz).</param>
    /// <param name="outRate">Desired output sample rate (Hz).</param>
    /// <param name="channels">Number of interleaved channels.</param>
    /// <param name="halfWidth">Kernel half-width, from 1 to 1024.</param>
    /// <param name="rolloff">Cutoff multiplier, greater than 0 and at most 1.</param>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="halfWidth"/> is outside 1 to 1024, or <paramref name="rolloff"/> is not greater than 0 and at most 1 (NaN is rejected).</exception>
    /// <exception cref="ArgumentException">Thrown when the arguments are invalid or the output would be too large for one array.</exception>
    public static float[] Resample(
        float[] inputData,
        int inRate,
        int outRate,
        int channels,
        int halfWidth,
        double rolloff)
    {
        if (inRate <= 0 || outRate <= 0)
            throw new ArgumentException("Sample rates must be positive.");
        if (channels <= 0)
            throw new ArgumentException("Channel count must be positive.");
        if (inputData is null || inputData.Length == 0)
            throw new ArgumentException("Input data cannot be null or empty.");
        if (inputData.Length % channels != 0)
            throw new ArgumentException("Input data length must be divisible by the number of channels.");
        if (halfWidth < 1 || halfWidth > ResampleGuard.MaxKernelHalfWidth)
            throw new ArgumentOutOfRangeException(nameof(halfWidth), halfWidth, $"Kernel half-width must be between 1 and {ResampleGuard.MaxKernelHalfWidth}.");
        if (!(rolloff > 0.0 && rolloff <= 1.0))
            throw new ArgumentOutOfRangeException(nameof(rolloff), rolloff, "Rolloff must be greater than 0 and at most 1.");
        if (inRate == outRate)
            return (float[])inputData.Clone();

        int inputFrames = inputData.Length / channels;
        int outputFrames = ResampleGuard.OutputFrames(Math.Round(inputFrames * (double)outRate / inRate), channels);
        var output = new float[outputFrames * channels];
        double ratio = inRate / (double)outRate;
        double cutoff = Math.Min(1.0, outRate / (double)inRate) * rolloff;

        var callCache = new ConcurrentDictionary<KernelKey, double[]>();

        Parallel.For(0, outputFrames, outputFrame =>
        {
            double sourcePosition = outputFrame * ratio;
            int center = (int)Math.Floor(sourcePosition);
            double frac = sourcePosition - center;

            double[] kernel = KernelCache.GetOrAdd(
                new KernelKey(halfWidth, Quantize(cutoff), Quantize(frac)),
                _ => BuildNormalizedKernel(halfWidth, cutoff, frac),
                2L * halfWidth,
                callCache);

            for (int channel = 0; channel < channels; channel++)
            {
                double sum = 0.0;
                for (int tap = 0; tap < kernel.Length; tap++)
                {
                    int inputFrame = Clamp(center - halfWidth + tap + 1, 0, inputFrames - 1);
                    sum += inputData[inputFrame * channels + channel] * kernel[tap];
                }

                output[outputFrame * channels + channel] = (float)sum;
            }
        });

        return output;
    }

    private static double[] BuildNormalizedKernel(int halfWidth, double cutoff, double frac)
    {
        int length = halfWidth * 2;
        var kernel = new double[length];
        double sum = 0.0;

        const double a0 = 0.3635819;
        const double a1 = 0.4891775;
        const double a2 = 0.1365995;
        const double a3 = 0.0106411;

        for (int tap = 0; tap < length; tap++)
        {
            int offset = tap - halfWidth + 1;
            double distance = frac - offset;
            double normalizedDistance = Math.Abs(distance) / halfWidth;
            if (normalizedDistance > 1.0)
                continue;

            double angle = Math.PI * normalizedDistance;
            double window = a0 + a1 * Math.Cos(angle) + a2 * Math.Cos(2.0 * angle) + a3 * Math.Cos(3.0 * angle);
            double weight = cutoff * Sinc(cutoff * distance) * window;
            kernel[tap] = weight;
            sum += weight;
        }

        if (Math.Abs(sum) > 1e-18)
        {
            for (int tap = 0; tap < kernel.Length; tap++)
                kernel[tap] /= sum;
        }

        return kernel;
    }

    private static double Sinc(double x)
    {
        if (Math.Abs(x) < 1e-12)
            return 1.0;

        double angle = Math.PI * x;
        return Math.Sin(angle) / angle;
    }

    private static int Clamp(int value, int min, int max)
        => value < min ? min : value > max ? max : value;

    private static int Quantize(double value)
        => (int)Math.Round(value * 1_000_000);

    private readonly record struct KernelKey(int HalfWidth, int Cutoff, int Fraction);
}
