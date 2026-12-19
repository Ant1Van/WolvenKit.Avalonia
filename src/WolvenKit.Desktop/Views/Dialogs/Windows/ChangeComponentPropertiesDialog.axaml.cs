using System;
using System.Collections.Generic;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using WolvenKit.App.ViewModels.Dialogs;
using WolvenKit.RED4.Types;
using Window = Avalonia.Controls.Window;

namespace WolvenKit.Desktop.Views.Dialogs.Windows;

public partial class ChangeComponentPropertiesDialog : Window
{
    private static bool s_remember;
    private static string? s_lastComponent;
    private static string? s_lastNewName;
    private static string? s_lastDepotPath;
    private static string? s_lastAppearance;
    private static ulong? s_lastChunkMask;

    private readonly CheckBox[] _bitChecks = new CheckBox[16];
    private ulong _currentMask = ulong.MaxValue;
    private bool _updatingMask;

    public ChangeComponentPropertiesDialogViewModel ViewModel { get; }

    public ChangeComponentPropertiesDialog()
    {
        ViewModel = null!;
        InitializeComponent();
    }

    public ChangeComponentPropertiesDialog(List<string> componentNames)
    {
        ViewModel = new ChangeComponentPropertiesDialogViewModel(componentNames);
        if (s_remember)
        {
            ViewModel.RememberValues = true;
            if (!string.IsNullOrEmpty(s_lastComponent) && ViewModel.ComponentNames.ContainsValue(s_lastComponent))
            {
                ViewModel.ComponentName = s_lastComponent;
            }

            ViewModel.NewComponentName = s_lastNewName ?? string.Empty;
            ViewModel.DepotPath = s_lastDepotPath ?? string.Empty;
            ViewModel.MeshAppearance = s_lastAppearance ?? string.Empty;
            if (s_lastChunkMask.HasValue)
            {
                _currentMask = s_lastChunkMask.Value;
                ViewModel.ChunkMask = (CUInt64)_currentMask;
            }
        }

        DataContext = ViewModel;
        InitializeComponent();

        for (var i = 0; i < _bitChecks.Length; i++)
        {
            var bitIndex = i;
            var cb = new CheckBox
            {
                Content = bitIndex.ToString(),
                Margin = new Thickness(0, 0, 10, 4),
                MinWidth = 44,
            };
            cb.IsCheckedChanged += (_, _) =>
            {
                if (_updatingMask)
                {
                    return;
                }

                if (cb.IsChecked == true)
                {
                    _currentMask |= 1UL << bitIndex;
                }
                else
                {
                    _currentMask &= ~(1UL << bitIndex);
                }

                SyncMaskToTextAndVm();
            };
            _bitChecks[i] = cb;
            ChunkBitsPanel.Children.Add(cb);
        }

        if (s_remember && s_lastChunkMask.HasValue)
        {
            EnableChunkMaskCheckBox.IsChecked = true;
        }

        SyncMaskToControls();
    }

    private void EnableChunkMaskCheckBox_OnChanged(object? sender, RoutedEventArgs e)
    {
        var enabled = EnableChunkMaskCheckBox.IsChecked == true;
        ChunkMaskBox.IsEnabled = enabled;
        ChunkMaskAllButton.IsEnabled = enabled;
        ChunkMaskNoneButton.IsEnabled = enabled;
        ChunkBitsSection.IsVisible = enabled;

        if (enabled)
        {
            SyncMaskToTextAndVm();
        }
        else
        {
            ViewModel.ChunkMask = null;
        }
    }

    private void ChunkMaskBox_OnTextChanged(object? sender, TextChangedEventArgs e)
    {
        if (_updatingMask || EnableChunkMaskCheckBox.IsChecked != true)
        {
            return;
        }

        var raw = (ChunkMaskBox.Text ?? string.Empty).Trim();
        if (TryParseMask(raw, out var parsed))
        {
            _currentMask = parsed;
            ViewModel.ChunkMask = (CUInt64)parsed;
            SyncMaskBitsOnly();
        }
    }

    private void ChunkMaskAllButton_OnClick(object? sender, RoutedEventArgs e)
    {
        _currentMask = ulong.MaxValue;
        SyncMaskToControls();
        ViewModel.ChunkMask = (CUInt64)_currentMask;
    }

    private void ChunkMaskNoneButton_OnClick(object? sender, RoutedEventArgs e)
    {
        _currentMask = 0UL;
        SyncMaskToControls();
        ViewModel.ChunkMask = (CUInt64)_currentMask;
    }

    private void SyncMaskToTextAndVm()
    {
        _updatingMask = true;
        try
        {
            ChunkMaskBox.Text = _currentMask.ToString(CultureInfo.InvariantCulture);
            if (EnableChunkMaskCheckBox.IsChecked == true)
            {
                ViewModel.ChunkMask = (CUInt64)_currentMask;
            }
        }
        finally
        {
            _updatingMask = false;
        }
    }

    private void SyncMaskToControls()
    {
        _updatingMask = true;
        try
        {
            ChunkMaskBox.Text = _currentMask.ToString(CultureInfo.InvariantCulture);
            for (var i = 0; i < _bitChecks.Length; i++)
            {
                _bitChecks[i].IsChecked = (_currentMask & (1UL << i)) != 0;
            }
        }
        finally
        {
            _updatingMask = false;
        }
    }

    private void SyncMaskBitsOnly()
    {
        _updatingMask = true;
        try
        {
            for (var i = 0; i < _bitChecks.Length; i++)
            {
                _bitChecks[i].IsChecked = (_currentMask & (1UL << i)) != 0;
            }
        }
        finally
        {
            _updatingMask = false;
        }
    }

    private static bool TryParseMask(string raw, out ulong value)
    {
        if (raw.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            return ulong.TryParse(raw[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value);
        }

        return ulong.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
    }

    private void CancelButton_OnClick(object? sender, RoutedEventArgs e) => Close(false);

    private void FinishButton_OnClick(object? sender, RoutedEventArgs e)
    {
        s_remember = ViewModel.RememberValues;
        if (s_remember)
        {
            s_lastComponent = ViewModel.ComponentName;
            s_lastNewName = ViewModel.NewComponentName;
            s_lastDepotPath = ViewModel.DepotPath;
            s_lastAppearance = ViewModel.MeshAppearance;
            s_lastChunkMask = EnableChunkMaskCheckBox.IsChecked == true ? _currentMask : null;
        }

        Close(true);
    }
}
