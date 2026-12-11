using NAudio.Wave;

namespace Transformations.Audio.Resampler
{
    /// <summary>
    /// Provides a basic linear interpolation resampler for interleaved multi-channel audio.
    /// </summary>
    ///     /// <example>
    /// Real-Time Integration Potential
    /// public class LinearStreamingResampler : IStreamingResampler
    /// {
    ///     private readonly ISampleProvider _source;
    ///     // internal ring buffer, interpolation logic, etc.
    /// 
    ///     public int InputSampleRate => ...
    ///     public int OutputSampleRate => ...
    ///     public int Channels => ...
    /// 
    ///     public int Read(float[] buffer, int offset, int count)
    ///     {
    ///         // Streaming resample logic here
    ///     }
    /// }
    /// 
    /// </example>
    public class LinearResampler : IAudioResampler
    {
        /// <summary>
        /// Resamples interleaved audio data using linear interpolation, based on input and output <see cref="WaveFormat"/>s.
        /// </summary>
        /// <param name="inputData">Interleaved audio samples as a float array.</param>
        /// <param name="inFormat">The <see cref="WaveFormat"/> describing the input sample rate and channel count.</param>
        /// <param name="outFormat">The <see cref="WaveFormat"/> describing the desired output sample rate. Its channel count must equal the input channel count.</param>
        /// <returns>Resampled interleaved audio data as a float array.</returns>
        /// <exception cref="ArgumentNullException">Thrown if either <paramref name="inFormat"/> or <paramref name="outFormat"/> is null.</exception>
        /// <exception cref="ArgumentException">Thrown if the input and output channel counts differ.</exception>
        public float[] Resample(float[] inputData, WaveFormat inFormat, WaveFormat outFormat)
        {
            int channels = ResampleGuard.MatchingChannels(inFormat, outFormat);
            return Resample(inputData, inFormat.SampleRate, outFormat.SampleRate, channels);
        }

        /// <summary>
        /// Resamples audio data using linear interpolation.
        /// </summary>
        /// <param name="inputData">Interleaved audio samples.</param>
        /// <param name="inRate">Input sample rate (Hz).</param>
        /// <param name="outRate">Desired output sample rate (Hz).</param>
        /// <param name="channels">Number of audio channels (e.g. 1 for mono, 2 for stereo).</param>
        /// <returns>Resampled interleaved audio data.</returns>
        public float[] Resample(float[] inputData, int inRate, int outRate, int channels)
        {
            // Validate inputs
            if (inRate <= 0 || outRate <= 0)
                throw new ArgumentException("Sample rates must be positive.");
            if (channels <= 0)
                throw new ArgumentException("Channel count must be positive.");
            if (inputData == null || inputData.Length == 0)
                throw new ArgumentException("Input data cannot be null or empty.");
            if (inputData.Length % channels != 0)
                throw new ArgumentException("Input data length must be divisible by the number of channels.");

            // If the sample rate hasn't changed, return the original data (no resampling needed)
            if (inRate == outRate)
                return (float[])inputData.Clone();

            // Calculate the ratio of input rate to output rate.
            double ratio = (double)inRate / outRate;

            int inputFrames = inputData.Length / channels;
            int outputFrames = ResampleGuard.OutputFrames(Math.Floor(inputFrames / ratio), channels); // How many frames we'll have in the output

            // Guard against producing an empty buffer
            if (outputFrames == 0)
                return Array.Empty<float>();

            float[] output = new float[outputFrames * channels];

            const int parallelFrameThreshold = 16_384;
            if (outputFrames < parallelFrameThreshold)
            {
                for (int i = 0; i < outputFrames; i++)
                    ResampleFrame(inputData, output, i, ratio, inputFrames, channels);

                return output;
            }

            // Process larger buffers in parallel for performance.
            Parallel.For(0, outputFrames, i =>
            {
                ResampleFrame(inputData, output, i, ratio, inputFrames, channels);
            });

            return output;
        }

        private static void ResampleFrame(float[] inputData, float[] output, int outputFrame, double ratio, int inputFrames, int channels)
        {
            double srcPos = outputFrame * ratio;
            int baseIndex = (int)srcPos;
            int outputIndex = outputFrame * channels;

            if (baseIndex >= inputFrames - 1)
            {
                int lastInputIndex = (inputFrames - 1) * channels;
                for (int ch = 0; ch < channels; ch++)
                    output[outputIndex + ch] = inputData[lastInputIndex + ch];

                return;
            }

            double frac = srcPos - baseIndex;
            int inputIndex = baseIndex * channels;
            int nextInputIndex = inputIndex + channels;

            for (int ch = 0; ch < channels; ch++)
            {
                float s1 = inputData[inputIndex + ch];
                float s2 = inputData[nextInputIndex + ch];
                output[outputIndex + ch] = (float)(s1 + (s2 - s1) * frac);
            }
        }
    }

    /// <summary>
    /// Provides a static entry point for linear resampling.
    /// </summary>
    public static class Linear
    {
        /// <summary>
        /// Resamples audio data using linear interpolation.
        /// </summary>
        /// <param name="inputData">Interleaved audio samples.</param>
        /// <param name="inRate">Input sample rate (Hz).</param>
        /// <param name="outRate">Desired output sample rate (Hz).</param>
        /// <param name="channels">Number of audio channels.</param>
        /// <returns>Resampled interleaved audio data.</returns>
        public static float[] Resample(float[] inputData, int inRate, int outRate, int channels)
        {
            LinearResampler lr = new LinearResampler();
            return lr.Resample(inputData, inRate, outRate, channels);
        }

    }
}
