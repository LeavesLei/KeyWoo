using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using KeyWoo.Core;

namespace KeyWoo.Windows;

internal readonly record struct KeyBurstVisualOptions(double Intensity, double Brightness, bool Flashes, bool ReduceMotion);

internal static class KeyBurstDrawing {
    public const double Width = 340;
    public const double Height = 224;
    private const double Inset = 24;
    private const double GlyphEmSize = 64;
    private const int MaximumGlyphs = KeyBurstDynamics.MaximumKeys;
    private const int GlyphCacheLimit = 128;
    private const int GlowRadius = 7;
    private const int GlowPasses = 3;
    private const int GlowPadding = GlowRadius * GlowPasses + 2;
    private const double FragmentDuration = 0.26;
    private const double MinimumOpacity = 0.002;

    private static readonly Typeface KeyTypeface = new(new FontFamily("Segoe UI, Segoe UI Symbol"),
        FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    // One vector face and one soft alpha mask per label, shared by all sizes and colors.
    private static readonly Dictionary<string, GlyphShape> Glyphs = new(StringComparer.Ordinal);
    private static readonly Pen GlyphInk = Stroke(Color.FromArgb(148, 0, 0, 0), 1.6);
    private static readonly Pen FragmentInk = Stroke(Color.FromArgb(56, 0, 0, 0), 2.4);
    private static readonly Pen FragmentHighlight = Stroke(Colors.White, 0.6);
    private static readonly KeyPalette[] Palettes = [
        new(Color.FromRgb(71, 255, 244)),
        new(Color.FromRgb(71, 167, 255)),
        new(Color.FromRgb(97, 71, 255)),
        new(Color.FromRgb(196, 71, 255)),
        new(Color.FromRgb(255, 71, 193)),
        new(Color.FromRgb(255, 182, 71))
    ];

    private static readonly Brush AnchorCyan = Fill(Color.FromArgb(97, 79, 227, 240));
    private static readonly Brush AnchorViolet = Fill(Color.FromArgb(97, 163, 150, 247));

    public static void Draw(DrawingContext context, Size size, KeyBurstDynamics dynamics, double time,
                            KeyBurstVisualOptions options) {
        if (!double.IsFinite(time) || !double.IsFinite(size.Width) || !double.IsFinite(size.Height) ||
            size.Width < 24 || size.Height < 36) return;

        double brightness = double.IsFinite(options.Brightness) ? Math.Clamp(options.Brightness, 0, 1) : 1;
        if (brightness <= MinimumOpacity) return;
        double baseline = size.Height * 0.55;
        bool flash = options.Flashes && !options.ReduceMotion;
        context.PushOpacity(brightness);
        if (dynamics.Accent is { } accent) DrawAccent(context, size, baseline, accent, time, options, flash);

        var keys = dynamics.Keys;
        if (keys.Count > 0) {
            Span<KeyPlacement> placements = stackalloc KeyPlacement[MaximumGlyphs];
            Layout(keys, placements, size.Width, baseline, time, options.ReduceMotion);
            for (int index = 0; index < keys.Count; index++) {
                var key = keys[index];
                var placement = placements[index];
                double fresh = flash ? Math.Clamp(1 - (time - key.Time) / 0.18, 0, 1) * 0.30 : 0;
                DrawGlyph(context, key, placement, KeyBurstDynamics.Opacity(key, time) * placement.Opacity,
                    0.18 + fresh);
            }
        }
        if (!dynamics.IsVisible(time, options.ReduceMotion)) {
            for (int i = 0; i < 3; i++) {
                var dot = new Point(size.Width - Inset - 29 + i * 7 + 1.5, baseline - 23 + 1.5);
                context.DrawEllipse(i == 1 ? AnchorViolet : AnchorCyan, null, dot, 1.5, 1.5);
            }
        }
        context.Pop();
    }

    private static void DrawAccent(DrawingContext context, Size size, double baseline, KeyBurstAccent accent,
                                   double time, KeyBurstVisualOptions options, bool flash) {
        var strike = accent.Strike;
        double age = Math.Max(0, time - strike.Time);
        bool isSpace = strike.Kind == KeyBurstKind.Space;
        double glyphDuration = options.ReduceMotion ? 0.22 : isSpace ? 0.095 : 0.14;
        bool drawFragments = isSpace && !options.ReduceMotion && age < FragmentDuration;
        if (age >= glyphDuration && !drawFragments) return;

        int count = Math.Max(1, accent.Keys.Count);
        bool standalone = accent.Keys.Count == 0;
        IReadOnlyList<KeyBurstGlyph> outgoing = standalone ? [strike] : accent.Keys;
        double snapshot = standalone ? strike.Time + .11 : strike.Time;
        Span<KeyPlacement> placements = stackalloc KeyPlacement[MaximumGlyphs];
        Layout(outgoing, placements, size.Width, baseline, snapshot, options.ReduceMotion);
        double centerX = 0;
        for (int index = 0; index < count; index++) {
            centerX += placements[index].Center.X;
        }
        centerX /= count;

        double charge = Math.Clamp(strike.AccentCharge, 0, 1);
        if (age < glyphDuration) {
            double progress = age / glyphDuration;
            double travel = Ease(progress);
            double flashGlow = flash ? Math.Min(1, age / .018) * (1 - progress) * (.18 + charge * .28) : 0;
            for (int index = 0; index < count; index++) {
                var key = standalone ? strike : accent.Keys[index];
                var placement = placements[index];
                if (!options.ReduceMotion) {
                    var center = placement.Center;
                    double direction = Direction(index, count);
                    center.X += isSpace ? direction * (8 + charge * 9) * travel
                                        : (centerX - center.X) * 0.17 * travel;
                    center.Y -= (isSpace ? 12 + charge * 10 : 13 + charge * 6) * travel;
                    placement = placement with {
                        Center = center,
                        Angle = placement.Angle + direction * (isSpace ? 14 : 5) * travel,
                        Scale = placement.Scale * (1 - travel * 0.40)
                    };
                }
                double opacity = KeyBurstDynamics.Opacity(key, strike.Time) * placement.Opacity *
                                 Math.Pow(1 - progress, 1.45);
                DrawGlyph(context, key, placement, opacity, 0.18 + flashGlow);
            }
        }

        if (drawFragments) DrawFragments(context, size, accent, placements[..count], age, charge,
            options.Intensity, flash);
    }

    private static void DrawFragments(DrawingContext context, Size size, KeyBurstAccent accent,
                                      ReadOnlySpan<KeyPlacement> placements, double age, double charge,
                                      double intensity, bool flash) {
        int count = Math.Clamp(placements.Length * 2, 6, 16);
        double progress = age / FragmentDuration;
        double travel = Ease(progress);
        double fade = Math.Min(1, age / 0.018) * Math.Pow(1 - progress, 1.4);
        double force = (double.IsFinite(intensity) ? Math.Clamp(intensity, 0, 1.3) : 1) * (0.72 + charge * 0.50);
        for (int fragment = 0; fragment < count; fragment++) {
            int index = fragment * placements.Length / count;
            var key = accent.Keys.Count == 0 ? accent.Strike : accent.Keys[index];
            var placement = placements[index];
            double opacity = fade * KeyBurstDynamics.Opacity(key, accent.Strike.Time) * placement.Opacity;
            if (opacity <= MinimumOpacity) continue;
            long seed = fragment * 17 + key.Sequence * 7 + VisualCode(key.Key);
            double jitter = (Mod(seed, 7) - 3) / 3.0;
            var start = new Point(placement.Center.X + jitter * placement.Edge * 0.13 * placement.Scale,
                placement.Center.Y + (Mod(seed, 5) - 2) * placement.Edge * 0.065 * placement.Scale);
            // Clamp the destination once, so the shard doesn't stop abruptly at an edge.
            double endX = Math.Clamp(start.X + (Direction(fragment, count) * 0.82 + jitter * 0.35) *
                (35 + charge * 35) * force, 12, size.Width - 12);
            double endY = Math.Max(18, start.Y - (30 + Mod(seed, 5) * 7 + charge * 20) * force);
            var point = new Point(start.X + (endX - start.X) * travel,
                start.Y + (endY - start.Y) * travel + 10 * progress * progress);
            double angle = Math.Atan2(endY - start.Y, endX - start.X);
            double halfLength = (2.4 + Mod(seed, 3) * 1.05) * (1 - progress * 0.30) / 2;
            var offset = new Vector(Math.Cos(angle) * halfLength, Math.Sin(angle) * halfLength);
            var from = point - offset;
            var to = point + offset;
            context.PushOpacity(opacity);
            context.DrawLine(FragmentInk, from, to);
            context.DrawLine(PaletteFor(key).Fragment, from, to);
            if (flash && age < 0.07 && fragment % 4 == 0) {
                context.PushOpacity((1 - age / 0.07) * 0.52);
                context.DrawLine(FragmentHighlight, from, to);
                context.Pop();
            }
            context.Pop();
        }
    }

    private static void DrawGlyph(DrawingContext context, KeyBurstGlyph key, KeyPlacement placement,
                                  double opacity, double glow) {
        if (opacity <= MinimumOpacity || string.IsNullOrEmpty(key.Label)) return;
        var shape = ShapeFor(key.Label);
        double fontSize = Math.Min(placement.Edge * 0.68, placement.Edge * 1.55 / key.Label.Length);
        double scale = fontSize * placement.Scale / GlyphEmSize;
        var transform = Matrix.Identity;
        transform.Scale(scale, scale);
        transform.Rotate(placement.Angle);
        transform.Translate(placement.Center.X, placement.Center.Y);

        var palette = PaletteFor(key);
        context.PushOpacity(opacity);
        context.PushTransform(new MatrixTransform(transform));
        if (shape.Glow is { } mask) {
            context.PushOpacity(.26 + glow * .18);
            context.PushOpacityMask(mask);
            context.DrawRectangle(palette.Face, null, shape.GlowBounds);
            context.Pop();
            context.Pop();
        }
        context.DrawGeometry(null, GlyphInk, shape.Face);
        context.DrawGeometry(palette.Face, null, shape.Face);
        context.PushOpacity(.06 + glow * .08);
        context.DrawGeometry(Brushes.White, null, shape.Face);
        context.Pop();
        context.Pop();
        context.Pop();
    }

    private static GlyphShape ShapeFor(string label) {
        if (Glyphs.TryGetValue(label, out var existing)) return existing;
        var text = new FormattedText(label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            KeyTypeface, GlyphEmSize, Brushes.White, 1);
        var geometry = text.BuildGeometry(new Point(-text.WidthIncludingTrailingWhitespace / 2, -text.Height / 2));
        geometry.Freeze();
        // Keep cache misses beyond the known keyboard vocabulary inexpensive.
        if (Glyphs.Count >= GlyphCacheLimit) return new(geometry, null, Rect.Empty);
        var shape = BuildGlow(geometry);
        Glyphs.Add(label, shape);
        return shape;
    }

    private static GlyphShape BuildGlow(Geometry face) {
        var bounds = face.Bounds;
        if (bounds.IsEmpty) return new(face, null, Rect.Empty);
        double left = Math.Floor(bounds.Left) - GlowPadding;
        double top = Math.Floor(bounds.Top) - GlowPadding;
        int width = (int)(Math.Ceiling(bounds.Right) + GlowPadding - left);
        int height = (int)(Math.Ceiling(bounds.Bottom) + GlowPadding - top);
        if (width > 256 || height > 256) return new(face, null, Rect.Empty);

        var visual = new DrawingVisual();
        using (var draw = visual.RenderOpen()) {
            draw.PushTransform(new TranslateTransform(-left, -top));
            draw.DrawGeometry(Brushes.White, null, face);
            draw.Pop();
        }
        var source = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        source.Render(visual);
        var pixels = new byte[width * height * 4];
        source.CopyPixels(pixels, width * 4, 0);
        var alpha = new byte[width * height];
        var scratch = new byte[alpha.Length];
        for (int i = 0; i < alpha.Length; i++) alpha[i] = pixels[i * 4 + 3];

        // Three separable box passes approximate a Gaussian. This runs once
        // when caching the label and works in software-rendered windows too.
        for (int pass = 0; pass < GlowPasses; pass++) {
            BlurAlpha(alpha, scratch, height, width, width, 1);
            BlurAlpha(scratch, alpha, width, height, 1, width);
        }
        for (int i = 0; i < alpha.Length; i++) {
            int offset = i * 4;
            pixels[offset] = pixels[offset + 1] = pixels[offset + 2] = pixels[offset + 3] = alpha[i];
        }
        var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Pbgra32, null, pixels, width * 4);
        bitmap.Freeze();
        var mask = new ImageBrush(bitmap) { Stretch = Stretch.Fill };
        mask.Freeze();
        return new(face, mask, new Rect(left, top, width, height));
    }

