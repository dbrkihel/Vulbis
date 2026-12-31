using System.Net;
using Vulbis.Launcher;

namespace Vulbis.Server.Network;

/// <summary>
/// Where the players reach this server: what it answers when a client asks which host to connect to.
/// </summary>
/// <remarks>
/// With nothing set it is this same machine, and the ports stay closed to the network
/// (<see cref="ServerBinding"/>). The environment wins over config/server_settings.json, so a service
/// file can set it without touching the settings.
/// </remarks>
public static class PublicEndpoint
{
    private const string Local = "127.0.0.1";

    /// <summary>The name or address the game, the game node and the chat are reached at.</summary>
    public static string Host => HostOf(Setting("VULBIS_PUBLIC_ADDRESS", ServerSettings.Current.PublicAddress));

    /// <summary>The address of the HTTP API as a client writes it, without the final slash.</summary>
    public static string ApiUrl(LaunchPorts ports) => ApiUrlOf(ApiSetting, Host, ports.Haapi);

    /// <summary>Whether players come from other machines.</summary>
    public static bool IsRemote => !IsLoopback(Host);

    /// <summary>
    /// Whether a reverse proxy on this machine answers for the API with HTTPS. The API then stays on the loopback,
    /// so that no password crosses the network in the clear.
    /// </summary>
    public static bool ApiBehindProxy => ApiSetting.StartsWith("https://", StringComparison.OrdinalIgnoreCase);

    private static string ApiSetting => Setting("VULBIS_PUBLIC_API_URL", ServerSettings.Current.PublicApiUrl);

    internal static string HostOf(string configured)
    {
        if (configured.Length == 0) return Local;
        if (Uri.CheckHostName(configured) == UriHostNameType.Unknown)
            throw new InvalidDataException($"PublicAddress has to be a host name or an IP address, without scheme or port: '{configured}'.");
        return configured;
    }

    internal static string ApiUrlOf(string configured, string host, int port)
    {
        if (configured.Length == 0) return $"http://{(IsIpv6(host) ? $"[{host}]" : host)}:{port}";
        if (!Uri.TryCreate(configured, UriKind.Absolute, out var url) || url.Scheme is not ("http" or "https"))
            throw new InvalidDataException($"PublicApiUrl has to start with https:// or http://: '{configured}'.");
        return configured.TrimEnd('/');
    }

    internal static bool IsLoopback(string host)
        => host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
           || IPAddress.TryParse(host, out var address) && IPAddress.IsLoopback(address);

    /// <summary>
    /// Who really asks for a request that came through the proxy: the last address of X-Forwarded-For, the one the
    /// proxy itself wrote. The ones before it are the caller's word, and nobody but the proxy is believed.
    /// </summary>
    internal static string CallerOf(IPAddress peer, string? forwardedFor, bool behindProxy)
    {
        if (behindProxy && IPAddress.IsLoopback(peer) && forwardedFor?.Split(',')[^1].Trim() is { Length: > 0 } last
            && IPAddress.TryParse(last, out var caller))
            return caller.ToString();
        return peer.ToString();
    }

    private static bool IsIpv6(string host) => Uri.CheckHostName(host) == UriHostNameType.IPv6;

    private static string Setting(string variable, string? saved)
        => (Environment.GetEnvironmentVariable(variable) is { Length: > 0 } set ? set : saved ?? "").Trim();
}
