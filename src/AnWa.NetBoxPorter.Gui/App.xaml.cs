using System.Windows;

using AnWa.NetBoxPorter.Core.Api;
using AnWa.NetBoxPorter.Core.Profiles;
using AnWa.NetBoxPorter.Core.Schema;
using AnWa.NetBoxPorter.Gui.Help;
using AnWa.NetBoxPorter.Gui.Windows;

using AnWaSoft.Design.Wpf.Theming;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace AnWa.NetBoxPorter.Gui;

public partial class App : Application
{
    private ServiceProvider? _services;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        HelpContext.Register();
        ProfileStore store = ProfileStore.CreateDefault();
        L.SetLanguage(store.LoadLanguage());

        _services = new ServiceCollection()
            .AddLogging(builder => builder.AddDebug().SetMinimumLevel(LogLevel.Debug))
            .AddSingleton(store)
            .AddSingleton<INetBoxClientFactory>(provider => new NetBoxClientFactory(
                provider.GetRequiredService<ProfileStore>(), provider.GetRequiredService<ILoggerFactory>()))
            .AddSingleton<ConnectionTester>()
            .AddSingleton(_ => SchemaCache.CreateDefault())
            .AddSingleton<ThemeService>()
            .AddTransient<MainWindow>()
            .BuildServiceProvider();

        // Apply the saved theme before the first window is shown.
        _services.GetRequiredService<ThemeService>().Apply(store.LoadTheme() switch
        {
            UiTheme.Light => ThemePreference.Light,
            UiTheme.Dark => ThemePreference.Dark,
            _ => ThemePreference.System,
        });

        MainWindow main = _services.GetRequiredService<MainWindow>();
        MainWindow = main;
        // The window brings itself to the front once, also when another process (for example the setup) started it.
        main.Topmost = true;
        main.ContentRendered += OnFirstRendered;
        main.Show();
    }

    /// <summary>Switches the language: a new main window takes the place of the old one, with the same position and selection.</summary>
    internal void ChangeLanguage(string language, MainWindow current)
    {
        L.SetLanguage(language);
        MainWindow next = _services!.GetRequiredService<MainWindow>();
        next.TakePlaceOf(current);
        MainWindow = next;
        next.Show();

        // The windows of the old language close with their owner.
        current.Close();
        next.Activate();
    }

    private static void OnFirstRendered(object? sender, EventArgs e)
    {
        var window = (Window)sender!;
        window.ContentRendered -= OnFirstRendered;
        window.Activate();
        window.Topmost = false;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _services?.Dispose();
        base.OnExit(e);
    }
}
