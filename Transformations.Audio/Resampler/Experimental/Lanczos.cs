using System;
using System.Buffers;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;

namespace Transformations.Audio.Resampler.Experimental
{
    /// <summary>
    /// A Lanczos resampling implementation for high-quality fractional delay interpolation.
    /// </summary>
    public static class Lanczos
    {
        // Cache kernel weights keyed by (effectiveA, rounded fractional offset)
        private static readonly ConcurrentDictionary<(int effectiveA, double frac), Lazy<double[]>> kernelCache =
            new ConcurrentDictionary<(int, double), Lazy<double[]>>();

        // The shared cache above never evicts, so every distinct offset would keep its kernel for the life of the
        // process. Once the shared budget (in taps, i.e. doubles) is spent, GetKernel builds kernels per call
        // instead; they are freed with the call. 4M taps = 32 MB.
        internal const long MaxCachedKernelTaps = 4L * 1024 * 1024;
        private static long cachedKernelTaps;

        /// <summary>Taps currently accounted for in the shared kernel cache (test hook).</summary>
        internal static long CachedKernelTaps => Interlocked.Read(ref cachedKernelTaps);

        /// <summary>Empties the shared kernel cache and resets its budget counter (test hook).</summary>
        internal static void ClearKernelCacheForTests()
        {
            kernelCache.Clear();
            Interlocked.Exchange(ref cachedKernelTaps, 0);
        }

        internal static float[] Resample(float[] inputData, int inRate, int outRate, int channels)
        {
            return Resample(inputData, inRate, outRate, channels, 3);
        }

        /// <summary>
        /// Resamples audio data using a Lanczos kernel.
        /// </summary>
        /// <param name="inputData">Input interleaved audio samples.</param>
        /// <param name="inRate">Input sample rate (Hz).</param>
        /// <param name="outRate">Desired output sample rate (Hz).</param>
        /// <param name="channels">Number of audio channels.</param>
        /// <param name="a">The Lanczos kernel parameter (number of lobes), from 1 to 1024.</param>
        /// <returns>Resampled interleaved audio samples.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="a"/> is outside 1 to 1024.</exception>
        /// <exception cref="ArgumentException">Thrown when the arguments are invalid or the output would be too large for one array.</exception>
        public static float[] Resample(float[] inputData, int inRate, int outRate, int channels, int a = 3)
        {
            // Input validation
            if (inRate <= 0 || outRate <= 0)
                throw new ArgumentException("Sample rates must be positive.");
            if (channels <= 0)
                throw new ArgumentException("Channel count must be positive.");
            if (inputData == null || inputData.Length == 0)
                throw new ArgumentException("Input data cannot be null or empty.");
            if (inputData.Length % channels != 0)
                throw new ArgumentException("Input data length must be divisible by the number of channels.");
            if (a < 1 || a > ResampleGuard.MaxKernelHalfWidth)
                throw new ArgumentOutOfRangeException(nameof(a), a, $"Lanczos parameter a must be between 1 and {ResampleGuard.MaxKernelHalfWidth}.");
            if (inRate == outRate)
                return inputData; // No resampling needed

            // Compute resampling ratio and output size
            double ratio = (double)inRate / outRate;
            int inputFrames = inputData.Length / channels;
            // Floor matches the old truncation for positive values; the guard rejects sizes past Array.MaxLength.
            int outputFrames = ResampleGuard.OutputFrames(Math.Floor(inputFrames / ratio), channels);
            if (outputFrames == 0)
                return Array.Empty<float>();

            // Adaptive kernel size: increase the effective kernel half-width when downsampling.
            // This boosts quality by using a wider kernel to capture low-frequency details.
            // Clamped to the kernel cap: beyond it (only for extreme ratios) the kernel would be tens of thousands
            // of taps per output sample. Computed in double so a huge ratio cannot overflow the int cast.
            int effectiveA = a;
            if (inRate > outRate)
            {
                effectiveA = (int)Math.Min(Math.Ceiling(a * ratio), ResampleGuard.MaxKernelHalfWidth);
            }

            var callCache = new ConcurrentDictionary<(int effectiveA, double frac), double[]>();

            // Rent a temporary output buffer
            float[] tempOutput = ArrayPool<float>.Shared.Rent(outputFrames * channels);

            Parallel.For(0, outputFrames, i =>
            {
                double fractionalPosition = i * ratio;
                int baseIndex = (int)fractionalPosition;
                // We round the fractional part (to 8 decimal places) to cluster similar positions.
                double fracPart = Math.Round(fractionalPosition - Math.Floor(fractionalPosition), 8);
                var kernelKey = (effectiveA, fracPart);

                // Retrieve or calculate the kernel weights based on the effective kernel width and fractional offset.
                double[] kernel = GetKernel(kernelKey, fracPart, callCache);

                int kernelLength = kernel.Length;
                for (int ch = 0; ch < channels; ch++)
                {
                    double result = 0.0;
                    double weightSum = 0.0;

                    for (int k = 0; k < kernelLength; k++)
                    {
                        // Compute the corresponding sample index and clamp it to valid bounds.
                        int sampleIndex = baseIndex + (k - effectiveA);
                        sampleIndex = sampleIndex < 0 ? 0 : (sampleIndex >= inputFrames ? inputFrames - 1 : sampleIndex);
                        double weight = kernel[k];

                        result += inputData[sampleIndex * channels + ch] * weight;
                        weightSum += weight;
                    }

                    // Write out the final value with a safeguard against division-by-zero.
                    tempOutput[i * channels + ch] = (float)(result / Math.Max(weightSum, 1e-8));
                }
            });

            // Slice the output buffer to the actual length and return it.
            float[] finalOutput = tempOutput[..(outputFrames * channels)];
            ArrayPool<float>.Shared.Return(tempOutput, clearArray: true);
            return finalOutput;
        }