    private static void BlurAlpha(byte[] source, byte[] target, int lines, int length, int lineStep, int pixelStep) {
        const int diameter = GlowRadius * 2 + 1;
        for (int line = 0; line < lines; line++) {
            int start = line * lineStep;
            int sum = 0;
            for (int pixel = 0; pixel <= GlowRadius && pixel < length; pixel++) {
                sum += source[start + pixel * pixelStep];
            }
            for (int pixel = 0; pixel < length; pixel++) {
                target[start + pixel * pixelStep] = (byte)((sum + diameter / 2) / diameter);
                int leaving = pixel - GlowRadius;
                int entering = pixel + GlowRadius + 1;
                if (leaving >= 0) sum -= source[start + leaving * pixelStep];
                if (entering < length) sum += source[start + entering * pixelStep];
            }
        }
    }

    private static void Layout(IReadOnlyList<KeyBurstGlyph> keys, Span<KeyPlacement> placements, double width,
                               double baseline, double time, bool reducedMotion) {
        Span<double> arrivals = stackalloc double[MaximumGlyphs];
        Span<double> presence = stackalloc double[MaximumGlyphs];
        double effective = 0;
        for (int i = 0; i < keys.Count; ++i) {
            double progress = Math.Clamp((time - keys[i].Time) / .11, 0, 1);
            arrivals[i] = reducedMotion ? 1 : progress * progress * (3 - 2 * progress);
            presence[i] = reducedMotion ? 1 : arrivals[i] * KeyBurstDynamics.Opacity(keys[i], time);
            effective += presence[i];
        }
        double compression = Math.Clamp(effective - 1, 0, 7);
        double edge = 42 - compression * 2, gap = 5 - compression / 7 * 3.8;
        // New keys share a fixed right edge. Older keys slide only as later keys arrive.
        double newer = 0;
        for (int i = keys.Count - 1; i >= 0; --i) {
            int code = VisualCode(keys[i].Key);
            double jitter = reducedMotion ? 0 : (code % 5 - 2) * .25;
            double angle = reducedMotion ? 0 : (code % 7 - 3) * .35;
            double arrival = arrivals[i];
            var center = new Point(width - Inset - edge / 2 - newer * (edge + gap) + (1 - arrival) * 4,
                                   baseline - edge / 2 + jitter + (1 - arrival) * 5);
            placements[i] = new(center, edge, angle, .92 + arrival * .08, arrival);
            newer += presence[i];
        }
    }

