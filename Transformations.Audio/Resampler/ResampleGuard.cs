using NAudio.Wave;

namespace Transformations.Audio.Resampler
{
    /// <summary>
    /// Shared argument and output-size checks used by the resamplers.
    /// </summary>
    internal static class ResampleGuard
    {
        /// <summary>
        /// Largest accepted Sinc kernel half-width. <see cref="ResampleQuality.BestQuality"/> is 256; the
        /// headroom above it stops absurd per-sample kernel allocations.
        /// </summary>
        internal const int MaxKernelHalfWidth = 1024;

        /// <summary>
        /// Tap budget shared by the static kernel caches (<see cref="BoundedKernelCache{TKey,TValue}"/>): 4M taps,
        /// i.e. doubles, which is 32 MB. Past the budget, kernels are built per call and freed with the call.
        /// </summary>
        internal const long MaxCachedKernelTaps = 4L * 1024 * 1024;

        /// <summary>
        /// Converts a computed output frame count to <see cref="int"/>, rejecting values that would overflow
        /// the output sample array.
        /// </summary>
        /// <param name="frames">Computed output frame count (not yet truncated).</param>
        /// <param name="channels">Channel count of the output.</param>
        /// <returns>The frame count as an <see cref="int"/>.</returns>
        /// <exception cref="ArgumentException">Thrown when the frame count is NaN, negative, or the total sample count exceeds <see cref="Array.MaxLength"/>.</exception>
        internal static int OutputFrames(double frames, int channels)
        {
            if (double.IsNaN(frames) || frames < 0 || frames * channels > Array.MaxLength)
            {
                throw new ArgumentException(
                    $"Resampling would produce {frames * channels:0} samples, more than one array can hold ({Array.MaxLength}). Resample in smaller blocks or use a smaller rate ratio.");
            }

            return (int)frames;
        }

        /// <summary>
        /// Validates that the input and output <see cref="WaveFormat"/>s agree on channel count, since
        /// resamplers change the sample rate only.
        /// </summary>
        /// <param name="inFormat">The input format.</param>
        /// <param name="outFormat">The output format.</param>
        /// <returns>The shared channel count.</returns>
        /// <exception cref="ArgumentNullException">Thrown when either format is <see langword="null"/>.</exception>
        /// <exception cref="ArgumentException">Thrown when the channel counts differ.</exception>
        internal static int MatchingChannels(WaveFormat inFormat, WaveFormat outFormat)
        {
            ArgumentNullException.ThrowIfNull(inFormat);
            ArgumentNullException.ThrowIfNull(outFormat);

            if (inFormat.Channels != outFormat.Channels)
            {
                throw new ArgumentException(
                    $"Input has {inFormat.Channels} channel(s) but the output format asks for {outFormat.Channels}. Resamplers change the sample rate only; convert channels first with Downmixer or DownmixExtensions (Transformations.Audio.Channels).",
                    nameof(outFormat));
            }

            return inFormat.Channels;
        }
    }
}
