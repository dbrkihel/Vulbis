using System.Net.Sockets;
using System.Text;

namespace Vulbis.Server;

/// <summary>
/// Tells systemd how the start is going (sd_notify), so that <c>systemctl start</c> waits until players can come in
/// and fails when they cannot. Without systemd it does nothing.
/// </summary>
internal static class ServiceManager
{
    internal static void Ready() => Tell("READY=1");

    internal static void Stopping() => Tell("STOPPING=1");

    private static void Tell(string state)
    {
        if (Environment.GetEnvironmentVariable("NOTIFY_SOCKET") is not { Length: > 0 } path || !OperatingSystem.IsLinux()) return;
        try
        {
            using var socket = new Socket(AddressFamily.Unix, SocketType.Dgram, ProtocolType.Unspecified);
            // An address that starts with @ is an abstract one, whose first byte is zero.
            socket.Connect(new UnixDomainSocketEndPoint(path[0] == '@' ? '\0' + path[1..] : path));
            socket.Send(Encoding.UTF8.GetBytes(state));
        }
        catch (SocketException ex)
        {
            Console.WriteLine($"[Service] systemd could not be told «{state}»: {ex.Message}");
        }
    }
}
