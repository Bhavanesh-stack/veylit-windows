using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;

namespace Veylit.Controls;

/// <summary>
/// Generates a MacBook-style Dynamic Island / Notch StreamGeometry with a flat top edge at Y=0,
/// concave outward-curving top-left and top-right "ears", and smooth rounded bottom corners.
/// Zero allocation overhead per settled frame; returns frozen StreamGeometry.
/// </summary>
public sealed class NotchGeometryConverter : IMultiValueConverter
{
    public const double DefaultEarRadius = 12.0;

    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        if (values.Length < 3 ||
            !TryGetDouble(values[0], out double bodyWidth) ||
            !TryGetDouble(values[1], out double height) ||
            !TryGetDouble(values[2], out double cornerRadius))
        {
            return Geometry.Empty;
        }

        double earRadius = values.Length >= 4 && TryGetDouble(values[3], out double customEar)
            ? customEar
            : DefaultEarRadius;

        double inset = parameter is string s && s.Equals("inset", StringComparison.OrdinalIgnoreCase)
            ? 0.5
            : 0.0;

        return BuildNotchGeometry(bodyWidth, height, cornerRadius, earRadius, inset);
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();

    public static StreamGeometry BuildNotchGeometry(
        double bodyWidth,
        double height,
        double bottomRadius,
        double earRadius = DefaultEarRadius,
        double inset = 0.0)
    {
        double w = Math.Max(20.0, bodyWidth);
        double h = Math.Max(12.0, height);
        double ear = Math.Clamp(earRadius, 2.0, Math.Min(16.0, h * 0.42));
        double r = Math.Clamp(bottomRadius, 2.0, Math.Min((w * 0.5) - 1.0, h - ear - 1.0));
        double totalW = w + (2.0 * ear);

        double topY = 0.0;
        double botY = Math.Max(ear + r + 1.0, h - inset);
        double leftOuterX = inset;
        double leftWallX = ear + inset;
        double rightWallX = totalW - ear - inset;
        double rightOuterX = totalW - inset;

        double earAdjusted = Math.Max(2.0, ear - inset * 0.5);
        double rAdjusted = Math.Max(2.0, r - inset);

        var geom = new StreamGeometry();
        using (StreamGeometryContext ctx = geom.Open())
        {
            ctx.BeginFigure(new Point(leftOuterX, topY), isFilled: true, isClosed: true);

            // Top-left concave outward ear curving from top edge (Y=0) into left vertical wall
            ctx.ArcTo(
                new Point(leftWallX, earAdjusted),
                new Size(earAdjusted, earAdjusted),
                0.0,
                isLargeArc: false,
                SweepDirection.Clockwise,
                isStroked: true,
                isSmoothJoin: true);

            // Left vertical side
            ctx.LineTo(new Point(leftWallX, botY - rAdjusted), isStroked: true, isSmoothJoin: true);

            // Bottom-left rounded corner
            ctx.ArcTo(
                new Point(leftWallX + rAdjusted, botY),
                new Size(rAdjusted, rAdjusted),
                0.0,
                isLargeArc: false,
                SweepDirection.Counterclockwise,
                isStroked: true,
                isSmoothJoin: true);

            // Bottom horizontal edge
            ctx.LineTo(new Point(rightWallX - rAdjusted, botY), isStroked: true, isSmoothJoin: true);

            // Bottom-right rounded corner
            ctx.ArcTo(
                new Point(rightWallX, botY - rAdjusted),
                new Size(rAdjusted, rAdjusted),
                0.0,
                isLargeArc: false,
                SweepDirection.Counterclockwise,
                isStroked: true,
                isSmoothJoin: true);

            // Right vertical side
            ctx.LineTo(new Point(rightWallX, earAdjusted), isStroked: true, isSmoothJoin: true);

            // Top-right concave outward ear flaring smoothly into Y=0 bezel
            ctx.ArcTo(
                new Point(rightOuterX, topY),
                new Size(earAdjusted, earAdjusted),
                0.0,
                isLargeArc: false,
                SweepDirection.Clockwise,
                isStroked: true,
                isSmoothJoin: true);
        }

        geom.Freeze();
        return geom;
    }

    private static bool TryGetDouble(object value, out double result)
    {
        switch (value)
        {
            case double d when !double.IsNaN(d) && !double.IsInfinity(d):
                result = d;
                return true;
            case CornerRadius cr:
                result = cr.TopLeft;
                return true;
            default:
                result = 0;
                return false;
        }
    }
}
