using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Threading.Tasks;

namespace AirPlayServer;

internal enum BonjourInstallOutcome
{
    AlreadyInstalled,
    Installed,
    Cancelled,
    DownloadFailed,
    SignatureFailed,
    LaunchFailed,
}

internal sealed record BonjourInstallResult(
    BonjourInstallOutcome Outcome,
    string Message,
    string? Detail = null);

internal sealed record BonjourDownloadProgress(
    string StageText,
    double? Percent,
    bool IsIndeterminate);

// Apple 公式サーバーから BonjourPSSetup.exe を直接ダウンロードし、
// タイムスタンプ付き Authenticode 署名（Apple Inc.）を検証したうえで通常表示起動する補助クラス。
// 本体の同梱（再配布）は一切行わない。
internal static class BonjourInstaller
{
    private const long MaxDownloadBytes = 50L * 1024 * 1024;
    private const int DownloadBufferBytes = 64 * 1024;
    private const int ErrorCancelledByUser = 1223;

    private static readonly HttpClient Client = new()
    {
        Timeout = Timeout.InfiniteTimeSpan,
    };

    static BonjourInstaller()
    {
        Client.DefaultRequestHeaders.UserAgent.ParseAdd($"{AppBranding.GitHubRepo}/{AppBranding.DefaultVersion}");
    }

    internal static bool IsTrustedAppleSigner(string? simpleName, string? subject)
    {
        if (!string.Equals(simpleName, "Apple Inc.", StringComparison.Ordinal))
        {
            return false;
        }
        return !string.IsNullOrEmpty(subject) &&
            subject.Contains("O=Apple Inc.", StringComparison.Ordinal);
    }

