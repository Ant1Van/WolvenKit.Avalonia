using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using WolvenKit.Presentation;
using WolvenKit.Projects;

namespace WolvenKit.Desktop;

public partial class RecentProjectsDialog : Window
{
    private readonly RecentProjectsStore? store;
    private readonly WorkbenchViewModel? workbench;
    private RecentProjectsSnapshot? snapshot;
    private bool refreshing;
    private bool opening;
    private bool Pinned => Group.SelectedIndex == 1;
    private RecentProject? Selected => Projects.SelectedItem as RecentProject;

    public RecentProjectsDialog()
    {
        InitializeComponent();
        Order.ItemsSource = new[] { "Last opened ↑", "Last opened ↓", "Added ↑", "Added ↓", "Name ↑", "Name ↓" };
        Closing += (_, e) => e.Cancel = opening;
    }

    internal RecentProjectsDialog(WorkbenchViewModel workbench, RecentProjectsStore store) : this()
    {
        this.workbench = workbench;
        this.store = store;
        Reload();
    }

    private void Reload()
    {
        if (store is null) return;
        Perform(() =>
        {
            snapshot = store.Load();
            Render();
        });
    }

    private void Render()
    {
        if (snapshot is null) return;
        var previous = Selected?.Path;
        refreshing = true;
        try
        {
            Order.SelectedIndex = (int)(Pinned ? snapshot.PinnedOrder : snapshot.RecentOrder);
            var entries = snapshot.Query(Pinned, Filter.Text ?? "", (RecentProjectSort)Order.SelectedIndex).ToArray();
            Projects.ItemsSource = entries;
            Projects.SelectedItem = entries.FirstOrDefault(item => item.Path == previous);
            if (entries.Length == 0) Message.Text = Pinned ? "No matching pinned projects." : "No matching recent projects.";
        }
        finally { refreshing = false; }
        UpdateActions(this, null);
    }

    private void UpdateGroup(object? sender, SelectionChangedEventArgs e)
    {
        if (store is not null) Perform(Render);
    }

    private void UpdateFilter(object? sender, TextChangedEventArgs e)
    {
        if (store is not null) Perform(Render);
    }

    private void UpdateOrder(object? sender, SelectionChangedEventArgs e)
    {
        if (refreshing || store is null || Order.SelectedIndex < 0) return;
        Perform(() => { store.SetOrder(Pinned, (RecentProjectSort)Order.SelectedIndex); Reload(); });
    }

    private void UpdateActions(object? sender, SelectionChangedEventArgs? e)
    {
        if (store is null) return;
        var selected = Selected;
        OpenButton.IsEnabled = LocateButton.IsEnabled = RevealButton.IsEnabled =
            PinButton.IsEnabled = RemoveButton.IsEnabled = selected is not null;
        PinButton.Content = selected?.IsPinned == true ? "Unpin" : "Pin";
    }

    private void Back(object? sender, RoutedEventArgs e) => Close();
    private void Pin(object? sender, RoutedEventArgs e) => Change(path => store!.TogglePin(path));
    private void Remove(object? sender, RoutedEventArgs e) => Change(path => store!.Remove(path));

    private void Change(Action<string> action)
    {
        if (Selected is { } item) Perform(() => { action(item.Path); Reload(); });
    }

    private async void Open(object? sender, RoutedEventArgs e) => await OpenSelected(locate: false);
    private async void Locate(object? sender, RoutedEventArgs e) => await OpenSelected(locate: true);

    private async Task OpenSelected(bool locate)
    {
        if (opening || workbench is null || Selected is not { } item) return;
        var path = item.Path;
        locate |= !File.Exists(path);
        opening = true;
        Form.IsEnabled = false;
        bool opened = false;
        try
        {
            if (locate)
            {
                var files = await StorageProvider.OpenFilePickerAsync(new()
                {
                    Title = $"Locate {item.Name}",
                    AllowMultiple = false,
                    FileTypeFilter = [new("WolvenKit Project") { Patterns = ["*.cpmodproj"] }]
                });
                if (files.FirstOrDefault()?.TryGetLocalPath() is not { } selected) return;
                path = selected;
            }
            opened = await workbench.OpenRecentProjectAsync(path, locate ? item.Path : null);
            if (!opened) Message.Text = workbench.HasError ? workbench.Error : workbench.Status;
        }
        catch (Exception error) { Message.Text = error.Message; }
        finally
        {
            opening = false;
            Form.IsEnabled = true;
            if (opened) Close();
        }
    }

    private void Reveal(object? sender, RoutedEventArgs e)
    {
        if (Selected is not { } item) return;
        Perform(() =>
        {
            if (!File.Exists(item.Path)) throw new FileNotFoundException("Project missing. Use Locate to update its path.");
            ProjectPaths.RejectLinks(item.Path);
            var command = OperatingSystem.IsMacOS() ? new ProcessStartInfo("/usr/bin/open") :
                OperatingSystem.IsWindows() ? new ProcessStartInfo("explorer.exe") : new ProcessStartInfo("xdg-open");
            if (OperatingSystem.IsMacOS()) command.ArgumentList.Add("-R");
            command.ArgumentList.Add(OperatingSystem.IsWindows() ? "/select," + item.Path :
                OperatingSystem.IsMacOS() ? item.Path : Path.GetDirectoryName(item.Path)!);
            Process.Start(command)?.Dispose();
        });
    }

    private void Perform(Action action)
    {
        Message.Text = "";
        try { action(); }
        catch (Exception error) { Message.Text = error.Message; }
    }
}
