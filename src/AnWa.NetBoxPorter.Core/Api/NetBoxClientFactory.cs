using AnWa.NetBoxPorter.Core.Profiles;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace AnWa.NetBoxPorter.Core.Api;

/// <summary>Creates a <see cref="NetBoxClient"/> for a profile.</summary>
public interface INetBoxClientFactory
{
    NetBoxClient Create(ConnectionProfile profile);
}

/// <summary>Creates HTTP clients with the decrypted token of the profile.</summary>
public sealed class NetBoxClientFactory(ProfileStore store, ILoggerFactory? loggerFactory = null) : INetBoxClientFactory
{
    private readonly ILoggerFactory _loggerFactory = loggerFactory ?? NullLoggerFactory.Instance;

    public NetBoxClient Create(ConnectionProfile profile)
    {
        var transport = new HttpNetBoxTransport(profile, store.UnprotectToken(profile));
        return new NetBoxClient(transport, _loggerFactory.CreateLogger<NetBoxClient>());
    }
}
