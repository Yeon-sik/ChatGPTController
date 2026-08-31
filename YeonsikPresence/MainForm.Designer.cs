#nullable enable
namespace YeonsikPresence;

partial class MainForm
{
    private System.ComponentModel.IContainer? components;
    private NotifyIcon notifyIcon = null!;
    private System.Windows.Forms.Timer elapsedTimer = null!;
    private System.Windows.Forms.Timer retryTimer = null!;
    private TabControl mainTabs = null!;
    private TabPage controlTowerTabPage = null!;
    private TabPage accountFleetTabPage = null!;
    private TabPage discordTabPage = null!;

    private Label statusValueLabel = null!;
    private Label applicationIdValueLabel = null!;
    private Label detailsValueLabel = null!;
    private Label stateValueLabel = null!;
    private Label assetsValueLabel = null!;
    private Label timerValueLabel = null!;
    private Label elapsedValueLabel = null!;

    private void InitializeComponent()
    {
        components = new System.ComponentModel.Container();

        mainTabs = new TabControl { Dock = DockStyle.Fill };
        controlTowerTabPage = new TabPage("작업 관제탑")
        {
            Padding = new Padding(3),
            UseVisualStyleBackColor = true
        };
        accountFleetTabPage = new TabPage("계정 Fleet")
        {
            Padding = new Padding(3),
            UseVisualStyleBackColor = true
        };
        discordTabPage = new TabPage("디스코드 송신")
        {
            Padding = new Padding(3),
            UseVisualStyleBackColor = true
        };
        mainTabs.TabPages.AddRange([
            controlTowerTabPage,
            accountFleetTabPage,
            discordTabPage
        ]);
        mainTabs.SelectedIndex = 0;

        var table = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(18),
            ColumnCount = 2,
            AutoSize = true
        };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 38));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 62));

        AddRow(table, "Connection status", out statusValueLabel);
        AddRow(table, "Discord Application ID", out applicationIdValueLabel);
        AddRow(table, "Details", out detailsValueLabel);
        AddRow(table, "State", out stateValueLabel);
        AddRow(table, "Image keys", out assetsValueLabel);
        AddRow(table, "Elapsed timer", out timerValueLabel);
        AddRow(table, "Current session elapsed", out elapsedValueLabel);

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            FlowDirection = FlowDirection.RightToLeft,
            Padding = new Padding(0, 12, 0, 0)
        };

        var minimize = new Button { Text = "최소 모드", AutoSize = true };
        minimize.Click += MinimizeButton_Click;
        var settings = new Button { Text = "Settings", AutoSize = true };
        settings.Click += SettingsButton_Click;
        var stop = new Button { Text = "Stop Presence", AutoSize = true };
        stop.Click += StopButton_Click;
        var apply = new Button { Text = "Apply Presence", AutoSize = true };
        apply.Click += ApplyButton_Click;

        buttons.Controls.AddRange([minimize, settings, stop, apply]);
        table.Controls.Add(buttons, 0, 7);
        table.SetColumnSpan(buttons, 2);

        var menu = new ContextMenuStrip(components);
        menu.Items.Add("Show", null, (_, _) => ShowWindow());
        menu.Items.Add("최소 모드", null, (_, _) => ShowMinimalMode());
        menu.Items.Add("Apply Presence", null, ApplyButton_Click);
        menu.Items.Add("Stop Presence", null, StopButton_Click);
        menu.Items.Add("Settings", null, SettingsButton_Click);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit", null, ExitMenuItem_Click);

        notifyIcon = new NotifyIcon(components)
        {
            Text = "Yeonsik Presence",
            Icon = SystemIcons.Application,
            Visible = true,
            ContextMenuStrip = menu
        };

        elapsedTimer = new System.Windows.Forms.Timer(components) { Interval = 1000, Enabled = true };
        retryTimer = new System.Windows.Forms.Timer(components) { Interval = 5000, Enabled = true };

        discordTabPage.Controls.Add(table);
        Controls.Add(mainTabs);

        AutoScaleMode = AutoScaleMode.Font;
        ClientSize = new Size(1180, 760);
        MinimumSize = new Size(900, 600);
        Text = "Yeonsik Presence";
        FormClosing += MainForm_FormClosing;
        Resize += MainForm_Resize;
    }

    private static void AddRow(TableLayoutPanel table, string caption, out Label value)
    {
        var row = table.RowCount++;
        table.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var label = new Label
        {
            Text = caption,
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Padding = new Padding(0, 5, 8, 5)
        };
        value = new Label
        {
            Text = "—",
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            AutoEllipsis = true,
            MaximumSize = new Size(290, 0),
            Padding = new Padding(0, 5, 0, 5)
        };

        table.Controls.Add(label, 0, row);
        table.Controls.Add(value, 1, row);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _minimalModeForm?.Dispose();
            try { _controlTower?.DisposeAsync().AsTask().GetAwaiter().GetResult(); }
            catch { }
            try { _accountFleet?.DisposeAsync().AsTask().GetAwaiter().GetResult(); }
            catch { }
            components?.Dispose();
        }

        base.Dispose(disposing);
    }
}
