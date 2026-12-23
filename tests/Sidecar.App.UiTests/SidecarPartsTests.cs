using Autofac;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Sidecar.App.Services.Dialogs;
using Sidecar.App.ViewModels;
using Sidecar.App.ViewModels.Lists;
using Sidecar.App.ViewModels.Settings;
using Sidecar.Core.Config;

namespace Sidecar.App.UiTests;

/// <summary>The app's own registrations, with real windows: everything a window needs is there, and dialogs open over the window they're for.</summary>
public sealed class SidecarPartsTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("sidecar-parts").FullName;

    public void Dispose() => Directory.Delete(folder, true);

    [AvaloniaFact]
    public void A_window_and_the_settings_over_it_are_built_from_the_registrations_each_with_its_own_dialogs()
    {
        var store = new SettingsStore(Path.Combine(folder, "settings.yaml"));
        store.SaveConfigFolder(folder);
        var builder = new ContainerBuilder();
        SidecarParts.AddWindowParts(builder);
        SidecarParts.AddThisMachine(builder, store, new WindowLayout());
        using var app = builder.Build();
        using var window = SidecarParts.BeginWindow(app, new Window());
        var main = window.Resolve<MainViewModel>();
        Assert.Same(main.Lists, main.Reference.Lists);   // one of each per window

        var settingsWindow = new Window();
        using var settings = SidecarParts.BeginDialogWindow(window, settingsWindow);
        Assert.NotNull(settings.Resolve<Func<string?, SettingsViewModel>>()(null));
        Assert.Same(settingsWindow, settings.Resolve<Window>());
        Assert.NotSame(window.Resolve<IQuestions>(), settings.Resolve<IQuestions>());
        Assert.Same(main.Lists, settings.Resolve<ListsViewModel>());   // the window's own parts stay the window's
        main.Notes.Dispose();
        main.Lists.Dispose();
    }
}
