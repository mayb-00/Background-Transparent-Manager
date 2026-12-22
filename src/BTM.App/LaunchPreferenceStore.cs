using BTM.Core;
using Microsoft.Win32;
using System.Runtime.Versioning;
using System.Security;

namespace BTM.App;

internal enum PreferenceKind { Ordinary, Preserved, Keep, Selection, Quiet }

// One fixed value per registered application and purpose. Never touch Run, startup rules or the recovery journal.
[SupportedOSPlatform("windows")]
internal sealed class LaunchPreferenceStore
{
    private readonly string Key;
    private readonly string id;
    internal LaunchPreferenceStore(string appId, PreferenceKind kind = PreferenceKind.Ordinary)
    {
        Key = kind switch
        {
            PreferenceKind.Ordinary => @"Software\BTM\LaunchPreferences",
            PreferenceKind.Preserved => @"Software\BTM\PreservedLaunchPreferences",
            PreferenceKind.Keep => @"Software\BTM\KeepPreferences",
            PreferenceKind.Quiet => @"Software\BTM\QuietLaunch",
            PreferenceKind.Selection => @"Software\BTM\ExitCheckboxes",
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
        if (!LaunchRequest.IsAppId(appId)) throw new ArgumentException("无效的启动标识。");
        id = appId;
    }

    private static bool Unavailable(Exception e) => e is IOException or SecurityException or UnauthorizedAccessException or ArgumentException;

    // The presence of a record is not proof that the current build and session match it.
    internal bool? HasRecord()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(Key);
            return key?.GetValueNames().Contains(id, StringComparer.OrdinalIgnoreCase) == true;
        }
        catch (Exception e) when (Unavailable(e)) { return null; }
    }

    internal bool Matches(string? scope)
    {
        if (scope == null) return false;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(Key);
            return key?.GetValue(id, null, RegistryValueOptions.DoNotExpandEnvironmentNames) is string value &&
                key.GetValueKind(id) == RegistryValueKind.String && LaunchPreference.Matches(scope, value);
        }
        catch (Exception e) when (Unavailable(e)) { return false; }
    }

    internal int? CheckedMask(string scope, string[] paths)
    {
        if (paths.Length is < 2 or > 8) return null;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(Key);
            if (key?.GetValue(id, null, RegistryValueOptions.DoNotExpandEnvironmentNames) is not string value ||
                key.GetValueKind(id) != RegistryValueKind.String) return null;
            for (int mask = 1; mask < (1 << paths.Length); ++mask)
                if (LaunchPreference.Matches(LaunchPreference.Selection(scope, paths, mask), value)) return mask;
        }
        catch (Exception e) when (Unavailable(e)) { }
        return null;
    }

    internal bool Remember(string scope)
    {
        if (scope.Length != 64 || !scope.All(Uri.IsHexDigit)) return false;
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(Key);
            key.SetValue(id, scope, RegistryValueKind.String);
            return Matches(scope);
        }
        catch (Exception e) when (Unavailable(e)) { return false; }
    }

    internal bool Reset()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(Key, writable: true);
            key?.DeleteValue(id, throwOnMissingValue: false);
            return key == null || !key.GetValueNames().Contains(id, StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception e) when (Unavailable(e)) { return false; }
    }
}
