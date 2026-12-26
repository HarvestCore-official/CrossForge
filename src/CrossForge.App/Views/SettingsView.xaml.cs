using System.Windows.Controls;
using System.Windows.Input;
using CrossForge.App.ViewModels;

namespace CrossForge.App.Views;

public partial class SettingsView : UserControl
{
    public SettingsView() => InitializeComponent();

    private async void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (DataContext is SettingsViewModel vm && vm.RecordingTarget is not null)
        {
            e.Handled = true;
            var actualKey = e.Key == Key.System ? e.SystemKey : e.Key;
            await vm.HandleRecordedKeyAsync(actualKey, Keyboard.Modifiers);
        }
    }
}
