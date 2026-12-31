using System;
using System.Threading;
using System.Threading.Tasks;
using Thrift;
using Zaap;

namespace Vulbis.Server.Network
{
    public class ZaapHandler : ZaapService.IAsync
    {
        public Task<string> connect(string gameName, string releaseName, int instanceId, string hash, CancellationToken cancellationToken = default)
        {
            Console.WriteLine($"[Thrift] connect(gameName: {gameName}, releaseName: {releaseName}, instanceId: {instanceId}, hash: {Censura.Valor(hash)})");
            if (!ClientLaunchRegistry.TryConnect(instanceId, hash, out string gameSession))
                throw new TApplicationException(TApplicationException.ExceptionType.InternalError,
                                                "Unknown launcher instance or invalid launch hash");
            return Task.FromResult(gameSession);
        }

        public Task<string> auth_getGameToken(string gameSession, int gameId, CancellationToken cancellationToken = default)
        {
            Console.WriteLine($"[Thrift] auth_getGameToken(gameSession: {Censura.Valor(gameSession)}, gameId: {gameId})");
            if (!ClientLaunchRegistry.TryGetByGameSession(gameSession, out var launch) || launch == null)
                throw new TApplicationException(TApplicationException.ExceptionType.InternalError,
                                                "Unknown or expired game session");
            long accId = launch.AccountId;
            string token = Guid.NewGuid().ToString("N");
            DatabaseManager.SetGameToken(accId, token);
            ClientLaunchRegistry.RegisterToken(accId, token);
            return Task.FromResult(token);
        }

        public Task<string> settings_get(string gameSession, string key, CancellationToken cancellationToken = default)
        {
            Console.WriteLine($"[Thrift] settings_get(gameSession: {Censura.Valor(gameSession)}, key: {key})");
            if (key == "autoConnectType") return Task.FromResult("0");
            if (key == "language" && ClientLaunchRegistry.TryGetByGameSession(gameSession, out var launch) && launch != null)
                return Task.FromResult(launch.Language);
            if (key == "connectionPort")
                return Task.FromResult((ClientLaunchRegistry.TryGetByGameSession(gameSession, out var started) && started != null
                    ? started.Ports : Launcher.LaunchPorts.Classic).Game.ToString());
            throw new TApplicationException(TApplicationException.ExceptionType.MissingResult, "Setting not found");
        }

        public Task<string> userInfo_get(string gameSession, CancellationToken cancellationToken = default)
        {
            Console.WriteLine($"[Thrift] userInfo_get(gameSession: {Censura.Valor(gameSession)})");
            if (!ClientLaunchRegistry.TryGetByGameSession(gameSession, out var launch) || launch == null)
                throw new TApplicationException(TApplicationException.ExceptionType.InternalError,
                                                "Unknown or expired game session");
            long accId = launch.AccountId;
            var account = DatabaseManager.GetAccountById(accId);
            if (account == null)
                throw new TApplicationException(TApplicationException.ExceptionType.InternalError,
                                                "Account no longer exists");
            string login = account.Login;
            string nick = account.Nickname;
            // The same tag the game and the chat service show next to the nickname.
            string tag = GameServerProxy.BuildAccountTag(accId);
            string json = $"{{\"id\":{accId},\"type\":\"ANKAMA\",\"login\":\"{login}\",\"nickname\":\"{nick}\",\"firstname\":\"{nick}\",\"lastname\":\"User\",\"nicknameWithTag\":\"{nick}#{tag}\",\"tag\":\"{tag}\",\"security\":[\"SHIELD\"],\"addedDate\":\"2026-06-21T22:51:08+02:00\",\"locked\":\"0\",\"parentEmailStatus\":null,\"avatar\":\"https://avatar.ankama.com/users/{accId}.png\",\"isGuest\":false,\"isErrored\":false,\"needRefresh\":true,\"isMain\":true,\"active\":true,\"acceptedTermsVersion\":14,\"all\":{{\"CGU\":\"14\"}},\"gameList\":[{{\"isFreeToPlay\":false,\"isFormerSubscriber\":false,\"isSubscribed\":true,\"totalPlayTime\":4065,\"endOfSubscribe\":\"{Subscription.EndDateFor(accId)}\",\"id\":1}}]}}";
            return Task.FromResult(json);
        }

        public Task<bool> updater_isUpdateAvailable(string gameSession, CancellationToken cancellationToken = default)
        {
            Console.WriteLine($"[Thrift] updater_isUpdateAvailable(gameSession: {Censura.Valor(gameSession)})");
            return Task.FromResult(false);
        }
    }
}
