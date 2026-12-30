using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace AirPlayServer;

public partial class ShortcutsPage : UserControl
{
    private readonly Dictionary<ShortcutActionId, Button> keyButtons = [];
    private readonly Dictionary<ShortcutActionId, TextBlock> keyTexts = [];
    private readonly Dictionary<ShortcutActionId, Button> clearButtons = [];

    private ShortcutManager? manager;
    private Action? onChanged;
    private ShortcutActionId? capturingAction;
    private ShortcutActionId? pendingConflictAction;
    private ShortcutChord pendingConflictChord;

    public ShortcutsPage()
    {
        InitializeComponent();
    }

    internal bool IsCapturing => capturingAction.HasValue;

    internal void Initialize(ShortcutManager shortcutManager, Action changedCallback)
    {
        manager = shortcutManager;
        onChanged = changedCallback;
        BuildGroups();
        RefreshBindings();
    }

    internal void CancelCapture()
    {
        if (!capturingAction.HasValue && !pendingConflictAction.HasValue)
        {
            return;
        }
        capturingAction = null;
        pendingConflictAction = null;
        pendingConflictChord = ShortcutChord.None;
        ConflictBanner.Visibility = Visibility.Collapsed;
        RefreshBindings();
    }

    internal bool HandleCaptureKey(KeyEventArgs e)
    {
        if (manager == null || capturingAction is not ShortcutActionId action)
        {
            return false;
        }

        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (IsModifierKey(key))
        {
            return true;
        }

        if (key == Key.Escape)
        {
            CancelCapture();
            return true;
        }

        int virtualKey = KeyInterop.VirtualKeyFromKey(key);
        if (virtualKey <= 0)
        {
            return true;
        }

        ModifierKeys modifiers = Keyboard.Modifiers;
        bool ctrl = (modifiers & ModifierKeys.Control) != 0;
        bool shift = (modifiers & ModifierKeys.Shift) != 0;
        bool alt = (modifiers & (ModifierKeys.Alt | ModifierKeys.Windows)) != 0;
        ShortcutChord chord = new(virtualKey, ctrl, shift, alt);

        ShortcutActionId? conflict = manager.Catalog.FindConflict(chord, action);
        if (conflict is ShortcutActionId other)
        {
            capturingAction = null;
            pendingConflictAction = action;
            pendingConflictChord = chord;
            string otherLabel = ShortcutManager.GetLabel(other);
            ConflictMessageText.Text = $"「{otherLabel}」に同じキー（{chord.FormatDisplay()}）が割り当てられています。上書きしますか？";
            ConflictBanner.Visibility = Visibility.Visible;
            RefreshBindings();
            return true;
        }

        capturingAction = null;
        pendingConflictAction = null;
        pendingConflictChord = ShortcutChord.None;
        ConflictBanner.Visibility = Visibility.Collapsed;
        manager.SetBinding(action, chord, overwriteConflict: false);
        RefreshBindings();
        onChanged?.Invoke();
        return true;
    }

    private static bool IsModifierKey(Key key) => key is
        Key.LeftCtrl or Key.RightCtrl or
        Key.LeftShift or Key.RightShift or
        Key.LeftAlt or Key.RightAlt or
        Key.LWin or Key.RWin or
        Key.System or Key.DeadCharProcessed;

    private void BuildGroups()
    {
        GroupsPanel.Children.Clear();
        keyButtons.Clear();
        keyTexts.Clear();
        clearButtons.Clear();

        string[] categoryOrder =
        [
            ShortcutManager.CategoryDisplay,
            ShortcutManager.CategoryMedia,
            ShortcutManager.CategoryNavigation,
        ];

        foreach (string category in categoryOrder)
        {
            List<ShortcutActionInfo> items = ShortcutManager.Actions
                .Where(a => a.Category == category)
                .ToList();
            if (items.Count == 0)
            {
                continue;
            }

            TextBlock header = new()
            {
                Text = category,
                Style = (Style)FindResource("SectionHeader"),
            };
            GroupsPanel.Children.Add(header);

            StackPanel rows = new();
            for (int i = 0; i < items.Count; i++)
            {
                ShortcutActionInfo item = items[i];
                if (i > 0)
                {
                    Border divider = new()
                    {
                        Height = 1,
                        Margin = new Thickness(0, 4, 0, 4),
                    };
                    divider.SetResourceReference(Border.BackgroundProperty, "DividerStrokeColorDefaultBrush");
                    rows.Children.Add(divider);
                }

                DockPanel row = new()
                {
                    Margin = new Thickness(0, 5, 0, 5),
                };

                StackPanel rightControls = new()
                {
                    Orientation = Orientation.Horizontal,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(12, 0, 0, 0),
                };
                DockPanel.SetDock(rightControls, Dock.Right);

                TextBlock keyText = new()
                {
                    FontSize = 11.5,
                    FontWeight = FontWeights.SemiBold,
                    VerticalAlignment = VerticalAlignment.Center,
                };
                Button keyButton = new()
                {
                    Content = keyText,
                    Padding = new Thickness(12, 5, 12, 5),
                    MinWidth = 104,
                    Cursor = Cursors.Hand,
                    HorizontalContentAlignment = HorizontalAlignment.Center,
                    Tag = item.Id,
                    ToolTip = "クリックして新しいキー割り当てを入力",
                };
                keyButton.Click += KeyButton_Click;
                keyButtons[item.Id] = keyButton;
                keyTexts[item.Id] = keyText;

                Button clearButton = new()
                {
                    Style = (Style)FindResource("SubtleCloseButton"),
                    Margin = new Thickness(6, 0, 0, 0),
                    Tag = item.Id,
                    ToolTip = "割り当てを解除",
                    Content = new TextBlock
                    {
                        FontFamily = (FontFamily)FindResource("IconFont"),
                        Text = "\uE711",
                        FontSize = 10,
                    },
                };
                clearButton.Click += ClearButton_Click;
                clearButtons[item.Id] = clearButton;

                rightControls.Children.Add(keyButton);
                rightControls.Children.Add(clearButton);

                StackPanel labelPanel = new()
                {
                    VerticalAlignment = VerticalAlignment.Center,
                };
                labelPanel.Children.Add(new TextBlock
                {
                    Text = item.Label,
                    FontSize = 13,
                    FontWeight = FontWeights.Medium,
                });
                TextBlock desc = new()
                {
                    Text = item.Description,
                    Style = (Style)FindResource("Description"),
                    FontSize = 11.5,
                    Margin = new Thickness(0, 1, 0, 0),
                };
                labelPanel.Children.Add(desc);

                row.Children.Add(rightControls);
                row.Children.Add(labelPanel);
                rows.Children.Add(row);
            }

            Border card = new()
            {
                Style = (Style)FindResource("Card"),
                Padding = new Thickness(16, 10, 16, 10),
                Child = rows,
            };
            GroupsPanel.Children.Add(card);
        }
    }

