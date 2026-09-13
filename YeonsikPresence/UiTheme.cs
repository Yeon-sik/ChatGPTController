using Microsoft.Win32;
using System.Drawing.Drawing2D;

namespace YeonsikPresence;

public enum ThemeMode
{
    Light,
    Dark,
    System
}

public enum UiSemanticAccent
{
    Unchanged,
    None,
    Primary,
    Info,
    Warning,
    Success,
    Danger,
    Muted,
    RecentlyActive,
    Completed
}

public enum UiSemanticTextRole
{
    Unchanged,
    Primary,
    Secondary,
    Muted,
    Success,
    Warning,
    Danger,
    Info
}

public enum UiInteractionState
{
    Normal,
    Hovered,
    Pressed
}

/// <summary>
/// Semantic palette values for one application appearance. Views consume the
/// semantic properties on UiTheme instead of selecting raw colors themselves.
/// </summary>
public sealed class UiPalette
{
    public required Color AppBackground { get; init; }
    public required Color WorkspaceBackground { get; init; }
    public required Color Surface { get; init; }
    public required Color SurfaceSubtle { get; init; }
    public required Color Border { get; init; }
    public required Color BorderStrong { get; init; }
    public required Color TextPrimary { get; init; }
    public required Color TextSecondary { get; init; }
    public required Color TextMuted { get; init; }
    public required Color TextOnAccent { get; init; }
    public required Color DisabledSurface { get; init; }
    public required Color DisabledText { get; init; }
    public required Color SelectionSurface { get; init; }
    public required Color Focus { get; init; }

    public required Color Primary { get; init; }
    public required Color PrimaryHover { get; init; }
    public required Color PrimaryPressed { get; init; }

    public required Color Success { get; init; }
    public required Color SuccessSurface { get; init; }
    public required Color SuccessAccent { get; init; }
    public required Color SuccessAccentHover { get; init; }
    public required Color SuccessAccentPressed { get; init; }
    public required Color Info { get; init; }
    public required Color InfoSurface { get; init; }
    public required Color InfoAccent { get; init; }
    public required Color InfoAccentHover { get; init; }
    public required Color InfoAccentPressed { get; init; }
    public required Color RecentlyActive { get; init; }
    public required Color Warning { get; init; }
    public required Color WarningSurface { get; init; }
    public required Color WarningAccent { get; init; }
    public required Color WarningAccentHover { get; init; }
    public required Color WarningAccentPressed { get; init; }
    public required Color Danger { get; init; }
    public required Color DangerSurface { get; init; }
    public required Color DangerAccent { get; init; }
    public required Color DangerAccentHover { get; init; }
    public required Color DangerAccentPressed { get; init; }
    public required Color MutedAccent { get; init; }
    public required Color MutedAccentHover { get; init; }
    public required Color MutedAccentPressed { get; init; }
    public required Color CompletedFilterAccent { get; init; }
    public required Color CompletedFilterAccentHover { get; init; }
    public required Color CompletedFilterAccentPressed { get; init; }

    public Color GetAccent(UiSemanticAccent accent, UiInteractionState state) =>
        accent switch
        {
            UiSemanticAccent.Primary => state switch
            {
                UiInteractionState.Hovered => PrimaryHover,
                UiInteractionState.Pressed => PrimaryPressed,
                _ => Primary
            },
            UiSemanticAccent.Info => state switch
            {
                UiInteractionState.Hovered => InfoAccentHover,
                UiInteractionState.Pressed => InfoAccentPressed,
                _ => InfoAccent
            },
            UiSemanticAccent.Warning => state switch
            {
                UiInteractionState.Hovered => WarningAccentHover,
                UiInteractionState.Pressed => WarningAccentPressed,
                _ => WarningAccent
            },
            UiSemanticAccent.Success => state switch
            {
                UiInteractionState.Hovered => SuccessAccentHover,
                UiInteractionState.Pressed => SuccessAccentPressed,
                _ => SuccessAccent
            },
            UiSemanticAccent.Danger => state switch
            {
                UiInteractionState.Hovered => DangerAccentHover,
                UiInteractionState.Pressed => DangerAccentPressed,
                _ => DangerAccent
            },
            UiSemanticAccent.Muted => state switch
            {
                UiInteractionState.Hovered => MutedAccentHover,
                UiInteractionState.Pressed => MutedAccentPressed,
                _ => MutedAccent
            },
            UiSemanticAccent.RecentlyActive => state switch
            {
                UiInteractionState.Hovered => SuccessAccentHover,
                UiInteractionState.Pressed => SuccessAccentPressed,
                _ => RecentlyActive
            },
            UiSemanticAccent.Completed => state switch
            {
                UiInteractionState.Hovered => CompletedFilterAccentHover,
                UiInteractionState.Pressed => CompletedFilterAccentPressed,
                _ => CompletedFilterAccent
            },
            _ => Surface
        };

