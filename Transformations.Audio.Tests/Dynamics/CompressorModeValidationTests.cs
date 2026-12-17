using NUnit.Framework;
using Transformations.Audio.Dynamics;

namespace Transformations.Audio.Tests.Dynamics;

[TestFixture]
public class CompressorModeValidationTests
{
    [Test]
    public void Process_RejectsUndefinedMode()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Compressor.Process(
            new float[] { 0.5f }, new CompressorOptions { Mode = (DynamicsMode)999 }));
    }

    [Test]
    public void Limit_ExtremeLookAheadCoversAvailableFrames()
    {
        var result = PeakLimiter.Limit(new float[] { 0.25f, 1f }, new PeakLimiterOptions
        {
            Channels = 1,
            ThresholdDbFs = -6,
            LookAheadMilliseconds = double.MaxValue,
            ReleaseMilliseconds = 0
        });
        Assert.That(result[0], Is.LessThan(0.2f));
    }
}