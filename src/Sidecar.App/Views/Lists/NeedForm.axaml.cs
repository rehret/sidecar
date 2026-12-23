using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Sidecar.App.ViewModels.Lists;

namespace Sidecar.App.Views.Lists;

public partial class NeedForm : UserControl
{
    private NeedFormViewModel? form;

    public NeedForm()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (form is not null) form.Added -= FocusName;
            form = DataContext as NeedFormViewModel;
            if (form is null) return;
            form.Added += FocusName;
            FocusName();
        };
        KeyDown += OnKey;
    }

    private void FocusName() => Dispatcher.UIThread.Post(() => NameBox.Focus(), DispatcherPriority.Background);

    /// <summary>Enter adds and Escape closes, unless the list of known names is open and takes them.</summary>
    private void OnKey(object? sender, KeyEventArgs e)
    {
        if (form is null || NameBox.IsDropDownOpen || e.Source is Button or ComboBox) return;
        if (e.Key == Key.Enter) form.AddCommand.Execute(null);
        else if (e.Key == Key.Escape) form.CloseCommand.Execute(null);
        else return;
        e.Handled = true;
    }
}
