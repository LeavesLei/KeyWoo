using System.Windows;
using System.Windows.Media;
using KeyWoo.Core;

namespace KeyWoo.Windows;

/// <summary>The two small desktop forms use the same 340 × 224 point canvas as the Mac painter.</summary>
internal static class PanelRhythmDrawing {
    private static readonly Color Cyan = Color.FromRgb(79, 227, 240);
    private static readonly Color Violet = Color.FromRgb(163, 150, 247);
    private static readonly Color Ice = Color.FromRgb(138, 217, 255);
    private static readonly GradientStopCollection BeamColors = Stops(
        (0, Color.FromRgb(43, 204, 240)), (.5, Color.FromRgb(94, 163, 255)), (1, Color.FromRgb(168, 110, 250)));
    private static readonly LinearGradientBrush BeamSurface = Frozen(new LinearGradientBrush(
        Stops((0, Alpha(Colors.White, .19)), (.48, Colors.Transparent), (1, Alpha(Colors.Black, .08))),
        new Point(.5, 0), new Point(.5, 1)));

    public static void DrawEnergy(DrawingContext dc, Size size, EdgeGlowDynamics state, double time,
                                  KeyBurstVisualOptions options) {
        if (!Drawable(size, time, options)) return;
        var frame = state.EnergyBar(time, options.Intensity);
        bool moving = options.Flashes && !options.ReduceMotion;
        double fullWidth = Math.Min(246, Math.Max(8, size.Width - 72));
        double width = 8 + (fullWidth - 8) * frame.Meter;
        double thickness = 6.5 + frame.High * 1.5, y = size.Height * .47;
        double left = (size.Width - fullWidth) / 2;
        var fill = new Rect(left, y - thickness / 2, width, thickness);
        var start = new Point(left, y); var end = new Point(left + fullWidth, y);
        var beam = Gradient(BeamColors, start, end);
        dc.PushOpacity(Math.Clamp(options.Brightness, 0, 1));
        double blur = 4.5 + frame.High * 2.5, glow = .14 + frame.Meter * .10 + frame.High * .14;
        var haze = fill; haze.Inflate(3 * blur, 3 * blur);
        dc.PushOpacity(glow);
        // The rounded ends occupy slightly less area than a rectangle of the same length.
        dc.PushOpacityMask(BlurredBand(haze.Width, Math.Max(1, width - thickness * .21), blur, horizontal: true));
        dc.PushOpacityMask(BlurredBand(haze.Height, thickness, blur, horizontal: false));
        dc.DrawRectangle(beam, null, haze);
        dc.Pop();
        dc.Pop();
        dc.Pop();
        dc.DrawRoundedRectangle(beam, null, fill, thickness / 2, thickness / 2);
        if (frame.High > .001) {
            double phase = moving ? time % 5.2 * Math.Tau / 5.2 : 0;
            var stops = new GradientStopCollection(11);
            for (int index = 0; index <= 10; index++) {
                double t = index / 10.0;
                var color = FlowColor(.61 + .11 * Math.Sin(phase - t * 3.8));
                stops.Add(new GradientStop(Alpha(color, frame.High * .78), t));
            }
            dc.DrawRoundedRectangle(Gradient(stops, start, end), null, fill, thickness / 2, thickness / 2);
            if (moving) {
                double glint = left - 42 + time % 3.8 / 3.8 * (fullWidth + 84);
                var wash = Gradient(Stops((0, Alpha(Colors.White, 0)), (.5, Alpha(Colors.White, frame.High * .24)),
                    (1, Alpha(Colors.White, 0))), new Point(glint - 34, fill.Top), new Point(glint + 34, fill.Bottom));
                dc.DrawRoundedRectangle(wash, null, fill, thickness / 2, thickness / 2);
            }
        }
        dc.DrawRoundedRectangle(BeamSurface, null, fill, thickness / 2, thickness / 2);
        if (moving && frame.Accent > .002)
            Light(dc, new Point(fill.Right - thickness / 2, y), 4 + frame.Accent * 4, frame.Accent * .26);
        dc.Pop();
    }

    // A Gaussian blur of a solid band is the integral between its two edges. Two small
    // gradient masks give the beam a continuous falloff without a per-frame blur bitmap.
    private static LinearGradientBrush BlurredBand(double length, double band, double blur, bool horizontal) {
        var stops = new GradientStopCollection();
        double edge = (length - band) / 2, middle = length / 2;
        void Add(double x) {
            double opacity = NormalCdf((x - edge) / blur) - NormalCdf((x - (length - edge)) / blur);
            stops.Add(new GradientStop(Alpha(Colors.White, opacity), x / length));
        }
        Add(0);
        for (int i = -6; i <= 6; i++) {
            double x = edge + i * .5 * blur;
            if (x > 0 && x < middle) Add(x);
        }
        Add(middle);
        for (int i = stops.Count - 2; i >= 0; --i)
            stops.Add(new GradientStop(stops[i].Color, 1 - stops[i].Offset));
        return new LinearGradientBrush(stops, new Point(0, 0), horizontal ? new Point(1, 0) : new Point(0, 1));
    }

