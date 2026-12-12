namespace KeyWoo.Core;

public readonly record struct EnergyBarFrame(double Meter, double High, double Accent);

public readonly record struct PulseWaveFrame(double Height, double Activity, double Accent) {
    /// <summary>Upward displacement of the wave at a horizontal distance from its peak.</summary>
    public double Offset(double distanceFromCenter) {
        double u = distanceFromCenter / (31 + Height * .28);
        double main = Math.Abs(u) < 1 ? Math.Pow(.5 + .5 * Math.Cos(Math.PI * u), 1.6) : 0;
        double v = (u - .98) / .48;
        double shoulder = Math.Abs(v) < 1 ? Math.Pow(.5 + .5 * Math.Cos(Math.PI * v), 2) : 0;
        return Height * (main - shoulder * (.07 + Activity * .035));
    }
}

public sealed partial class EdgeGlowDynamics {
    public const double PanelSettleTime = 6.4;
    private double highUntil = double.NegativeInfinity, highCarry;
    private static readonly Lazy<Dictionary<int, (double Lane, double Row)>> PanelPositions = new(MakePanelPositions);

    public bool PanelIsActive(double time) =>
        lastHit is double last && time >= last && time - last < PanelSettleTime;

    public EnergyBarFrame EnergyBar(double time, double intensity) {
        if (!double.IsFinite(time)) return default;
        intensity = Intensity(intensity);
        return new(1 - Math.Pow(1 - Energy(time), intensity), HighLevel(time),
            AccentLight(time) * Math.Min(1.2, intensity));
    }

    public PulseWaveFrame PulseWave(double time, double intensity, bool reducedMotion) {
        if (!double.IsFinite(time)) return default;
        intensity = Intensity(intensity);
        double ordinary = 0, strong = 0;
        foreach (var hit in pulses) {
            double age = time - hit.Time;
            if (age < 0 || age >= 2) continue;
            if (hit.Space || hit.Return) {
                double gain = hit.Strength / hit.Impact;
                strong += hit.Space ? 38 * gain * Envelope(age, .018, .22)
                                    : 28 * gain * Envelope(age, .016, .19);
            } else {
                ordinary += (5.5 + hit.Lane) * Envelope(age, .010, .10 + hit.Frequency * .005);
            }
        }
        double movement = 10 * Math.Tanh(ordinary / 10) + strong;
        double maximum = Math.Min(62, 52 * intensity);
        double height = reducedMotion ? 0 : maximum * Math.Tanh(movement * intensity / maximum);
        return new(height, Math.Tanh(movement / 18), reducedMotion ? 0 : AccentLight(time));
    }

    private double HighLevel(double time) {
        if (lastHit is not double last || double.IsNegativeInfinity(highUntil)) return 0;
        double elapsed = Math.Max(0, time - last), holdRemaining = Math.Max(0, highUntil - last);
        double held = 1 - (1 - highCarry) * Math.Exp(-Math.Min(elapsed, holdRemaining) / .18);
        return held * Math.Exp(-Math.Max(0, elapsed - holdRemaining) / .5);
    }

    private double AccentLight(double time) {
        double total = 0;
        foreach (var hit in pulses) {
            double age = time - hit.Time;
            if ((!hit.Space && !hit.Return) || age < 0 || age >= .5) continue;
            total += (hit.Space ? 1 : .74) * (.25 + hit.Charge * .4) * Envelope(age, .012, .12)
                * Math.Pow(1 - age / .5, 2);
        }
        return Math.Tanh(total);
    }

    private static double Envelope(double age, double attack, double release) {
        double peak = attack * Math.Log(1 + 2 * release / attack);
        double normalizer = Math.Pow(1 - Math.Exp(-peak / attack), 2) * Math.Exp(-peak / release);
        return Math.Pow(1 - Math.Exp(-age / attack), 2) * Math.Exp(-age / release) / normalizer;
    }

    private static double Intensity(double value) => double.IsFinite(value) ? Math.Clamp(value, .4, 1.5) : 1;

    private static (double Lane, double Row) PanelLocation(int code) =>
        PanelPositions.Value.TryGetValue(code, out var position) ? position : (code % 13 / 12.0, .5);

    // The same ANSI key widths as the Mac overlay determine the pitch and height of an ordinary hit.
    private static Dictionary<int, (double, double)> MakePanelPositions() {
        int[][] rows = [.. Rows, [63,59,58,55,49,54,61,123,126,125,124]];
        var positions = new Dictionary<int, (double, double)>();
        for (int row = 0; row < rows.Length; ++row) {
            double width = rows[row].Sum(Width), x = 0;
            foreach (int code in rows[row]) {
                double keyWidth = Width(code);
                positions[code] = ((x + keyWidth / 2) / width, row / 4.0);
                x += keyWidth;
            }
        }
        return positions;
    }

    private static double Width(int code) => code switch {
        51 or 48 => 1.5, 57 or 36 => 1.75, 56 or 60 => 2.25,
        55 or 54 => 1.25, 49 => 5, 126 or 124 => .67, 125 => .66, _ => 1
    };
}