    internal static async Task<BonjourInstallResult> DownloadVerifyAndInstallAsync(
        Func<bool> isBonjourAlreadyRunning,
        IProgress<BonjourDownloadProgress> progress,
        CancellationToken cancellation)
    {
        if (isBonjourAlreadyRunning())
        {
            return new BonjourInstallResult(
                BonjourInstallOutcome.AlreadyInstalled,
                "Bonjour サービスはすでに稼働しています。");
        }

        string url = AppBranding.BonjourDirectDownloadUrl;
        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) ||
            !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return new BonjourInstallResult(
                BonjourInstallOutcome.DownloadFailed,
                "ダウンロード URL が無効です。",
                url);
        }

        string tempDir = Path.Combine(Path.GetTempPath(), AppBranding.SettingsFolderName);
        string tempPath = Path.Combine(tempDir, $"BonjourPSSetup_{Guid.NewGuid():N}.exe");

        try
        {
            Directory.CreateDirectory(tempDir);
            progress.Report(new BonjourDownloadProgress("Apple 公式サーバーに接続しています...", null, IsIndeterminate: true));

            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation))
            {
                timeout.CancelAfter(TimeSpan.FromMinutes(3));
                using HttpResponseMessage response = await Client.GetAsync(
                    uri, HttpCompletionOption.ResponseHeadersRead, timeout.Token);

                if (!response.IsSuccessStatusCode)
                {
                    return new BonjourInstallResult(
                        BonjourInstallOutcome.DownloadFailed,
                        $"ダウンロードに失敗しました（HTTP {(int)response.StatusCode}）。",
                        response.ReasonPhrase);
                }

                long? totalBytes = response.Content.Headers.ContentLength;
                if (totalBytes is > MaxDownloadBytes)
                {
                    return new BonjourInstallResult(
                        BonjourInstallOutcome.DownloadFailed,
                        "ダウンロードファイルのサイズが想定を超えています。",
                        $"{totalBytes} bytes");
                }

                await using Stream netStream = await response.Content.ReadAsStreamAsync(timeout.Token);
                await using FileStream fileStream = new(
                    tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                    DownloadBufferBytes, useAsync: true);

                byte[] buffer = new byte[DownloadBufferBytes];
                long received = 0;
                long lastReported = 0;
                int read;
                while ((read = await netStream.ReadAsync(buffer, timeout.Token)) > 0)
                {
                    received += read;
                    if (received > MaxDownloadBytes)
                    {
                        return new BonjourInstallResult(
                            BonjourInstallOutcome.DownloadFailed,
                            "ダウンロードファイルのサイズが想定を超えています。");
                    }
                    await fileStream.WriteAsync(buffer.AsMemory(0, read), timeout.Token);

                    if (received - lastReported >= 64 * 1024 || received == totalBytes)
                    {
                        lastReported = received;
                        double recMb = received / (1024.0 * 1024.0);
                        if (totalBytes is > 0)
                        {
                            double totMb = totalBytes.Value / (1024.0 * 1024.0);
                            double pct = Math.Clamp(received * 100.0 / totalBytes.Value, 0.0, 100.0);
                            progress.Report(new BonjourDownloadProgress(
                                $"ダウンロード中... {recMb:0.0} / {totMb:0.0} MB",
                                pct,
                                IsIndeterminate: false));
                        }
                        else
                        {
                            progress.Report(new BonjourDownloadProgress(
                                $"ダウンロード中... {recMb:0.0} MB",
                                null,
                                IsIndeterminate: true));
                        }
                    }
                }
            }

            cancellation.ThrowIfCancellationRequested();

            progress.Report(new BonjourDownloadProgress("Apple Inc. のデジタル署名を検証しています...", null, IsIndeterminate: true));
            string sigDetail = "";
            bool valid = await Task.Run(() => VerifyAppleAuthenticode(tempPath, out sigDetail), cancellation);
            if (!valid)
            {
                return new BonjourInstallResult(
                    BonjourInstallOutcome.SignatureFailed,
                    "デジタル署名の検証に失敗したため、インストーラーを実行せず中止しました。",
                    sigDetail);
            }

            cancellation.ThrowIfCancellationRequested();

            progress.Report(new BonjourDownloadProgress(
                "Apple 公式インストーラーを実行しています（UAC 確認と画面の案内に従ってください）...",
                null,
                IsIndeterminate: true));

            Process? proc;
            try
            {
                // サイレント実行せず、公式インストーラー画面と使用許諾を通常表示する。
                proc = Process.Start(new ProcessStartInfo(tempPath)
                {
                    UseShellExecute = true,
                });
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode == ErrorCancelledByUser)
            {
                return new BonjourInstallResult(
                    BonjourInstallOutcome.Cancelled,
                    "インストールがキャンセルされました。");
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
            {
                return new BonjourInstallResult(
                    BonjourInstallOutcome.LaunchFailed,
                    "インストーラーを起動できませんでした。",
                    ex.Message);
            }

            if (proc == null)
            {
                return new BonjourInstallResult(
                    BonjourInstallOutcome.LaunchFailed,
                    "インストーラープロセスを開始できませんでした。");
            }

            using (proc)
            {
                await proc.WaitForExitAsync(CancellationToken.None);
            }

            return new BonjourInstallResult(
                BonjourInstallOutcome.Installed,
                "インストーラーが終了しました。Bonjour の稼働状態を確認しています...");
        }
        catch (OperationCanceledException)
        {
            return new BonjourInstallResult(
                BonjourInstallOutcome.Cancelled,
                "ダウンロードをキャンセルしました。");
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException)
        {
            return new BonjourInstallResult(
                BonjourInstallOutcome.DownloadFailed,
                "ダウンロード中にエラーが発生しました。公式ページから手動でお試しください。",
                ex.Message);
        }
        finally
        {
            TryDeleteTempFile(tempPath);
        }
    }

    private static void TryDeleteTempFile(string path)
    {
        for (int attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (attempt < 4)
                {
                    Thread.Sleep(250);
                }
            }
        }
    }

    internal static bool VerifyAppleAuthenticode(string filePath, out string detail)
    {
        if (!File.Exists(filePath))
        {
            detail = "File not found.";
            return false;
        }

        Guid action = WinTrustActionGenericVerifyV2;
        nint filePathPtr = 0;
        nint fileInfoPtr = 0;
        WinTrustData trustData = default;
        bool needClose = false;

        try
        {
            filePathPtr = Marshal.StringToCoTaskMemUni(filePath);
            WinTrustFileInfo fileInfo = new()
            {
                cbStruct = (uint)Marshal.SizeOf<WinTrustFileInfo>(),
                pcwszFilePath = filePathPtr,
                hFile = 0,
                pgKnownSubject = 0,
            };
            fileInfoPtr = Marshal.AllocCoTaskMem(Marshal.SizeOf<WinTrustFileInfo>());
            Marshal.StructureToPtr(fileInfo, fileInfoPtr, fDeleteOld: false);

            // dwProvFlags = 0 とすることで、2010 年ビルドのタイムスタンプ付き Apple 署名を正しく有効判定する
            // （WTD_LIFETIME_SIGNING_FLAG を立てると期限切れとして誤判定される）。
            trustData = new WinTrustData
            {
                cbStruct = (uint)Marshal.SizeOf<WinTrustData>(),
                pPolicyCallbackData = 0,
                pSIPClientData = 0,
                dwUIChoice = WtdUiNone,
                fdwRevocationChecks = WtdRevokeNone,
                dwUnionChoice = WtdChoiceFile,
                pFile = fileInfoPtr,
                dwStateAction = WtdStateActionVerify,
                hWVTStateData = 0,
                pwszURLReference = 0,
                dwProvFlags = 0,
                dwUIContext = 0,
                pSignatureSettings = 0,
            };

            int status = WinVerifyTrust(0, ref action, ref trustData);
            needClose = trustData.hWVTStateData != 0;
            if (status != 0)
            {
                detail = $"WinVerifyTrust failed: 0x{status:X8}";
                return false;
            }

            nint provData = WTHelperProvDataFromStateData(trustData.hWVTStateData);
            if (provData == 0)
            {
                detail = "WTHelperProvDataFromStateData returned null.";
                return false;
            }
            nint provSigner = WTHelperGetProvSignerFromChain(provData, 0, fCounterSigner: false, 0);
            if (provSigner == 0)
            {
                detail = "WTHelperGetProvSignerFromChain returned null.";
                return false;
            }
            nint provCert = WTHelperGetProvCertFromChain(provSigner, 0);
            if (provCert == 0)
            {
                detail = "WTHelperGetProvCertFromChain returned null.";
                return false;
            }

            CryptProviderCert pCertStruct = Marshal.PtrToStructure<CryptProviderCert>(provCert);
            if (pCertStruct.pCert == 0)
            {
                detail = "Signer certificate context is null.";
                return false;
            }
            CertContext certCtx = Marshal.PtrToStructure<CertContext>(pCertStruct.pCert);
            if (certCtx.pbCertEncoded == 0 || certCtx.cbCertEncoded == 0 || certCtx.cbCertEncoded > 1024 * 1024)
            {
                detail = "Invalid encoded signer certificate.";
                return false;
            }

            byte[] rawCert = new byte[certCtx.cbCertEncoded];
            Marshal.Copy(certCtx.pbCertEncoded, rawCert, 0, rawCert.Length);
            using X509Certificate2 cert = X509CertificateLoader.LoadCertificate(rawCert);
            string simpleName = cert.GetNameInfo(X509NameType.SimpleName, forIssuer: false);
            string subject = cert.Subject;

            if (!IsTrustedAppleSigner(simpleName, subject))
            {
                detail = $"Unexpected signer: {subject}";
                return false;
            }

            detail = $"Verified: {subject}";
            return true;
        }
        catch (Exception ex)
        {
            detail = ex.Message;
            return false;
        }
        finally
        {
            if (needClose)
            {
                trustData.dwStateAction = WtdStateActionClose;
                _ = WinVerifyTrust(0, ref action, ref trustData);
            }
            if (fileInfoPtr != 0)
            {
                Marshal.FreeCoTaskMem(fileInfoPtr);
            }
            if (filePathPtr != 0)
            {
                Marshal.FreeCoTaskMem(filePathPtr);
            }
        }
    }

    private const uint WtdUiNone = 2;
    private const uint WtdRevokeNone = 0;
    private const uint WtdChoiceFile = 1;
    private const uint WtdStateActionVerify = 1;
    private const uint WtdStateActionClose = 2;

    private static readonly Guid WinTrustActionGenericVerifyV2 =
        new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");

    [StructLayout(LayoutKind.Sequential)]
    private struct WinTrustFileInfo
    {
        public uint cbStruct;
        public nint pcwszFilePath;
        public nint hFile;
        public nint pgKnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WinTrustData
    {
        public uint cbStruct;
        public nint pPolicyCallbackData;
        public nint pSIPClientData;
        public uint dwUIChoice;
        public uint fdwRevocationChecks;
        public uint dwUnionChoice;
        public nint pFile;
        public uint dwStateAction;
        public nint hWVTStateData;
        public nint pwszURLReference;
        public uint dwProvFlags;
        public uint dwUIContext;
        public nint pSignatureSettings;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CryptProviderCert
    {
        public uint cbStruct;
        public nint pCert;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CertContext
    {
        public uint dwCertEncodingType;
        public nint pbCertEncoded;
        public uint cbCertEncoded;
    }

    [DllImport("wintrust.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int WinVerifyTrust(nint hwnd, ref Guid pgActionID, ref WinTrustData pWVTData);

    [DllImport("wintrust.dll", ExactSpelling = true)]
    private static extern nint WTHelperProvDataFromStateData(nint hStateData);

    [DllImport("wintrust.dll", ExactSpelling = true)]
    private static extern nint WTHelperGetProvSignerFromChain(
        nint pProvData, uint idxSigner, [MarshalAs(UnmanagedType.Bool)] bool fCounterSigner, uint idxCounterSigner);

    [DllImport("wintrust.dll", ExactSpelling = true)]
    private static extern nint WTHelperGetProvCertFromChain(nint pSgnr, uint idxCert);
}
