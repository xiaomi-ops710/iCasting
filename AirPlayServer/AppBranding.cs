namespace AirPlayServer;

// アプリ名や配布リポジトリ名を変更したい場合は、このファイルの定数を書き換えるだけで全体に反映されます。
internal static class AppBranding
{
    // ▼ アプリ表示名（ここを1行変更するとウィンドウタイトル・トレイ・ダイアログ・ファイアウォール規則名に反映）
    public const string AppName = "iCasting";
    public const string ExecutableName = "iCasting.exe";
    public const string ScreenshotPrefix = "iCasting";

    public const string DefaultVersion = "0.1.0";

    // ▼ GitHub リポジトリ設定（オーナー名・リポジトリ名）
    public const string GitHubOwner = "xiaomi-ops710";
    public const string GitHubRepo = "iCasting";

    // ▼ GitHub Releases（xiaomi-ops710/iCasting）の自動更新確認を有効化（方針 U1: 通知＋ページ誘導のみ）
    public const bool EnableGitHubUpdateChecks = true;

    public const string Repository = GitHubOwner + "/" + GitHubRepo;
    public const string RepositoryUrl = "https://github.com/" + Repository;
    public const string ReleasesUrl = RepositoryUrl + "/releases";
    public const string LatestReleaseApiUrl = "https://api.github.com/repos/" + Repository + "/releases/latest";

    // 外部公式リンク・クレジット
    public const string BonjourDownloadUrl = "https://support.apple.com/kb/DL999";
    public const string BonjourDirectDownloadUrl = "https://download.info.apple.com/Mac_OS_X/061-8098.20100603.gthyu/BonjourPSSetup.exe";
    public const string UpstreamRepoUrl = "https://github.com/xenos1337/AirPlayServer";
    public const string OriginalRepoUrl = "https://github.com/fingergit/airplay2-win";

    // 多重起動防止・設定保存・スタートアップ用識別子
    public const string InstanceMutexName = @"Local\iCasting.Instance";
    public const string ActivateEventName = @"Local\iCasting.Activate";
    public const string ActivatedEventName = @"Local\iCasting.Activated";
    public const string SettingsFolderName = "iCasting";
    public const string LegacySettingsFolderName = "AirPlayServer";
    public const string RunValueName = "iCasting";

    // スクリーンショット保存フォルダ名（ピクチャ配下、AppName 変更に自動追従）
    public static string ScreenshotFolderName
    {
        get
        {
            char[] invalid = System.IO.Path.GetInvalidFileNameChars();
            string cleaned = new string(System.Array.FindAll(
                AppName.ToCharArray(), c => System.Array.IndexOf(invalid, c) < 0)).Trim().TrimEnd('.');
            return cleaned.Length > 0 ? cleaned : SettingsFolderName;
        }
    }
}
