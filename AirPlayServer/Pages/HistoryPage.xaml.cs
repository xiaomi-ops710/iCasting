using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Shapes;

namespace AirPlayServer;

public partial class HistoryPage : UserControl
{
    private DeviceHistoryStore? store;
    private string? activeDeviceKey;
    private Action<DeviceRecord>? onDeviceChanged;
    private Action? onBlockListChanged;

    public HistoryPage()
    {
        InitializeComponent();
    }

    internal void Initialize(
        DeviceHistoryStore store,
        Action<DeviceRecord> onDeviceChanged,
        Action onBlockListChanged)
    {
        this.store = store;
        this.onDeviceChanged = onDeviceChanged;
        this.onBlockListChanged = onBlockListChanged;
        Refresh(null);
    }

    internal void Refresh(string? currentDeviceKey)
    {
        activeDeviceKey = currentDeviceKey;
        if (store == null)
        {
            return;
        }
        IReadOnlyList<DeviceRecord> devices = store.GetAllSortedByRecent();
        DeviceListPanel.Children.Clear();

        EmptyStateCard.Visibility = devices.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ClearButton.Visibility = devices.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        SubtitleText.Text = devices.Count > 0
            ? $"全 {devices.Count} 台を記録済み。端末ごとのニックネーム・初期設定・接続ブロックを管理できます。"
            : "過去にミラーリング・音声接続した端末ごとの個別設定と接続ブロックを管理します。";

        foreach (DeviceRecord device in devices)
        {
            DeviceListPanel.Children.Add(BuildDeviceCard(device));
        }
    }

