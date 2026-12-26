using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using CrossForge.App.ViewModels;

namespace CrossForge.App.Views;

public partial class DesignerView : UserControl
{
    private DesignerViewModel? _subscribedVm;

    public DesignerView()
    {
        InitializeComponent();
        DataContextChanged += OnDesignerDataContextChanged;
        Unloaded += OnDesignerUnloaded;
    }

    private void OnDesignerDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_subscribedVm is not null)
        {
            _subscribedVm.PropertyChanged -= OnViewModelPropertyChanged;
            _subscribedVm = null;
        }

        if (e.NewValue is DesignerViewModel vm)
        {
            _subscribedVm = vm;
            vm.PropertyChanged += OnViewModelPropertyChanged;
        }
    }

    private void OnDesignerUnloaded(object sender, RoutedEventArgs e)
    {
        if (_subscribedVm is not null)
        {
            _subscribedVm.PropertyChanged -= OnViewModelPropertyChanged;
            _subscribedVm = null;
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_subscribedVm is null) return;

        if (e.PropertyName == nameof(DesignerViewModel.IsImportPanelOpen) && _subscribedVm.IsImportPanelOpen)
        {
            FocusTextBoxAsync(ImportCodeTextBox);
        }
        else if (e.PropertyName == nameof(DesignerViewModel.IsPasteCodeBarOpen) && _subscribedVm.IsPasteCodeBarOpen)
        {
            FocusTextBoxAsync(QuickPasteTextBox);
        }
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);

        if (e.Key == Key.V &&
            Keyboard.Modifiers == ModifierKeys.Control &&
            DataContext is DesignerViewModel vm &&
            Keyboard.FocusedElement is not TextBoxBase &&
            Clipboard.ContainsText())
        {
            var clipText = Clipboard.GetText();
            if (vm.TryOpenImportWithClipboardText(clipText))
            {
                FocusTextBoxAsync(ImportCodeTextBox);
                e.Handled = true;
            }
        }
    }

    private void FocusTextBoxAsync(TextBox target)
    {
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (target.IsVisible)
            {
                target.Focus();
                target.SelectAll();
            }
        });
    }
}
