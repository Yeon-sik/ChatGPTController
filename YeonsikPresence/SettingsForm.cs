using YeonsikPresence.Models;
using YeonsikPresence.Validation;

namespace YeonsikPresence;

public partial class SettingsForm : Form
{
    private readonly Func<bool, bool>? _startupSettingApplier;

    public PresenceSettings Settings { get; private set; }

    public SettingsForm(
        PresenceSettings settings,
        Func<bool, bool>? startupSettingApplier = null)
    {
        Settings = settings.Clone();
        _startupSettingApplier = startupSettingApplier;
        InitializeComponent();
        LoadValues();
    }

    private void LoadValues()
    {
        applicationIdTextBox.Text = Settings.DiscordApplicationId;
        detailsTextBox.Text = Settings.Details;
        stateTextBox.Text = Settings.State;
        largeKeyTextBox.Text = Settings.LargeImageKey;
        largeTextTextBox.Text = Settings.LargeImageText;
        smallKeyTextBox.Text = Settings.SmallImageKey;
        smallTextTextBox.Text = Settings.SmallImageText;
        timerCheckBox.Checked = Settings.UseElapsedTimer;
        startWithWindowsCheckBox.Checked = Settings.StartWithWindows;
        themeModeComboBox.SelectedItem = UiTheme.GetThemeModeLabel(Settings.ThemeMode);
        button1LabelTextBox.Text = Settings.Button1Label;
        button1UrlTextBox.Text = Settings.Button1Url;
        button2LabelTextBox.Text = Settings.Button2Label;
        button2UrlTextBox.Text = Settings.Button2Url;
    }

    private void SaveButton_Click(object? sender, EventArgs e)
    {
        var candidate = new PresenceSettings
        {
            DiscordApplicationId = applicationIdTextBox.Text,
            Details = detailsTextBox.Text,
            State = stateTextBox.Text,
            LargeImageKey = largeKeyTextBox.Text,
            LargeImageText = largeTextTextBox.Text,
            SmallImageKey = smallKeyTextBox.Text,
            SmallImageText = smallTextTextBox.Text,
            UseElapsedTimer = timerCheckBox.Checked,
            StartWithWindows = startWithWindowsCheckBox.Checked,
            ThemeMode = themeModeComboBox.SelectedItem is string selectedTheme
                ? UiTheme.ParseThemeMode(selectedTheme)
                : Settings.ThemeMode,
            Button1Label = button1LabelTextBox.Text,
            Button1Url = button1UrlTextBox.Text,
            Button2Label = button2LabelTextBox.Text,
            Button2Url = button2UrlTextBox.Text
        };

        var result = PresenceSettingsValidator.Validate(candidate);
        if (!result.IsValid)
        {
            MessageBox.Show(result.ErrorMessage, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        if (result.Warnings.Count > 0)
        {
            MessageBox.Show(string.Join(Environment.NewLine, result.Warnings), Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        if (_startupSettingApplier is not null &&
            !_startupSettingApplier(candidate.StartWithWindows))
        {
            return;
        }

        Settings = candidate;
        DialogResult = DialogResult.OK;
        Close();
    }
}
