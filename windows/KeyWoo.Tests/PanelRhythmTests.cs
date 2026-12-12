using KeyWoo.Core;
using Xunit;

namespace KeyWoo.Tests;

public sealed class PanelRhythmTests {
    private static readonly PhysicalKey Letter = new(0x41, 0x1e);
    private static readonly PhysicalKey Space = new(0x20, 0x39);
    private static readonly PhysicalKey Enter = new(0x0d, 0x1c);

    [Fact]
    public void AddingHitsChargesOneContinuousMeterAndSettlesWithoutRedrawing() {
        var state = new EdgeGlowDynamics();
        for (int i = 0; i < 32; i++) {
            double time = i * .05;
            var before = state.EnergyBar(time, 1);
            state.PressPanel(Letter, time);
            var after = state.EnergyBar(time, 1);
            Assert.Equal(before.Meter, after.Meter, 10);
            Assert.Equal(before.High, after.High, 10);
        }
        double last = 31 * .05;
        var full = state.EnergyBar(last + .25, 1);
        Assert.InRange(full.Meter, .97, 1);
        Assert.InRange(full.High, .7, 1);
        Assert.True(state.PanelIsActive(last + .25));
        Assert.False(state.PanelIsActive(last + EdgeGlowDynamics.PanelSettleTime + .001));
        var settled = state.EnergyBar(last + EdgeGlowDynamics.PanelSettleTime, 1);
        Assert.InRange(settled.Meter, 0, .01);
        Assert.InRange(settled.High, 0, .001);
        state.Reset();
        Assert.Equal(default, state.EnergyBar(last, 1));
    }

    [Fact]
    public void PulseBuildsOneCrestWithAReboundAndHonorsReducedMotion() {
        PulseWaveFrame Strike(PhysicalKey key, bool reducedMotion = false) {
            var state = new EdgeGlowDynamics();
            state.PressPanel(key, 1);
            return state.PulseWave(1.05, 1, reducedMotion);
        }
        var letter = Strike(Letter);
        var space = Strike(Space);
        var enter = Strike(Enter);
        Assert.True(space.Height > enter.Height && enter.Height > letter.Height && letter.Height > 0);
        Assert.Equal(space.Height, space.Offset(0), 10);
        Assert.True(space.Offset(18) < space.Height && space.Offset(18) > 0);
        Assert.True(space.Offset(31 + .28 * space.Height) < 0);
        Assert.Equal(0, space.Offset(-123));
        Assert.Equal(0, space.Offset(123));
        var reduced = Strike(Space, true);
        Assert.Equal(0, reduced.Height);
        Assert.Equal(0, reduced.Accent);
        Assert.Equal(space.Activity, reduced.Activity, 10);
    }
}
