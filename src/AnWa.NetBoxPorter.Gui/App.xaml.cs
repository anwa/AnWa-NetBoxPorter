using System.Globalization;
using System.Windows;
using System.Windows.Markup;

using AnWa.NetBoxPorter.Core.Api;
using AnWa.NetBoxPorter.Core.Profiles;
using AnWa.NetBoxPorter.Core.Schema;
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

        // The user interface is German; numbers and dates use de-DE.
        CultureInfo culture = CultureInfo.GetCultureInfo("de-DE");
        CultureInfo.DefaultThreadCurrentCulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
        FrameworkElement.LanguageProperty.OverrideMetadata(typeof(FrameworkElement),
            new FrameworkPropertyMetadata(XmlLanguage.GetLanguage(culture.IetfLanguageTag)));

        _services = new ServiceCollection()
            .AddLogging(builder => builder.AddDebug().SetMinimumLevel(LogLevel.Debug))
            .AddSingleton(_ => ProfileStore.CreateDefault())
            .AddSingleton<INetBoxClientFactory>(provider => new NetBoxClientFactory(
                provider.GetRequiredService<ProfileStore>(), provider.GetRequiredService<ILoggerFactory>()))
            .AddSingleton<ConnectionTester>()
            .AddSingleton(_ => SchemaCache.CreateDefault())
            .AddSingleton<ThemeService>()
            .AddTransient<MainWindow>()
            .BuildServiceProvider();

        // Apply the saved theme before the first window is shown.
        _services.GetRequiredService<ThemeService>().Apply(_services.GetRequiredService<ProfileStore>().LoadTheme() switch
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
