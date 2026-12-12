using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Automation;
using ShapePath = System.Windows.Shapes.Path;

namespace KeyWoo.Windows;

public sealed partial class MainWindow {
    private enum Glyph { Keyboard, Laptop, Mahjong, Typewriter, Paper, Drop, Arcade, Bubble, Brick, Drum, Wood, Laser, Effects, Remap, Chart, Settings, Speaker, Muted, Play, Pause, PlayPause, Previous, Next, Star, StarFilled, Pin, PinFilled, Check, Close }

    // A shared 24 DIP drawing box keeps optical size, baseline and stroke weight stable.
    private static readonly Dictionary<Glyph, Geometry> GlyphShapes = new() {
        [Glyph.Keyboard] = Symbol("M4.5,5.5 H19.5 Q21.5,5.5 21.5,7.5 V16.5 Q21.5,18.5 19.5,18.5 H4.5 Q2.5,18.5 2.5,16.5 V7.5 Q2.5,5.5 4.5,5.5 Z M6.5,9.8 h.7 M10.1,9.8 h.7 M13.7,9.8 h.7 M17.2,9.8 h.7 M7,14.1 h1 M10.7,14.1 h6.3"),
        [Glyph.Laptop] = Symbol("M5,15.5 V5.5 Q5,4 6.5,4 H17.5 Q19,4 19,5.5 V15.5 Z M5,15.5 L2.6,18.5 Q2.1,19.6 4.4,19.6 H19.6 Q21.9,19.6 21.4,18.5 L19,15.5"),
        [Glyph.Mahjong] = Symbol("M6,2.8 H15.8 Q18.8,2.8 18.8,5.8 V16.7 Q18.8,19.1 16,19.1 H6 Q3.8,19.1 3.8,16.8 V5 Q3.8,2.8 6,2.8 Z M18.5,4 L20.6,6.5 V18.7 Q20.6,21.2 18,21.2 H7.5 L4.9,19 M8,8 H14.4 V12.4 H8 Z M11.2,5.8 V16"),
        [Glyph.Typewriter] = Symbol("M6.8,10 V3.2 H17.2 V10 M4.8,10 H19.2 L21.2,17.8 Q21.6,20 19.3,20 H4.7 Q2.4,20 2.8,17.8 Z M7.1,13.4 h.6 M11.7,13.4 h.6 M16.3,13.4 h.6 M8.3,16.8 h7.4"),
        [Glyph.Paper] = Symbol("M6,2.8 H14.5 L19.3,7.8 V20.8 H5 V3.8 Q5,2.8 6,2.8 Z M14,3.4 V8.4 H18.7 M8.1,12 H15.8 M8.1,15.8 H14"),
        [Glyph.Drop] = Symbol("M12,2.6 C10.2,6.6 5.1,10.7 5.1,14.5 A6.9,6.9 0 0 0 18.9,14.5 C18.9,10.7 13.8,6.6 12,2.6 Z M8.6,14.8 Q8.9,17.4 11.2,18"),
        [Glyph.Arcade] = Symbol("M12,12 V7 M14.6,4.8 A2.6,2.6 0 1 1 9.4,4.8 A2.6,2.6 0 1 1 14.6,4.8 Z M5.4,12.5 H18.6 L21,16.2 V20 H3 V16.2 Z M3.6,16.2 H20.4 M16.6,14.1 H17.3"),
        [Glyph.Bubble] = Symbol("M14.8,14.4 A6,6 0 1 1 2.8,14.4 A6,6 0 1 1 14.8,14.4 Z M20.9,6.4 A3.4,3.4 0 1 1 14.1,6.4 A3.4,3.4 0 1 1 20.9,6.4 Z M6.3,13.2 Q6.5,11.9 7.7,11.4"),
        [Glyph.Brick] = Symbol("M3.3,10.8 L14.5,5.7 L21,9.2 V16.7 L10,21.3 L3.3,17.4 Z M3.5,10.8 L10,14.5 L20.7,9.5 M10,14.5 V20.8 M8,7.8 V5.9 Q9.8,4.3 11.5,5.8 V7.4 M13.2,5.6 V4.1 Q15,2.4 16.7,3.9 V6.5"),
        [Glyph.Drum] = Symbol("M3.4,10.8 C3.4,6.6 20.6,6.6 20.6,10.8 C20.6,15 3.4,15 3.4,10.8 Z M3.4,11 V17.3 C3.4,21.8 20.6,21.8 20.6,17.3 V11 M6.2,13 L8.2,19.8 M11.7,14 V20.3 M17.8,13 L15.6,19.8 M5,3 L12,7 M19.5,2.5 L13.6,7.8"),
        [Glyph.Wood] = Symbol("M3.2,12 L14.8,6.7 L21,10.1 V16.1 L9.5,21 L3.2,17.5 Z M3.2,12 L9.5,15.5 L21,10.1 M9.5,15.5 V21 M6.1,14.5 L7.2,15.1 M7,3 L12.6,6"),
        [Glyph.Laser] = Symbol("M3,18.3 L14.1,10.5 M6.4,20.1 L15.3,13.4 M15.8,8.2 L17.5,4 M19.3,9.4 L21.5,8.8 M17.9,12 L20.7,13.3"),
        [Glyph.Effects] = Symbol("M12.3,5 H4.3 Q2.5,5 2.5,6.8 V15.2 Q2.5,17 4.3,17 H19 Q20.8,17 20.8,15.2 V12.3 M11.8,17 V20.3 M7.8,20.3 H15.8 M17.9,2.5 Q18.4,6.4 21.9,6.9 Q18.4,7.5 17.9,11 Q17.3,7.5 13.7,6.9 Q17.3,6.3 17.9,2.5 Z"),
        [Glyph.Remap] = Symbol("M4.5,7.4 H19 M15.2,3.5 L19.3,7.4 L15.2,11.2 M19.3,16.6 H4.7 M8.6,12.8 L4.5,16.6 L8.6,20.5"),
        [Glyph.Chart] = Symbol("M3,4 V18.7 Q3,20.2 4.5,20.2 H21 M7.5,15.5 V11.5 M12.5,15.5 V6.4 M17.5,15.5 V9"),
        [Glyph.Settings] = Symbol("M9.8,3 H14.2 L14.7,5.1 L16.6,6.2 L18.7,5.6 L20.8,9.3 L19.2,10.8 V13.1 L20.8,14.7 L18.7,18.4 L16.6,17.8 L14.7,18.9 L14.2,21 H9.8 L9.3,18.9 L7.4,17.8 L5.3,18.4 L3.2,14.7 L4.8,13.1 V10.8 L3.2,9.3 L5.3,5.6 L7.4,6.2 L9.3,5.1 Z M15,12 A3,3 0 1 1 9,12 A3,3 0 1 1 15,12"),
        [Glyph.Speaker] = Symbol("M3.5,8.5 H7 L12.5,4.2 V19.8 L7,15.5 H3.5 Z M16,8 Q19.5,12 16,16 M18.8,5.2 Q24.9,12 18.8,18.8"),
        [Glyph.Muted] = Symbol("M3,5 L21,21 M7,8.5 H3.5 V15.5 H7 L12.5,19.8 V14.6 M9.7,6.5 L12.5,4.2 V9 M16,8 Q18.15,10.4 17.4,13 M18.8,5.2 Q23.1,10.1 20.9,16.6"),
        [Glyph.Play] = Symbol("M6.5,3.8 Q6.5,3 7.5,3.6 L20,11.2 Q21.1,12 20,12.8 L7.5,20.4 Q6.5,21 6.5,20 Z"),
        [Glyph.Pause] = Symbol("M5.5,4 H10 V20 H5.5 Z M14,4 H18.5 V20 H14 Z"),
        [Glyph.PlayPause] = Symbol("M2,4.5 L12,12 L2,19.5 Z M14,4.5 H16.8 V19.5 H14 Z M19.2,4.5 H22 V19.5 H19.2 Z"),
        [Glyph.Previous] = Symbol("M3.5,4.5 H6.5 V19.5 H3.5 Z M19.5,4.5 V19.5 L8,12 Z"),
        [Glyph.Next] = Symbol("M17.5,4.5 H20.5 V19.5 H17.5 Z M4.5,4.5 L16,12 L4.5,19.5 Z"),
        [Glyph.Star] = Symbol("M12,2.8 L14.8,8.65 L21.3,9.6 L16.6,14.2 L17.75,20.7 L12,17.6 L6.25,20.7 L7.4,14.2 L2.7,9.6 L9.2,8.65 Z"),
        [Glyph.Pin] = Symbol("M8,4 H16 M9,4 V9 L6.5,12 V13.5 H17.5 V12 L15,9 V4 M12,13.5 V21"),
        [Glyph.PinFilled] = Symbol("M8,3.5 H16 V5.5 H15.4 V9.1 L18,12.2 V14 H13 V20.8 L12,22 L11,20.8 V14 H6 V12.2 L8.6,9.1 V5.5 H8 Z"),
        [Glyph.Check] = Symbol("M4.4,12.3 L9.2,17 L19.6,6.8"),
        [Glyph.Close] = Symbol("M6,6 L18,18 M18,6 L6,18")
    };