    private static double NormalCdf(double x) =>
        .5 * (1 + Math.Tanh(.79788456 * x * (1 + .044715 * x * x)));

    public static void DrawPulse(DrawingContext dc, Size size, EdgeGlowDynamics state, double time,
                                 KeyBurstVisualOptions options) {
        if (!Drawable(size, time, options)) return;
        var frame = state.PulseWave(time, options.Intensity, options.ReduceMotion);
        var center = new Point(size.Width / 2, size.Height * .47);
        double left = center.X - 123, right = center.X + 123;
        Point At(double x) => new(x, center.Y - frame.Offset(x - center.X));
        var line = new StreamGeometry();
        using (var path = line.Open()) {
            // Both endpoints lie on the baseline. WPF implicitly closes this figure for fill only.
            path.BeginFigure(At(left), isFilled: true, isClosed: false);
            if (frame.Height < .0001) path.LineTo(At(right), true, false);
            else for (int i = 1; i <= 164; ++i) path.LineTo(At(left + (right - left) * i / 164), true, false);
        }
        line.Freeze();
        var stroke = Gradient(Stops((0, Alpha(Cyan, .06)), (.30, Alpha(Cyan, .58 + frame.Activity * .30)),
            (.52, Alpha(Ice, .66 + frame.Activity * .34)), (.74, Alpha(Violet, .60 + frame.Activity * .28)),
            (1, Alpha(Violet, .06))), new Point(left, center.Y), new Point(right, center.Y));
        dc.PushOpacity(Math.Clamp(options.Brightness, 0, 1));
        if (frame.Height > .1) {
            var wash = Gradient(Stops((0, Alpha(Cyan, .12 * frame.Activity)), (1, Alpha(Cyan, 0))),
                new Point(center.X, center.Y - frame.Height), center);
            dc.DrawGeometry(wash, null, line);
        }
        double glow = .16 + frame.Activity * .14;
        dc.DrawGeometry(null, Stroke(new SolidColorBrush(Alpha(Colors.Black, .08)), 5), line);
        dc.PushOpacity(glow * .28);
        dc.DrawGeometry(null, Stroke(stroke, 7), line);
        dc.Pop();
        dc.PushOpacity(glow * .50);
        dc.DrawGeometry(null, Stroke(stroke, 4), line);
        dc.Pop();
        dc.DrawGeometry(null, Stroke(stroke, 1.85), line);
        if (options.Flashes && frame.Accent > .002) {
            Light(dc, At(center.X), 5 + frame.Accent * 6, frame.Accent * .24);
            var tip = new StreamGeometry();
            using (var path = tip.Open()) {
                path.BeginFigure(At(center.X - 5), false, false);
                for (int i = 1; i <= 12; i++) path.LineTo(At(center.X - 5 + i * 10.0 / 12), true, false);
            }
            dc.DrawGeometry(null, Stroke(new SolidColorBrush(Alpha(Colors.White, frame.Accent * .38)), 1.2), tip);
        }
        dc.Pop();
    }

    private static bool Drawable(Size size, double time, KeyBurstVisualOptions options) =>
        double.IsFinite(time) && double.IsFinite(size.Width) && double.IsFinite(size.Height)
        && size.Width >= 8 && size.Height >= 8 && double.IsFinite(options.Brightness) && options.Brightness > 0;

    private static void Light(DrawingContext dc, Point center, double radius, double opacity) =>
        dc.DrawEllipse(new RadialGradientBrush(Alpha(Cyan, opacity), Alpha(Cyan, 0)), null, center, radius, radius);

    private static Pen Stroke(Brush brush, double width) => new(brush, width) {
        StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round
    };

    private static LinearGradientBrush Gradient(GradientStopCollection stops, Point start, Point end) =>
        new(stops, start, end) { MappingMode = BrushMappingMode.Absolute };

    private static GradientStopCollection Stops(params (double Offset, Color Color)[] stops) {
        var result = new GradientStopCollection(stops.Length);
        foreach (var stop in stops) result.Add(new GradientStop(stop.Color, stop.Offset));
        return Frozen(result);
    }

    private static T Frozen<T>(T value) where T : Freezable { value.Freeze(); return value; }
    private static Color Alpha(Color color, double opacity) => Color.FromArgb((byte)Math.Round(255 * Math.Clamp(opacity, 0, 1)),
        color.R, color.G, color.B);

    // HSV with the Mac high-energy gradient's fixed saturation and brightness.
    private static Color FlowColor(double hue) {
        double Channel(double offset) {
            double k = (offset + hue * 6) % 6;
            return 1 - .63 * Math.Clamp(Math.Min(k, 4 - k), 0, 1);
        }
        return Color.FromRgb((byte)Math.Round(255 * Channel(5)), (byte)Math.Round(255 * Channel(3)),
            (byte)Math.Round(255 * Channel(1)));
    }
}