        /// <summary>
        /// Returns the kernel for <paramref name="key"/>. Uses the shared cache while its tap budget lasts, then a
        /// per-call cache so that a single call still reuses kernels without growing the shared cache.
        /// </summary>
        private static double[] GetKernel((int effectiveA, double frac) key, double fracPart,
            ConcurrentDictionary<(int effectiveA, double frac), double[]> callCache)
        {
            if (kernelCache.TryGetValue(key, out var shared))
                return shared.Value;

            if (Interlocked.Read(ref cachedKernelTaps) < MaxCachedKernelTaps)
            {
                var created = new Lazy<double[]>(() => ComputeKernel(key.effectiveA, fracPart), true);

                // Only the thread whose TryAdd wins counts its taps, so the counter stays exact under races.
                if (kernelCache.TryAdd(key, created))
                {
                    Interlocked.Add(ref cachedKernelTaps, 2L * key.effectiveA + 1);
                    return created.Value;
                }

                if (kernelCache.TryGetValue(key, out shared))
                    return shared.Value;
                // Removed by a concurrent ClearKernelCacheForTests: fall through to the per-call cache.
            }

            return callCache.GetOrAdd(key, k => ComputeKernel(k.effectiveA, fracPart));
        }

        private static double[] ComputeKernel(int effectiveA, double fracPart)
        {
            int len = 2 * effectiveA + 1;
            double[] arr = new double[len];
            for (int k = -effectiveA; k <= effectiveA; k++)
            {
                // We compute the weight for each tap: comparing the fractional offset relative to each tap.
                arr[k + effectiveA] = LanczosKernel(fracPart - k, effectiveA);
            }
            return arr;
        }

        // Lanczos kernel function: sinc(x) * sinc(x / a)
        private static double LanczosKernel(double x, int a)
        {
            x = Math.Abs(x);
            if (x == 0)
                return 1;
            if (x >= a)
                return 0;

            double pix = Math.PI * x;
            return a * Math.Sin(pix) * Math.Sin(pix / a) / (pix * pix);
        }
    }
}



////////using System.Buffers;

////////namespace Transformations.Audio.Resampler.Experimental
////////{
////////    public static class Lanczos
////////    {
////////        internal static float[] Resample(float[] inputData, int inRate, int outRate, int channels)
////////        {
////////            return Resample(inputData, inRate, outRate, channels, 3);
////////        }

////////        public static float[] Resample(float[] inputData, int inRate, int outRate, int channels, int a = 3)
////////        {
////////            // Input validation
////////            if (inRate <= 0 || outRate <= 0)
////////                throw new ArgumentException("Sample rates must be positive.");
////////            if (channels <= 0)
////////                throw new ArgumentException("Channel count must be positive.");
////////            if (inputData == null || inputData.Length == 0)
////////                throw new ArgumentException("Input data cannot be null or empty.");
////////            if (inputData.Length % channels != 0)
////////                throw new ArgumentException("Input data length must be divisible by the number of channels.");
////////            if (inRate == outRate)
////////                return inputData; // No resampling needed

////////            // Compute resampling ratio and output size
////////            double ratio = (double)inRate / outRate;
////////            int inputFrames = inputData.Length / channels;
////////            int outputFrames = (int)(inputFrames / ratio);
////////            if (outputFrames == 0)
////////                return System.Array.Empty<float>();

////////            // Adaptive kernel size: increase the effective kernel half-width when downsampling.
////////            // This boosts quality by using a wider kernel to better capture low-frequency details.
////////            int effectiveA = a;
////////            if (inRate > outRate)
////////            {
////////                effectiveA = (int)Math.Ceiling(a * ratio);
////////            }

////////            // Use ArrayPool for memory efficiency
////////            float[] tempOutput = ArrayPool<float>.Shared.Rent(outputFrames * channels);

