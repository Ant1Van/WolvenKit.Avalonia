using Avalonia.Controls;
using Avalonia.Interactivity;
using WolvenKit.App.Scripting;

namespace WolvenKit.Desktop.Views.Dialogs.Windows;

public partial class ScriptSettingsWindow : Window
{
    public ScriptSettingsWindow()
    {
        InitializeComponent();
    }

    public ScriptSettingsWindow(ScriptSettingsDictionary scriptSettings) : this()
    {
        ScriptSettingsPropertyGrid.SetObject(scriptSettings);
    }

    private void OnOkClick(object? sender, RoutedEventArgs e) => Close(true);
    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close(false);
}
