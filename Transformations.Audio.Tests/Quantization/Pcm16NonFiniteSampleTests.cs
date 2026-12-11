using NUnit.Framework;
using Transformations.Audio.Quantization;

namespace Transformations.Audio.Tests.Quantization;

[TestFixture]
public sealed class Pcm16NonFiniteSampleTests
{
    [Test]
    public void Without_dither_nan_becomes_silence_and_infinities_clamp_to_full_scale()
    {
        float[] samples = [float.NaN, float.PositiveInfinity, float.NegativeInfinity];

        var pcm = Pcm16Converter.ToInt16(
            samples,
            Pcm16ConversionOptions.Default with { Dither = DitherMode.None });

        Assert.That(pcm, Is.EqualTo(new short[] { 0, short.MaxValue, short.MinValue }));
    }

    [Test]
    public void With_tpdf_dither_nan_stays_silent_and_infinities_land_within_one_lsb_of_full_scale()
    {
        float[] samples = [float.NaN, float.PositiveInfinity, float.NegativeInfinity];

        var pcm = Pcm16Converter.ToInt16(
            samples,
            Pcm16ConversionOptions.Default with { Dither = DitherMode.Tpdf });

        // NaN bypasses dither entirely. Dither adds up to +/-1 LSB to the full-scale value before the clamp.
        Assert.That(pcm[0], Is.EqualTo((short)0));
        Assert.That(pcm[1], Is.InRange((short)(short.MaxValue - 1), short.MaxValue));
        Assert.That(pcm[2], Is.InRange(short.MinValue, (short)(short.MinValue + 1)));
    }
}
