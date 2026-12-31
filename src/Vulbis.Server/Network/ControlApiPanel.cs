using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Vulbis.Launcher;
using Vulbis.Server.Bots;
using Vulbis.Server.Handlers;

namespace Vulbis.Server.Network
{
    /// <summary>
    /// What a server window shows and does. No account is behind it: the
    /// window and this process share a key, handed over in the environment by whoever started the server on
    /// this same machine. Without the variable the routes do not exist.
    /// </summary>
    public static partial class ControlApi
    {
        internal const string PanelKeyVariable = "VULBIS_PANEL_KEY";
        /// <summary>Copies asked for by hand, apart from the ones each start makes and rotates.</summary>
        internal const string PanelBackups = "backups-manuais";
        private const int PanelBackupsKept = 20;
        private static readonly string PanelKey = Environment.GetEnvironmentVariable(PanelKeyVariable) ?? "";
        private static readonly SemaphoreSlim PanelBackup = new(1, 1);

        private static Respuesta? PanelRoute(string ruta, string cuerpo)
        {
            const string root = Prefijo + "panel/";
            if (!ruta.StartsWith(root, StringComparison.Ordinal)) return null;
            if (!PanelAllows(PanelKey, Texto(cuerpo, "key"))) return Mal(404, "ruta");
            return ruta[root.Length..] switch
            {
                "state" => PanelState(),
                "announce" => PanelAnnounce(cuerpo),
                "save" => PanelSave(),
                "backup" => PanelBackUp(),
                _ => Mal(404, "ruta"),
            };
        }

        internal static bool PanelAllows(string key, string given)
            => key.Length > 0 && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(key), Encoding.UTF8.GetBytes(given));

        private static Respuesta PanelState()
        {
            using var me = Process.GetCurrentProcess();
            var bots = SimulatedPlayers.ManagedStatus(0);
            return Bien(new
            {
                process = me.Id,
                players = ServerRestart.PlayersInside,
                accounts = ClientLaunchRegistry.ActiveCount,
                bots = bots.InWorld, botsWanted = bots.TargetPopulation, botsFighting = bots.InCombat,
                fights = FightHandler.CombatesEnCurso,
                uptimeSeconds = (long)(DateTime.Now - me.StartTime).TotalSeconds,
                cpuMilliseconds = (long)me.TotalProcessorTime.TotalMilliseconds,
                memory = me.WorkingSet64,
                game = GameServerProxy.IsRunning, login = LauncherProtocol.ZaapServer.IsRunning, database = BaseEnPie(),
                mods = ActiveMods(),
            });
        }

        private static Respuesta PanelAnnounce(string cuerpo)
        {
            string text = Texto(cuerpo, "text").Trim();
            if (text.Length is 0 or > 200) return Mal(400, "text");
            int told = Task.Run(() => CommandHandler.AnnounceToAllAsync("announce.line", text)).GetAwaiter().GetResult();
            Console.WriteLine($"[Panel] Announced to {told} player(s): {text}");
            return Bien(new { told });
        }

        private static Respuesta PanelSave()
        {
            int saved = Task.Run(CommandHandler.SaveEverybodyAsync).GetAwaiter().GetResult();
            return Bien(new { saved });
        }

        private static Respuesta PanelBackUp()
        {
            if (!PanelBackup.Wait(0)) return Mal(409, "busy");
            try
            {
                Task.Run(CommandHandler.SaveEverybodyAsync).GetAwaiter().GetResult();
                var databases = new List<string> { Paths.AuthDb, Paths.WorldDb }.Where(File.Exists);
                string root = Path.Combine(Path.GetDirectoryName(Paths.DatabaseBackupsDir)!, PanelBackups);
                var made = DatabaseBackups.Create(databases, root, PanelBackupsKept);
                Console.WriteLine($"[Panel] Verified backup created in {made.Directory}.");
                return Bien(new { directory = made.Directory });
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
            {
                Console.WriteLine($"[Panel] The backup failed: {ex.Message}");
                return Mal(500, "backup");
            }
            finally { PanelBackup.Release(); }
        }
    }
}
