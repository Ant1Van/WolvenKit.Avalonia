using Avalonia.Controls;
using WolvenKit.App.ViewModels.Dialogs;

namespace WolvenKit.Desktop.Views.Dialogs.Windows;

public partial class FirstSetupWindow : Window
{
    public FirstSetupWindow()
    {
        InitializeComponent();
    }

    public FirstSetupWindow(FirstSetupViewModel viewModel) : this()
    {
        DataContext = viewModel;

        PART_HelpButton.Click += (_, _) => viewModel.OpenLinkCommand.Execute(viewModel.WikiHelpLink);
        PART_SkipButton.Click += (_, _) => Close(false);
        PART_FinishButton.Click += (_, _) =>
        {
            viewModel.ExecuteFinish();
            Close(true);
        };
    }
}
