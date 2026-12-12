using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using KeyWoo.Core;

namespace KeyWoo.Windows;

internal static class PanelRhythmVerification {
    private const int Width = 340, Height = 224;
    private static readonly PhysicalKey Letter = new(0x41, 0x1e);
    private static readonly PhysicalKey Space = new(0x20, 0x39);
    private static readonly KeyBurstVisualOptions Standard = new(1, 1, true, false);
    internal sealed record Result(bool EnergyPassed, bool PulsePassed, int ChargedBeamWidth,
        int PulseRisePixels, bool NativeWindowsPassed, bool SettingsPersistencePassed);

    internal static Result Run(string report) {
        VerifySettings();
        var dynamics = new EdgeGlowDynamics();
        Frame restingBeam = Paint("energy", dynamics, 0, Standard);
        for (int i = 0; i < 25; i++) dynamics.PressPanel(Letter, i * .05);
        Frame charged = Paint("energy", dynamics, 1.32, Standard);
        Frame fading = Paint("energy", dynamics, 4, Standard);
        Require(restingBeam.Width is > 0 and < 25 && charged.Width > 195 &&
            Math.Abs(charged.Left - restingBeam.Left) < 8 && charged.Width > fading.Width && fading.Width > restingBeam.Width,
            $"Energy must fill and drain from its fixed left end. Rest={restingBeam.Width}, charged={charged.Width}, fade={fading.Width}.");
        Require(Paint("energy", dynamics, 1.32, Standard with {Brightness = .25}).Light < charged.Light,
            "The opacity slider must dim the charged beam.");
        Save(charged, Path.ChangeExtension(report, ".energy-charged.png"));
        Save(fading, Path.ChangeExtension(report, ".energy-decay.png"));

        dynamics.Reset();
        Frame restingWave = Paint("pulse", dynamics, 0, Standard);
        dynamics.PressPanel(Letter, 1);
        Frame letter = Paint("pulse", dynamics, 1.05, Standard);
        dynamics.PressPanel(Space, 1.2);
        Frame accent = Paint("pulse", dynamics, 1.25, Standard);
        Frame tail = Paint("pulse", dynamics, 3, Standard);
        Frame reduced = Paint("pulse", dynamics, 1.25, Standard with {ReduceMotion = true});
        Require(restingWave.Width > 175 && restingWave.Top - letter.Top >= 2 &&
            letter.Top - accent.Top > 10 && accent.CenterTop == accent.Top && Math.Abs(restingWave.Top - tail.Top) <= 2,
            $"Pulse must lift one central crest and settle back to the baseline. Top pixels for rest, letter, space and tail: {restingWave.Top}, {letter.Top}, {accent.Top}, {tail.Top}.");
        Require(reduced.Top >= restingWave.Top - 5 && reduced.Light > 0,
            "Reduced motion must keep a lit baseline without the Space peak.");
        Require(Paint("pulse", dynamics, 1.25, Standard with {Brightness = .25}).Light < accent.Light,
            "Pulse opacity must affect the rendered brightness.");
        Save(accent, Path.ChangeExtension(report, ".pulse-space.png"));
        Save(reduced, Path.ChangeExtension(report, ".pulse-reduced.png"));

        using var overlay = new KeyBurstOverlay();
        VerifyWindow(overlay, "energy", report);
        VerifyWindow(overlay, "pulse", report);
        return new(true, true, charged.Width, restingWave.Top - accent.Top, true, true);
    }

    private static void VerifySettings() {
        string directory = Directory.CreateTempSubdirectory("KeyWoo-panel-settings-").FullName;
        string path = Path.Combine(directory, "settings.json");
        try {
            var settings = new Settings { KeyBurstEnabled = true, KeyBurstBrightness = .47 };
            foreach (string style in new[] {"edgeGlow", "energy", "pulse", "burst"}) {
                settings.DesktopStyle = style;
                settings.SaveAsync(path).GetAwaiter().GetResult();
                var reloaded = Settings.Load(path, out string? error);
                Require(error == null && reloaded.DesktopStyle == style && reloaded.KeyBurstEnabled &&
                    reloaded.KeyBurstBrightness == .47, $"Reload must preserve {style} and its visual settings.");
            }
            foreach (string legacy in new[] {"{}", """{"DesktopStyle":"unknown"}"""}) {
                File.WriteAllText(path, legacy);
                var reloaded = Settings.Load(path, out string? error);
                Require(error == null && reloaded.DesktopStyle == "edgeGlow" && !reloaded.KeyBurstEnabled,
                    "An omitted or unrecognized style must select Bottom Glow without enabling effects.");
            }
        } finally { Directory.Delete(directory, true); }
    }

