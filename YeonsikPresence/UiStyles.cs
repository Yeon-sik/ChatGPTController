using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace YeonsikPresence;

public enum UiButtonStyle
{
    Primary,
    Secondary,
    Danger,
    Ghost
}

/// <summary>
/// Idempotent WinForms styling layer. Each interaction handler is registered
/// once and resolves colors from the current semantic palette at paint time.
/// </summary>
public static class UiStyles
{
    private sealed class ButtonState
    {
        public UiButtonStyle Style { get; set; }
        public UiSemanticAccent Accent { get; set; }
        public bool Hovered { get; set; }
        public bool Pressed { get; set; }
    }

    private sealed class InputState
    {
        public bool Registered { get; set; }
    }

    private sealed class TabState
    {
        public int HoveredIndex { get; set; } = -1;
    }

    private sealed class LabelState
    {
        public UiSemanticTextRole Role { get; set; } = UiSemanticTextRole.Primary;
        public bool UseSemanticSurface { get; set; }
    }

    private static readonly ConditionalWeakTable<Button, ButtonState> ButtonStates = new();
    private static readonly ConditionalWeakTable<TextBox, InputState> InputStates = new();
    private static readonly ConditionalWeakTable<TabControl, TabState> TabStates = new();
    private static readonly ConditionalWeakTable<Label, LabelState> LabelStates = new();
    private static readonly ConditionalWeakTable<ContextMenuStrip, object> ContextMenuStates = new();
    private static readonly ConditionalWeakTable<Control, object> CardStates = new();
    private static readonly ConditionalWeakTable<Control, object> ThemeRootStates = new();
    private static readonly List<WeakReference<Control>> ThemeRoots = [];
    private static readonly List<WeakReference<ContextMenuStrip>> ContextMenus = [];
    private static readonly object ThemeRootGate = new();
    private static readonly object ContextMenuGate = new();

    private const int DwmwaUseImmersiveDarkMode = 20;

    static UiStyles()
    {
        UiTheme.ThemeChanged += UiTheme_ThemeChanged;
    }

    public static void RegisterThemeRoot(Control root)
    {
        ArgumentNullException.ThrowIfNull(root);
        if (ThemeRootStates.TryGetValue(root, out _))
        {
            return;
        }

        ThemeRootStates.Add(root, new object());
        lock (ThemeRootGate)
        {
            ThemeRoots.Add(new WeakReference<Control>(root));
        }

        if (root is Form form)
        {
            form.HandleCreated += (_, _) => ApplyTitleBar(form);
            ApplyTitleBar(form);
        }
    }

    public static void ApplyForm(Form form)
    {
        RegisterThemeRoot(form);
        form.BackColor = UiTheme.AppBackground;
        form.ForeColor = UiTheme.TextPrimary;
        form.Font = UiTheme.BodyFont;
        ApplyTitleBar(form);
    }

    public static void ApplyCardSurface(Control control)
    {
        CardStates.GetValue(control, static item =>
        {
            item.Paint += CardSurface_Paint;
            return new object();
        });
        control.BackColor = UiTheme.Surface;
        control.ForeColor = UiTheme.TextPrimary;
    }

    public static void ApplyLabel(
        Label label,
        UiSemanticTextRole role = UiSemanticTextRole.Unchanged,
        bool useSemanticSurface = false)
    {
        var state = LabelStates.GetValue(label, static _ => new LabelState());
        if (role != UiSemanticTextRole.Unchanged)
        {
            state.Role = role;
        }

        label.ForeColor = ResolveTextColor(state.Role);
        if (useSemanticSurface)
        {
            state.UseSemanticSurface = true;
        }

        if (state.UseSemanticSurface)
        {
            label.BackColor = ResolveSemanticSurface(state.Role);
        }
    }

    public static void ApplyContextMenu(ContextMenuStrip menu)
    {
        ArgumentNullException.ThrowIfNull(menu);
        if (!ContextMenuStates.TryGetValue(menu, out _))
        {
            ContextMenuStates.Add(menu, new object());
            lock (ContextMenuGate)
            {
                ContextMenus.Add(new WeakReference<ContextMenuStrip>(menu));
            }
        }

        menu.Renderer = new ToolStripProfessionalRenderer(new UiProfessionalColorTable());
        menu.BackColor = UiTheme.Surface;
        menu.ForeColor = UiTheme.TextPrimary;
        menu.ShowImageMargin = false;
        foreach (ToolStripItem item in menu.Items)
        {
            ApplyToolStripItem(item);
        }
    }

