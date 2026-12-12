namespace KeyWoo.Core;

/// <summary>Music and strikes deform the same ribbon. Positions are normalized across the screen.</summary>
public sealed class EdgeLightField {
    public readonly record struct Sample(double Height, double Opacity, double Hue, double InnerHeight, double InnerHue, double InnerLight, double CrestLight);
    private readonly record struct Hit(double X, double Radius, double Strength, bool FollowsLight);
    private readonly List<Hit> fronts = [], hits = [];
    private readonly IReadOnlyList<EdgeMusicRegion> regions;
    private readonly double[] glow;
    private readonly double bass, mids, high, beat, presence, expansion, keyGain, still;
    private readonly bool reduced;

    private static double Ease(double value) {
        double t = Math.Clamp(value, 0, 1);
        return t * t * (3 - 2 * t);
    }

    internal static double Hill(double x) {
        double level = Math.Max(0, 1 - x * x);
        return level * level;
    }

    internal static double Source(double x, double expansion) {
        double offset = 2 * x - 1;
        return .5 + .5 * offset / (1 + expansion * (1 - Math.Abs(offset)));
    }

    private static double Strength(EdgeGlowDynamics.Pulse p) =>
        (p.Space ? .94 : .52) * (.68 + .32 * p.Charge) * Math.Min(1.8, p.Strength / p.Impact);

    internal static double Expansion(IReadOnlyList<EdgeGlowDynamics.Pulse> accents, double time) {
        double sum = 0;
        foreach (var p in accents) {
            double age = time - p.Time;
            if (age <= 0 || age >= (p.Space ? .82 : .55)) continue;
            sum += Strength(p) * Ease(age / (p.Space ? .34 : .22))
                * (1 - Ease((age - (p.Space ? .36 : .23)) / (p.Space ? .46 : .32)));
        }
        return 1.65 * Math.Tanh(sum / 1.65);
    }

    public EdgeLightField(AudioSpectrum spectrum, EdgeGlowDynamics keys, double time, double intensity, bool reducedMotion) {
        reduced = reducedMotion;
        var shape = spectrum.Contour ?? new AudioContour(spectrum.Low, spectrum.Mid, spectrum.High, spectrum.Level, spectrum.Beat);
        double total = .22 + shape.Low + shape.Mid + shape.High;
        bass = shape.Low / total;
        mids = shape.Mid / total;
        high = shape.High / total;
        beat = shape.Beat;
        double level = Math.Max(shape.Level, Math.Max(shape.Low, Math.Max(shape.Mid, shape.High)) * .65);
        presence = Ease((level - .008) / .17);
        double energy = keys.Energy(time);
        regions = EdgeMusicGeometry.Regions(spectrum, time, intensity, 0, reduced, energy * .55);
        glow = reduced ? [] : keys.Glow(time);
        still = reduced && keys.LastHit is double last && time - last < 6.4 ? energy : 0;
        keyGain = Math.Sqrt(Math.Clamp(intensity, .4, 1.5));
        expansion = reduced ? 0 : Expansion(keys.Accents, time);
        if (!reduced) foreach (var p in keys.Accents) {
            double age = time - p.Time;
            if (!p.Space || age <= 0 || age >= .56) continue;
            double strength = Ease(age / .085) * (1 - Ease((age - .30) / .26)) * Math.Min(1, Strength(p) / .88);
            fronts.Add(new(.63 + .29 * Ease(age / .39), .115, strength, false));
        }
        foreach (var p in keys.Pulses) {
            double age = time - p.Time;
            if (age < 0 || age >= .305) continue;
            double gain = Math.Min(1.8, p.Strength / p.Impact);
            if (p.Space || p.Return) {
                double strike = Ease(age / .030) * (1 - Ease((age - .04) / .12));
                if (strike > 0) hits.Add(new(.5, p.Space ? .15 : .13, (p.Space ? .75 : .64) * strike * gain, false));
            } else {
                double strike = Ease(age / .035) * (1 - Ease((age - .045) / .26));
                double birth = reduced ? 0 : Expansion(keys.Accents, p.Time);
                hits.Add(new(Source(.10 + .80 * p.Lane, birth), .082 + .040 * Ease(age / .27), .66 * strike * gain * p.Impact / .24, true));
            }
        }
    }

