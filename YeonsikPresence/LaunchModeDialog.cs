namespace YeonsikPresence;

internal enum LaunchMode { Transmission, Full }

internal sealed class LaunchModeDialog : Form
{
    public LaunchMode SelectedMode { get; private set; }

    public LaunchModeDialog()
    {
        UiStyles.ApplyForm(this);
        Text = "GPT Controller";
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        AutoScaleMode = AutoScaleMode.Font;
        MinimizeBox = MaximizeBox = false;
        ClientSize = new Size(532, 249);
        KeyPreview = true;
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) Close(); };

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 4,
            Padding = new Padding(22, 15, 22, 15),
            BackColor = UiTheme.WorkspaceBackground
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 150));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        foreach (var height in new[] { 45, 68, 68, 38 })
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
        Controls.Add(layout);

        var title = Caption("실행 모드를 선택하세요", UiTheme.TitleFont, UiSemanticTextRole.Primary);
        layout.Controls.Add(title, 0, 0);
        layout.SetColumnSpan(title, 2);
        AddChoice(1, LaunchMode.Transmission, "전송 모드",
            "작업과 계정 사용량을 확인하고\nDiscord에 상태를 전송합니다.");
        AddChoice(2, LaunchMode.Full, "총합 관제탑",
            "전송 기능과 함께 실험 서버를 시작하고\n수익화 대시보드를 엽니다.");
        var hint = Caption("관제탑을 닫아도 서버는 계속 실행됩니다. 종료는 수익화 실험 탭에서 할 수 있습니다.",
            UiTheme.SmallFont, UiSemanticTextRole.Secondary);
        layout.Controls.Add(hint, 0, 3);
        layout.SetColumnSpan(hint, 2);

        void AddChoice(int row, LaunchMode mode, string label, string summary)
        {
            var button = new Button { Text = label, Dock = DockStyle.Fill, Margin = new Padding(3, 9, 15, 9) };
            UiStyles.ApplyButton(button, mode == LaunchMode.Full ? UiButtonStyle.Primary : UiButtonStyle.Secondary);
            button.Font = UiTheme.BodySemiboldFont;
            button.Click += (_, _) => { SelectedMode = mode; DialogResult = DialogResult.OK; };
            layout.Controls.Add(button, 0, row);
            layout.Controls.Add(Caption(summary, UiTheme.BodyFont, UiSemanticTextRole.Primary), 1, row);
        }
    }

    private static Label Caption(string text, Font font, UiSemanticTextRole role)
    {
        var label = new Label { Text = text, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Font = font };
        UiStyles.ApplyLabel(label, role);
        return label;
    }
}
