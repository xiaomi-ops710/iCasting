using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace AirPlayServer;

// 環境チェックページから出力するマスク済み診断レポートを生成する。
internal static class DiagnosticReportExporter
{
    private const int MaxLogTailLines = 80;

    public static string BuildReport(
        DiagnosticSnapshot diagnostics,
        Settings settings,
        ApStats stats,
        string hostName,
        string? programPath,
        string? debugLogPath,
        bool receptionPaused,
        IEnumerable<string?>? extraSensitiveTokens = null)
    {
        List<string?> sensitiveTokens =
        [
            Environment.UserName,
            Environment.MachineName,
            hostName,
            settings.DeviceName,
            diagnostics.Network.WifiSsid,
            diagnostics.Network.ProfileName,
            diagnostics.Network.LocalIpv4Address,
        ];
        if (extraSensitiveTokens != null)
        {
            sensitiveTokens.AddRange(extraSensitiveTokens);
        }

        string exeName = !string.IsNullOrWhiteSpace(programPath)
            ? Path.GetFileName(programPath)
            : AppBranding.ExecutableName;
        string maskedPath = !string.IsNullOrWhiteSpace(programPath)
            ? DiagnosticTextMasker.Mask(programPath, sensitiveTokens)
            : "(不明)";

        StringBuilder sb = new();
        sb.AppendLine($"=== {AppBranding.AppName} 診断レポート ===");
        sb.AppendLine($"生成日時 (UTC): {DateTimeOffset.UtcNow:yyyy-MM-dd HH:mm:ss 'UTC'}");
        sb.AppendLine("※ プライバシー保護のため、Wi-Fi SSID・IP アドレス・ホスト名・ユーザー名・端末 ID・PIN はマスクしています。");
        sb.AppendLine();

        sb.AppendLine("[アプリ / 実行環境]");
        sb.AppendLine($"アプリ名: {AppBranding.AppName}");
        sb.AppendLine($"バージョン: {UpdateChecker.CurrentVersion}");
        sb.AppendLine($"実行ファイル: {exeName}");
        sb.AppendLine($"実行パス: {maskedPath}");
        sb.AppendLine($"OS: {RuntimeInformation.OSDescription} ({RuntimeInformation.OSArchitecture})");
        sb.AppendLine($".NET ランタイム: {RuntimeInformation.FrameworkDescription}");
        sb.AppendLine();

        sb.AppendLine("[環境チェック]");
        sb.AppendLine($"良好項目数: {diagnostics.PassedCount} / 4");
        sb.AppendLine($"Bonjour: {FormatBonjourStatus(diagnostics.BonjourStatus)} (error={diagnostics.BonjourError})");
        sb.AppendLine($"接続種別: {diagnostics.Network.ConnectionKind}");
        sb.AppendLine($"Wi-Fi SSID: {(string.IsNullOrWhiteSpace(diagnostics.Network.WifiSsid) ? "(未取得)" : "[マスク済み]")}");
        sb.AppendLine($"位置情報制限による SSID 非表示: {diagnostics.Network.SsidRestrictedByLocationPrivacy}");
        sb.AppendLine($"プロファイル名: {(string.IsNullOrWhiteSpace(diagnostics.Network.ProfileName) ? "(未取得)" : "[マスク済み]")}");
        sb.AppendLine($"ネットワーク種別: {diagnostics.Network.ProfileCategory}");
        sb.AppendLine($"ローカル IPv4: {DiagnosticTextMasker.MaskIpv4Structured(diagnostics.Network.LocalIpv4Address)}");
        sb.AppendLine($"ファイアウォール ({exeName}): {diagnostics.FirewallStatus}");
        sb.AppendLine($"パブリック参考情報モード: {diagnostics.IsPublicInfoOnly}");
        sb.AppendLine($"検出 VPN アダプター数: {diagnostics.Network.ActiveVpnAdapters.Count}");
        sb.AppendLine($"無視中 VPN アダプター数: {settings.IgnoredVpnAdapters.Count}");
        sb.AppendLine();

        sb.AppendLine("[主要設定]");
        sb.AppendLine($"受信機名: {(string.IsNullOrWhiteSpace(settings.DeviceName) ? "[既定の PC 名]" : "[カスタム設定・マスク済み]")}");
        sb.AppendLine($"解像度モード: {(settings.MatchReceiverMonitor ? "モニターに合わせる" : $"カスタム ({settings.CustomWidth}x{settings.CustomHeight})")}");
        sb.AppendLine($"画質プリセット: {settings.QualityPreset}");
        sb.AppendLine($"外観テーマ: {settings.AppTheme}");
        sb.AppendLine($"常に PIN 要求: {settings.RequirePin}");
        sb.AppendLine($"オンデマンド PIN: {settings.OnDemandPin}");
        sb.AppendLine($"動画 URL ストリーミング: {settings.VideoStreaming}");
        sb.AppendLine($"クリーンフィード: {settings.ScreenCastEnabled}");
        sb.AppendLine($"受付一時停止フラグ: {receptionPaused}");
        sb.AppendLine();

        sb.AppendLine("[受信エンジン状態]");
        sb.AppendLine($"サーバー状態: {FormatServerState(stats.ServerState)}");
        sb.AppendLine($"サーバーエラー: {stats.ServerError}");
        unsafe
        {
            string renderer = Marshal.PtrToStringAnsi((nint)stats.Renderer) ?? "";
            sb.AppendLine($"レンダラー: {(renderer.Length > 0 ? renderer : "(未初期化)")}");
        }
        sb.AppendLine($"映像サイズ: {(stats.VideoWidth > 0 && stats.VideoHeight > 0 ? $"{stats.VideoWidth}x{stats.VideoHeight}" : "(なし)")}");
        sb.AppendLine($"表示 FPS / 目標 FPS: {stats.DisplayFps:0.0} / {stats.TargetFps:0}");
        sb.AppendLine($"ビットレート: {stats.BitrateMbps:0.00} Mbps");
        sb.AppendLine($"フレーム: total={stats.TotalFrames}, dropped={stats.DroppedFrames}");
        sb.AppendLine($"音声レート: stream={stats.AudioStreamRate} Hz, device={stats.AudioDeviceRate} Hz");
        sb.AppendLine($"音声エラー: underruns={stats.AudioUnderruns}, dropped={stats.AudioDropped}");
        sb.AppendLine();

        if (!string.IsNullOrWhiteSpace(debugLogPath) && File.Exists(debugLogPath))
        {
            sb.AppendLine("[デバッグログ末尾（マスク済み）]");
            try
            {
                string[] tail = File.ReadLines(debugLogPath).TakeLast(MaxLogTailLines).ToArray();
                foreach (string line in tail)
                {
                    sb.AppendLine(DiagnosticTextMasker.Mask(line, sensitiveTokens));
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                sb.AppendLine($"(ログを読み込めませんでした: {DiagnosticTextMasker.Mask(e.Message, sensitiveTokens)})");
            }
        }
        else
        {
            sb.AppendLine("[デバッグログ]");
            sb.AppendLine("(デバッグログは有効になっていません。必要な場合は --debug を付けて起動してください。)");
        }

        return sb.ToString();
    }

    private static string FormatBonjourStatus(int status) => status switch
    {
        0 => "稼働中",
        Native.BonjourMissing => "未インストール",
        Native.BonjourStopped => "停止中",
        Native.BonjourStartFailed => "起動失敗",
        _ => $"不明 ({status})",
    };

    private static string FormatServerState(int state) => state switch
    {
        Native.ServerRunning => "公開中",
        Native.ServerStarting => "起動中",
        Native.ServerPaused => "受付一時停止中",
        _ => "停止中",
    };
}
