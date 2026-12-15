using Microsoft.DurableTask;
using Microsoft.DurableTask.Testing;
using Microsoft.Extensions.DependencyInjection;
using System.Net;
using System.Net.Sockets;

namespace UnitTestEx.Azure.Functions.Durable.TestHost;

/// <summary>Starts the upstream in-memory <see cref="DurableTaskTestHost"/> on an OS-assigned free port.</summary>
/// <remarks>Without an explicit <see cref="DurableTaskTestHostOptions.Port"/>, the upstream host binds a random, unchecked port, which intermittently fails with "address already in use" when many hosts start in parallel (for example under CI).
/// Use this in place of <see cref="DurableTaskTestHost.StartAsync(Action{DurableTaskRegistry}, DurableTaskTestHostOptions?, CancellationToken)"/> when using the upstream host directly.</remarks>
public static class DurableTaskTestHostFactory
{
    /// <summary>The maximum number of start attempts when the assigned port is taken before the host binds it.</summary>
    private const int MaxAttempts = 5;

    /// <summary>Starts the upstream host, assigning a free port and retrying the residual port race when no port is specified.</summary>
    /// <param name="configure">The SDK registry configuration. It is first invoked against a scratch registry to validate it before anything is started (so keep it a pure registration callback), as the upstream host starts its listener before configuring the registry and does not stop it when configuration fails.</param>
    /// <param name="options">The optional host options. When <see cref="DurableTaskTestHostOptions.Port"/> is set it is used as-is without retry; otherwise a free port is assigned to these options for each attempt.
    /// Its <see cref="DurableTaskTestHostOptions.ConfigureServices"/> is likewise first invoked against a scratch service collection, for the same reason.</param>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
    /// <returns>The started host; the caller owns its lifetime.</returns>
    /// <remarks>A failure while the upstream worker host starts (for example a throwing hosted service) still cannot be cleaned up, as the upstream host provides no handle until started.</remarks>
    public static async Task<DurableTaskTestHost> StartAsync(Action<DurableTaskRegistry> configure, DurableTaskTestHostOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(configure);
        configure(new DurableTaskRegistry());

        options ??= new DurableTaskTestHostOptions();
        options.ConfigureServices?.Invoke(new ServiceCollection());
        if (options.Port.HasValue)
            return await DurableTaskTestHost.StartAsync(configure, options, cancellationToken).ConfigureAwait(false);

        for (int attempt = 1; ; attempt++)
        {
            options.Port = GetFreePort();
            try
            {
                return await DurableTaskTestHost.StartAsync(configure, options, cancellationToken).ConfigureAwait(false);
            }
            catch (IOException ex) when (attempt < MaxAttempts && IsAddressInUse(ex)) { }
        }
    }

    /// <summary>Gets an OS-assigned port that is currently free on both the IPv4 and IPv6 loopback stacks used by 'localhost'.</summary>
    private static int GetFreePort()
    {
        if (Socket.OSSupportsIPv6)
        {
            using var dual = new Socket(AddressFamily.InterNetworkV6, SocketType.Stream, ProtocolType.Tcp) { DualMode = true };
            dual.Bind(new IPEndPoint(IPAddress.IPv6Any, 0));
            return ((IPEndPoint)dual.LocalEndPoint!).Port;
        }

        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        socket.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        return ((IPEndPoint)socket.LocalEndPoint!).Port;
    }

    /// <summary>Determines whether a host start failed only because its port was taken.</summary>
    private static bool IsAddressInUse(Exception ex)
    {
        for (Exception? e = ex; e is not null; e = e.InnerException)
        {
            if (e is SocketException { SocketErrorCode: SocketError.AddressAlreadyInUse })
                return true;
        }

        return false;
    }
}
