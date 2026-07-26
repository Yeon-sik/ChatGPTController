using YeonsikPresence.Models;

namespace YeonsikPresence.Validation;

public static class PresenceSettingsValidator
{
    public static ValidationResult Validate(PresenceSettings settings)
    {
        settings.DiscordApplicationId = settings.DiscordApplicationId.Trim();
        settings.Details = settings.Details.Trim();
        settings.State = settings.State.Trim();
        settings.LargeImageKey = settings.LargeImageKey.Trim();
        settings.SmallImageKey = settings.SmallImageKey.Trim();

        if (string.IsNullOrWhiteSpace(settings.DiscordApplicationId) ||
            !settings.DiscordApplicationId.All(char.IsDigit))
            return ValidationResult.Failure("Discord Application ID must contain digits only.");

        if (!IsLowercaseKey(settings.LargeImageKey) || !IsLowercaseKey(settings.SmallImageKey))
            return ValidationResult.Failure("Image keys must use lowercase letters, numbers, hyphens, or underscores.");

        if (HasInvalidCompleteButton(settings.Button1Label, settings.Button1Url) || HasInvalidCompleteButton(settings.Button2Label, settings.Button2Url))
            return ValidationResult.Failure("A button requires both a label and a valid http:// or https:// URL.");

        var warnings = new List<string>();
        if (string.IsNullOrWhiteSpace(settings.Details) && string.IsNullOrWhiteSpace(settings.State))
            warnings.Add("Both Details and State are empty. Discord will show a minimal activity.");
        if (HasPartialButton(settings.Button1Label, settings.Button1Url) || HasPartialButton(settings.Button2Label, settings.Button2Url))
            warnings.Add("An incomplete button was ignored.");
        return ValidationResult.Success(warnings);
    }

    public static bool HasCompleteButton(string? label, string? url) => IsCompleteButton(label, url);
    private static bool HasPartialButton(string? label, string? url) => !string.IsNullOrWhiteSpace(label) ^ !string.IsNullOrWhiteSpace(url);
    private static bool HasInvalidCompleteButton(string? label, string? url) =>
        !string.IsNullOrWhiteSpace(label) && !string.IsNullOrWhiteSpace(url) && !IsCompleteButton(label, url);
    private static bool IsCompleteButton(string? label, string? url) =>
        string.IsNullOrWhiteSpace(label) && string.IsNullOrWhiteSpace(url) ||
        !string.IsNullOrWhiteSpace(label) && Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
        (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
    private static bool IsLowercaseKey(string value) => value.Length == 0 || value.All(c => char.IsLower(c) || char.IsDigit(c) || c is '-' or '_');
}