    public static void ApplyControlTree(Control root, bool parentIsCard = false)
    {
        RegisterThemeRoot(root);
        ApplyControlTreeCore(root, parentIsCard);
    }

    public static void ApplyButton(
        Button button,
        UiButtonStyle style = UiButtonStyle.Secondary,
        UiSemanticAccent accent = UiSemanticAccent.Unchanged)
    {
        button.Font = UiTheme.SmallSemiboldFont;
        button.AutoSize = true;
        button.UseVisualStyleBackColor = false;
        button.FlatStyle = FlatStyle.Flat;
        button.FlatAppearance.BorderSize = 1;

        var state = ButtonStates.GetValue(button, static item =>
        {
            var created = new ButtonState { Accent = UiSemanticAccent.None };
            item.MouseEnter += (_, _) =>
            {
                created.Hovered = true;
                ApplyButtonVisual(item, created);
            };
            item.MouseLeave += (_, _) =>
            {
                created.Hovered = false;
                created.Pressed = false;
                ApplyButtonVisual(item, created);
            };
            item.MouseDown += (_, _) =>
            {
                created.Pressed = true;
                ApplyButtonVisual(item, created);
            };
            item.MouseUp += (_, _) =>
            {
                created.Pressed = false;
                ApplyButtonVisual(item, created);
            };
            item.EnabledChanged += (_, _) => ApplyButtonVisual(item, created);
            item.Enter += (_, _) => ApplyButtonVisual(item, created);
            item.Leave += (_, _) => ApplyButtonVisual(item, created);
            return created;
        });

        state.Style = style;
        if (accent != UiSemanticAccent.Unchanged)
        {
            state.Accent = accent;
        }

        ApplyButtonVisual(button, state);
    }

    public static void ApplyInput(TextBox textBox)
    {
        textBox.BorderStyle = BorderStyle.FixedSingle;
        textBox.Font = UiTheme.BodyFont;
        var state = InputStates.GetValue(textBox, static item =>
        {
            item.Enter += Input_Enter;
            item.Leave += Input_Leave;
            return new InputState { Registered = true };
        });
        _ = state.Registered;
        ApplyInputVisual(textBox);
    }

    public static void ApplyComboBox(ComboBox comboBox)
    {
        comboBox.Font = UiTheme.BodyFont;
        comboBox.ForeColor = UiTheme.TextPrimary;
        comboBox.BackColor = UiTheme.Surface;
        comboBox.FlatStyle = FlatStyle.Standard;
    }

