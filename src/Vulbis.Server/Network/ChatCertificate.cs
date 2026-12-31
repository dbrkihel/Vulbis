using System.Net;
using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Vulbis.Server.Network;

/// <summary>
/// The certificate the chat shows: the one in the settings, read again when its file changes, so that a renewal
/// does not take the players out. With none set, one the server makes for itself.
/// </summary>
internal sealed class ChatCertificate(string file, string keyFile, Action<string> log)
{
    /// <summary>A certificate and the ones that signed it.</summary>
    internal sealed record Signed(X509Certificate2 Certificate, X509Certificate2Collection Authorities)
    {
        /// <summary>Whoever signed it goes along: without it a client cannot reach an authority it knows.</summary>
        internal SslStreamCertificateContext Context { get; } = SslStreamCertificateContext.Create(Certificate, Authorities, offline: true);
    }

    /// <summary>How often the file's date is looked at.</summary>
    internal TimeSpan Pause { get; init; } = TimeSpan.FromMinutes(1);

    private readonly Lock _reading = new();
    private Signed? _signed;
    private (DateTime File, DateTime Key) _read;
    private long _lookAgain;

    /// <summary>The certificate to show now, or null when there has never been a good one.</summary>
    internal Signed? Current
    {
        get
        {
            lock (_reading)
            {
                if (_lookAgain != 0 && Environment.TickCount64 < _lookAgain) return _signed;
                _lookAgain = Environment.TickCount64 + (long)Pause.TotalMilliseconds;
                try
                {
                    if (file.Length == 0) return _signed ??= new Signed(SelfSigned(), []);
                    var changed = (File.GetLastWriteTimeUtc(file), File.GetLastWriteTimeUtc(KeyOf(file, keyFile)));
                    if (_signed != null && changed == _read) return _signed;
                    // The one before is not disposed: a client may be coming in with it.
                    _signed = Read(file, keyFile);
                    _read = changed;
                    log($"[Chat Server] Certificate valid until {_signed.Certificate.NotAfter:yyyy-MM-dd}.");
                    if (_signed.Certificate.NotAfter < DateTime.Now) log("[-] Chat Server: that certificate has expired, and clients will refuse it.");
                }
                catch (Exception ex) when (ex is CryptographicException or IOException or UnauthorizedAccessException or ArgumentException)
                {
                    log(_signed == null ? $"[-] Chat Server: no certificate, so there is no chat: {ex.Message}"
                                        : $"[-] Chat Server: the new certificate cannot be read, and the one before stays: {ex.Message}");
                }
                return _signed;
            }
        }
    }

    /// <summary>The certificate of a PEM file, which comes first in it, and the ones that signed it.</summary>
    internal static Signed Read(string file, string keyFile)
    {
        using var read = X509Certificate2.CreateFromPemFile(file, KeyOf(file, keyFile));
        var authorities = new X509Certificate2Collection();
        authorities.ImportFromPemFile(file);
        authorities.RemoveAt(0);
        // Windows does not serve a key that only lives in memory.
        return new Signed(X509CertificateLoader.LoadPkcs12(read.Export(X509ContentType.Pfx), ""), authorities);
    }

    private static string KeyOf(string file, string keyFile) => keyFile.Length == 0 ? file : keyFile;

    private static X509Certificate2 SelfSigned()
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=" + PublicEndpoint.Host, rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var sanBuilder = new SubjectAlternativeNameBuilder();
        sanBuilder.AddIpAddress(IPAddress.Parse("127.0.0.1"));
        sanBuilder.AddDnsName("localhost");
        if (IPAddress.TryParse(PublicEndpoint.Host, out var publicAddress)) sanBuilder.AddIpAddress(publicAddress);
        else sanBuilder.AddDnsName(PublicEndpoint.Host);
        request.CertificateExtensions.Add(sanBuilder.Build());

        request.CertificateExtensions.Add(
            new X509BasicConstraintsExtension(false, false, 0, false));

        request.CertificateExtensions.Add(
            new X509KeyUsageExtension(
                X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment,
                false));

        request.CertificateExtensions.Add(
            new X509EnhancedKeyUsageExtension(
                new OidCollection { new Oid("1.3.6.1.5.5.7.3.1") },
                false));

        var certificate = request.CreateSelfSigned(
            DateTimeOffset.UtcNow.AddDays(-1),
            DateTimeOffset.UtcNow.AddYears(5));
        return X509CertificateLoader.LoadPkcs12(certificate.Export(X509ContentType.Pfx), "", X509KeyStorageFlags.MachineKeySet);
    }
}
