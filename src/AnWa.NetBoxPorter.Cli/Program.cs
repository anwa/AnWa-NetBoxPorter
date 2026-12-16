using AnWa.NetBoxPorter.Cli;
using AnWa.NetBoxPorter.Core.Api;
using AnWa.NetBoxPorter.Core.Profiles;

using Microsoft.Extensions.DependencyInjection;

// Umlauts in help texts and messages; the Windows console otherwise uses the OEM code page.
Console.OutputEncoding = System.Text.Encoding.UTF8;
Console.InputEncoding = System.Text.Encoding.UTF8;

var services = new ServiceCollection()
    .AddSingleton(_ => ProfileStore.CreateDefault())
    .AddSingleton(provider => new CliHost(
        provider.GetRequiredService<ProfileStore>(),
        loggerFactory => new NetBoxClientFactory(provider.GetRequiredService<ProfileStore>(), loggerFactory),
        Console.Out,
        Console.Error,
        Console.In,
        isInteractive: !Console.IsInputRedirected && !Console.IsOutputRedirected));

using ServiceProvider provider = services.BuildServiceProvider();
return await CliApp.RunAsync(args, provider.GetRequiredService<CliHost>());