    private static void VerifyWindow(KeyBurstOverlay overlay, string style, string report) {
        overlay.Configure(true, true, 1, 1, style);
        Require(WaitFor(() => overlay.Handle != 0 && IsWindowVisible(overlay.Handle) && !overlay.IsRendering),
            $"Enabling {style} must show its resting graphic without running an idle frame timer.");
        var visual = HwndSource.FromHwnd(overlay.Handle)?.RootVisual
            ?? throw new InvalidDataException($"Cannot read the {style} overlay visual.");
        Frame idle = Capture(visual);
        Require(style == "energy" ? idle.Width is > 0 and < 30 : idle.Width > 160,
            $"The native {style} window drew an unexpected resting shape ({idle.Width}px).");
        overlay.Enqueue(Space);
        Frame changed = idle;
        Require(WaitFor(() => {
            if (!overlay.IsRendering) return false;
            changed = Capture(visual);
            return changed.Light > 0 && !idle.Pixels.AsSpan().SequenceEqual(changed.Pixels);
        }), $"A queued key must animate the actual {style} window.");
        Save(changed, Path.ChangeExtension(report, "." + style + "-native-key.png"));

        overlay.SetSuspended(true);
        Require(!overlay.IsRendering && !IsWindowVisible(overlay.Handle), $"Pausing must hide {style} and stop frames.");
        overlay.Enqueue(Letter);
        overlay.Preview();
        Require(!overlay.IsRendering && !IsWindowVisible(overlay.Handle), "Suspension must also block demos.");
        overlay.Configure(false, true, 1, 1, style);
        overlay.SetSuspended(false);
        Dispatcher.CurrentDispatcher.Invoke(() => {}, DispatcherPriority.Background);
        Require(!overlay.IsRendering && !IsWindowVisible(overlay.Handle), "Keys queued during suspension cannot leak into a new run.");
        overlay.Preview();
        Require(WaitFor(() => overlay.IsRendering && IsWindowVisible(overlay.Handle)), $"A {style} preview must wake its window.");
        overlay.Reset();
        Require(!overlay.IsRendering && !IsWindowVisible(overlay.Handle), $"Reset must stop and hide the {style} demo.");
    }

    private sealed record Frame(RenderTargetBitmap Bitmap, byte[] Pixels, int Left, int Width, int Top, int CenterTop, long Light);

    private static Frame Paint(string style, EdgeGlowDynamics dynamics, double time, KeyBurstVisualOptions options) {
        var visual = new DrawingVisual();
        using (var drawing = visual.RenderOpen()) {
            if (style == "energy") PanelRhythmDrawing.DrawEnergy(drawing, new Size(Width, Height), dynamics, time, options);
            else PanelRhythmDrawing.DrawPulse(drawing, new Size(Width, Height), dynamics, time, options);
        }
        return Capture(visual);
    }

    private static Frame Capture(Visual visual) {
        var bitmap = new RenderTargetBitmap(Width, Height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        byte[] pixels = new byte[Width * Height * 4];
        bitmap.CopyPixels(pixels, Width * 4, 0);
        int left = Width, right = -1, top = Height, centerTop = Height;
        long light = 0;
        for (int y = 0; y < Height; y++) for (int x = 0; x < Width; x++) {
            int i = 4 * (y * Width + x);
            int brightness = Math.Max(pixels[i], Math.Max(pixels[i + 1], pixels[i + 2]));
            light += brightness;
            if (brightness < 12) continue;
            left = Math.Min(x, left);
            right = Math.Max(x, right);
            top = Math.Min(y, top);
            if (Math.Abs(x - Width / 2) <= 8) centerTop = Math.Min(centerTop, y);
        }
        return new(bitmap, pixels, left, Math.Max(0, right - left + 1), top, centerTop, light);
    }

    private static void Save(Frame frame, string path) {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(frame.Bitmap));
        using var file = File.Create(path);
        encoder.Save(file);
    }

    private static bool WaitFor(Func<bool> condition) {
        if (condition()) return true;
        var frame = new DispatcherFrame();
        var clock = Stopwatch.StartNew();
        bool met = false;
        var timer = new DispatcherTimer(DispatcherPriority.Background) {Interval = TimeSpan.FromMilliseconds(16)};
        timer.Tick += (_, _) => {
            met = condition();
            if (met || clock.Elapsed.TotalSeconds >= 3) frame.Continue = false;
        };
        timer.Start();
        try { Dispatcher.PushFrame(frame); }
        finally { timer.Stop(); }
        return met;
    }

    private static void Require(bool condition, string message) {
        if (!condition) throw new InvalidDataException(message);
    }

    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
}
