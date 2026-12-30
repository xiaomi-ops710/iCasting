using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace AirPlayServer;

internal sealed record ShortcutActionInfo(
    ShortcutActionId Id,
    string Category,
    string Label,
    string Description);

internal sealed class ShortcutManager
{
    public const string CategoryDisplay = "表示・ウィンドウ";
    public const string CategoryMedia = "映像・セッション操作";
    public const string CategoryNavigation = "ナビゲーション・診断";

    public static readonly IReadOnlyList<ShortcutActionInfo> Actions =
    [
        new(ShortcutActionId.ToggleSidebar, CategoryDisplay, "右サイドバーの開閉", "ミラーリング中の操作パネルを表示・折りたたみ"),
        new(ShortcutActionId.ToggleFullscreen, CategoryDisplay, "フルスクリーン切替", "枠なしフルスクリーンのオン・オフ（Esc で終了）"),
        new(ShortcutActionId.TogglePip, CategoryDisplay, "ピクチャー イン ピクチャー", "最前面の小窓表示へ切り替え"),
        new(ShortcutActionId.ToggleAlwaysOnTop, CategoryDisplay, "最前面に固定", "常に他のウィンドウの手前に表示"),
        new(ShortcutActionId.FitVideo, CategoryDisplay, "映像比率に合わせる", "黒帯をなくして映像比率にぴったりリサイズ"),
        new(ShortcutActionId.Rotate, CategoryDisplay, "90° 回転", "映像を時計回りに 90° 回転"),
        new(ShortcutActionId.ResetView, CategoryDisplay, "ズーム・回転をリセット", "表示倍率と回転角を初期状態に戻す"),

        new(ShortcutActionId.ToggleFreeze, CategoryMedia, "映像を一時停止", "通信を切らずに表示中のフレームを固定"),
        new(ShortcutActionId.ToggleFlipH, CategoryMedia, "左右反転", "映像の左右反転をオン・オフ"),
        new(ShortcutActionId.TogglePrivacy, CategoryMedia, "画面録画から隠す", "画面共有・録画アプリから映像を除外"),
        new(ShortcutActionId.SaveScreenshot, CategoryMedia, "スクリーンショット保存", "ピクチャフォルダに PNG で即保存"),
        new(ShortcutActionId.Disconnect, CategoryMedia, "接続を切断", "現在のミラーリングセッションを終了"),

        new(ShortcutActionId.ToggleStats, CategoryNavigation, "統計ページ切替", "統計・パフォーマンス画面を表示・戻る"),
    ];

    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        AppBranding.SettingsFolderName,
        "shortcuts.json");

    public ShortcutBindingCatalog Catalog { get; } = new();

    public static ShortcutManager Load()
    {
        ShortcutManager manager = new();
        if (!File.Exists(FilePath))
        {
            return manager;
        }
        try
        {
            manager.Catalog.LoadFromJson(File.ReadAllText(FilePath));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            App.LogError("shortcuts", e);
        }
        return manager;
    }

    public bool Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, Catalog.SerializeJson());
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            App.LogError("shortcuts", e);
            return false;
        }
    }

    public void SetBinding(ShortcutActionId action, ShortcutChord chord, bool overwriteConflict)
    {
        if (overwriteConflict && Catalog.FindConflict(chord, action) is ShortcutActionId other)
        {
            Catalog.Set(other, ShortcutChord.None);
        }
        Catalog.Set(action, chord);
        Save();
    }

    public void ResetDefaults()
    {
        Catalog.ResetDefaults();
        Save();
    }

    public static string GetLabel(ShortcutActionId action) =>
        Actions.FirstOrDefault(a => a.Id == action)?.Label ?? action.ToString();
}