    public Sample At(double x) {
        double source = Source(x, expansion), height = 0, opacity = 0, innerHeight = 0, innerLight = 0;
        double hueWeight = 0, hue = 0, innerHue = 0;
        foreach (var region in regions) {
            bool left = region.Profile == EdgeMusicProfile.Bass;
            double u = (source - region.CenterX) / region.CrestRadiusX;
            double peakX = reduced ? (left ? -.18 : .25) : left ? -.20 + mids * .29 : .22 + high * .24;
            double width = reduced ? .86 : left ? .76 + bass * .53 + beat * .15 : .81 - high * .43 + mids * .12 + beat * .09;
            double peak = Hill((u - peakX) / width);
            double shoulder = Hill((u - (left ? .51 : -.43)) / (reduced ? .62 : .61 + mids * .27))
                * (reduced ? .40 : region.Shoulder * .58 + mids * .68);
            double inward = left ? source - region.CenterX : region.CenterX - source;
            double foot = Hill((inward - .055) / (region.RadiusX * 1.58)) * (.16 + region.Shoulder * .10);
            double ridge = peak + (1 - peak) * shoulder;
            double contour = ridge + (1 - ridge) * foot;
            double light = region.CrestOpacity * contour + region.BodyOpacity * (foot + shoulder) * (1 - peak) * .27;
            height += region.CrestHeight * contour * presence;
            innerHeight += region.CrestHeight * (peak * region.InnerHeightRatio + shoulder * (1 - peak) * .76 + foot * (1 - ridge) * .68) * presence;
            opacity += light;
            innerLight += light * region.InnerLight;
            hueWeight += light;
            hue += light * region.Hue;
            innerHue += light * region.InnerHue;
        }
        double strike = 0;
        foreach (var hit in hits) strike += hit.Strength * Hill(((hit.FollowsLight ? source : x) - hit.X) / hit.Radius);
        strike = Math.Tanh(strike) * keyGain;
        opacity *= presence;
        innerLight *= presence;
        double rest = 1 - presence, warmth = still;
        if (glow.Length > 1) {
            double position = source * (glow.Length - 1);
            int lower = Math.Clamp((int)position, 0, glow.Length - 2);
            warmth = glow[lower] + (glow[lower + 1] - glow[lower]) * (position - lower);
        }
        double ember = warmth * rest * keyGain;
        if (reduced) {
            if (still > 0 || strike > 0) height += (13 + 3 * Hill((x - .5) / .45)) * rest;
        } else height += ember * 26 + strike * (14 + 14 * rest + 9 * Math.Min(1, opacity * 3));
        innerHeight += ember * 10 + (reduced ? 0 : strike * (9 + 7 * rest));
        opacity += ember * .39 + (.18 + rest * .23 + opacity * .13) * strike;
        innerLight += ember * .16 + (.14 + rest * .10) * strike;
        double leftHue = regions.Count > 0 ? .52 + (regions[0].Hue - .52) * presence : .52;
        double rightHue = regions.Count > 0 ? .77 + (regions[^1].Hue - .77) * presence : .77;
        double palette = leftHue + (rightHue - leftHue) * Math.Clamp((source - .16) / .68, 0, 1);
        double edge = Ease(Math.Min(x, 1 - x) / .035);
        double front = 0;
        foreach (var f in fronts) front += Hill((.5 + Math.Abs(x - .5) - f.X) / f.Radius) * f.Strength;
        double crest = opacity * .88 + Math.Tanh(front) * Math.Min(.24, (hueWeight * presence + ember) * .88);
        return new(height * edge, Math.Min(.68, opacity) * edge, (hue + .035 * palette) / (hueWeight + .035),
            Math.Min(height, innerHeight) * edge, (innerHue + .035 * (palette + .06)) / (hueWeight + .035),
            Math.Min(.39, innerLight) * edge, Math.Min(.72, crest) * edge);
    }
}
