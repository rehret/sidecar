using Avalonia;
using Avalonia.Headless;
using Sidecar.App.UiTests;

[assembly: AvaloniaTestApplication(typeof(HeadlessApp))]

namespace Sidecar.App.UiTests;

/// <summary>Runs Sidecar's app, with its styles, without a screen. With no desktop lifetime it opens no main window and reads no settings.</summary>
public static class HeadlessApp
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UseHeadless(new AvaloniaHeadlessPlatformOptions());
}
