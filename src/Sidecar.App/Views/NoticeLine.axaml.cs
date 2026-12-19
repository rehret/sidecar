using Avalonia.Controls;
using Sidecar.App.ViewModels;

namespace Sidecar.App.Views;

public partial class NoticeLine : UserControl
{
    public NoticeLine()
    {
        InitializeComponent();
        PointerEntered += (_, _) => (DataContext as NoticeLineViewModel)?.Hold();
        PointerExited += (_, _) => (DataContext as NoticeLineViewModel)?.Release();
    }
}
