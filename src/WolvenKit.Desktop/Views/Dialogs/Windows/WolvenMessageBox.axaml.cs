using System;
using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Media;
using WolvenKit.App.Interaction;
using WolvenKit.Desktop.Views.Templates;

namespace WolvenKit.Desktop.Views.Dialogs.Windows;

public partial class WolvenMessageBox : Window
{
    private WMessageBoxResult _result = WMessageBoxResult.Cancel;

    public WolvenMessageBox()
    {
        InitializeComponent();
    }

    public WolvenMessageBox(
        string text,
        string caption,
        WMessageBoxImage image,
        WMessageBoxButtons buttons,
        string? hyperlink = null,
        string? hyperlinkText = null) : this()
    {
        Title = string.IsNullOrWhiteSpace(caption) ? "WolvenKit" : caption;
        PART_Message.Text = text ?? string.Empty;

        ConfigureIcon(image);
        ConfigureLink(hyperlink, hyperlinkText);
        ConfigureButtons(buttons);
    }

    private void ConfigureIcon(WMessageBoxImage image)
    {
        switch (image)
        {
            case WMessageBoxImage.Error:
                PART_Icon.Kind = "Error";
                PART_Icon.Foreground = SolidColorBrush.Parse("#DF2935");
                break;
            case WMessageBoxImage.Warning:
                PART_Icon.Kind = "Warning";
                PART_Icon.Foreground = SolidColorBrush.Parse("#FFA359");
                break;
            case WMessageBoxImage.Question:
                PART_Icon.Kind = "HelpCircleOutline";
                PART_Icon.Foreground = SolidColorBrush.Parse("#52F1FF");
                break;
            case WMessageBoxImage.Information:
                PART_Icon.Kind = "Info";
                PART_Icon.Foreground = SolidColorBrush.Parse("#52F1FF");
                break;
            default:
                PART_Icon.IsVisible = false;
                break;
        }
    }

    private void ConfigureLink(string? hyperlink, string? hyperlinkText)
    {
        if (string.IsNullOrWhiteSpace(hyperlink))
        {
            return;
        }

        PART_LinkButton.IsVisible = true;
        PART_LinkButton.Content = string.IsNullOrWhiteSpace(hyperlinkText) ? "Open Link" : hyperlinkText;
        PART_LinkButton.Click += (_, _) => OpenUrl(hyperlink);
    }

    private void ConfigureButtons(WMessageBoxButtons buttons)
    {
        switch (buttons)
        {
            case WMessageBoxButtons.Ok:
                AddButton("OK", WMessageBoxResult.OK, isPrimary: true, isDefault: true, isCancel: true);
                break;
            case WMessageBoxButtons.OkCancel:
                AddButton("OK", WMessageBoxResult.OK, isPrimary: true, isDefault: true);
                AddButton("Cancel", WMessageBoxResult.Cancel, isCancel: true);
                break;
            case WMessageBoxButtons.Yes:
                AddButton("Yes", WMessageBoxResult.Yes, isPrimary: true, isDefault: true);
                break;
            case WMessageBoxButtons.YesNo:
                AddButton("Yes", WMessageBoxResult.Yes, isPrimary: true, isDefault: true);
                AddButton("No", WMessageBoxResult.No, isCancel: true);
                break;
            case WMessageBoxButtons.YesNoCancel:
                AddButton("Yes", WMessageBoxResult.Yes, isPrimary: true, isDefault: true);
                AddButton("No", WMessageBoxResult.No);
                AddButton("Cancel", WMessageBoxResult.Cancel, isCancel: true);
                break;
            case WMessageBoxButtons.No:
                AddButton("No", WMessageBoxResult.No, isDefault: true, isCancel: true);
                break;
            default:
                AddButton("OK", WMessageBoxResult.OK, isPrimary: true, isDefault: true, isCancel: true);
                break;
        }
    }

    private void AddButton(string label, WMessageBoxResult result, bool isPrimary = false, bool isDefault = false, bool isCancel = false)
    {
        var btn = new Button
        {
            Content = label,
            MinWidth = 84,
            IsDefault = isDefault,
            IsCancel = isCancel,
        };
        btn.Classes.Add(isPrimary ? "wk-accent" : "wk-surface");
        btn.Click += (_, _) =>
        {
            _result = result;
            Close(_result);
        };
        PART_Buttons.Children.Add(btn);
    }

    private static void OpenUrl(string url)
    {
        try
        {
            if (OperatingSystem.IsMacOS())
            {
                Process.Start(new ProcessStartInfo("open", url) { UseShellExecute = false });
            }
            else if (OperatingSystem.IsLinux())
            {
                Process.Start(new ProcessStartInfo("xdg-open", url) { UseShellExecute = false });
            }
            else
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
        }
        catch
        {
            // Ignore URL launch failures on headless environments.
        }
    }
}
