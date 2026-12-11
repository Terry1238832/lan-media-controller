using System.Windows;
using System.Windows.Media;
using System.Windows.Shapes;

namespace LanMediaController.UI;

/// <summary>
/// Architectural Porcelain + Single Optical Cobalt design tokens and crisp 1.5px vector icons.
/// Zero emojis, zero purple gradients, zero cluttered colored badges.
/// </summary>
internal static class OpticalTheme
{
    public const string StageBgHex = "#F3F4F6";
    public const string DeckTopHex = "#FFFFFF";
    public const string DeckBottomHex = "#FAFBFD";
    public const string RecessedWellHex = "#EEF0F4";
    public const string HairlineHex = "#E1E5EC";
    public const string ActiveHairlineHex = "#84BAFF";

    public const string InkPrimaryHex = "#101318";
    public const string InkSecondaryHex = "#5A6372";
    public const string InkMutedHex = "#8E97A6";

    public const string CobaltHex = "#1677FF";
    public const string CobaltLightHex = "#3CA1FF";
    public const string CobaltDeepHex = "#0D5AE0";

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

    public static LinearGradientBrush TactileSecondaryButtonBrush()
    {
        var b = new LinearGradientBrush
        {
            StartPoint = new System.Windows.Point(0, 0),
            EndPoint = new System.Windows.Point(0, 1)
        };
        b.GradientStops.Add(new GradientStop(ColorFromHex("#FAFBFD"), 0.0));
        b.GradientStops.Add(new GradientStop(ColorFromHex("#EFF2F7"), 1.0));
        return b;
    }

    public static LinearGradientBrush ObsidianActuatorBrush()
    {
        var b = new LinearGradientBrush
        {
            StartPoint = new System.Windows.Point(0, 0),
            EndPoint = new System.Windows.Point(0, 1)
        };
        b.GradientStops.Add(new GradientStop(ColorFromHex("#1D212A"), 0.0));
        b.GradientStops.Add(new GradientStop(ColorFromHex("#0D1016"), 1.0));
        return b;
    }

    public static LinearGradientBrush CobaltActuatorBrush()
    {
        var b = new LinearGradientBrush
        {
            StartPoint = new System.Windows.Point(0, 0),
            EndPoint = new System.Windows.Point(1, 1)
        };
        b.GradientStops.Add(new GradientStop(ColorFromHex("#42A5FF"), 0.0));
        b.GradientStops.Add(new GradientStop(ColorFromHex("#1677FF"), 0.52));
        b.GradientStops.Add(new GradientStop(ColorFromHex("#0C56D9"), 1.0));
        return b;
    }

    public static System.Windows.Shapes.Path CreateVectorIcon(string geometryData, double size, string strokeOrFillHex, bool filled = true, double strokeThickness = 1.6)
    {
        var path = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse(geometryData),
            Width = size,
            Height = size,
            Stretch = Stretch.Uniform,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            IsHitTestVisible = false
        };

        if (filled)
        {
            path.Fill = Brush(strokeOrFillHex);
        }
        else
        {
            path.Stroke = Brush(strokeOrFillHex);
            path.StrokeThickness = strokeThickness;
            path.StrokeStartLineCap = PenLineCap.Round;
            path.StrokeEndLineCap = PenLineCap.Round;
            path.StrokeLineJoin = PenLineJoin.Round;
        }
        return path;
    }

    // Precision geometric SVG path data (zero emojis)
    public const string IconPlay = "M 3,1.8 C 3,1.1 3.7,0.7 4.3,1.1 L 13.6,6.8 C 14.2,7.2 14.2,8.0 13.6,8.4 L 4.3,14.1 C 3.7,14.5 3,14.1 3,13.4 Z";
    public const string IconPause = "M 2.5,1.5 H 5.8 V 14.5 H 2.5 Z M 9.2,1.5 H 12.5 V 14.5 H 9.2 Z";
    public const string IconPrev = "M 2,2 H 3.8 V 14 H 2 Z M 13.8,2.4 L 5.6,8 L 13.8,13.6 Z";
    public const string IconNext = "M 12.2,2 H 14 V 14 H 12.2 Z M 2.2,2.4 L 10.4,8 L 2.2,13.6 Z";
    public const string IconScan = "M 13.5,8 A 5.5,5.5 0 1 1 11.9,4.1 M 12.2,1.8 V 4.6 H 9.4";
    public const string IconSliders = "M 2,4 H 14 M 2,8 H 14 M 2,12 H 14 M 5,2.5 V 5.5 M 10.5,6.5 V 9.5 M 6.5,10.5 V 13.5";
}
