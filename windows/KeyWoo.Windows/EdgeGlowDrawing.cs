using System.Windows;
using System.Windows.Media;
using KeyWoo.Core;

namespace KeyWoo.Windows;

internal static class EdgeGlowDrawing {
    internal static void Draw(DrawingContext context, Size size, EdgeGlowDynamics dynamics, AudioSpectrum spectrum,
                              double time, KeyBurstVisualOptions options) {
        if (size.Width < 24 || size.Height < 36 || !double.IsFinite(time)) return;
        if (!dynamics.IsVisible(time) && spectrum.IsSilent) return;
        var field = new EdgeLightField(spectrum, dynamics, time, options.Intensity, options.ReduceMotion);
        int intervals = Math.Clamp((int)Math.Ceiling(size.Width / 12), 80, 256);
        var body = new StreamGeometry();
        var fold = new StreamGeometry();
        var rim = new StreamGeometry();
        var lower = new Point[intervals + 1];
        LinearGradientBrush Gradient() => new() { MappingMode = BrushMappingMode.Absolute,
            StartPoint = new(0, size.Height), EndPoint = new(size.Width, size.Height) };
        var bodyTint = Gradient();
        var foldTint = Gradient();
        var rimTint = Gradient();
        double shine = options.Flashes && !options.ReduceMotion ? 1 : .67;
        using (var outline = body.Open())
        using (var layer = fold.Open())
        using (var line = rim.Open()) {
            for (int i = 0; i <= intervals; ++i) {
                double t = (double)i / intervals, x = t * size.Width;
                var sample = field.At(t);
                double height = Math.Min(size.Height - 1, sample.Height), inner = Math.Min(height, sample.InnerHeight);
                Point top = new(x, size.Height - height);
                Point thread = new(x, size.Height - (height * .79 + inner * .21));
                lower[i] = new(x, size.Height - (height * .28 + inner * .57));
                if (i == 0) {
                    outline.BeginFigure(top, true, true);
                    layer.BeginFigure(top, true, true);
                    line.BeginFigure(thread, false, false);
                } else {
                    outline.LineTo(top, true, true);
                    layer.LineTo(top, true, true);
                    line.LineTo(thread, true, true);
                }
                AddStop(bodyTint, Hsv(sample.Hue, .80), Math.Min(.80, sample.Opacity * 1.36), t);
                AddStop(foldTint, Hsv(sample.InnerHue, .56), Math.Min(.62, (sample.Opacity * .37 + sample.InnerLight * 1.16) * shine), t);
                AddStop(rimTint, Hsv(sample.Hue * .76 + sample.InnerHue * .24, .32 + sample.Opacity * .12),
                    Math.Min(.82, sample.CrestLight * 1.60 * shine), t);
            }
            outline.LineTo(new(size.Width, size.Height + 12), true, false);
            outline.LineTo(new(0, size.Height + 12), true, false);
            for (int i = intervals; i >= 0; --i) layer.LineTo(lower[i], true, true);
        }
        context.PushOpacity(Math.Clamp(options.Brightness, 0, 1));
        SoftShape(context, body, bodyTint, 9);
        SoftShape(context, fold, foldTint, 3.1);
        context.DrawGeometry(null, new Pen(rimTint, 2.4) {LineJoin = PenLineJoin.Round}, rim);
        context.Pop();
    }

    // A few translucent strokes soften the vector silhouette without a per-frame bitmap allocation.
    private static void SoftShape(DrawingContext context, Geometry geometry, Brush brush, double radius) {
        foreach (double spread in new[] { 2.0, 1.2, .5 }) {
            context.PushOpacity(.085);
            context.DrawGeometry(brush,new Pen(brush,radius*spread),geometry);
            context.Pop();
        }
        context.PushOpacity(.72);
        context.DrawGeometry(brush,null,geometry);
        context.Pop();
    }
    private static void AddStop(GradientBrush brush,Color color,double opacity,double position) => brush.GradientStops.Add(new(Color.FromArgb((byte)Math.Round(Math.Clamp(opacity,0,1)*255),color.R,color.G,color.B),position));
    internal static Color Hsv(double hue,double saturation) {
        double h = (hue-Math.Floor(hue))*6, x = 1-saturation*Math.Abs(h%2-1), low = 1-saturation;
        var rgb = (int)h switch {0 => (1.0,x,low),1 => (x,1.0,low),2 => (low,1.0,x),3 => (low,x,1.0),4 => (x,low,1.0),_ => (1.0,low,x)};
        return Color.FromRgb((byte)Math.Round(rgb.Item1*255),(byte)Math.Round(rgb.Item2*255),(byte)Math.Round(rgb.Item3*255));
    }
}