    public static void ApplyGrid(DataGridView grid)
    {
        grid.BackgroundColor = UiTheme.Surface;
        grid.BorderStyle = BorderStyle.None;
        grid.GridColor = UiTheme.Border;
        grid.EnableHeadersVisualStyles = false;
        grid.ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = UiTheme.WorkspaceBackground,
            ForeColor = UiTheme.TextSecondary,
            SelectionBackColor = UiTheme.WorkspaceBackground,
            SelectionForeColor = UiTheme.TextSecondary,
            Font = UiTheme.SmallSemiboldFont,
            Padding = new Padding(UiTheme.Space1, 0, UiTheme.Space1, 0)
        };
        grid.DefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = UiTheme.Surface,
            ForeColor = UiTheme.TextPrimary,
            SelectionBackColor = UiTheme.SelectionSurface,
            SelectionForeColor = UiTheme.TextPrimary,
            Font = UiTheme.SmallFont,
            Padding = new Padding(UiTheme.Space1, 0, UiTheme.Space1, 0)
        };
        grid.RowHeadersVisible = false;
        grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single;
        grid.ColumnHeadersHeight = 28;
        grid.RowTemplate.Height = 26;
    }

    public static void ApplySegmentedTabs(TabControl tabs)
    {
        tabs.DrawMode = TabDrawMode.OwnerDrawFixed;
        tabs.SizeMode = TabSizeMode.Fixed;
        tabs.ItemSize = new Size(180, 36);
        tabs.Padding = new Point(10, 4);
        tabs.BackColor = UiTheme.WorkspaceBackground;
        tabs.ForeColor = UiTheme.TextSecondary;

        var state = TabStates.GetValue(tabs, static item =>
        {
            var created = new TabState();
            item.DrawItem += (_, e) => DrawTab(item, created, e);
            item.MouseMove += (_, e) =>
            {
                var index = -1;
                for (var i = 0; i < item.TabCount; i++)
                {
                    if (item.GetTabRect(i).Contains(e.Location))
                    {
                        index = i;
                        break;
                    }
                }

                if (index != created.HoveredIndex)
                {
                    created.HoveredIndex = index;
                    item.Invalidate();
                }
            };
            item.MouseLeave += (_, _) =>
            {
                created.HoveredIndex = -1;
                item.Invalidate();
            };
            item.SelectedIndexChanged += (_, _) => item.Invalidate();
            item.Enter += (_, _) => item.Invalidate();
            item.Leave += (_, _) => item.Invalidate();
            return created;
        });
        _ = state.HoveredIndex;
        tabs.Invalidate();
    }

    private static void ApplyControlTreeCore(Control root, bool parentIsCard)
    {
        var isCardSurface = parentIsCard || root is UiCardGroupBox || root is UiCardPanel;
        ApplyControl(root, isCardSurface);
        foreach (Control child in root.Controls)
        {
            ApplyControlTreeCore(child, isCardSurface);
        }
    }

    private static void ApplyControl(Control control, bool isCardSurface)
    {
        if (control is not Label)
        {
            control.Font = UiTheme.BodyFont;
        }

        if (CardStates.TryGetValue(control, out _))
        {
            ApplyCardSurface(control);
        }

        switch (control)
        {
            case UiCardGroupBox card:
                card.BackColor = UiTheme.Surface;
                card.ForeColor = UiTheme.TextPrimary;
                card.Font = UiTheme.BodySemiboldFont;
                break;
            case UiCardPanel cardPanel:
                cardPanel.BackColor = UiTheme.Surface;
                cardPanel.ForeColor = UiTheme.TextPrimary;
                break;
            case Form form:
                ApplyForm(form);
                break;
            case TabPage tabPage:
                tabPage.BackColor = UiTheme.WorkspaceBackground;
                break;
            case TabControl tabs:
                ApplySegmentedTabs(tabs);
                break;
            case DataGridView grid:
                ApplyGrid(grid);
                break;
            case TextBox textBox:
                ApplyInput(textBox);
                break;
            case ComboBox comboBox:
                ApplyComboBox(comboBox);
                break;
            case UiProgressBar progressBar:
                ApplyProgressBar(progressBar);
                break;
            case CheckBox checkBox:
                checkBox.ForeColor = UiTheme.TextPrimary;
                break;
            case Button button:
                if (ButtonStates.TryGetValue(button, out var buttonState))
                {
                    ApplyButton(button, buttonState.Style, buttonState.Accent);
                }
                else
                {
                    ApplyButton(button);
                }
                break;
            case Label label:
                if (LabelStates.TryGetValue(label, out var labelState))
                {
                    ApplyLabel(label, labelState.Role);
                }
                else
                {
                    ApplyLabel(label, UiSemanticTextRole.Primary);
                }
                break;
            case Panel or TableLayoutPanel or FlowLayoutPanel:
                if (!CardStates.TryGetValue(control, out _))
                {
                    control.BackColor = isCardSurface
                        ? UiTheme.Surface
                        : UiTheme.WorkspaceBackground;
                }
                break;
            default:
                control.ForeColor = UiTheme.TextPrimary;
                break;
        }
    }

    private static Color ResolveTextColor(UiSemanticTextRole role) => role switch
    {
        UiSemanticTextRole.Secondary => UiTheme.TextSecondary,
        UiSemanticTextRole.Muted => UiTheme.TextMuted,
        UiSemanticTextRole.Success => UiTheme.Success,
        UiSemanticTextRole.Warning => UiTheme.Warning,
        UiSemanticTextRole.Danger => UiTheme.Danger,
        UiSemanticTextRole.Info => UiTheme.Info,
        _ => UiTheme.TextPrimary
    };

    private static Color ResolveSemanticSurface(UiSemanticTextRole role) => role switch
    {
        UiSemanticTextRole.Success => UiTheme.SuccessSurface,
        UiSemanticTextRole.Warning => UiTheme.WarningSurface,
        UiSemanticTextRole.Danger => UiTheme.DangerSurface,
        UiSemanticTextRole.Info => UiTheme.InfoSurface,
        _ => UiTheme.SurfaceSubtle
    };

    private static void ApplyToolStripItem(ToolStripItem item)
    {
        item.ForeColor = UiTheme.TextPrimary;
        item.BackColor = UiTheme.Surface;
        if (item is ToolStripDropDownItem dropDownItem)
        {
            foreach (ToolStripItem child in dropDownItem.DropDownItems)
            {
                ApplyToolStripItem(child);
            }
        }
    }

    public static void ApplyProgressBar(UiProgressBar progressBar)
    {
        progressBar.BackColor = UiTheme.SurfaceSubtle;
        progressBar.ForeColor = UiTheme.Primary;
        progressBar.Invalidate();
    }

    private static void ApplyButtonVisual(Button button, ButtonState state)
    {
        var interaction = state.Pressed
            ? UiInteractionState.Pressed
            : state.Hovered
                ? UiInteractionState.Hovered
                : UiInteractionState.Normal;
        var hasAccent = state.Accent is not UiSemanticAccent.Unchanged and not UiSemanticAccent.None;
        var background = hasAccent
            ? UiTheme.CurrentPalette.GetAccent(state.Accent, interaction)
            : state.Style switch
            {
                UiButtonStyle.Primary => UiTheme.CurrentPalette.GetAccent(UiSemanticAccent.Primary, interaction),
                UiButtonStyle.Danger => UiTheme.CurrentPalette.GetAccent(UiSemanticAccent.Danger, interaction),
                UiButtonStyle.Ghost when state.Hovered => UiTheme.SurfaceSubtle,
                UiButtonStyle.Ghost when state.Pressed => UiTheme.WorkspaceBackground,
                _ => UiTheme.Surface
            };
        var foreground = state.Style is UiButtonStyle.Primary or UiButtonStyle.Danger || hasAccent
            ? UiTheme.TextOnAccent
            : state.Style == UiButtonStyle.Ghost
                ? UiTheme.TextSecondary
                : UiTheme.TextPrimary;
        var border = hasAccent
            ? background
            : state.Style switch
            {
                UiButtonStyle.Primary => UiTheme.Primary,
                UiButtonStyle.Danger => UiTheme.Danger,
                UiButtonStyle.Ghost => UiTheme.Border,
                _ => UiTheme.BorderStrong
            };

        if (!button.Enabled)
        {
            background = UiTheme.DisabledSurface;
            foreground = UiTheme.DisabledText;
            border = UiTheme.Border;
        }

        button.BackColor = background;
        button.ForeColor = foreground;
        button.FlatAppearance.MouseOverBackColor = button.Enabled
            ? (hasAccent
                ? UiTheme.CurrentPalette.GetAccent(state.Accent, UiInteractionState.Hovered)
                : background)
            : UiTheme.DisabledSurface;
        button.FlatAppearance.MouseDownBackColor = button.Enabled
            ? (hasAccent
                ? UiTheme.CurrentPalette.GetAccent(state.Accent, UiInteractionState.Pressed)
                : background)
            : UiTheme.DisabledSurface;
        button.FlatAppearance.BorderColor = button.Focused && !hasAccent
            ? UiTheme.Focus
            : border;
        button.FlatAppearance.BorderSize = hasAccent || button.Focused ? 2 : 1;
        button.Invalidate();
    }

    private static void ApplyInputVisual(TextBox textBox)
    {
        textBox.BackColor = !textBox.Enabled
            ? UiTheme.DisabledSurface
            : textBox.Focused
                ? UiTheme.SelectionSurface
                : UiTheme.Surface;
        textBox.ForeColor = textBox.Enabled ? UiTheme.TextPrimary : UiTheme.DisabledText;
    }

    private static void Input_Enter(object? sender, EventArgs e)
    {
        if (sender is TextBox textBox)
        {
            ApplyInputVisual(textBox);
        }
    }

    private static void Input_Leave(object? sender, EventArgs e)
    {
        if (sender is TextBox textBox)
        {
            ApplyInputVisual(textBox);
        }
    }

    private static void DrawTab(TabControl tabs, TabState state, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= tabs.TabPages.Count)
        {
            return;
        }

        var selected = e.Index == tabs.SelectedIndex;
        var hovered = e.Index == state.HoveredIndex;
        var bounds = e.Bounds;
        bounds.Inflate(-2, -2);
        var fill = selected
            ? UiTheme.Surface
            : hovered
                ? UiTheme.SurfaceSubtle
                : UiTheme.WorkspaceBackground;
        var text = selected ? UiTheme.TextPrimary : UiTheme.TextSecondary;
        using var fillBrush = new SolidBrush(fill);
        using var borderPen = new Pen(selected ? UiTheme.BorderStrong : UiTheme.Border);
        using var path = UiTheme.CreateRoundedRectangle(bounds, UiTheme.Radius);
        e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        e.Graphics.FillPath(fillBrush, path);
        e.Graphics.DrawPath(borderPen, path);

        if (selected && tabs.Focused)
        {
            using var focusPen = new Pen(UiTheme.Focus, 2f);
            var focusBounds = bounds;
            focusBounds.Inflate(-2, -2);
            using var focusPath = UiTheme.CreateRoundedRectangle(focusBounds, UiTheme.Radius);
            e.Graphics.DrawPath(focusPen, focusPath);
        }

        TextRenderer.DrawText(
            e.Graphics,
            tabs.TabPages[e.Index].Text,
            UiTheme.BodySemiboldFont,
            bounds,
            text,
            TextFormatFlags.HorizontalCenter |
            TextFormatFlags.VerticalCenter |
            TextFormatFlags.EndEllipsis);
    }

    private static void CardSurface_Paint(object? sender, PaintEventArgs e)
    {
        if (sender is not Control control)
        {
            return;
        }

        using var pen = new Pen(UiTheme.BorderStrong);
        var bounds = new Rectangle(
            0,
            0,
            Math.Max(1, control.Width - 1),
            Math.Max(1, control.Height - 1));
        using var path = UiTheme.CreateRoundedRectangle(bounds, UiTheme.Radius);
        e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        e.Graphics.DrawPath(pen, path);
    }

    private static void UiTheme_ThemeChanged(object? sender, EventArgs e)
    {
        List<WeakReference<ContextMenuStrip>> menus;
        lock (ContextMenuGate)
        {
            menus = ContextMenus.ToList();
        }

        foreach (var weakMenu in menus)
        {
            if (weakMenu.TryGetTarget(out var menu) && !menu.IsDisposed)
            {
                try
                {
                    if (menu.InvokeRequired && menu.IsHandleCreated)
                    {
                        menu.BeginInvoke(() => ApplyContextMenu(menu));
                    }
                    else
                    {
                        ApplyContextMenu(menu);
                    }
                }
                catch (InvalidOperationException)
                {
                    // A tray menu may be disposed while the system theme changes.
                }
            }
        }

        List<WeakReference<Control>> roots;
        lock (ThemeRootGate)
        {
            roots = ThemeRoots.ToList();
        }

        foreach (var weakRoot in roots)
        {
            if (!weakRoot.TryGetTarget(out var root) || root.IsDisposed)
            {
                continue;
            }

            try
            {
                if (root.InvokeRequired)
                {
                    root.BeginInvoke(() => ApplyControlTree(root));
                }
                else
                {
                    ApplyControlTree(root);
                }
            }
            catch (InvalidOperationException)
            {
                // A form may be closing while the system theme changes.
            }
        }
    }

    private static void ApplyTitleBar(Form form)
    {
        if (!form.IsHandleCreated)
        {
            return;
        }

        try
        {
            var useDarkMode = UiTheme.IsDark ? 1 : 0;
            _ = DwmSetWindowAttribute(
                form.Handle,
                DwmwaUseImmersiveDarkMode,
                ref useDarkMode,
                sizeof(int));
        }
        catch (DllNotFoundException)
        {
            // DWM is not available on every Windows-compatible runtime.
        }
        catch (EntryPointNotFoundException)
        {
            // Older Windows builds may not expose this attribute.
        }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(
        IntPtr hwnd,
        int attribute,
        ref int value,
        int valueSize);
}

