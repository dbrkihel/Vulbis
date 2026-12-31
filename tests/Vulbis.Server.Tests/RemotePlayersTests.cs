using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Thrift.Protocol;
using Thrift.Transport.Client;
using Vulbis.LauncherProtocol;
using Vulbis.Server.Network;
using Xunit;
using Zaap;

namespace Vulbis.Server.Tests;

/// <summary>What a server on the internet owes to players who are not on its own computer.</summary>
public sealed class RemotePlayersTests
{
    [Fact]
    public async Task A_launch_only_answers_whoever_has_its_secret()
    {
        const long account = 7_700_001;
        var launch = ClientLaunchRegistry.Register(account, "", Guid.NewGuid().ToString("N"), "pt", "203.0.113.9");
        try
        {
            var handler = new ZaapHandler();
            await Assert.ThrowsAnyAsync<Exception>(() => AskAsync(handler, game => game.connect("dofus", "dofus3", launch.InstanceId, "guess")));
            string session = await AskAsync(handler, game => game.connect("dofus", "dofus3", launch.InstanceId, launch.Hash));
            Assert.Equal("pt", await AskAsync(handler, game => game.settings_get(session, "language")));
            await Assert.ThrowsAnyAsync<Exception>(() => AskAsync(handler, game => game.userInfo_get("another session")));
        }
        finally { ClientLaunchRegistry.Remove(launch); }
    }

    [Fact]
    public void Nobody_creates_accounts_on_a_server_that_did_not_open_them()
    {
        Assert.False(new ServerSettings().OpenRegistration);
        var answer = ControlApi.Responder("/api/crear-cuenta", "POST", """{"usuario":"stranger","clave":"a long enough one"}""", "203.0.113.9");
        using var body = JsonDocument.Parse(answer!.Value.Json);
        Assert.False(body.RootElement.GetProperty("bien").GetBoolean());
        Assert.Equal("registro-cerrado", body.RootElement.GetProperty("motivo").GetString());
    }

    [Fact]
    public async Task A_client_that_only_trusts_known_authorities_accepts_the_chat_of_a_signed_certificate()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            using var root = Authority("root", null);
            using var middle = Authority("middle", root);
            using var key = RSA.Create(2048);
            var request = new CertificateRequest("CN=play.example.org", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            var names = new SubjectAlternativeNameBuilder();
            names.AddDnsName("play.example.org");
            request.CertificateExtensions.Add(names.Build());
            using var signed = request.Create(middle, DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30), [1, 2, 3]);
            string file = Path.Combine(folder.FullName, "fullchain.pem"), keyFile = Path.Combine(folder.FullName, "privkey.pem");
            File.WriteAllText(file, signed.ExportCertificatePem() + "\n" + middle.ExportCertificatePem() + "\n");
            File.WriteAllText(keyFile, key.ExportPkcs8PrivateKeyPem());

            var (certificate, authorities) = ChatServer.ReadCertificate(file, keyFile);
            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            using var client = new TcpClient();
            await client.ConnectAsync((IPEndPoint)listener.LocalEndpoint);
            _ = ChatServer.HandleClientAsync(await listener.AcceptTcpClientAsync(), certificate, _ => { }, authorities);

            using var tls = new SslStream(client.GetStream());
            await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
            {
                TargetHost = "play.example.org",
                CertificateChainPolicy = new X509ChainPolicy
                {
                    TrustMode = X509ChainTrustMode.CustomRootTrust, CustomTrustStore = { root },
                    RevocationMode = X509RevocationMode.NoCheck, DisableCertificateDownloads = true,
                },
            });
            Assert.True(tls.IsAuthenticated);
        }
        finally { folder.Delete(recursive: true); }
    }

    private static X509Certificate2 Authority(string name, X509Certificate2? signer)
    {
        var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=" + name, key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        DateTimeOffset from = DateTimeOffset.UtcNow.AddDays(-2), to = DateTimeOffset.UtcNow.AddDays(60);
        return signer == null ? request.CreateSelfSigned(from, to) : request.Create(signer, from.AddHours(1), to.AddDays(-1), [9]).CopyWithPrivateKey(key);
    }

    /// <summary>One question as the launcher sends it: in the client's own encoding.</summary>
    private static async Task<T> AskAsync<T>(ZaapHandler handler, Func<ZaapService.Client, Task<T>> question)
    {
        var output = new MemoryStream();
        var input = new MemoryStream();
        var client = new ZaapService.Client(new TBinaryProtocol(new TStreamTransport(input, output, new Thrift.TConfiguration())));
        // The first try only writes: the answer is not there yet.
        try { await question(client); } catch (Thrift.Transport.TTransportException) { }
        byte[] answer = await ZaapOverHttp.AnswerAsync(handler, output.ToArray());
        return await question(new ZaapService.Client(new TBinaryProtocol(new TStreamTransport(new MemoryStream(answer), new MemoryStream(), new Thrift.TConfiguration()))));
    }
}
