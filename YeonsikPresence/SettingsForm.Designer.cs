namespace YeonsikPresence;

partial class SettingsForm
{
    private TextBox applicationIdTextBox = null!, detailsTextBox = null!, stateTextBox = null!, largeKeyTextBox = null!, largeTextTextBox = null!, smallKeyTextBox = null!, smallTextTextBox = null!, button1LabelTextBox = null!, button1UrlTextBox = null!, button2LabelTextBox = null!, button2UrlTextBox = null!;
    private CheckBox timerCheckBox = null!;
    private CheckBox startWithWindowsCheckBox = null!;
    private void InitializeComponent()
    {
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(14), AutoScroll = true, ColumnCount = 2 };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 34)); root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 66)); Controls.Add(root);
        applicationIdTextBox = AddText(root, "Discord Application ID"); detailsTextBox = AddText(root, "Details"); stateTextBox = AddText(root, "State");
        largeKeyTextBox = AddText(root, "Large image key"); largeTextTextBox = AddText(root, "Large image tooltip"); smallKeyTextBox = AddText(root, "Small image key"); smallTextTextBox = AddText(root, "Small image tooltip");
        var row = root.RowCount++; root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); timerCheckBox = new CheckBox { Text = "Use elapsed timer", AutoSize = true, Padding = new Padding(0, 4, 0, 4) }; root.Controls.Add(timerCheckBox, 0, row); root.SetColumnSpan(timerCheckBox, 2);
        row = root.RowCount++; root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); startWithWindowsCheckBox = new CheckBox { Text = "Windows 시작 시 자동 실행", AutoSize = true, Padding = new Padding(0, 4, 0, 4) }; root.Controls.Add(startWithWindowsCheckBox, 0, row); root.SetColumnSpan(startWithWindowsCheckBox, 2);
        button1LabelTextBox = AddText(root, "Button 1 label (optional)"); button1UrlTextBox = AddText(root, "Button 1 URL (optional)"); button2LabelTextBox = AddText(root, "Button 2 label (optional)"); button2UrlTextBox = AddText(root, "Button 2 URL (optional)");
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(0, 10, 0, 0) };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true }; var save = new Button { Text = "Save", AutoSize = true }; save.Click += SaveButton_Click; buttons.Controls.AddRange([cancel, save]);
        row = root.RowCount++; root.Controls.Add(buttons, 0, row); root.SetColumnSpan(buttons, 2);
        AcceptButton = save; CancelButton = cancel; AutoScaleMode = AutoScaleMode.Font; ClientSize = new Size(560, 510); MinimumSize = new Size(520, 450); Text = "Yeonsik Presence Settings"; StartPosition = FormStartPosition.CenterParent;
    }
    private static TextBox AddText(TableLayoutPanel table, string caption)
    {
        var row = table.RowCount++; table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        table.Controls.Add(new Label { Text = caption, AutoSize = true, Anchor = AnchorStyles.Left, Padding = new Padding(0, 5, 8, 5) }, 0, row);
        var box = new TextBox { Dock = DockStyle.Fill }; table.Controls.Add(box, 1, row); return box;
    }
}
