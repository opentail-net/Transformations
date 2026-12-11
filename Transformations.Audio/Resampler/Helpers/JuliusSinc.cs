namespace Transformations.Audio.Resampler;

/// <summary>
/// Julius-style low-pass windowed sinc resampler. Backs the promoted sinc_v2 algorithm.
/// </summary>
public static class JuliusSinc
{
    private const int DefaultZeros = 24;
    private const double DefaultRolloff = 0.945;

    private static readonly BoundedKernelCache<KernelKey, double[][]> KernelCache = new(ResampleGuard.MaxCachedKernelTaps);

    // The tap budget and the test hooks are shared by all static kernel caches (see BoundedKernelCache).
    internal const long MaxCachedKernelTaps = ResampleGuard.MaxCachedKernelTaps;

    /// <summary>Taps currently accounted for in the shared kernel cache (test hook).</summary>
    internal static long CachedKernelTaps => KernelCache.CachedTaps;

    /// <summary>Empties the shared kernel cache and resets its budget counter (test hook).</summary>
    internal static void ClearKernelCacheForTests() => KernelCache.Clear();

    /// <summary>
    /// Resamples the given audio data using a low-pass windowed sinc filter with default settings.
    /// </summary>
    /// <param name="inputData">Input interleaved audio samples.</param>
    /// <param name="inRate">Input sample rate (Hz).</param>
    /// <param name="outRate">Desired output sample rate (Hz).</param>
    /// <param name="channels">Number of audio channels.</param>
    /// <returns>Resampled interleaved audio samples.</returns>
    public static float[] Resample(float[] inputData, int inRate, int outRate, int channels)
        => Resample(inputData, inRate, outRate, channels, DefaultZeros, DefaultRolloff);

    /// <summary>
    /// Resamples the given audio data using a low-pass windowed sinc filter with custom settings.
    /// </summary>
    /// <param name="inputData">Input interleaved audio samples.</param>
    /// <param name="inRate">Input sample rate (Hz).</param>
    /// <param name="outRate">Desired output sample rate (Hz).</param>
    /// <param name="channels">Number of audio channels.</param>
    /// <param name="zeros">Number of zero crossings (kernel half-width).</param>
    /// <param name="rolloff">The filter rolloff factor (0 to 1).</param>
    /// <returns>Resampled interleaved audio samples.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="zeros"/> is outside 1 to 1024, or <paramref name="rolloff"/> is not greater than 0 and at most 1 (NaN is rejected).</exception>
    /// <exception cref="ArgumentException">Thrown when the arguments are invalid, the output would be too large for one array, or the kernel bank for the rate pair is larger than the cache budget (for example 48000 to 44101 Hz).</exception>
    public static float[] Resample(
        float[] inputData,
        int inRate,
        int outRate,
        int channels,
        int zeros,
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
        if (zeros < 1 || zeros > ResampleGuard.MaxKernelHalfWidth)
            throw new ArgumentOutOfRangeException(nameof(zeros), zeros, $"Zero crossing count must be between 1 and {ResampleGuard.MaxKernelHalfWidth}.");
        if (!(rolloff > 0.0 && rolloff <= 1.0))
            throw new ArgumentOutOfRangeException(nameof(rolloff), rolloff, "Rolloff must be greater than 0 and at most 1.");
        if (inRate == outRate)
            return (float[])inputData.Clone();

        int inputFrames = inputData.Length / channels;
        int outputFrames = ResampleGuard.OutputFrames(Math.Floor(inputFrames * (double)outRate / inRate), channels);
        var output = new float[outputFrames * channels];

        int gcd = GreatestCommonDivisor(inRate, outRate);
        int oldRate = inRate / gcd;
        int newRate = outRate / gcd;
        double effectiveRate = Math.Min(oldRate, newRate) * rolloff;

        // The kernel bank is newRate kernels of 2 * width + oldRate taps, and it is built whole. For coprime pairs such
        // as 48000 -> 44101 that is tens of GB, so it is rejected before any allocation when it cannot fit the cache
        // budget. Computed in double, because zeros * oldRate and the bank size can exceed the int range.
        double widthExact = Math.Max(1.0, Math.Ceiling(zeros * (double)oldRate / effectiveRate));
        double bankTaps = newRate * (2.0 * widthExact + oldRate);
        if (bankTaps > ResampleGuard.MaxCachedKernelTaps)
        {
            throw new ArgumentException(
                $"JuliusSinc needs a {bankTaps:0}-tap kernel bank for {inRate}->{outRate} Hz (reduced {oldRate}:{newRate}), more than the {ResampleGuard.MaxCachedKernelTaps} limit. Use Sinc or NormalizedSinc for rate pairs with a large reduced ratio.");
        }

        int width = (int)widthExact;
        var kernels = KernelCache.GetOrAdd(
            new KernelKey(oldRate, newRate, zeros, Quantize(rolloff)),
            _ => BuildKernels(oldRate, newRate, zeros, rolloff, width),
            (long)bankTaps,
            null);

        Parallel.For(0, outputFrames, outputFrame =>
        {
            int phase = outputFrame % newRate;
            int baseFrame = outputFrame / newRate * oldRate - width;
            double[] kernel = kernels[phase];

            for (int channel = 0; channel < channels; channel++)
            {
                double sum = 0;
                for (int tap = 0; tap < kernel.Length; tap++)
                {
                    int inputFrame = Clamp(baseFrame + tap, 0, inputFrames - 1);
                    sum += inputData[inputFrame * channels + channel] * kernel[tap];
                }

                output[outputFrame * channels + channel] = (float)sum;
            }
        });

        return output;
    }

    private static double[][] BuildKernels(int oldRate, int newRate, int zeros, double rolloff, int width)
    {
        double effectiveRate = Math.Min(oldRate, newRate) * rolloff;
        int kernelLength = 2 * width + oldRate;
        var kernels = new double[newRate][];

        Parallel.For(0, newRate, phase =>
        {
            var kernel = new double[kernelLength];
            double sum = 0;

            for (int tap = 0; tap < kernelLength; tap++)
            {
                int idx = tap - width;
                double t = (-phase / (double)newRate + idx / (double)oldRate) * effectiveRate;
                double clamped = Math.Clamp(t, -zeros, zeros);
                double angle = Math.PI * clamped;
                double window = Math.Pow(Math.Cos(angle / zeros / 2.0), 2);
                double value = Sinc(angle) * window;
                kernel[tap] = value;
                sum += value;
            }

            if (Math.Abs(sum) > 1e-18)
            {
                for (int tap = 0; tap < kernel.Length; tap++)
                    kernel[tap] /= sum;
            }

            kernels[phase] = kernel;
        });

        return kernels;
    }

    private static double Sinc(double x)
        => Math.Abs(x) < 1e-12 ? 1.0 : Math.Sin(x) / x;

    private static int Clamp(int value, int min, int max)
        => value < min ? min : value > max ? max : value;

    private static int GreatestCommonDivisor(int a, int b)
    {
        while (b != 0)
        {
            int t = b;
            b = a % b;
            a = t;
        }

        return Math.Abs(a);
    }

    private static int Quantize(double value)
        => (int)Math.Round(value * 1_000_000);

    private readonly record struct KernelKey(int OldRate, int NewRate, int Zeros, int Rolloff);
}
