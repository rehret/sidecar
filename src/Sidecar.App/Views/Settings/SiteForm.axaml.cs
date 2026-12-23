using Avalonia.Controls;
using Sidecar.App.ViewModels.Settings;

namespace Sidecar.App.Views.Settings;

public partial class SiteForm : UserControl
{
    public SiteForm()
    {
        InitializeComponent();
        AttachedToVisualTree += (_, _) => AddressBox.Focus();
    }

    /// <summary>Whether it can be used; says what's missing when not.</summary>
    public bool IsFilledIn()
    {
        if (DataContext is not SiteFormViewModel form) return false;
        // The problem has a line of its own already.
        MissingText.Text = form.Problem is null ? form.Missing : null;
        MissingText.IsVisible = MissingText.Text is not null;
        return form.Missing is null;
    }
}
