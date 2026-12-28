using Autofac;
using Avalonia.Controls;
using CommunityToolkit.Mvvm.Messaging;
using Sidecar.App.Services;
using Sidecar.App.Services.Dialogs;
using Sidecar.App.Services.Pictures;
using Sidecar.App.ViewModels;
using Sidecar.App.ViewModels.Home;
using Sidecar.App.ViewModels.Lists;
using Sidecar.App.ViewModels.Notes;
using Sidecar.App.ViewModels.Reference;
using Sidecar.App.ViewModels.Settings;
using Sidecar.Core.Apps;
using Sidecar.Core.Config;
using Sidecar.Core.Extensions;
using Sidecar.Core.Notes;

namespace Sidecar.App;

/// <summary>What Sidecar is built from, registered with Autofac: what the whole app shares, and what each window has its own of.</summary>
public static class SidecarParts
{
    /// <summary>The tag of a window's scope: each window has its own screens, messenger and the state its screens share.</summary>
    public const string WindowScope = "window";

    /// <summary>The screens of a window, the state they share and its messenger, one each per window.</summary>
    public static void AddWindowParts(ContainerBuilder builder)
    {
        builder.RegisterType<WeakReferenceMessenger>().As<IMessenger>().InstancePerMatchingLifetimeScope(WindowScope);
        foreach (var type in new[] { typeof(NowPlaying), typeof(GamePages), typeof(GameApps), typeof(StatusLine), typeof(PlaySessions), typeof(NoticeLineViewModel), typeof(MainViewModel) })
            builder.RegisterType(type).InstancePerMatchingLifetimeScope(WindowScope);
        // The notice line follows every screen that says what it did.
        builder.RegisterType<HomeViewModel>().AsSelf().As<ITellsWhatHappened>().InstancePerMatchingLifetimeScope(WindowScope);
        builder.RegisterType<ReferenceViewModel>().AsSelf().As<ITellsWhatHappened>().InstancePerMatchingLifetimeScope(WindowScope);
        // The window disposes these as it closes, in the order that saves what's typed, so the scope doesn't.
        builder.RegisterType<ListsViewModel>().AsSelf().As<ITellsWhatHappened>().InstancePerMatchingLifetimeScope(WindowScope).ExternallyOwned();
        builder.RegisterType<NotesViewModel>().AsSelf().As<ITellsWhatHappened>().InstancePerMatchingLifetimeScope(WindowScope).ExternallyOwned();
        // A new one each time, through Func<string?, SettingsViewModel>.
        builder.RegisterType<SettingsViewModel>();
    }

    /// <summary>The dialogs and the desktop of the window registered in the scope they're asked for in: the main window, or the settings window over it.</summary>
    public static void AddDialogs(ContainerBuilder builder)
    {
        builder.RegisterType<Questions>().As<IQuestions>().InstancePerLifetimeScope();
        builder.RegisterType<FilePickers>().As<IFilePickers>().InstancePerLifetimeScope();
        builder.RegisterType<GoalDialogs>().As<IGoalDialogs>().InstancePerLifetimeScope();
        builder.RegisterType<ReferenceDialog>().As<IReferenceDialogs>().InstancePerLifetimeScope();
        builder.RegisterType<SettingsDialogs>().As<ISettingsDialogs>().InstancePerLifetimeScope();
        builder.RegisterType<JournalDialog>().As<IJournalDialogs>().InstancePerLifetimeScope();
        builder.RegisterType<WindowDesktop>().As<IDesktop>().InstancePerLifetimeScope();
    }

    /// <summary>What every window on this machine shares: the settings, the layout the window was left in, the clock, updates, and what Windows and Steam have.</summary>
    public static void AddThisMachine(ContainerBuilder builder, SettingsStore store, WindowLayout layout)
    {
        builder.RegisterInstance(store);
        builder.RegisterInstance(layout);
        builder.RegisterInstance(AppLauncher.ForThisMachine());
        builder.RegisterInstance<Func<DateTime>>(() => DateTime.Now);
        builder.RegisterType<WindowsRecycleBin>().As<IRecycleBin>().SingleInstance();
        builder.Register(_ => SteamLibrary.ForThisMachine()).SingleInstance();
        builder.RegisterInstance(PagePictures.ForThisMachine);
        builder.RegisterType<VelopackUpdater>().As<IUpdater>().SingleInstance();
        builder.RegisterType<Updates>().SingleInstance();
        builder.Register(c => new BrowserExtensions(c.Resolve<SettingsStore>(), new ExtensionFolders(ExtensionFolders.ForCurrentUser),
            new ChromeStore(new HttpClient { Timeout = TimeSpan.FromMinutes(2) }, BrowserEngine.Shared?.BrowserVersion ?? "0"), BrowserEngine.Shared)).SingleInstance();
        AddDialogs(builder);
    }

    /// <summary>A scope for one window: its own parts, with its dialogs opening over it.</summary>
    public static ILifetimeScope BeginWindow(ILifetimeScope app, Window window) =>
        app.BeginLifetimeScope(WindowScope, scope => scope.RegisterInstance(window).As<Window>().ExternallyOwned());

    /// <summary>A scope for a dialog window over another: what's built in it opens its own dialogs over that window.</summary>
    public static ILifetimeScope BeginDialogWindow(ILifetimeScope owner, Window window) =>
        owner.BeginLifetimeScope(scope => scope.RegisterInstance(window).As<Window>().ExternallyOwned());
}