internal sealed class UiProfessionalColorTable : ProfessionalColorTable
{
    public override Color MenuBorder => UiTheme.BorderStrong;
    public override Color MenuItemBorder => UiTheme.BorderStrong;
    public override Color MenuItemSelected => UiTheme.SelectionSurface;
    public override Color MenuItemSelectedGradientBegin => UiTheme.SelectionSurface;
    public override Color MenuItemSelectedGradientEnd => UiTheme.SelectionSurface;
    public override Color ToolStripDropDownBackground => UiTheme.Surface;
    public override Color ImageMarginGradientBegin => UiTheme.Surface;
    public override Color ImageMarginGradientMiddle => UiTheme.Surface;
    public override Color ImageMarginGradientEnd => UiTheme.Surface;
    public override Color SeparatorDark => UiTheme.Border;
    public override Color SeparatorLight => UiTheme.Surface;
}

public sealed class UiTabControl : TabControl
{
    private const int WmEraseBackground = 0x0014;

    protected override void WndProc(ref Message message)
    {
        if (message.Msg == WmEraseBackground && IsHandleCreated)
        {
            using var graphics = Graphics.FromHdc(message.WParam);
            graphics.Clear(UiTheme.WorkspaceBackground);
            message.Result = (IntPtr)1;
            return;
        }

        base.WndProc(ref message);
    }
}

