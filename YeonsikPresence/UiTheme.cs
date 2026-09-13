using System.Drawing.Drawing2D;

namespace YeonsikPresence;

/// <summary>
/// Semantic light palette shared by every WinForms surface. The shape keeps a
/// future alternate palette possible without coupling views to raw colors.
/// </summary>
public static class UiTheme
{
    public static readonly Color AppBackground = Color.FromArgb(226, 232, 240); // slate-200
    public static readonly Color WorkspaceBackground = Color.FromArgb(241, 245, 249); // slate-100
    public static readonly Color Surface = Color.White;
    public static readonly Color SurfaceSubtle = Color.FromArgb(248, 250, 252); // slate-50
    public static readonly Color Border = Color.FromArgb(226, 232, 240); // slate-200
    public static readonly Color BorderStrong = Color.FromArgb(203, 213, 225); // slate-300
    public static readonly Color TextPrimary = Color.FromArgb(15, 23, 42); // slate-900
    public static readonly Color TextSecondary = Color.FromArgb(71, 85, 105); // slate-600
    public static readonly Color TextMuted = Color.FromArgb(100, 116, 139); // slate-500
    public static readonly Color DisabledSurface = Color.FromArgb(241, 245, 249);
    public static readonly Color DisabledText = Color.FromArgb(148, 163, 184);
    public static readonly Color SelectionSurface = Color.FromArgb(224, 242, 241);

    public static readonly Color Primary = Color.FromArgb(15, 118, 110); // teal-700
    public static readonly Color PrimaryHover = Color.FromArgb(13, 148, 136); // teal-600
    public static readonly Color PrimaryPressed = Color.FromArgb(17, 94, 89); // teal-800
    public static readonly Color Focus = Color.FromArgb(13, 148, 136); // teal-600

    public static readonly Color Success = Color.FromArgb(5, 150, 105); // emerald-600
    public static readonly Color SuccessSurface = Color.FromArgb(236, 253, 245); // emerald-50
    public static readonly Color Info = Color.FromArgb(2, 132, 199); // sky-600
    public static readonly Color RecentlyActive = Color.Teal; // semantic teal status
    public static readonly Color InfoSurface = Color.FromArgb(240, 249, 255); // sky-50
    public static readonly Color Warning = Color.FromArgb(180, 83, 9); // amber-700
    public static readonly Color WarningSurface = Color.FromArgb(255, 251, 235); // amber-50
    public static readonly Color Danger = Color.FromArgb(185, 28, 28); // red-700
    public static readonly Color DangerHover = Color.FromArgb(220, 38, 38); // red-600
    public static readonly Color DangerPressed = Color.FromArgb(153, 27, 27); // red-800
    public static readonly Color DangerSurface = Color.FromArgb(254, 242, 242); // red-50
    public static readonly Color CompletedFilterAccent = Color.SeaGreen;

    public static readonly Font BodyFont = new("Segoe UI", 9f, FontStyle.Regular, GraphicsUnit.Point);
    public static readonly Font BodySemiboldFont = new("Segoe UI", 9f, FontStyle.Bold, GraphicsUnit.Point);
    public static readonly Font SmallFont = new("Segoe UI", 8f, FontStyle.Regular, GraphicsUnit.Point);
    public static readonly Font SmallSemiboldFont = new("Segoe UI", 8f, FontStyle.Bold, GraphicsUnit.Point);
    public static readonly Font TitleFont = new("Segoe UI", 10f, FontStyle.Bold, GraphicsUnit.Point);

    public const int Radius = 4;
    public const int Space1 = 4;
    public const int Space2 = 8;
    public const int Space3 = 12;
    public const int Space4 = 16;

    internal static GraphicsPath CreateRoundedRectangle(Rectangle bounds, int radius)
    {
        var path = new GraphicsPath();
        var diameter = radius * 2;
        path.AddArc(bounds.Left, bounds.Top, diameter, diameter, 180, 90);
        path.AddArc(bounds.Right - diameter, bounds.Top, diameter, diameter, 270, 90);
        path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(bounds.Left, bounds.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }
}
