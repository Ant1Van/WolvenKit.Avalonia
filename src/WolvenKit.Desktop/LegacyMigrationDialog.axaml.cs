using Avalonia.Controls;
using Avalonia.Interactivity;
using WolvenKit.Presentation;
using WolvenKit.Projects;

namespace WolvenKit.Desktop;

public partial class LegacyMigrationDialog : Window
{
    private readonly WorkbenchViewModel? workbench;
    private readonly ProjectLegacyMigration? migration;
    private LegacyMigrationPlan? plan;
    private CancellationTokenSource? operation;

    public LegacyMigrationDialog()
    {
        InitializeComponent();
        Closing += (_, e) =>
        {
            if (operation is null) return;
            operation.Cancel();
            e.Cancel = true;
        };
    }

    internal LegacyMigrationDialog(WorkbenchViewModel workbench, ProjectLegacyMigration migration) : this()
    {
        this.workbench = workbench;
        this.migration = migration;
        Message.Text = "Preview shows the paths and dependencies before any files are changed.";
    }

    private void InvalidatePreview(object? sender, RoutedEventArgs e)
    {
        if (workbench is null) return;
        plan = null;
        Confirmed.IsChecked = false;
        ApplyButton.IsEnabled = false;
        Rows.ItemsSource = null;
        LayoutDescription.Text = "";
        Message.Text = "Preview the selected migration before applying it.";
    }

    private void UpdateApply(object? sender, RoutedEventArgs e)
    {
        if (workbench is null) return;
        ApplyButton.IsEnabled = operation is null && Confirmed.IsChecked == true &&
            plan?.Items.Any(item => item.State == ProjectItemState.Ready) == true;
    }

    private async void Preview(object? sender, RoutedEventArgs e)
    {
        if (workbench is null || migration is null || operation is not null) return;
        InvalidatePreview(this, e);
        await Run(async token =>
        {
            plan = await workbench.PreviewLegacyMigrationAsync(migration, UseAuthor.IsChecked == true, token);
            if (plan is null)
            {
                Message.Text = workbench.HasError ? workbench.Error : workbench.Status;
                return;
            }
            var layout = plan.Layout;
            LayoutDescription.Text = $"Project {layout.RootPath}\nSource {layout.SourcePath}\nArchive {layout.ArchivePath}\nRaw {layout.RawPath}\nResources {layout.ResourcesPath}" +
                (layout.Notes.Count == 0 ? "" : "\n" + string.Join("\n", layout.Notes));
            Rows.ItemsSource = plan.Items.Select(Describe).ToArray();
            Message.Text = plan.Items.Count == 0 ? "No legacy changes found." :
                "Only ready rows with successful prerequisites are applied. Empty legacy directories are retained.";
        });
    }

    private async void Apply(object? sender, RoutedEventArgs e)
    {
        if (workbench is null || migration is null || operation is not null ||
            Confirmed.IsChecked != true || plan is not { } approved) return;
        plan = null;
        Confirmed.IsChecked = false;
        await Run(async token =>
        {
            var result = await workbench.ApplyLegacyMigrationAsync(migration, approved, token);
            if (result is not null) Rows.ItemsSource = result.Items.Select(Describe).ToArray();
            Message.Text = result is null ? (workbench.HasError ? workbench.Error : workbench.Status) :
                $"{result.State} · {result.Items.Count(item => item.State == ProjectItemState.Applied)} applied. Preview again to continue.";
        });
    }

    private async Task Run(Func<CancellationToken, Task> action)
    {
        using var cancellation = new CancellationTokenSource();
        operation = cancellation;
        PreviewButton.IsEnabled = ApplyButton.IsEnabled = Confirmed.IsEnabled = UseAuthor.IsEnabled = false;
        CancelButton.Content = "Stop";
        try { await action(cancellation.Token); }
        catch (Exception error) { Message.Text = error.Message; }
        finally
        {
            operation = null;
            PreviewButton.IsEnabled = Confirmed.IsEnabled = UseAuthor.IsEnabled = true;
            UpdateApply(this, new RoutedEventArgs());
            CancelButton.Content = "Close";
        }
    }

    private void Cancel(object? sender, RoutedEventArgs e)
    {
        if (operation is { } running) running.Cancel();
        else Close();
    }

    private static string Describe(LegacyMigrationItem item)
    {
        var action = item.Source is null ? $"Create folder {item.Destination}" :
            item.Source == item.Destination ? item.Source : $"{item.Source} → {item.Destination}";
        var dependencies = item.DependsOn.Count == 0 ? "" : $" · requires {string.Join(", ", item.DependsOn.Select(id => id + 1))}";
        var detail = item.Reason is null ? "" : "\n" + item.Reason;
        var recovery = item.RecoveryPath is null ? "" : "\nRecovery: " + item.RecoveryPath;
        return $"{item.Id + 1}. {item.State} · {action}{dependencies}{detail}{recovery}";
    }
}
