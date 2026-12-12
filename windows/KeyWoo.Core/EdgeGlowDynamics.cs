namespace KeyWoo.Core;

/// <summary>A bounded typing envelope shared by both bottom-edge light layers.</summary>
public sealed partial class EdgeGlowDynamics {
    internal readonly record struct Pulse(double Time, double Impact, double Strength, double Charge, double Lane, bool Space, bool Return, double Frequency = 4.25);
    private readonly List<Pulse> pulses = new(24);
    private readonly List<Pulse> accents = new(32);
    private readonly double[] targets = new double[33], visible = new double[33];
    internal IReadOnlyList<Pulse> Accents => accents;
    internal double? LastHit => lastHit;
    private readonly Queue<double> characters = new(8);
    private double? lastHit, lastCharge;
    private double meterTarget, meterCarry, charge;
    private double hold = .28;
    internal IReadOnlyList<Pulse> Pulses => pulses;

    public double Energy(double time) {
        if (!double.IsFinite(time) || lastHit is not double last) return 0;
        double elapsed = Math.Max(0, time - last);
        double held = Math.Min(elapsed, hold);
        double value = meterTarget + (meterCarry - meterTarget) * Math.Exp(-held / .10);
        if (elapsed <= hold) return Math.Clamp(value, 0, 1);
        double tail = elapsed - hold;
        return Math.Clamp(value * Math.Exp(-tail / .10) + meterTarget * .85 / .75 *
            (Math.Exp(-tail / .85) - Math.Exp(-tail / .10)), 0, 1);
    }

    public void Press(PhysicalKey key, double time) => Press(key, time, panel: false);

    public void PressPanel(PhysicalKey key, double time) => Press(key, time, panel: true);

    private void Press(PhysicalKey key, double time, bool panel) {
        if (!double.IsFinite(time)) return;
        time = Math.Max(lastHit ?? time, time);
        var kind = KeyBurstDynamics.KindFor(key);
        bool space = kind == KeyBurstKind.Space, enter = kind == KeyBurstKind.Return;
        bool character = kind == KeyBurstKind.Character;
        double impact = kind switch {
            KeyBurstKind.Space => 1, KeyBurstKind.Return => .74, KeyBurstKind.Modifier => .27,
            KeyBurstKind.Navigation => .34, KeyBurstKind.Delete => .42, _ => .24
        };
        double previousCharge = charge * Math.Exp(-Math.Max(0, time - (lastCharge ?? time)) / .6);
        double spent = space || enter ? previousCharge : 0;
        if (character) {
            while (characters.TryPeek(out var oldest) && time - oldest > .6) characters.Dequeue();
            charge = Math.Min(1, previousCharge + .08 + Math.Min(1, characters.Count / 6.0) * .16);
            if (characters.Count == 8) characters.Dequeue();
            characters.Enqueue(time);
            lastCharge = time;
        } else if (space || enter) { charge = 0; lastCharge = time; }
        meterCarry = Energy(time);
        double previousTarget = meterTarget * Math.Exp(-Math.Max(0, time - (lastHit ?? time) - hold) / .85);
        double increment = space || enter ? .10 + .08 * spent : character ? .08 : .05;
        meterTarget = Math.Min(1, previousTarget + increment);
        highCarry = HighLevel(time);
        if (time <= highUntil || (meterTarget >= .98 && meterCarry >= .72)) {
            highUntil = time + 1.4;
            hold = 1.4;
            meterTarget = 1;
        } else {
            hold = .28;
        }
        pulses.RemoveAll(pulse => time - pulse.Time > (pulse.Space ? 1.35 : 1.05));
        if (pulses.Count == 24) pulses.RemoveAt(0);
        var location = panel ? PanelLocation(key.MacCode) : (KeyLane(key), .5);
        var (lane, row) = location;
        var pulse = new Pulse(time, impact, impact * (1 + (space || enter ? spent * .85 : Math.Min(1, characters.Count / 11.0) * .24)), spent, lane, space, enter, 2.5 + row * 3.5 + key.MacCode % 5 * .29);
        accents.RemoveAll(hit => time - hit.Time >= 1.13);
        if (!panel) Deposit(pulse, EdgeLightField.Expansion(accents, time));
        lastHit = time;
        if (!panel && (space || enter)) {
            if (accents.Count == 32) accents.RemoveAt(0);
            accents.Add(pulse);
        }
        pulses.Add(pulse);
    }

    private static readonly int[][] Rows = [ [50,18,19,20,21,23,22,26,28,25,29,27,24,51], [48,12,13,14,15,17,16,32,34,31,35,33,30,42],
            [57,0,1,2,3,5,4,38,40,37,41,39,36], [56,6,7,8,9,11,45,46,43,47,44,60] ];
    private static double KeyLane(PhysicalKey key) {
        int code = key.MacCode;
        foreach (var row in Rows) {
            int index = Array.IndexOf(row, code);
            if (index >= 0) return (index + .5) / row.Length;
        }
        return .5;
    }

    private (double attack, double release, double carry) Weights(double time) {
        double age = Math.Max(0, time - (lastHit ?? time));
        double attack = Math.Exp(-age / .075), release = Math.Exp(-age / .82);
        return (attack, release, (release - attack) * .82 / (.82 - .075));
    }

    private void Deposit(Pulse hit, double expansion) {
        var (attack, release, carry) = Weights(hit.Time);
        bool accent = hit.Space || hit.Return;
        double center = EdgeLightField.Source(accent ? .5 : .10 + .80 * hit.Lane, expansion);
        double radius = accent ? .28 : .15;
        for (int i = 0; i < visible.Length; ++i) {
            double offset = Math.Abs(i / 32.0 - center);
            double distance = accent ? (offset * offset - .105 * .105) / radius : offset;
            visible[i] = visible[i] * attack + targets[i] * carry;
            targets[i] = Math.Min(2.5, targets[i] * release + hit.Strength * (accent ? .73 : 1.45) * EdgeLightField.Hill(distance / radius));
        }
    }

    internal double[] Glow(double time) {
        if (!lastHit.HasValue || time - lastHit >= 6.4) return [];
        var (attack, _, carry) = Weights(time);
        var result = new double[visible.Length];
        for (int i = 0; i < result.Length; ++i) result[i] = Math.Tanh(visible[i] * attack + targets[i] * carry);
        return result;
    }

    public void Reset() { Array.Clear(visible); Array.Clear(targets); accents.Clear(); pulses.Clear(); characters.Clear(); lastHit = lastCharge = null; meterTarget = meterCarry = charge = highCarry = 0; highUntil = double.NegativeInfinity; hold = .28; }
    public bool IsVisible(double time) => Energy(time) > .001 || pulses.Any(pulse => time - pulse.Time < .8);
}