    private Border BuildDeviceCard(DeviceRecord device)
    {
        bool isActive = !string.IsNullOrEmpty(activeDeviceKey) &&
            string.Equals(device.DeviceKey, activeDeviceKey, StringComparison.OrdinalIgnoreCase);

        Border card = new()
        {
            Style = (Style)FindResource(isActive ? "HighlightCard" : "Card"),
            Padding = new Thickness(16, 14, 16, 14),
            Margin = new Thickness(0, 0, 0, 10),
        };

        StackPanel root = new();
        card.Child = root;

        // 上段ヘッダー
        DockPanel header = new();
        StackPanel rightControls = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(rightControls, Dock.Right);

        CheckBox blockToggle = new()
        {
            Style = (Style)FindResource("ToggleSwitch"),
            IsChecked = device.Blocked,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(10, 0, 0, 0),
            Content = new TextBlock { Text = "ブロック", FontSize = 12 },
            ToolTip = "オンにすると接続を即拒否し、PIN 画面も表示しません",
        };
        blockToggle.Click += (_, _) =>
        {
            device.Blocked = blockToggle.IsChecked == true;
            store?.Save();
            onBlockListChanged?.Invoke();
            onDeviceChanged?.Invoke(device);
            Refresh(activeDeviceKey);
        };
        rightControls.Children.Add(blockToggle);
        header.Children.Add(rightControls);

        Border iconBg = new()
        {
            Width = 38,
            Height = 38,
            CornerRadius = new CornerRadius(19),
            Margin = new Thickness(0, 0, 12, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        iconBg.SetResourceReference(Border.BackgroundProperty, "SubtleFillColorSecondaryBrush");
        DockPanel.SetDock(iconBg, Dock.Left);
        TextBlock glyph = new()
        {
            Text = DeviceHistoryStore.GetDeviceGlyph(device.Model),
            FontSize = 17,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        glyph.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
        glyph.SetResourceReference(TextBlock.ForegroundProperty,
            device.Blocked ? "SystemFillColorCriticalBrush" : "AccentFillColorDefaultBrush");
        iconBg.Child = glyph;
        header.Children.Add(iconBg);

        StackPanel info = new() { VerticalAlignment = VerticalAlignment.Center };
        StackPanel titleRow = new() { Orientation = Orientation.Horizontal };
        titleRow.Children.Add(new TextBlock
        {
            Text = device.DisplayName,
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
        });
        if (isActive)
        {
            titleRow.Children.Add(CreatePill("接続中", "SystemFillColorSuccessBrush"));
        }
        if (device.Blocked)
        {
            titleRow.Children.Add(CreatePill("ブロック中", "SystemFillColorCriticalBrush"));
        }
        info.Children.Add(titleRow);

        string modelText = DeviceHistoryStore.FormatFriendlyModel(device.Model);
        string meta = !string.IsNullOrWhiteSpace(device.Nickname) && !string.IsNullOrWhiteSpace(device.OriginalName)
            ? $"元の名前: {device.OriginalName} · {modelText} · {device.ConnectionCount} 回接続 · 最終: {device.LastConnectedUtc.LocalDateTime:yyyy/MM/dd HH:mm}"
            : $"{modelText} · {device.ConnectionCount} 回接続 · 最終: {device.LastConnectedUtc.LocalDateTime:yyyy/MM/dd HH:mm}";
        TextBlock metaText = new()
        {
            Text = meta,
            Style = (Style)FindResource("Description"),
            FontSize = 11.5,
            Margin = new Thickness(0, 2, 0, 0),
        };
        info.Children.Add(metaText);
        header.Children.Add(info);
        root.Children.Add(header);

        // 下段: 折りたたみ式・端末別設定
        Expander expander = new()
        {
            Style = (Style)FindResource("ModernExpander"),
            Margin = new Thickness(0, 12, 0, 0),
            Header = new TextBlock { Text = "端末別設定（ニックネーム・初期値・映像調整）", FontSize = 12, FontWeight = FontWeights.SemiBold },
        };
        StackPanel body = new();

        // 1. ニックネーム
        DockPanel nickRow = new() { Margin = new Thickness(0, 0, 0, 10) };
        TextBox nickBox = new()
        {
            Width = 240,
            Text = device.Nickname,
            VerticalAlignment = VerticalAlignment.Center,
        };
        DockPanel.SetDock(nickBox, Dock.Right);
        nickBox.TextChanged += (_, _) =>
        {
            device.Nickname = nickBox.Text.Trim();
            store?.Save();
            onDeviceChanged?.Invoke(device);
        };
        nickRow.Children.Add(nickBox);
        nickRow.Children.Add(new TextBlock { Text = "表示ニックネーム", VerticalAlignment = VerticalAlignment.Center });
        body.Children.Add(nickRow);

        // 2. 自動フルスクリーン
        DockPanel fsRow = new() { Margin = new Thickness(0, 0, 0, 10) };
        ComboBox fsCombo = new() { Width = 240, VerticalAlignment = VerticalAlignment.Center };
        fsCombo.Items.Add("共通設定に従う");
        fsCombo.Items.Add("オン");
        fsCombo.Items.Add("オフ");
        fsCombo.SelectedIndex = device.AutoFullscreen switch { true => 1, false => 2, _ => 0 };
        DockPanel.SetDock(fsCombo, Dock.Right);
        fsCombo.SelectionChanged += (_, _) =>
        {
            device.AutoFullscreen = fsCombo.SelectedIndex switch { 1 => true, 2 => false, _ => null };
            store?.Save();
            onDeviceChanged?.Invoke(device);
        };
        fsRow.Children.Add(fsCombo);
        fsRow.Children.Add(new TextBlock { Text = "接続時の自動フルスクリーン", VerticalAlignment = VerticalAlignment.Center });
        body.Children.Add(fsRow);

        // 3. 初期回転角
        DockPanel rotRow = new() { Margin = new Thickness(0, 0, 0, 10) };
        ComboBox rotCombo = new() { Width = 240, VerticalAlignment = VerticalAlignment.Center };
        rotCombo.Items.Add("共通（0°）");
        rotCombo.Items.Add("90°");
        rotCombo.Items.Add("180°");
        rotCombo.Items.Add("270°");
        rotCombo.SelectedIndex = device.InitialRotation switch { 90 => 1, 180 => 2, 270 => 3, _ => 0 };
        DockPanel.SetDock(rotCombo, Dock.Right);
        rotCombo.SelectionChanged += (_, _) =>
        {
            device.InitialRotation = rotCombo.SelectedIndex switch { 1 => 90, 2 => 180, 3 => 270, _ => null };
            store?.Save();
            onDeviceChanged?.Invoke(device);
        };
        rotRow.Children.Add(rotCombo);
        rotRow.Children.Add(new TextBlock { Text = "初期回転角", VerticalAlignment = VerticalAlignment.Center });
        body.Children.Add(rotRow);

        // 4. 画質プリセット
        DockPanel qualRow = new() { Margin = new Thickness(0, 0, 0, 10) };
        ComboBox qualCombo = new() { Width = 240, VerticalAlignment = VerticalAlignment.Center };
        qualCombo.Items.Add("共通設定に従う");
        qualCombo.Items.Add("高画質（30 fps）");
        qualCombo.Items.Add("標準（60 fps・推奨）");
        qualCombo.Items.Add("低遅延（60 fps）");
        qualCombo.SelectedIndex = device.QualityPreset is >= 0 and <= 2 ? device.QualityPreset.Value + 1 : 0;
        DockPanel.SetDock(qualCombo, Dock.Right);
        qualCombo.SelectionChanged += (_, _) =>
        {
            device.QualityPreset = qualCombo.SelectedIndex > 0 ? qualCombo.SelectedIndex - 1 : null;
            store?.Save();
            onDeviceChanged?.Invoke(device);
        };
        qualRow.Children.Add(qualCombo);
        qualRow.Children.Add(new TextBlock { Text = "画質プリセット", VerticalAlignment = VerticalAlignment.Center });
        body.Children.Add(qualRow);

        // 5. 初期音量
        StackPanel volPanel = new() { Margin = new Thickness(0, 0, 0, 10) };
        DockPanel volHeader = new();
        CheckBox volOverride = new()
        {
            Content = "この端末の初期音量を指定",
            IsChecked = device.InitialVolume.HasValue,
            VerticalAlignment = VerticalAlignment.Center,
        };
        TextBlock volValue = new()
        {
            Text = $"{device.InitialVolume ?? 30}%",
            Style = (Style)FindResource("Description"),
            VerticalAlignment = VerticalAlignment.Center,
        };
        DockPanel.SetDock(volValue, Dock.Right);
        volHeader.Children.Add(volValue);
        volHeader.Children.Add(volOverride);
        Slider volSlider = new()
        {
            Minimum = 0,
            Maximum = 100,
            TickFrequency = 1,
            IsSnapToTickEnabled = true,
            Value = device.InitialVolume ?? 30,
            Margin = new Thickness(24, 4, 0, 0),
            IsEnabled = device.InitialVolume.HasValue,
        };
        volOverride.Click += (_, _) =>
        {
            bool enabled = volOverride.IsChecked == true;
            volSlider.IsEnabled = enabled;
            device.InitialVolume = enabled ? (int)Math.Round(volSlider.Value) : null;
            store?.Save();
            onDeviceChanged?.Invoke(device);
        };
        volSlider.ValueChanged += (_, _) =>
        {
            int v = (int)Math.Round(volSlider.Value);
            volValue.Text = $"{v}%";
            if (volOverride.IsChecked == true)
            {
                device.InitialVolume = v;
                store?.Save();
                onDeviceChanged?.Invoke(device);
            }
        };
        volPanel.Children.Add(volHeader);
        volPanel.Children.Add(volSlider);
        body.Children.Add(volPanel);

        // 6. カラー・反転上書きサマリー
        DockPanel colorRow = new() { Margin = new Thickness(0, 0, 0, 10) };
        Button clearColorBtn = new()
        {
            Content = "共通に戻す",
            Padding = new Thickness(10, 4, 10, 4),
            Visibility = device.UseCustomVideoAdjustments ? Visibility.Visible : Visibility.Collapsed,
        };
        DockPanel.SetDock(clearColorBtn, Dock.Right);
        clearColorBtn.Click += (_, _) =>
        {
            device.UseCustomVideoAdjustments = false;
            device.FlipH = false;
            device.FlipV = false;
            device.Brightness = 0.0;
            device.Contrast = 1.0;
            device.Saturation = 1.0;
            store?.Save();
            onDeviceChanged?.Invoke(device);
            Refresh(activeDeviceKey);
        };
        colorRow.Children.Add(clearColorBtn);
        string colorSummary = device.UseCustomVideoAdjustments
            ? $"端末専用: 反転={(device.FlipH ? "左右" : "")}{(device.FlipV ? "上下" : "")}{(!device.FlipH && !device.FlipV ? "なし" : "")} / 明るさ {device.Brightness * 100:+0;-0;0}% / コントラスト {device.Contrast * 100:0}% / 彩度 {device.Saturation * 100:0}%"
            : "共通設定に従う（ミラーリング右サイドバーの「この端末に保存」で登録可能）";
        StackPanel colorText = new();
        colorText.Children.Add(new TextBlock { Text = "カラー・反転プリセット" });
        colorText.Children.Add(new TextBlock { Text = colorSummary, Style = (Style)FindResource("Description"), FontSize = 11 });
        colorRow.Children.Add(colorText);
        body.Children.Add(colorRow);

        // 7. 削除ボタン
        Button deleteBtn = new()
        {
            Content = "この履歴を削除",
            HorizontalAlignment = HorizontalAlignment.Right,
            Padding = new Thickness(12, 5, 12, 5),
        };
        deleteBtn.Click += (_, _) =>
        {
            if (store?.Remove(device.DeviceKey) == true)
            {
                onBlockListChanged?.Invoke();
                Refresh(activeDeviceKey);
            }
        };
        body.Children.Add(deleteBtn);

        expander.Content = body;
        root.Children.Add(expander);
        return card;
    }

    private Border CreatePill(string text, string brushKey)
    {
        Border pill = new()
        {
            Style = (Style)FindResource("StatusPill"),
            Padding = new Thickness(8, 2, 8, 2),
            Margin = new Thickness(8, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        StackPanel sp = new() { Orientation = Orientation.Horizontal };
        Ellipse dot = new() { Width = 6, Height = 6, VerticalAlignment = VerticalAlignment.Center };
        dot.SetResourceReference(Shape.FillProperty, brushKey);
        sp.Children.Add(dot);
        sp.Children.Add(new TextBlock { Text = text, FontSize = 10.5, Margin = new Thickness(5, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        pill.Child = sp;
        return pill;
    }

    private void ClearHistory_Click(object sender, RoutedEventArgs e)
    {
        if (store == null || store.TotalCount == 0)
        {
            return;
        }
        MessageBoxResult result = MessageBox.Show(
            Window.GetWindow(this),
            "接続履歴をクリアしますか？\n\n「はい」: ブロック中の端末を残して履歴をクリア\n「いいえ」: ブロック設定も含めてすべて削除",
            AppBranding.AppName,
            MessageBoxButton.YesNoCancel,
            MessageBoxImage.Question);
        if (result == MessageBoxResult.Cancel)
        {
            return;
        }
        store.ClearHistory(keepBlocked: result == MessageBoxResult.Yes);
        onBlockListChanged?.Invoke();
        Refresh(activeDeviceKey);
    }
}
