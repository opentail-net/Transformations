using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Transformations.Audio.Resampler
{
    namespace Transformations.Audio.Resampler
    {
        /// <summary>
        /// Factory for creating audio resamplers.
        /// </summary>
        /// <example>
        /// var resampler = ResamplerFactory.Create(ResampleAlgorithm.Linear);
        /// float[] output = resampler.Resample(inputData, 48000, 44100, 2);
        /// </example>
        // Kept rather than deleted: removing a public type is a breaking change (see DEPRECATION_POLICY.md).
        // It is a duplicate in the wrong namespace, and nothing in the repo references it.
        [Obsolete("Duplicate in the wrong namespace (Transformations.Audio.Resampler.Transformations.Audio.Resampler). Use Transformations.Audio.Resampler.ResamplerFactory instead.")]
        [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
        public static class ResamplerFactory
        {
            /// <summary>
            /// Creates an <see cref="IAudioResampler"/> based on the specified algorithm.
            /// </summary>
            /// <param name="algorithm">The algorithm to use.</param>
            /// <returns>A new <see cref="IAudioResampler"/>.</returns>
            public static IAudioResampler Create(ResampleAlgorithm algorithm)
            {
                return algorithm switch
                {
                    ResampleAlgorithm.Linear => new LinearResampler(),
                    ResampleAlgorithm.Sinc => new SincResampler(), // placeholder for now
                    _ => throw new ArgumentOutOfRangeException(nameof(algorithm), "Unsupported resampler type.")
                };
            }
        }
    }
}
