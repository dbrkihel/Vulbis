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

            var certificate = ChatCertificate.Read(file, keyFile);
            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            using var client = new TcpClient();
            await client.ConnectAsync((IPEndPoint)listener.LocalEndpoint);
            _ = ChatServer.HandleClientAsync(await listener.AcceptTcpClientAsync(), certificate, _ => { });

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

    [Fact]
    public void A_renewed_chat_certificate_is_shown_without_a_restart_and_a_bad_one_changes_nothing()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            string file = Path.Combine(folder.FullName, "both.pem");
            void Write(string text, int minute)
            {
                File.WriteAllText(file, text);
                File.SetLastWriteTimeUtc(file, new DateTime(2026, 1, 1, 0, minute, 0, DateTimeKind.Utc));
            }
            static string Pem(X509Certificate2 made) => made.ExportCertificatePem() + "\n" + made.GetRSAPrivateKey()!.ExportPkcs8PrivateKeyPem();
            using var first = Authority("first", null);
            using var second = Authority("second", null);
            var said = new List<string>();
            var chat = new ChatCertificate(file, "", said.Add) { Pause = TimeSpan.Zero };

            Assert.Null(chat.Current);
            Write(Pem(first), 1);
            Assert.Equal(first.Thumbprint, chat.Current!.Certificate.Thumbprint);
            Assert.Same(chat.Current, chat.Current);
            Write("half a file", 2);
            Assert.Equal(first.Thumbprint, chat.Current!.Certificate.Thumbprint);
            Assert.Contains("the one before stays", said[^1]);
            Write(Pem(second), 3);
            Assert.Equal(second.Thumbprint, chat.Current!.Certificate.Thumbprint);
        }
        finally { folder.Delete(recursive: true); }
    }

    [Fact]
    public async Task Whoever_has_not_signed_in_to_the_chat_cannot_announce_a_large_message()
    {
        using var input = new MemoryStream([0, 2, 0, 0, 1]);
        bool signedIn = false;
        await ChatServer.ServeAsync(input, () => signedIn = true);
        Assert.Equal(4, input.Position); // Refused on its size, before any of it is read.
        Assert.False(signedIn);
    }

    [Theory]
    [InlineData("play.example.org", "not for play.example.org")]
    [InlineData("203.0.113.9", "not a domain name")]
    [InlineData("localhost", "not a domain name")]
    public void A_domain_is_only_set_with_a_certificate_made_for_it(string domain, string reason)
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            string file = Path.Combine(folder.FullName, "both.pem");
            using var other = Authority("other.example.org", null);
            File.WriteAllText(file, other.ExportCertificatePem() + "\n" + other.GetRSAPrivateKey()!.ExportPkcs8PrivateKeyPem());
            var output = new StringWriter();
            Assert.Equal(1, OwnerCommands.Run(["domain", domain, file, file], () => "", output));
            Assert.Contains(reason, output.ToString());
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