////////            Parallel.For(0, outputFrames, i =>
////////            {
////////                double fractionalPosition = i * ratio;
////////                int baseIndex = (int)fractionalPosition;

////////                for (int ch = 0; ch < channels; ch++)
////////                {
////////                    // Use double for accumulation to enhance numerical precision.
////////                    double result = 0.0;
////////                    double weightSum = 0.0;

////////                    for (int k = -effectiveA; k <= effectiveA; k++)
////////                    {
////////                        int sampleIndex = baseIndex + k;
////////                        // Clamp the index to valid bounds.
////////                        sampleIndex = sampleIndex < 0 ? 0 : (sampleIndex >= inputFrames ? inputFrames - 1 : sampleIndex);

////////                        double distance = fractionalPosition - sampleIndex;
////////                        double weight = LanczosKernel(distance, effectiveA);

////////                        result += inputData[sampleIndex * channels + ch] * weight;
////////                        weightSum += weight;
////////                    }

////////                    // Convert accumulated result back to float.
////////                    tempOutput[i * channels + ch] = (float)(result / Math.Max(weightSum, 1e-8));
////////                }
////////            });

////////            // Slice and return final output, and return the pooled array.
////////            float[] finalOutput = tempOutput[..(outputFrames * channels)];
////////            ArrayPool<float>.Shared.Return(tempOutput, clearArray: true);
////////            return finalOutput;
////////        }

////////        // Lanczos interpolation kernel: sinc(x) * sinc(x / a)
////////        private static double LanczosKernel(double x, int a)
////////        {
////////            x = Math.Abs(x);
////////            if (x == 0)
////////                return 1;
////////            if (x >= a)
////////                return 0;

////////            double pix = Math.PI * x;
////////            return a * Math.Sin(pix) * Math.Sin(pix / a) / (pix * pix);
////////        }
////////    }
////////}




////using System.Buffers;

////namespace Transformations.Audio.Resampler.Experimental
////{
////    public static class Lanczos
////    {
////        internal static float[] Resample(float[] inputData, int inRate, int outRate, int channels)
////        {
////            return Resample(inputData, inRate, outRate, channels, 3);
////        }

////        public static float[] Resample(float[] inputData, int inRate, int outRate, int channels, int a = 3)
////        {
////            // Input validation
////            if (inRate <= 0 || outRate <= 0)
////                throw new ArgumentException("Sample rates must be positive.");
////            if (channels <= 0)
////                throw new ArgumentException("Channel count must be positive.");
////            if (inputData == null || inputData.Length == 0)
////                throw new ArgumentException("Input data cannot be null or empty.");
////            if (inputData.Length % channels != 0)
////                throw new ArgumentException("Input data length must be divisible by the number of channels.");
////            if (inRate == outRate)
////                return inputData; // No resampling needed

////            // Compute resampling ratio and output size
////            double ratio = (double)inRate / outRate;
////            int inputFrames = inputData.Length / channels;
////            int outputFrames = (int)(inputFrames / ratio);

////            if (outputFrames == 0)
////                return Array.Empty<float>();

////            // Use ArrayPool for memory efficiency
////            float[] tempOutput = ArrayPool<float>.Shared.Rent(outputFrames * channels);

////            Parallel.For(0, outputFrames, i =>
////            {
////                double fractionalPosition = i * ratio;
////                int baseIndex = (int)fractionalPosition;

////                for (int ch = 0; ch < channels; ch++)
////                {
////                    float result = 0;
////                    float weightSum = 0;

////                    for (int k = -a; k <= a; k++)
////                    {
////                        int sampleIndex = baseIndex + k;
////                        sampleIndex = sampleIndex < 0 ? 0 : sampleIndex >= inputFrames ? inputFrames - 1 : sampleIndex;

////                        double distance = fractionalPosition - sampleIndex;
////                        float weight = (float)LanczosKernel(distance, a);

////                        result += inputData[sampleIndex * channels + ch] * weight;
////                        weightSum += weight;
////                    }

////                    tempOutput[i * channels + ch] = result / Math.Max(weightSum, 1e-8f);
////                }
////            });

////            // Slice and return final output
////            float[] finalOutput = tempOutput[..(outputFrames * channels)];
////            ArrayPool<float>.Shared.Return(tempOutput, clearArray: true);
////            return finalOutput;
////        }

////        // Lanczos interpolation kernel: sinc(x) * sinc(x / a)
////        private static double LanczosKernel(double x, int a)
////        {
////            x = Math.Abs(x);
////            if (x == 0) return 1;
////            if (x >= a) return 0;

////            double pix = Math.PI * x;
////            return a * Math.Sin(pix) * Math.Sin(pix / a) / (pix * pix);
////        }
////    }
////}
