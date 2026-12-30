using System;
using System.Collections.Generic;
using System.Text.Json;

namespace AirPlayServer;

internal enum ShortcutActionId
{
    ToggleSidebar,
    ToggleFullscreen,
    TogglePip,
    ToggleAlwaysOnTop,
    FitVideo,
    Rotate,
    ResetView,
    ToggleFreeze,
    ToggleFlipH,
    TogglePrivacy,
    SaveScreenshot,
    Disconnect,
    ToggleStats,
}

internal readonly record struct ShortcutChord(int VirtualKey, bool Ctrl, bool Shift, bool Alt)
{
    public static readonly ShortcutChord None = new(0, false, false, false);

    public bool IsEmpty => VirtualKey <= 0;

    public bool Matches(int virtualKey, bool ctrl, bool shift, bool alt) =>
        !IsEmpty && VirtualKey == virtualKey && Ctrl == ctrl && Shift == shift && Alt == alt;

    public string FormatDisplay()
    {
        if (IsEmpty)
        {
            return "未割り当て";
        }
        List<string> parts = [];
        if (Ctrl) parts.Add("Ctrl");
        if (Shift) parts.Add("Shift");
        if (Alt) parts.Add("Alt");
        parts.Add(FormatVirtualKey(VirtualKey));
        return string.Join(" + ", parts);
    }

    public static string FormatVirtualKey(int vk)
    {
        if (vk is >= 0x41 and <= 0x5A) return ((char)vk).ToString();
        if (vk is >= 0x30 and <= 0x39) return ((char)vk).ToString();
        if (vk is >= 0x70 and <= 0x7B) return $"F{vk - 0x6F}";
        if (vk is >= 0x60 and <= 0x69) return $"Num{vk - 0x60}";
        return vk switch
        {
            0x20 => "Space",
            0x0D => "Enter",
            0x09 => "Tab",
            0x08 => "BackSpace",
            0x2E => "Delete",
            0x2D => "Insert",
            0x24 => "Home",
            0x23 => "End",
            0x21 => "PgUp",
            0x22 => "PgDn",
            0x25 => "←",
            0x26 => "↑",
            0x27 => "→",
            0x28 => "↓",
            0xBC => ",",
            0xBE => ".",
            0xBF => "/",
            0xBD => "-",
            0xBB => "=",
            0xBA => ";",
            0xDE => "'",
            0xDB => "[",
            0xDD => "]",
            0xDC => "\\",
            0xC0 => "`",
            _ => $"VK_{vk:X2}",
        };
    }
}

internal sealed class ShortcutBindingCatalog
{
    private static readonly Dictionary<ShortcutActionId, ShortcutChord> Defaults = new()
    {
        [ShortcutActionId.ToggleSidebar] = new(0x48, false, false, false),      // H
        [ShortcutActionId.ToggleFullscreen] = new(0x46, false, false, false),   // F
        [ShortcutActionId.TogglePip] = new(0x50, false, false, false),          // P
        [ShortcutActionId.ToggleAlwaysOnTop] = ShortcutChord.None,
        [ShortcutActionId.FitVideo] = ShortcutChord.None,
        [ShortcutActionId.Rotate] = new(0x52, false, false, false),             // R
        [ShortcutActionId.ResetView] = ShortcutChord.None,
        [ShortcutActionId.ToggleFreeze] = new(0x4B, false, false, false),       // K
        [ShortcutActionId.ToggleFlipH] = ShortcutChord.None,
        [ShortcutActionId.TogglePrivacy] = new(0x48, true, true, false),        // Ctrl+Shift+H
        [ShortcutActionId.SaveScreenshot] = new(0x53, true, false, false),      // Ctrl+S
        [ShortcutActionId.Disconnect] = ShortcutChord.None,
        [ShortcutActionId.ToggleStats] = new(0x70, false, false, false),        // F1
    };

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    private readonly Dictionary<ShortcutActionId, ShortcutChord> bindings = new(Defaults);

    public ShortcutChord Get(ShortcutActionId action) =>
        bindings.TryGetValue(action, out ShortcutChord chord) ? chord : ShortcutChord.None;

    public static ShortcutChord GetDefault(ShortcutActionId action) =>
        Defaults.TryGetValue(action, out ShortcutChord chord) ? chord : ShortcutChord.None;

    public void Set(ShortcutActionId action, ShortcutChord chord)
    {
        bindings[action] = chord.VirtualKey <= 0 ? ShortcutChord.None : chord;
    }

    public void ResetDefaults()
    {
        bindings.Clear();
        foreach (KeyValuePair<ShortcutActionId, ShortcutChord> pair in Defaults)
        {
            bindings[pair.Key] = pair.Value;
        }
    }

    public ShortcutActionId? FindConflict(ShortcutChord chord, ShortcutActionId excludingAction)
    {
        if (chord.IsEmpty)
        {
            return null;
        }
        foreach (KeyValuePair<ShortcutActionId, ShortcutChord> pair in bindings)
        {
            if (pair.Key != excludingAction && pair.Value == chord)
            {
                return pair.Key;
            }
        }
        return null;
    }

    public bool TryMatch(int virtualKey, bool ctrl, bool shift, bool alt, out ShortcutActionId action)
    {
        foreach (KeyValuePair<ShortcutActionId, ShortcutChord> pair in bindings)
        {
            if (pair.Value.Matches(virtualKey, ctrl, shift, alt))
            {
                action = pair.Key;
                return true;
            }
        }
        action = default;
        return false;
    }

    public string SerializeJson()
    {
        Dictionary<string, ShortcutChord> map = new(StringComparer.Ordinal);
        foreach (KeyValuePair<ShortcutActionId, ShortcutChord> pair in bindings)
        {
            map[pair.Key.ToString()] = pair.Value;
        }
        return JsonSerializer.Serialize(map, JsonOptions);
    }

    public void LoadFromJson(string json)
    {
        ResetDefaults();
        if (string.IsNullOrWhiteSpace(json))
        {
            return;
        }
        Dictionary<string, ShortcutChord>? loaded =
            JsonSerializer.Deserialize<Dictionary<string, ShortcutChord>>(json, JsonOptions);
        if (loaded == null)
        {
            return;
        }
        foreach (KeyValuePair<string, ShortcutChord> pair in loaded)
        {
            if (Enum.TryParse(pair.Key, ignoreCase: true, out ShortcutActionId id))
            {
                Set(id, pair.Value);
            }
        }
    }
}
