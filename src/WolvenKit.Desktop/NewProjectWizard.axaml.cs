using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using WolvenKit.Presentation;

namespace WolvenKit.Desktop;

public partial class NewProjectWizard : Window
{
    public NewProjectWizard() : this(new NewProjectDefaults()) { }

    internal NewProjectWizard(NewProjectDefaults defaults)
    {
        var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        var lastParent = Directory.Exists(defaults.LastParent) ? defaults.LastParent! : documents;
        Model = new(lastParent, defaults.DefaultParent, defaults.Author, defaults.Email);
        InitializeComponent();
        DataContext = Model;
        Model.Validate();
    }

    internal NewProjectWizardViewModel Model { get; }

    private async void ChooseParent(object? sender, RoutedEventArgs e)
    {
        try
        {
            PickerError.IsVisible = false;
            var suggested = Directory.Exists(Model.Parent)
                ? await StorageProvider.TryGetFolderFromPathAsync(Model.Parent)
                : null;
            var folders = await StorageProvider.OpenFolderPickerAsync(new()
            {
                Title = "Select the folder to create the project in",
                AllowMultiple = false,
                SuggestedStartLocation = suggested
            });
            if (folders.FirstOrDefault()?.TryGetLocalPath() is { } parent)
                Model.Parent = parent;
        }
        catch (Exception error)
        {
            PickerError.Text = error.Message;
            PickerError.IsVisible = true;
        }
    }

    private void Back(object? sender, RoutedEventArgs e) => Close(false);

    private void Create(object? sender, RoutedEventArgs e)
    {
        if (Model.Validate()) Close(true);
    }
}
