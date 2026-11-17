using Avalonia.Controls;
using Avalonia.Interactivity;
using WolvenKit.Presentation;

namespace WolvenKit.Desktop;

public partial class ProjectSettingsDialog : Window
{
    private readonly WorkbenchViewModel? workbench;
    private bool saving;

    public ProjectSettingsDialog()
    {
        InitializeComponent();
        Closing += (_, e) => e.Cancel = saving;
    }

    internal ProjectSettingsDialog(WorkbenchViewModel workbench, ProjectSettingsDraft draft) : this()
    {
        this.workbench = workbench;
        DataContext = draft;
    }

    private void Cancel(object? sender, RoutedEventArgs e) => Close();

    private async void Save(object? sender, RoutedEventArgs e)
    {
        if (saving || workbench is null || DataContext is not ProjectSettingsDraft draft) return;
        saving = true;
        Form.IsEnabled = false;
        bool saved;
        try { saved = await workbench.SaveProjectSettingsAsync(draft); }
        finally
        {
            saving = false;
            Form.IsEnabled = true;
        }
        if (saved) Close();
        else SaveError.Text = workbench.Error.Length > 0 ? workbench.Error : workbench.Status;
    }
}