    private static double Ease(double progress) => 1 - Math.Pow(1 - Math.Clamp(progress, 0, 1), 3);
    private static double Direction(int index, int count) => count > 1 ? 2.0 * index / (count - 1) - 1 : 0;
    private static int Mod(long value, int modulus) => (int)((value % modulus + modulus) % modulus);
    private static int VisualCode(PhysicalKey key) {
        int code = key.MacCode;
        return code == ushort.MaxValue || KeyboardKeys.IsOneShot(key.VirtualKey) ? key.VirtualKey : code;
    }
    private static KeyPalette PaletteFor(KeyBurstGlyph key) =>
        Palettes[Mod(VisualCode(key.Key) * 7L, Palettes.Length)];

    private static SolidColorBrush Fill(Color color) {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private static Pen Stroke(Color color, double width) {
        var pen = new Pen(Fill(color), width) {
            LineJoin = PenLineJoin.Round,
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round
        };
        pen.Freeze();
        return pen;
    }

    private readonly record struct KeyPlacement(Point Center, double Edge, double Angle, double Scale, double Opacity);
    private readonly record struct GlyphShape(Geometry Face, ImageBrush? Glow, Rect GlowBounds);

    private sealed class KeyPalette(Color color) {
        public SolidColorBrush Face { get; } = Fill(color);
        public Pen Fragment { get; } = Stroke(Color.FromArgb(240, color.R, color.G, color.B), 1.35);
    }
}
