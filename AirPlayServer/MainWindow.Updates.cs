using System;
using System.Threading;
using System.Windows;
using System.Windows.Threading;

namespace AirPlayServer;

// 方針 U1: 新バージョン検知時は通知とリリースノート表示のみ行い、
// ダウンロードページをブラウザで開く（自己置換による破損や誤検知を回避）。
public partial class MainWindow
{
    private static readonly TimeSpan UpdateCheckInterval = TimeSpan.FromDays(1);
    private static readonly TimeSpan UpdateRetryInterval = TimeSpan.FromHours(1);

    private readonly DispatcherTimer updateTimer = new();
    private UpdateWindow? updatePrompt;
    private (UpdateInfo Info, bool Manual)? pendingUpdate;
    private bool updatePromptQueued;
    private bool updatePromptInterrupted;
    private CancellationTokenSource? updateWork;
    private string updateStatus = "";

    private void ScheduleUpdateCheck(TimeSpan interval)
    {
        updateTimer.Stop();
        if (!quitting && settings.CheckForUpdates && UpdateChecker.IsReleaseBuild)
        {
            updateTimer.Interval = interval;
            updateTimer.Start();
        }
    }

    private void UpdateOptionsChanged()
    {
        if (!settings.CheckForUpdates)
        {
            updateWork?.Cancel();
            pendingUpdate = null;
            updateStatus = "";
        }
        ScheduleUpdateCheck(TimeSpan.FromSeconds(10));
        RefreshUpdateStatus();
    }

    private void RefreshUpdateStatus()
    {
        SettingsPageView.ShowUpdateStatus(updateStatus, updateWork != null);
    }

    private async void CheckForUpdates(bool manual = false)
    {
        if (quitting || !settings.CheckForUpdates || !UpdateChecker.IsReleaseBuild ||
            updatePrompt != null || updateWork != null)
        {
            return;
        }

        using CancellationTokenSource work = new();
        updateWork = work;
        updateStatus = manual ? "更新を確認しています..." : "";
        RefreshUpdateStatus();
        TimeSpan next = UpdateCheckInterval;
        try
        {
            UpdateCheckResult result = await UpdateChecker.CheckResultAsync(work.Token);
            work.Token.ThrowIfCancellationRequested();
            pendingUpdate = null;

            if (result.Status == UpdateCheckStatus.UpdateAvailable && result.Update is UpdateInfo update)
            {
                updateStatus = result.FormatStatusMessage(manual, UpdateChecker.CurrentVersion);
                if (manual || update.Tag != settings.IgnoredVersion)
                {
                    pendingUpdate = (update, manual);
                    QueueUpdatePrompt();
                }
            }
            else if (result.Status == UpdateCheckStatus.UpToDate)
            {
                updateStatus = result.FormatStatusMessage(manual, UpdateChecker.CurrentVersion);
            }
            else
            {
                App.LogError("update", $"{result.Status}: {result.ErrorDetail}");
                // 自動チェック時はエラーやダイアログを出さず静かに次回へ回す
                updateStatus = result.FormatStatusMessage(manual, UpdateChecker.CurrentVersion);
                next = UpdateRetryInterval;
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception e)
        {
            if (!work.IsCancellationRequested)
            {
                App.LogError("update", e);
                updateStatus = manual ? "更新を確認できませんでした。しばらくしてからお試しください" : "";
                next = UpdateRetryInterval;
            }
        }
        finally
        {
            if (updateWork == work)
            {
                updateWork = null;
                if (!quitting && !work.IsCancellationRequested)
                {
                    settings.LastUpdateCheck = DateTimeOffset.UtcNow;
                    ScheduleSave();
                    ScheduleUpdateCheck(next);
                }
                RefreshUpdateStatus();
            }
        }
    }

    private void QueueUpdatePrompt()
    {
        if (pendingUpdate == null || updatePromptQueued || quitting)
        {
            return;
        }
        updatePromptQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
        {
            updatePromptQueued = false;
            ShowPendingUpdate();
        });
    }

    private void ShowPendingUpdate()
    {
        if (quitting || updatePrompt != null || pinWindow != null ||
            pendingUpdate is not { } pending || !settings.CheckForUpdates)
        {
            return;
        }
        bool home = !connected && !streaming && !fullscreen && !pip && IsVisible &&
            WindowState != WindowState.Minimized && Win32.IsWindowEnabled(hwnd);
        (UpdateInfo update, bool manual) = pending;
        if (!manual && !home)
        {
            return;
        }

        pendingUpdate = null;
        UpdateWindow prompt = new(update) { Owner = this, MaxHeight = MaxDialogHeight };
        updatePrompt = prompt;
        updatePromptInterrupted = false;
        prompt.ShowDialog();
        updatePrompt = null;
        if (quitting || !settings.CheckForUpdates)
        {
            return;
        }
        if (prompt.Skipped)
        {
            settings.IgnoredVersion = update.Tag;
            ScheduleSave();
        }
        else if (updatePromptInterrupted)
        {
            pendingUpdate = pending;
            QueueUpdatePrompt();
        }
        updateStatus = "";
        RefreshUpdateStatus();
    }

    private void InterruptUpdatePrompt()
    {
        if (updatePrompt != null)
        {
            updatePromptInterrupted = true;
            updatePrompt.Close();
        }
    }
}