public sealed class UiProgressBar : ProgressBar
{
    private const int WmPaint = 0x000F;

    public UiProgressBar()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Style = ProgressBarStyle.Continuous;
        Height = 16;
        TabStop = false;
    }

    protected override void WndProc(ref Message message)
    {
        base.WndProc(ref message);
        if (message.Msg == WmPaint && IsHandleCreated)
        {
            using var graphics = Graphics.FromHwnd(Handle);
            DrawProgressBar(graphics);
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        DrawProgressBar(e.Graphics);
    }

    private void DrawProgressBar(Graphics graphics)
    {
        var bounds = new Rectangle(0, 0, Math.Max(1, Width - 1), Math.Max(1, Height - 1));
        using var trackBrush = new SolidBrush(Enabled ? UiTheme.SurfaceSubtle : UiTheme.DisabledSurface);
        using var borderPen = new Pen(UiTheme.Border);
        using var trackPath = UiTheme.CreateRoundedRectangle(bounds, 3);
        graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        graphics.FillPath(trackBrush, trackPath);
        graphics.DrawPath(borderPen, trackPath);

        var range = Maximum - Minimum;
        if (!Enabled || range <= 0 || Value <= Minimum)
        {
            return;
        }

        var width = Math.Max(1, (int)Math.Round((bounds.Width - 2) *
            ((Value - Minimum) / (double)range)));
        var fillBounds = new Rectangle(bounds.Left + 1, bounds.Top + 1,
            Math.Min(width, bounds.Width - 2), Math.Max(1, bounds.Height - 2));
        using var fillBrush = new SolidBrush(ForeColor);
        using var fillPath = UiTheme.CreateRoundedRectangle(fillBounds, 2);
        graphics.FillPath(fillBrush, fillPath);
    }
}

