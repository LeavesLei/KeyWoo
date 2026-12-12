using KeyWoo.Core;
using Xunit;

namespace KeyWoo.Tests;

public sealed class EdgeLightFieldTests {
    private static double PeakX(EdgeLightField field, int from, int to) =>
        Enumerable.Range(from, to - from + 1).MaxBy(i => field.At(i / 1000d).Height) / 1000d;

    [Fact]
    public void SpaceCarriesMusicOutwardsEvenDuringDenseTyping() {
        var keys = new EdgeGlowDynamics();
        var music = new AudioSpectrum(.9, .5, .35, .85, .34);
        var before = new EdgeLightField(music, keys, 1, 1, false);
        keys.Press(new(0x20, 0x39), 1);
        for (int i = 1; i <= 32; ++i) keys.Press(new(0x47, 0x22), 1 + .006 * i);
        var after = new EdgeLightField(music, keys, 1.32, 1, false);
        Assert.True(PeakX(after, 0, 299) < PeakX(before, 0, 299) - .02);
        Assert.True(PeakX(after, 700, 1000) > PeakX(before, 700, 1000) + .02);
        var still = new EdgeLightField(music, keys, 1.32, 1, true);
        var stillBaseline = new EdgeLightField(music, new(), 1.32, 1, true);
        Assert.Equal(PeakX(stillBaseline, 0, 299), PeakX(still, 0, 299));
    }

    [Fact]
    public void AQuietKeyLeavesLocalLightThenFadesAndResets() {
        var keys = new EdgeGlowDynamics();
        keys.Press(new(0x41, 0x1e), 1);
        var field = new EdgeLightField(AudioSpectrum.Silent, keys, 1.4, 1, false);
        Assert.True(field.At(.2).Opacity > field.At(.8).Opacity);
        Assert.True(field.At(.2).Height > 0);
        Assert.Equal(0, new EdgeLightField(AudioSpectrum.Silent, keys, 9, 1, false).At(.2).Opacity);
        keys.Reset();
        Assert.Equal(0, new EdgeLightField(AudioSpectrum.Silent, keys, 1.4, 1, false).At(.2).Opacity);
    }
}
