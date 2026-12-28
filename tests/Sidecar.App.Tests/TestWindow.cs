using Autofac;
using Sidecar.App.Services;
using Sidecar.App.Services.Dialogs;
using Sidecar.App.Services.Pictures;
using Sidecar.App.ViewModels;
using Sidecar.Core.Apps;
using Sidecar.Core.Config;
using Sidecar.Core.Notes;

namespace Sidecar.App.Tests;

/// <summary>A window's parts as Sidecar registers them, with stand-ins for the dialogs and for what's outside the app.</summary>
internal static class TestWindow
{
    /// <summary>A window's scope, to take any of its parts from.</summary>
    /// <param name="dialogs">Answers every dialog; none answers none, so a test that opens one fails.</param>
    /// <param name="pictures">Pictures of web pages; none keeps them in a folder that stays empty.</param>
    /// <param name="layout">The window as it was left; none is a window used for the first time.</param>
    public static ILifetimeScope Open(SettingsStore store, AppLauncher launcher, Func<DateTime>? clock = null, IRecycleBin? recycleBin = null, SteamLibrary? steam = null,
        FakeDialogs? dialogs = null, IDesktop? desktop = null, PagePictures? pictures = null, WindowLayout? layout = null, BrowserExtensions? extensions = null)
    {
        var builder = new ContainerBuilder();
        SidecarParts.AddWindowParts(builder);
        builder.RegisterInstance(store);
        builder.RegisterInstance(launcher);
        builder.RegisterInstance(layout ?? new WindowLayout());
        builder.RegisterInstance(clock ?? (() => DateTime.Now));
        builder.RegisterInstance(recycleBin ?? new WindowsRecycleBin());
        builder.RegisterInstance(steam ?? new SteamLibrary(null));
        builder.RegisterInstance(pictures ?? new PagePictures(Path.Combine(Path.GetTempPath(), "sidecar-no-pictures")));
        builder.RegisterInstance(desktop ?? new FakeDesktop());
        if (extensions is not null) builder.RegisterInstance(extensions);
        builder.RegisterInstance(dialogs ?? new FakeDialogs()).As<IQuestions>().As<IFilePickers>().As<IGoalDialogs>().As<IReferenceDialogs>().As<ISettingsDialogs>().As<IJournalDialogs>();
        return builder.Build().BeginLifetimeScope(SidecarParts.WindowScope);
    }

    /// <summary>The window's view model, built the way the app builds it.</summary>
    public static MainViewModel Build(SettingsStore store, AppLauncher launcher, Func<DateTime>? clock = null, IRecycleBin? recycleBin = null, SteamLibrary? steam = null,
        FakeDialogs? dialogs = null, IDesktop? desktop = null, PagePictures? pictures = null, WindowLayout? layout = null, BrowserExtensions? extensions = null) =>
        Open(store, launcher, clock, recycleBin, steam, dialogs, desktop, pictures, layout, extensions).Resolve<MainViewModel>();
}
