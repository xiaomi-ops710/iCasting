using System;
using System.Windows;
using System.Windows.Interop;

namespace AirPlayServer;

public partial class UpdateWindow : Window
{
    private readonly string pageUrl;

    internal UpdateWindow(UpdateInfo update)
    {
        pageUrl = update.PageUrl;
        InitializeComponent();
        UiAnimations.AttachDialogAnimations(this);
        TitleText.Text = $"{AppBranding.AppName} {update.Tag} が公開されています";
        DetailText.Text = $"現在のバージョン: v{UpdateChecker.CurrentVersion}　→　最新: {update.Tag}\nGitHub のダウンロードページから最新版を入手できます。";
        NotesText.Text = update.Notes.Length > 0 ? update.Notes : "リリースノートは記載されていません。";
    }

    public bool Skipped { get; private set; }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        Win32.ApplyModernWindowFrame(new WindowInteropHelper(this).Handle, applyMica: true, forceDark: App.IsForcedDarkTheme);
    }

    private void OpenRelease_Click(object sender, RoutedEventArgs e)
    {
        if (!App.OpenExternal(pageUrl))
        {
            MessageBox.Show(this,
                $"ページを開けませんでした。以下の URL にアクセスしてください。\n\n{pageUrl}",
                AppBranding.AppName, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        Close();
    }

    private void Skip_Click(object sender, RoutedEventArgs e)
    {
        Skipped = true;
        Close();
    }
}
