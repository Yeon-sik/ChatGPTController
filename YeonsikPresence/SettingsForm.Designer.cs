namespace YeonsikPresence;

partial class SettingsForm
{
    private TextBox applicationIdTextBox = null!, detailsTextBox = null!, stateTextBox = null!, largeKeyTextBox = null!, largeTextTextBox = null!, smallKeyTextBox = null!, smallTextTextBox = null!, button1LabelTextBox = null!, button1UrlTextBox = null!, button2LabelTextBox = null!, button2UrlTextBox = null!;
    private CheckBox timerCheckBox = null!;
    private CheckBox startWithWindowsCheckBox = null!;
    private ComboBox themeModeComboBox = null!;
    private void InitializeComponent()
    {
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, BackColor = UiTheme.Surface, Padding = new Padding(UiTheme.Space4), AutoScroll = true, ColumnCount = 2 };
        UiStyles.ApplyCardSurface(root);
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 34)); root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 66)); Controls.Add(root);
        applicationIdTextBox = AddText(root, "Discord Application ID"); detailsTextBox = AddText(root, "Details"); stateTextBox = AddText(root, "State");
        largeKeyTextBox = AddText(root, "Large image key"); largeTextTextBox = AddText(root, "Large image tooltip"); smallKeyTextBox = AddText(root, "Small image key"); smallTextTextBox = AddText(root, "Small image tooltip");
        var row = root.RowCount++; root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); timerCheckBox = new CheckBox { Text = "Use elapsed timer", AutoSize = true, ForeColor = UiTheme.TextPrimary, Padding = new Padding(0, UiTheme.Space1, 0, UiTheme.Space1) }; root.Controls.Add(timerCheckBox, 0, row); root.SetColumnSpan(timerCheckBox, 2);
        row = root.RowCount++; root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); startWithWindowsCheckBox = new CheckBox { Text = "Windows 시작 시 자동 실행", AutoSize = true, ForeColor = UiTheme.TextPrimary, Padding = new Padding(0, UiTheme.Space1, 0, UiTheme.Space1) }; root.Controls.Add(startWithWindowsCheckBox, 0, row); root.SetColumnSpan(startWithWindowsCheckBox, 2);
        row = root.RowCount++; root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); var themeLabel = new Label { Text = "Theme", AutoSize = true, Anchor = AnchorStyles.Left, Font = UiTheme.SmallSemiboldFont, Padding = new Padding(0, UiTheme.Space1, UiTheme.Space2, UiTheme.Space1) }; UiStyles.ApplyLabel(themeLabel, UiSemanticTextRole.Secondary); root.Controls.Add(themeLabel, 0, row); themeModeComboBox = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList, Items = { "Light", "Dark", "System" } }; UiStyles.ApplyComboBox(themeModeComboBox); root.Controls.Add(themeModeComboBox, 1, row);
        button1LabelTextBox = AddText(root, "Button 1 label (optional)"); button1UrlTextBox = AddText(root, "Button 1 URL (optional)"); button2LabelTextBox = AddText(root, "Button 2 label (optional)"); button2UrlTextBox = AddText(root, "Button 2 URL (optional)");
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(0, UiTheme.Space3, 0, 0) };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true }; UiStyles.ApplyButton(cancel, UiButtonStyle.Ghost); var save = new Button { Text = "Save", AutoSize = true }; UiStyles.ApplyButton(save, UiButtonStyle.Primary); save.Click += SaveButton_Click; buttons.Controls.AddRange([cancel, save]);
        row = root.RowCount++; root.Controls.Add(buttons, 0, row); root.SetColumnSpan(buttons, 2);
        AcceptButton = save; CancelButton = cancel; UiStyles.ApplyForm(this); BackColor = UiTheme.WorkspaceBackground; AutoScaleMode = AutoScaleMode.Font; ClientSize = new Size(560, 510); MinimumSize = new Size(520, 450); Text = "Yeonsik Presence Settings"; StartPosition = FormStartPosition.CenterParent;
    }
    private static TextBox AddText(TableLayoutPanel table, string caption)
    {
        var row = table.RowCount++; table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var captionLabel = new Label { Text = caption, AutoSize = true, Anchor = AnchorStyles.Left, Font = UiTheme.SmallSemiboldFont, Padding = new Padding(0, UiTheme.Space1, UiTheme.Space2, UiTheme.Space1) }; UiStyles.ApplyLabel(captionLabel, UiSemanticTextRole.Secondary); table.Controls.Add(captionLabel, 0, row);
        var box = new TextBox { Dock = DockStyle.Fill }; UiStyles.ApplyInput(box); table.Controls.Add(box, 1, row); return box;
    }
}
