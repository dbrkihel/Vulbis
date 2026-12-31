using System.Net;

namespace Vulbis.Launcher;

/// <summary>What a player types to say which server they play on.</summary>
public static class ServerAddress
{
    private const int PlainPort = 8888;

    /// <summary>
    /// The HTTP APIs that address may mean, the encrypted one first. Empty when it is not an address.
    /// </summary>
    public static IReadOnlyList<string> Candidates(string typed)
    {
        typed = typed.Trim();
        bool chosen = typed.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || typed.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
        if (typed.Length == 0 || !Uri.TryCreate(chosen ? typed : "https://" + typed, UriKind.Absolute, out var url)
            || url.Host.Length == 0 || url.UserInfo.Length > 0) return [];
        if (chosen) return [url.GetLeftPart(UriPartial.Authority)];
        string host = url.HostNameType == UriHostNameType.IPv6 ? $"[{url.IdnHost}]" : url.IdnHost;
        // Uri hides the port when it is the scheme's own.
        bool withPort = !url.IsDefaultPort || typed.EndsWith(":443", StringComparison.Ordinal);
        return withPort ? [$"https://{host}:{url.Port}", $"http://{host}:{url.Port}"] : [$"https://{host}", $"http://{host}:{PlainPort}"];
    }

    /// <summary>Whether a password sent there can be read on the way.</summary>
    public static bool IsExposed(string api)
        => Uri.TryCreate(api, UriKind.Absolute, out var url) && url.Scheme == "http" && !url.IsLoopback
           && !(IPAddress.TryParse(url.IdnHost, out var address) && IPAddress.IsLoopback(address));
}
