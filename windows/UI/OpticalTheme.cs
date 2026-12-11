using System.Windows;
using System.Windows.Media;
using System.Windows.Shapes;

namespace LanMediaController.UI;

/// <summary>
/// Warm Listening Room Design Tokens (inspired by Anthropic/Oura warm ivory paper + PostHog tactile keycaps).
/// Zero generic SaaS blue, zero emojis.
/// </summary>
internal static class OpticalTheme
{
    public const string StageBgHex = "#F4EFE6";          // Warm rag paper
    public const string DeckTopHex = "#FFFDF8";          // Warm ivory card top
    public const string DeckBottomHex = "#FAF6EE";       // Warm ivory card bottom
    public const string RecessedWellHex = "#ECE5D8";     // Oat linen recessed input/track
    public const string HairlineHex = "#E2DACB";         // Warm sand hairline
    public const string ActiveHairlineHex = "#D99375";   // Terracotta warm active border

    public const string InkPrimaryHex = "#1C1917";       // Deep espresso
    public const string InkSecondaryHex = "#635C52";     // Warm stone
    public const string InkMutedHex = "#968E82";         // Ash linen

    public const string TerracottaHex = "#D9653B";       // Primary warm accent
    public const string TerracottaLightHex = "#E7815A";
    public const string TerracottaDeepHex = "#BC4D26";
    public const string SageHex = "#4B8361";             // Live LAN botanical sage

    public static System.Windows.Media.Color ColorFromHex(string hex)
    {
        return System.Windows.Media.ColorConverter.ConvertFromString(hex) is System.Windows.Media.Color c
            ? c
            : Colors.White;
    }

    public static SolidColorBrush Brush(string hex) => new(ColorFromHex(hex));

    public static LinearGradientBrush DeckSurfaceBrush()
    {
        var b = new LinearGradientBrush
        {
            StartPoint = new System.Windows.Point(0, 0),
            EndPoint = new System.Windows.Point(0, 1)
        };
        b.GradientStops.Add(new GradientStop(ColorFromHex(DeckTopHex), 0.0));
        b.GradientStops.Add(new GradientStop(ColorFromHex(DeckBottomHex), 1.0));
        return b;
    }

    public static LinearGradientBrush OatKeycapBrush()
    {
        var b = new LinearGradientBrush
        {
            StartPoint = new System.Windows.Point(0, 0),
            EndPoint = new System.Windows.Point(0, 1)
        };
        b.GradientStops.Add(new GradientStop(ColorFromHex("#FAF6EE"), 0.0));
        b.GradientStops.Add(new GradientStop(ColorFromHex("#EFE8DA"), 1.0));
        return b;
    }

    public static LinearGradientBrush EspressoActuatorBrush()
    {
        var b = new LinearGradientBrush
        {
            StartPoint = new System.Windows.Point(0, 0),
            EndPoint = new System.Windows.Point(0, 1)
        };
        b.GradientStops.Add(new GradientStop(ColorFromHex("#2A2623"), 0.0));
        b.GradientStops.Add(new GradientStop(ColorFromHex("#181513"), 1.0));
        return b;
    }

    public static LinearGradientBrush TerracottaActuatorBrush()
    {
        var b = new LinearGradientBrush
        {
            StartPoint = new System.Windows.Point(0, 0),
            EndPoint = new System.Windows.Point(1, 1)
        };
        b.GradientStops.Add(new GradientStop(ColorFromHex(TerracottaLightHex), 0.0));
        b.GradientStops.Add(new GradientStop(ColorFromHex(TerracottaHex), 0.55));
        b.GradientStops.Add(new GradientStop(ColorFromHex(TerracottaDeepHex), 1.0));
        return b;
    }

    /// <summary>Creates a centered vector icon inside an explicit 16x16 Viewbox so bounding-box stretch never shifts alignment.</summary>
    public static System.Windows.Controls.Viewbox CreateCenteredVectorIcon(string geometryData, double displaySize, string hex, bool filled = true, double strokeThickness = 1.6)
    {
        var path = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse(geometryData),
            IsHitTestVisible = false
        };
        if (filled)
        {
            path.Fill = Brush(hex);
        }
        else
        {
            path.Stroke = Brush(hex);
            path.StrokeThickness = strokeThickness;
            path.StrokeStartLineCap = PenLineCap.Round;
            path.StrokeEndLineCap = PenLineCap.Round;
            path.StrokeLineJoin = PenLineJoin.Round;
        }
        var canvas = new System.Windows.Controls.Canvas { Width = 16, Height = 16 };
        canvas.Children.Add(path);
        return new System.Windows.Controls.Viewbox
        {
            Width = displaySize,
            Height = displaySize,
            Stretch = Stretch.Uniform,
            Child = canvas,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            IsHitTestVisible = false
        };
    }

    // Mathematically centered 16x16 coordinate paths (center = 8,8)
    public const string IconPlay = "M 5.0,3.2 C 5.0,2.5 5.8,2.1 6.4,2.5 L 13.4,7.3 C 14.0,7.7 14.0,8.3 13.4,8.7 L 6.4,13.5 C 5.8,13.9 5.0,13.5 5.0,12.8 Z";
    public const string IconPause = "M 4.2,2.8 H 6.9 V 13.2 H 4.2 Z M 9.1,2.8 H 11.8 V 13.2 H 9.1 Z";
    public const string IconPrev = "M 3.0,3.2 H 4.8 V 12.8 H 3.0 Z M 13.0,3.5 L 6.0,8.0 L 13.0,12.5 Z";
    public const string IconNext = "M 11.2,3.2 H 13.0 V 12.8 H 11.2 Z M 3.0,3.5 L 10.0,8.0 L 3.0,12.5 Z";
}
