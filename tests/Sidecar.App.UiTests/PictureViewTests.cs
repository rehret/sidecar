using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Sidecar.App.Controls;

namespace Sidecar.App.UiTests;

/// <summary>A picture much larger than the space it's shown in.</summary>
public sealed class PictureViewTests
{
    [AvaloniaFact]
    public async Task A_large_picture_is_drawn_from_a_copy_the_size_it_is_shown_at_until_zoomed_past_it()
    {
        using var picture = new WriteableBitmap(new PixelSize(6000, 3000), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
        var view = new PictureView { Source = picture };
        var window = new Window { Width = 600, Height = 400, Content = view };
        window.Show();
        window.UpdateLayout();

        await WaitFor(() => view.ShownCopy is not null);
        Assert.Equal(new PixelSize(600, 300), view.ShownCopy!.PixelSize);   // fits the width, half as tall
        Assert.Same(view.ShownCopy, view.PictureToDraw);

        window.Width = 300;   // a divider dragged: the copy is drawn, a little large, until it's made again
        window.UpdateLayout();
        Assert.Same(view.ShownCopy, view.PictureToDraw);
        await WaitFor(() => view.ShownCopy?.PixelSize.Width == 300);

        view.ZoomBy(4);   // past what the copy has: the picture itself
        Assert.Same(picture, view.PictureToDraw);
        window.Close();
    }

    private static async Task WaitFor(Func<bool> condition)
    {
        for (var tries = 0; tries < 200 && !condition(); tries++)
        {
            await Task.Delay(10);
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Dispatcher.UIThread.RunJobs();
        }
        Assert.True(condition());
    }
}