    public static UiPalette Light { get; } = new()
    {
        AppBackground = Color.FromArgb(226, 232, 240),
        WorkspaceBackground = Color.FromArgb(241, 245, 249),
        Surface = Color.White,
        SurfaceSubtle = Color.FromArgb(248, 250, 252),
        Border = Color.FromArgb(226, 232, 240),
        BorderStrong = Color.FromArgb(203, 213, 225),
        TextPrimary = Color.FromArgb(15, 23, 42),
        TextSecondary = Color.FromArgb(71, 85, 105),
        TextMuted = Color.FromArgb(100, 116, 139),
        TextOnAccent = Color.White,
        DisabledSurface = Color.FromArgb(241, 245, 249),
        DisabledText = Color.FromArgb(148, 163, 184),
        SelectionSurface = Color.FromArgb(224, 242, 241),
        Focus = Color.FromArgb(13, 148, 136),
        Primary = Color.FromArgb(15, 118, 110),
        PrimaryHover = Color.FromArgb(13, 148, 136),
        PrimaryPressed = Color.FromArgb(17, 94, 89),
        Success = Color.FromArgb(5, 150, 105),
        SuccessSurface = Color.FromArgb(236, 253, 245),
        SuccessAccent = Color.FromArgb(5, 150, 105),
        SuccessAccentHover = Color.FromArgb(4, 120, 87),
        SuccessAccentPressed = Color.FromArgb(4, 100, 73),
        Info = Color.FromArgb(2, 132, 199),
        InfoSurface = Color.FromArgb(240, 249, 255),
        InfoAccent = Color.FromArgb(2, 132, 199),
        InfoAccentHover = Color.FromArgb(3, 105, 161),
        InfoAccentPressed = Color.FromArgb(7, 89, 133),
        RecentlyActive = Color.Teal,
        Warning = Color.FromArgb(180, 83, 9),
        WarningSurface = Color.FromArgb(255, 251, 235),
        WarningAccent = Color.FromArgb(180, 83, 9),
        WarningAccentHover = Color.FromArgb(146, 64, 14),
        WarningAccentPressed = Color.FromArgb(120, 53, 15),
        Danger = Color.FromArgb(185, 28, 28),
        DangerSurface = Color.FromArgb(254, 242, 242),
        DangerAccent = Color.FromArgb(185, 28, 28),
        DangerAccentHover = Color.FromArgb(220, 38, 38),
        DangerAccentPressed = Color.FromArgb(153, 27, 27),
        MutedAccent = Color.FromArgb(100, 116, 139),
        MutedAccentHover = Color.FromArgb(71, 85, 105),
        MutedAccentPressed = Color.FromArgb(51, 65, 85),
        CompletedFilterAccent = Color.SeaGreen,
        CompletedFilterAccentHover = Color.FromArgb(46, 139, 87),
        CompletedFilterAccentPressed = Color.FromArgb(35, 107, 66)
    };

    public static UiPalette Dark { get; } = new()
    {
        AppBackground = Color.FromArgb(0, 0, 0),
        WorkspaceBackground = Color.FromArgb(23, 23, 23),
        Surface = Color.FromArgb(10, 10, 10),
        SurfaceSubtle = Color.FromArgb(38, 38, 38),
        Border = Color.FromArgb(64, 64, 64),
        BorderStrong = Color.FromArgb(82, 82, 82),
        TextPrimary = Color.FromArgb(250, 250, 250),
        TextSecondary = Color.FromArgb(212, 212, 216),
        TextMuted = Color.FromArgb(161, 161, 170),
        TextOnAccent = Color.White,
        DisabledSurface = Color.FromArgb(38, 38, 38),
        DisabledText = Color.FromArgb(113, 113, 122),
        SelectionSurface = Color.FromArgb(19, 78, 74),
        Focus = Color.FromArgb(45, 212, 191),
        Primary = Color.FromArgb(15, 118, 110),
        PrimaryHover = Color.FromArgb(13, 148, 136),
        PrimaryPressed = Color.FromArgb(17, 94, 89),
        Success = Color.FromArgb(52, 211, 153),
        SuccessSurface = Color.FromArgb(6, 78, 59),
        SuccessAccent = Color.FromArgb(4, 120, 87),
        SuccessAccentHover = Color.FromArgb(5, 150, 105),
        SuccessAccentPressed = Color.FromArgb(6, 95, 70),
        Info = Color.FromArgb(56, 189, 248),
        InfoSurface = Color.FromArgb(7, 47, 73),
        InfoAccent = Color.FromArgb(3, 105, 161),
        InfoAccentHover = Color.FromArgb(2, 132, 199),
        InfoAccentPressed = Color.FromArgb(7, 89, 133),
        RecentlyActive = Color.FromArgb(45, 212, 191),
        Warning = Color.FromArgb(251, 191, 36),
        WarningSurface = Color.FromArgb(120, 53, 15),
        WarningAccent = Color.FromArgb(180, 83, 9),
        WarningAccentHover = Color.FromArgb(217, 119, 6),
        WarningAccentPressed = Color.FromArgb(146, 64, 14),
        Danger = Color.FromArgb(248, 113, 113),
        DangerSurface = Color.FromArgb(127, 29, 29),
        DangerAccent = Color.FromArgb(185, 28, 28),
        DangerAccentHover = Color.FromArgb(220, 38, 38),
        DangerAccentPressed = Color.FromArgb(153, 27, 27),
        MutedAccent = Color.FromArgb(82, 82, 91),
        MutedAccentHover = Color.FromArgb(113, 113, 122),
        MutedAccentPressed = Color.FromArgb(63, 63, 70),
        CompletedFilterAccent = Color.FromArgb(21, 128, 61),
        CompletedFilterAccentHover = Color.FromArgb(22, 163, 74),
        CompletedFilterAccentPressed = Color.FromArgb(21, 101, 52)
    };
}

