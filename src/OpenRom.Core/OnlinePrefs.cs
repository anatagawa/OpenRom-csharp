// OpenROM — Online feature preference keys
// C# port of the Dart core by M5 Dev | GPL v3

namespace OpenRom.Core;

/// <summary>
/// Preference keys for online features.
/// All default to false (opt-in).
/// </summary>
public static class OnlinePrefs
{
    // Auto-update check
    public const string AutoUpdateEnabled = "online_auto_update_enabled";

    // RetroAchievements
    public const string RaEnabled = "online_ra_enabled";
    public const string RaApiKey = "online_ra_api_key";
    public const string RaUsername = "online_ra_username";
}
