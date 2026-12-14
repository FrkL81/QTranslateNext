using Avalonia.Controls;
using QTranslateNext.App.ViewModels;

namespace QTranslateNext.App;

public partial class SettingsWindow : Window
{
    public SettingsWindow(SettingsViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        viewModel.Closed += (_, _) => Close();
    }
}