    private static Geometry Symbol(string path) {
        var geometry = Geometry.Parse(path);
        geometry.Freeze();
        return geometry;
    }

    private static Viewbox IconView(Glyph glyph, Brush? foreground = null, double size = 16) {
        bool solid = glyph is Glyph.Play or Glyph.Pause or Glyph.Previous or Glyph.Next or Glyph.PlayPause or Glyph.StarFilled or Glyph.PinFilled;
        var path = new ShapePath {
            Data = GlyphShapes[glyph == Glyph.StarFilled ? Glyph.Star : glyph], Stretch = Stretch.None,
            StrokeThickness = 1.85, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round
        };
        var ink = solid ? ShapePath.FillProperty : ShapePath.StrokeProperty;
        if (foreground is not null) path.SetValue(ink, foreground);
        else path.SetBinding(ink, new Binding(nameof(Control.Foreground)) {
            RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(Button), 1)
        });
        var canvas = new Grid { Width = 24, Height = 24 };
        canvas.Children.Add(path);
        var icon = new Viewbox {
            Child = canvas, Width = size, Height = size, Stretch = Stretch.Uniform,
            IsHitTestVisible = false, Focusable = false, VerticalAlignment = VerticalAlignment.Center
        };
        return icon;
    }

    private static void SetActionIcon(Button button, Glyph glyph, string name, bool showLabel = false) {
        // Several status refreshes revisit every sound card. Only replace visuals on a state change.
        if (button.Content is FrameworkElement old && Equals(old.Tag, (glyph, name, showLabel))) return;
        var icon = IconView(glyph);
        FrameworkElement content = icon;
        if (showLabel) {
            var row = new StackPanel { Orientation = Orientation.Horizontal, IsHitTestVisible = false };
            icon.Margin = new Thickness(0, 0, 5, 0);
            row.Children.Add(icon);
            row.Children.Add(new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center });
            content = row;
        }
        content.Tag = (glyph, name, showLabel);
        button.Content = content;
        AutomationProperties.SetName(button, name);
        if (!showLabel) button.ToolTip = name;
    }
}