    private void RefreshBindings()
    {
        if (manager == null)
        {
            return;
        }
        foreach (ShortcutActionInfo info in ShortcutManager.Actions)
        {
            ShortcutChord chord = manager.Catalog.Get(info.Id);
            bool isCapturing = capturingAction == info.Id;

            if (keyButtons.TryGetValue(info.Id, out Button? btn) &&
                keyTexts.TryGetValue(info.Id, out TextBlock? txt))
            {
                if (isCapturing)
                {
                    txt.Text = "キーを押してください (Esc で中止)";
                    btn.SetResourceReference(Control.BackgroundProperty, "AccentFillColorDefaultBrush");
                    btn.SetResourceReference(Control.BorderBrushProperty, "AccentFillColorDefaultBrush");
                    btn.SetResourceReference(Control.ForegroundProperty, "TextOnAccentFillColorPrimaryBrush");
                }
                else
                {
                    txt.Text = chord.FormatDisplay();
                    btn.SetResourceReference(Control.BackgroundProperty, "SubtleFillColorSecondaryBrush");
                    btn.SetResourceReference(Control.BorderBrushProperty, "ControlStrokeColorDefaultBrush");
                    if (chord.IsEmpty)
                    {
                        btn.SetResourceReference(Control.ForegroundProperty, "TextFillColorSecondaryBrush");
                    }
                    else
                    {
                        btn.SetResourceReference(Control.ForegroundProperty, "TextFillColorPrimaryBrush");
                    }
                }
            }

            if (clearButtons.TryGetValue(info.Id, out Button? clearBtn))
            {
                clearBtn.Visibility = !isCapturing && !chord.IsEmpty
                    ? Visibility.Visible
                    : Visibility.Collapsed;
            }
        }
    }

    private void KeyButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: ShortcutActionId action })
        {
            return;
        }
        pendingConflictAction = null;
        pendingConflictChord = ShortcutChord.None;
        ConflictBanner.Visibility = Visibility.Collapsed;

        capturingAction = capturingAction == action ? null : action;
        RefreshBindings();
    }

    private void ClearButton_Click(object sender, RoutedEventArgs e)
    {
        if (manager == null || sender is not Button { Tag: ShortcutActionId action })
        {
            return;
        }
        CancelCapture();
        manager.SetBinding(action, ShortcutChord.None, overwriteConflict: false);
        RefreshBindings();
        onChanged?.Invoke();
    }

    private void ConfirmOverwrite_Click(object sender, RoutedEventArgs e)
    {
        if (manager == null || pendingConflictAction is not ShortcutActionId action)
        {
            return;
        }
        ShortcutChord chord = pendingConflictChord;
        pendingConflictAction = null;
        pendingConflictChord = ShortcutChord.None;
        ConflictBanner.Visibility = Visibility.Collapsed;

        manager.SetBinding(action, chord, overwriteConflict: true);
        RefreshBindings();
        onChanged?.Invoke();
    }

    private void CancelConflict_Click(object sender, RoutedEventArgs e)
    {
        CancelCapture();
    }

    private void ResetAll_Click(object sender, RoutedEventArgs e)
    {
        if (manager == null)
        {
            return;
        }
        CancelCapture();
        manager.ResetDefaults();
        RefreshBindings();
        onChanged?.Invoke();
    }
}