public class UiCardPanel : Panel
{
    public UiCardPanel()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer, true);
        BackColor = UiTheme.Surface;
        BorderStyle = BorderStyle.None;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using var path = UiTheme.CreateRoundedRectangle(
            new Rectangle(0, 0, Math.Max(1, Width - 1), Math.Max(1, Height - 1)),
            UiTheme.Radius);
        using var pen = new Pen(UiTheme.BorderStrong);
        e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        e.Graphics.DrawPath(pen, path);
    }
}

public class UiCardGroupBox : GroupBox
{
    public UiCardGroupBox()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer, true);
        BackColor = UiTheme.Surface;
        ForeColor = UiTheme.TextPrimary;
        Font = UiTheme.BodySemiboldFont;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(BackColor);
        e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        var borderBounds = new Rectangle(0, 4, Math.Max(1, Width - 1), Math.Max(1, Height - 5));
        using var path = UiTheme.CreateRoundedRectangle(borderBounds, UiTheme.Radius);
        using var pen = new Pen(UiTheme.BorderStrong);
        e.Graphics.DrawPath(pen, path);

        if (!string.IsNullOrWhiteSpace(Text))
        {
            var titleSize = TextRenderer.MeasureText(Text, Font);
            var titleBounds = new Rectangle(10, 0, titleSize.Width + 8, titleSize.Height);
            using var brush = new SolidBrush(BackColor);
            e.Graphics.FillRectangle(brush, titleBounds);
            TextRenderer.DrawText(e.Graphics, Text, Font, titleBounds,
                ForeColor, TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
        }
    }
}
