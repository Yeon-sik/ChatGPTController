using System.Text.Json;
using YeonsikPresence.Models;
using YeonsikPresence.Services;
using YeonsikPresence.Validation;

var failures = new List<string>();
void Check(bool condition, string name) { if (!condition) failures.Add(name); }

var valid = new PresenceSettings { DiscordApplicationId = "123456789012345678", LargeImageKey = "chatgpt", SmallImageKey = "yeonsik" };
Check(PresenceSettingsValidator.Validate(valid).IsValid, "valid settings accepted");
Check(!PresenceSettingsValidator.Validate(new PresenceSettings { DiscordApplicationId = "abc", LargeImageKey = "chatgpt", SmallImageKey = "yeonsik" }).IsValid, "invalid Application ID rejected");
Check(!PresenceSettingsValidator.Validate(new PresenceSettings { DiscordApplicationId = "1", LargeImageKey = "ChatGPT", SmallImageKey = "yeonsik" }).IsValid, "uppercase image key rejected");
Check(!PresenceSettingsValidator.Validate(new PresenceSettings { DiscordApplicationId = "1", LargeImageKey = "chatgpt", SmallImageKey = "yeonsik", Button1Label = "Open", Button1Url = "ftp://example.com" }).IsValid, "invalid button URL rejected");
Check(PresenceSettingsValidator.Validate(new PresenceSettings { DiscordApplicationId = "1", LargeImageKey = "chatgpt", SmallImageKey = "yeonsik", Button1Label = "Open" }).IsValid, "partial button ignored with warning");
var json = JsonSerializer.Serialize(valid); var reloaded = JsonSerializer.Deserialize<PresenceSettings>(json);
Check(reloaded?.DiscordApplicationId == valid.DiscordApplicationId && reloaded.Details == valid.Details, "settings JSON roundtrip");
Check(PresenceStatusText.ToDisplay(PresenceStatus.PresenceActive) == "Presence active" && PresenceStatusText.ToDisplay(PresenceStatus.DiscordNotDetected) == "Discord not detected", "presence status text transitions");
if (failures.Count > 0) { Console.Error.WriteLine("FAILED: " + string.Join(", ", failures)); return 1; }
Console.WriteLine("All 7 checks passed."); return 0;
