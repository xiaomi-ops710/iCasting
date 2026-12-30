using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security;
using System.Text;
using Microsoft.Win32;

namespace AirPlayServer;

// The settings file lives under %APPDATA% (see FilePath). Earlier versions kept it
// next to the exe, which is read-only when installed under Program Files; it is
// copied over once.
internal sealed class Settings
{
    public const int MinReceiverWidth = 640;
    public const int MinReceiverHeight = 360;
    public const int MaxReceiverWidth = 7680;
    public const int MaxReceiverHeight = 4320;

    // What the receiver calls itself when it has no usable name.
    public const string FallbackReceiverName = "AirPlay Receiver";

    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValue = AppBranding.RunValueName;

    // OverlayState values written by earlier versions.
    private const int OverlayExpanded = 0;
    private const int OverlayLauncher = 1;
    private const int OverlayHidden = 2;

    private const string FileName = "airplay_settings.ini";

    public static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        AppBranding.SettingsFolderName, FileName);

    private IniFile ini = null!;

    public string DeviceName = "";
    public int QualityPreset = 1;
    public bool AutoFullscreenOnConnect;
    public bool MinimizeOnClose;
    public bool HideToTrayOnDisconnect;
    // デフォルトは折りたたみ（映像表示領域を最大化）。ユーザーの開閉状態を次回起動に記憶。
    public bool ShowControls = false;
    // 左ナビゲーションバーの展開状態（起動時・待機画面）。
    public bool NavExpanded = true;
    public bool OnboardingCompleted;
    public List<string> IgnoredVpnAdapters = [];
    public bool ConfirmDisconnect = true;
    public bool AlwaysOnTop;
    public string AppTheme = "system"; // "system" | "dark" | "light"
    public bool MatchReceiverMonitor = true;
    public int CustomWidth = 1920;
    public int CustomHeight = 1080;
    public bool ScreenCastEnabled;
    public bool ScreenCastHideInterface = true;
    public bool ScreenCastCropToVideo = true;
    public bool VideoStreaming;
    public bool RequirePin;
    public bool OnDemandPin = true;
    public bool HidePin = true;
    // The volume the user last chose; see MainWindow for the one in effect.
    public int LocalVolume = 100;
    // 映像一時停止（フリーズ）時に音声を自動ミュートするか（既定 ON）。
    public bool FreezeMuteAudio = true;
    // グローバル映像調整・反転設定（端末別上書きがある場合はそちらを優先）。
    public bool VideoFlipH;
    public bool VideoFlipV;
    public double VideoBrightness;
    public double VideoContrast = 1.0;
    public double VideoSaturation = 1.0;
    public bool CheckForUpdates = true;
    public DateTimeOffset? LastUpdateCheck;
    public string IgnoredVersion = "";

    public static int ClampReceiverDimension(int value, int minimum, int maximum)
    {
        return Math.Clamp(value, minimum, maximum) & ~1;
    }

    public static Settings Load()
    {
        if (!File.Exists(FilePath))
        {
            // 旧アプリ名フォルダ（%APPDATA%\AirPlayServer）から非破壊コピーで引き継ぐ。
            string legacyAppDataPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                AppBranding.LegacySettingsFolderName, FileName);
            string legacyExePath = Path.Combine(AppContext.BaseDirectory, FileName);
            string? source = File.Exists(legacyAppDataPath) ? legacyAppDataPath
                : File.Exists(legacyExePath) ? legacyExePath
                : null;
            if (source != null)
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                    File.Copy(source, FilePath, overwrite: false);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                }
            }
        }

        Settings settings = new() { ini = IniFile.Load(FilePath) };

        string name = settings.ReadString("General", "DeviceName", "");
        if (name.Length > 0 && Native.IsValidName(name))
        {
            settings.DeviceName = name;
        }

        int preset = settings.ReadInt("General", "QualityPreset", 1);
        if (preset >= 0 && preset <= 2)
        {
            settings.QualityPreset = preset;
        }
        settings.AutoFullscreenOnConnect = settings.ReadInt("General", "AutoFullscreenOnConnect", 0) != 0;
        settings.MinimizeOnClose = settings.ReadInt("General", "MinimizeOnClose", 0) != 0;
        settings.HideToTrayOnDisconnect = settings.ReadInt("General", "HideToTrayOnDisconnect", 0) != 0;
        settings.VideoStreaming = settings.ReadInt("General", "VideoStreaming", 0) != 0;
        settings.MatchReceiverMonitor = settings.ReadInt("Display", "MatchReceiverMonitor", 1) != 0;
        settings.CustomWidth = ClampReceiverDimension(settings.ReadInt("Display", "CustomWidth", 1920),
            MinReceiverWidth, MaxReceiverWidth);
        settings.CustomHeight = ClampReceiverDimension(settings.ReadInt("Display", "CustomHeight", 1080),
            MinReceiverHeight, MaxReceiverHeight);
        settings.ScreenCastEnabled = settings.ReadInt("ScreenCast", "Enabled", 0) != 0;
        settings.ScreenCastHideInterface = settings.ReadInt("ScreenCast", "HideInterface", 1) != 0;
        settings.ScreenCastCropToVideo = settings.ReadInt("ScreenCast", "CropToVideo", 1) != 0;
        settings.RequirePin = settings.ReadInt("Security", "RequirePin", 0) != 0;
        settings.OnDemandPin = settings.ReadInt("Security", "OnDemandPin", 1) != 0;
        settings.HidePin = settings.ReadInt("Security", "HidePin", 1) != 0;
        settings.ConfirmDisconnect = settings.ReadInt("General", "ConfirmDisconnect", 1) != 0;
        settings.AlwaysOnTop = settings.ReadInt("General", "AlwaysOnTop", 0) != 0;
        string theme = settings.ReadString("General", "AppTheme", "system").ToLowerInvariant();
        settings.AppTheme = theme is "dark" or "light" ? theme : "system";
        settings.LocalVolume = Math.Clamp(settings.ReadInt("Audio", "LocalVolume", 100), 0, 100);
        settings.FreezeMuteAudio = settings.ReadInt("Audio", "FreezeMuteAudio", 1) != 0;
        settings.VideoFlipH = settings.ReadInt("Video", "FlipH", 0) != 0;
        settings.VideoFlipV = settings.ReadInt("Video", "FlipV", 0) != 0;
        settings.VideoBrightness = Math.Clamp(settings.ReadDouble("Video", "Brightness", 0.0), -1.0, 1.0);
        settings.VideoContrast = Math.Clamp(settings.ReadDouble("Video", "Contrast", 1.0), 0.2, 2.0);
        settings.VideoSaturation = Math.Clamp(settings.ReadDouble("Video", "Saturation", 1.0), 0.0, 2.0);
        settings.CheckForUpdates = settings.ReadInt("Updates", "CheckForUpdates", 1) != 0;
        if (DateTimeOffset.TryParseExact(settings.ReadString("Updates", "LastCheckUtc", ""), "O",
            CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTimeOffset lastCheck))
        {
            settings.LastUpdateCheck = lastCheck;
        }
        settings.IgnoredVersion = settings.ReadString("Updates", "IgnoredVersion", "");
        settings.OnboardingCompleted = settings.ReadInt("General", "OnboardingCompleted", 0) != 0;
        settings.NavExpanded = settings.ReadInt("General", "NavExpanded", 1) != 0;
        string ignoredRaw = settings.ReadString("General", "IgnoredVpnAdapters", "");
        if (ignoredRaw.Length > 0)
        {
            HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
            foreach (string entry in ignoredRaw.Split('|', StringSplitOptions.RemoveEmptyEntries))
            {
                string trimmed = entry.Trim();
                if (trimmed.Length > 0 && seen.Add(trimmed))
                {
                    settings.IgnoredVpnAdapters.Add(trimmed);
                }
            }
        }

        // 未設定時はデフォルトで折りたたみ（ShowControls = false）。
        // ユーザーが一度開閉すると OverlayState / ShowOverlay が保存され次回以降も維持されます。
        string legacyOverlay = settings.ReadString("General", "ShowOverlay", "");
        int overlayState = settings.ReadInt("General", "OverlayState", -1);
        if (overlayState < OverlayExpanded || overlayState > OverlayHidden)
        {
            settings.ShowControls = legacyOverlay.Length > 0 && ParseLegacyFlag(legacyOverlay);
        }
        else if (legacyOverlay.Length > 0 &&
            ParseLegacyFlag(legacyOverlay) != (overlayState == OverlayExpanded))
        {
            settings.ShowControls = ParseLegacyFlag(legacyOverlay);
        }
        else
        {
            settings.ShowControls = overlayState == OverlayExpanded;
        }

        if (settings.ini.LoadFailed)
        {
            // The file is there but could not be read, so these are the
            // defaults. They only replace it once the user changes one of them.
            settings.Store();
            settings.ini.MarkUnchanged();
        }
        return settings;
    }

    public bool IgnoreVpnAdapters(IEnumerable<string> names)
    {
        bool changed = false;
        HashSet<string> existing = new(IgnoredVpnAdapters, StringComparer.OrdinalIgnoreCase);
        foreach (string raw in names)
        {
            string trimmed = raw.Trim();
            if (trimmed.Length > 0 && existing.Add(trimmed))
            {
                IgnoredVpnAdapters.Add(trimmed);
                changed = true;
            }
        }
        return changed;
    }

    public bool ClearIgnoredVpnAdapters()
    {
        if (IgnoredVpnAdapters.Count == 0)
        {
            return false;
        }
        IgnoredVpnAdapters.Clear();
        return true;
    }

    // Returns false with the reason if the file could not be written.
    public bool TrySave(out string error)
    {
        Store();
        try
        {
            ini.Save();
            error = "";
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            error = e.Message;
            return false;
        }
    }

    // The receiver name in effect: the saved one, or the PC name, or the name
    // the receiver itself falls back to when it cannot advertise either.
    public string ReceiverName(string hostName)
    {
        return DeviceName.Length > 0 && Native.IsValidName(DeviceName) ? DeviceName : DefaultReceiverName(hostName);
    }

    // The name used while no receiver name is set.
    public static string DefaultReceiverName(string hostName)
    {
        return hostName.Length > 0 && Native.IsValidName(hostName) ? hostName : FallbackReceiverName;
    }

    // localVolume is the volume in effect, which is not always the saved one.
    public unsafe ApConfig ToConfig(string hostName, int localVolume)
    {
        ApConfig config = new()
        {
            PinEnabled = RequirePin ? 1 : 0,
            MatchMonitor = MatchReceiverMonitor ? 1 : 0,
            CustomWidth = CustomWidth,
            CustomHeight = CustomHeight,
            Quality = QualityPreset,
            ScreenCast = ScreenCastEnabled ? 1 : 0,
            ScreenCastCrop = ScreenCastCropToVideo ? 1 : 0,
            LocalVolume = localVolume,
            VideoStreaming = VideoStreaming ? 1 : 0,
            OnDemandPin = OnDemandPin ? 1 : 0,
        };
        // A name the receiver accepts is never longer than this.
        byte[] name = Encoding.UTF8.GetBytes(ReceiverName(hostName));
        int length = Math.Min(name.Length, Native.NameMaxBytes);
        for (int i = 0; i < length; i++)
        {
            config.DeviceName[i] = name[i];
        }
        config.DeviceName[length] = 0;
        return config;
    }

    // Whether this exe is the one started at sign-in. An entry left behind by
    // a copy that has since moved does not count.
    public static bool QueryAutoStart()
    {
        if (Environment.ProcessPath is not string path)
        {
            return false;
        }
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(RunValue) is string command &&
                command.StartsWith($"\"{path}\"", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is SecurityException or UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }

    public static void ApplyAutoStart(bool enabled)
    {
        try
        {
            using RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (!enabled)
            {
                key.DeleteValue(RunValue, false);
            }
            else if (Environment.ProcessPath is string path)
            {
                key.SetValue(RunValue, $"\"{path}\" --tray", RegistryValueKind.String);
            }
        }
        catch (Exception e) when (e is SecurityException or UnauthorizedAccessException or IOException)
        {
        }
    }

    private void Store()
    {
        Write("General", "DeviceName", DeviceName.Length > 0 ? DeviceName : null);
        Write("Security", "RequirePin", Flag(RequirePin));
        Write("Security", "OnDemandPin", Flag(OnDemandPin));
        Write("Security", "HidePin", Flag(HidePin));
        Write("Security", "PinProtected", null);
        Write("General", "QualityPreset", Number(QualityPreset));
        Write("General", "AutoFullscreenOnConnect", Flag(AutoFullscreenOnConnect));
        Write("General", "MinimizeOnClose", Flag(MinimizeOnClose));
        Write("General", "HideToTrayOnDisconnect", Flag(HideToTrayOnDisconnect));
        Write("General", "VideoStreaming", Flag(VideoStreaming));
        Write("Display", "MatchReceiverMonitor", Flag(MatchReceiverMonitor));
        Write("Display", "CustomWidth", Number(CustomWidth));
        Write("Display", "CustomHeight", Number(CustomHeight));
        Write("ScreenCast", "Enabled", Flag(ScreenCastEnabled));
        Write("ScreenCast", "HideInterface", Flag(ScreenCastHideInterface));
        Write("ScreenCast", "CropToVideo", Flag(ScreenCastCropToVideo));
        Write("General", "OverlayState", Number(ShowControls ? OverlayExpanded : OverlayHidden));
        Write("General", "ShowOverlay", Flag(ShowControls));
        Write("General", "NavExpanded", Flag(NavExpanded));
        Write("General", "OnboardingCompleted", Flag(OnboardingCompleted));
        Write("General", "IgnoredVpnAdapters", IgnoredVpnAdapters.Count > 0 ? string.Join("|", IgnoredVpnAdapters) : null);
        Write("General", "ConfirmDisconnect", Flag(ConfirmDisconnect));
        Write("General", "AlwaysOnTop", Flag(AlwaysOnTop));
        Write("General", "AppTheme", AppTheme);
        Write("Audio", "LocalVolume", Number(LocalVolume));
        Write("Audio", "FreezeMuteAudio", Flag(FreezeMuteAudio));
        Write("Video", "FlipH", Flag(VideoFlipH));
        Write("Video", "FlipV", Flag(VideoFlipV));
        Write("Video", "Brightness", VideoBrightness.ToString("0.###", CultureInfo.InvariantCulture));
        Write("Video", "Contrast", VideoContrast.ToString("0.###", CultureInfo.InvariantCulture));
        Write("Video", "Saturation", VideoSaturation.ToString("0.###", CultureInfo.InvariantCulture));
        Write("Updates", "CheckForUpdates", Flag(CheckForUpdates));
        Write("Updates", "IgnoredVersion", IgnoredVersion.Length > 0 ? IgnoredVersion : null);
        // A scheduled check must not overwrite an unreadable settings file with defaults.
        if (!ini.LoadFailed)
        {
            Write("Updates", "LastCheckUtc", LastUpdateCheck?.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));
        }
    }

    private static bool ParseLegacyFlag(string value)
    {
        return TryParseNumber(value, out int number) && number != 0;
    }

    private static string Flag(bool value) => value ? "1" : "0";

    // The file holds plain digits whatever the regional settings are.
    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static bool TryParseNumber(string? text, out int value)
    {
        return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
    }

    private string ReadString(string section, string key, string fallback)
    {
        return ini.Get(section, key) ?? fallback;
    }

    private int ReadInt(string section, string key, int fallback)
    {
        return TryParseNumber(ini.Get(section, key), out int value) ? value : fallback;
    }

    private double ReadDouble(string section, string key, double fallback)
    {
        return double.TryParse(ini.Get(section, key), NumberStyles.Float, CultureInfo.InvariantCulture, out double value) &&
            double.IsFinite(value)
            ? value
            : fallback;
    }

    private void Write(string section, string key, string? value)
    {
        ini.Set(section, key, value);
    }
}
