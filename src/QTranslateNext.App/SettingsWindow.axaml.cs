using Avalonia.Controls;
using QTranslateNext.App.ViewModels;

namespace QTranslateNext.App;

public partial class SettingsWindow : Window
{
    public SettingsWindow(SettingsViewModel viewModel)
    {
        InitializeComponent();
        Icon = AppIcons.CreateWindowIcon();
        DataContext = viewModel;
        Closing += (_, _) => viewModel.RevertIfNotSaved();
        viewModel.Closed += (_, _) => Close();
    }
}
