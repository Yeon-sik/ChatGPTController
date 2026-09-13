using System.Runtime.CompilerServices;

namespace YeonsikPresence;

public enum UiButtonStyle
{
    Primary,
    Secondary,
    Danger,
    Ghost
}

/// <summary>
/// Small WinForms styling layer. It owns control defaults and interaction
/// states so individual screens only select semantic roles.
/// </summary>
public static class UiStyles
{
    private sealed class ButtonState
    {
        public UiButtonStyle Style { get; set; }
        public bool Hovered { get; set; }
        public bool Pressed { get; set; }
    }

    private static readonly ConditionalWeakTable<Button, ButtonState> ButtonStates = new();

    public static void ApplyForm(Form form)
    {
        form.BackColor = UiTheme.AppBackground;
        form.ForeColor = UiTheme.TextPrimary;
        form.Font = UiTheme.BodyFont;
    }

    public static void ApplyCardSurface(Control control)
    {
        control.BackColor = UiTheme.Surface;
        control.ForeColor = UiTheme.TextPrimary;
        control.Paint += (_, e) =>
        {
            using var pen = new Pen(UiTheme.BorderStrong);
            var bounds = new Rectangle(0, 0, Math.Max(1, control.Width - 1), Math.Max(1, control.Height - 1));
            using var path = UiTheme.CreateRoundedRectangle(bounds, UiTheme.Radius);
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            e.Graphics.DrawPath(pen, path);
        };
    }

    public static void ApplyControlTree(Control root, bool parentIsCard = false)
    {
        var isCardSurface = parentIsCard || root is UiCardGroupBox || root is UiCardPanel;
        ApplyControl(root, isCardSurface);
        foreach (Control child in root.Controls)
        {
            ApplyControlTree(child, isCardSurface);
        }
    }

    public static void ApplyButton(Button button, UiButtonStyle style = UiButtonStyle.Secondary)
    {
        button.Font = UiTheme.SmallSemiboldFont;
        button.AutoSize = true;
        button.UseVisualStyleBackColor = false;
        button.FlatStyle = FlatStyle.Flat;
        button.FlatAppearance.BorderSize = 1;
        button.FlatAppearance.MouseOverBackColor = UiTheme.Surface;
        button.FlatAppearance.MouseDownBackColor = UiTheme.Surface;

        var state = ButtonStates.GetValue(button, static item =>
        {
            var created = new ButtonState();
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
        ApplyButtonVisual(button, state);
    }

    public static void ApplyInput(TextBox textBox)
    {
        textBox.BackColor = UiTheme.Surface;
        textBox.ForeColor = UiTheme.TextPrimary;
        textBox.BorderStyle = BorderStyle.FixedSingle;
        textBox.Font = UiTheme.BodyFont;
        textBox.Enter += (_, _) =>
        {
            if (textBox.Enabled)
            {
                textBox.BackColor = UiTheme.SelectionSurface;
            }
        };
        textBox.Leave += (_, _) => textBox.BackColor = UiTheme.Surface;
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

        var hoveredIndex = -1;
        tabs.DrawItem += (_, e) =>
        {
            if (e.Index < 0 || e.Index >= tabs.TabPages.Count)
            {
                return;
            }

            var selected = e.Index == tabs.SelectedIndex;
            var hovered = e.Index == hoveredIndex;
            var bounds = e.Bounds;
            bounds.Inflate(-2, -2);
            var fill = selected ? UiTheme.Surface : hovered ? UiTheme.SurfaceSubtle : UiTheme.WorkspaceBackground;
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

            TextRenderer.DrawText(e.Graphics, tabs.TabPages[e.Index].Text, UiTheme.BodySemiboldFont,
                bounds, text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        };
        tabs.MouseMove += (_, e) =>
        {
            var index = -1;
            for (var i = 0; i < tabs.TabCount; i++)
            {
                if (tabs.GetTabRect(i).Contains(e.Location))
                {
                    index = i;
                    break;
                }
            }

            if (index != hoveredIndex)
            {
                hoveredIndex = index;
                tabs.Invalidate();
            }
        };
        tabs.MouseLeave += (_, _) =>
        {
            hoveredIndex = -1;
            tabs.Invalidate();
        };
        tabs.SelectedIndexChanged += (_, _) => tabs.Invalidate();
        tabs.Enter += (_, _) => tabs.Invalidate();
        tabs.Leave += (_, _) => tabs.Invalidate();
    }

    private static void ApplyControl(Control control, bool isCardSurface)
    {
        control.Font = UiTheme.BodyFont;
        control.ForeColor = UiTheme.TextPrimary;

        switch (control)
        {
            case UiCardGroupBox card:
                card.BackColor = UiTheme.Surface;
                card.ForeColor = UiTheme.TextPrimary;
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
            case Button button:
                ApplyButton(button);
                break;
            case Label label:
                label.ForeColor = UiTheme.TextPrimary;
                break;
            case Panel or TableLayoutPanel or FlowLayoutPanel:
                control.BackColor = isCardSurface ? UiTheme.Surface : UiTheme.WorkspaceBackground;
                break;
        }
    }

    private static void ApplyButtonVisual(Button button, ButtonState state)
    {
        var (background, foreground, border) = state.Style switch
        {
            UiButtonStyle.Primary => (UiTheme.Primary, Color.White, UiTheme.Primary),
            UiButtonStyle.Danger => (UiTheme.Danger, Color.White, UiTheme.Danger),
            UiButtonStyle.Ghost => (Color.Transparent, UiTheme.TextSecondary, UiTheme.Border),
            _ => (UiTheme.Surface, UiTheme.TextPrimary, UiTheme.BorderStrong)
        };

        if (!button.Enabled)
        {
            button.BackColor = UiTheme.DisabledSurface;
            button.ForeColor = UiTheme.DisabledText;
            button.FlatAppearance.BorderColor = UiTheme.Border;
            button.FlatAppearance.BorderSize = 1;
            return;
        }

        if (state.Pressed)
        {
            background = state.Style switch
            {
                UiButtonStyle.Primary => UiTheme.PrimaryPressed,
                UiButtonStyle.Danger => UiTheme.DangerPressed,
                UiButtonStyle.Ghost => UiTheme.WorkspaceBackground,
                _ => UiTheme.WorkspaceBackground
            };
        }
        else if (state.Hovered)
        {
            background = state.Style switch
            {
                UiButtonStyle.Primary => UiTheme.PrimaryHover,
                UiButtonStyle.Danger => UiTheme.DangerHover,
                UiButtonStyle.Ghost => UiTheme.SurfaceSubtle,
                _ => UiTheme.SurfaceSubtle
            };
        }

        button.BackColor = background;
        button.ForeColor = foreground;
        button.FlatAppearance.BorderColor = button.Focused ? UiTheme.Focus : border;
        button.FlatAppearance.BorderSize = button.Focused ? 2 : 1;
        button.Invalidate();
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