public static class UiTheme
{
    private static ThemeMode _mode = ThemeMode.Light;
    private static UiPalette _currentPalette = UiPalette.Light;

    static UiTheme()
    {
        try
        {
            SystemEvents.UserPreferenceChanged += SystemEvents_UserPreferenceChanged;
        }
        catch
        {
            // System theme monitoring is best-effort. Explicit modes remain available.
        }
    }

    public static event EventHandler? ThemeChanged;

    public static ThemeMode Mode => _mode;
    public static UiPalette CurrentPalette => _currentPalette;
    public static bool IsDark => ReferenceEquals(_currentPalette, UiPalette.Dark);

    public static Color AppBackground => _currentPalette.AppBackground;
    public static Color WorkspaceBackground => _currentPalette.WorkspaceBackground;
    public static Color Surface => _currentPalette.Surface;
    public static Color SurfaceSubtle => _currentPalette.SurfaceSubtle;
    public static Color Border => _currentPalette.Border;
    public static Color BorderStrong => _currentPalette.BorderStrong;
    public static Color TextPrimary => _currentPalette.TextPrimary;
    public static Color TextSecondary => _currentPalette.TextSecondary;
    public static Color TextMuted => _currentPalette.TextMuted;
    public static Color DisabledSurface => _currentPalette.DisabledSurface;
    public static Color DisabledText => _currentPalette.DisabledText;
    public static Color SelectionSurface => _currentPalette.SelectionSurface;
    public static Color Primary => _currentPalette.Primary;
    public static Color PrimaryHover => _currentPalette.PrimaryHover;
    public static Color PrimaryPressed => _currentPalette.PrimaryPressed;
    public static Color Focus => _currentPalette.Focus;
    public static Color Success => _currentPalette.Success;
    public static Color SuccessSurface => _currentPalette.SuccessSurface;
    public static Color Info => _currentPalette.Info;
    public static Color RecentlyActive => _currentPalette.RecentlyActive;
    public static Color InfoSurface => _currentPalette.InfoSurface;
    public static Color Warning => _currentPalette.Warning;
    public static Color WarningSurface => _currentPalette.WarningSurface;
    public static Color Danger => _currentPalette.Danger;
    public static Color DangerHover => _currentPalette.DangerAccentHover;
    public static Color DangerPressed => _currentPalette.DangerAccentPressed;
    public static Color DangerSurface => _currentPalette.DangerSurface;
    public static Color CompletedFilterAccent => _currentPalette.CompletedFilterAccent;
    public static Color TextOnAccent => _currentPalette.TextOnAccent;

    public static Font BodyFont { get; } = new("Segoe UI", 9f, FontStyle.Regular, GraphicsUnit.Point);
    public static Font BodySemiboldFont { get; } = new("Segoe UI", 9f, FontStyle.Bold, GraphicsUnit.Point);
    public static Font SmallFont { get; } = new("Segoe UI", 8f, FontStyle.Regular, GraphicsUnit.Point);
    public static Font SmallSemiboldFont { get; } = new("Segoe UI", 8f, FontStyle.Bold, GraphicsUnit.Point);
    public static Font TitleFont { get; } = new("Segoe UI", 10f, FontStyle.Bold, GraphicsUnit.Point);

    public const int Radius = 4;
    public const int Space1 = 4;
    public const int Space2 = 8;
    public const int Space3 = 12;
    public const int Space4 = 16;

    public static void Apply(ThemeMode mode)
    {
        var palette = ResolvePalette(mode);
        var changed = _mode != mode || !ReferenceEquals(_currentPalette, palette);
        _mode = mode;
        _currentPalette = palette;
        if (changed)
        {
            ThemeChanged?.Invoke(null, EventArgs.Empty);
        }
    }

    public static ThemeMode ParseThemeMode(string? value) =>
        Enum.TryParse<ThemeMode>(value, true, out var mode) ? mode : ThemeMode.Light;

    public static string GetThemeModeLabel(ThemeMode mode) => mode switch
    {
        ThemeMode.Dark => "Dark",
        ThemeMode.System => "System",
        _ => "Light"
    };

    private static UiPalette ResolvePalette(ThemeMode mode) =>
        mode == ThemeMode.Dark || mode == ThemeMode.System && IsSystemDarkMode()
            ? UiPalette.Dark
            : UiPalette.Light;

    private static bool IsSystemDarkMode()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int lightTheme && lightTheme == 0;
        }
        catch
        {
            return false;
        }
    }

    private static void SystemEvents_UserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        if (_mode == ThemeMode.System)
        {
            Apply(ThemeMode.System);
        }
    }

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
