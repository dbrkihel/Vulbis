using System;
using System.Globalization;
using System.Threading.Tasks;
using Vulbis.Server.Handlers;
using Vulbis.Server.Managers;

namespace Vulbis.Server.Network
{
    /// <summary>
    /// Ctrl + click on the client's world map, for the staff: the client module sends the
    /// coordinates and the subzone under the mouse -- <c>{"x": 4, "y": -19, "subArea": 95}</c> --
    /// and the account's character goes there, as with «.teleport».
    /// </summary>
    public static partial class ControlApi
    {
        private static readonly TimeSpan TeleportTurnWait = TimeSpan.FromSeconds(5);

        private static Respuesta MapTeleport(string cuerpo, long account)
        {
            var session = InTheWorld(account);
            if (session == null) return Mal(409, "world");
            var match = MapLookup.AtCoordinates((int)Numero(cuerpo, "x"), (int)Numero(cuerpo, "y"), (int)Numero(cuerpo, "subArea"));
            if (match == null) return Mal(404, "map");

            // On the session's turn, so that it does not cross a packet being answered; the command
            // checks the role and the fight, and answers in the chat.
            bool ran = Task.Run(async () =>
            {
                if (!await session.UnoCadaVez.WaitAsync(TeleportTurnWait)) return false;
                try
                {
                    await CommandHandler.ExecuteAsync(session, ".teleport " + match.Map.MapId.ToString(CultureInfo.InvariantCulture));
                    return true;
                }
                finally { session.UnoCadaVez.Release(); }
            }).GetAwaiter().GetResult();
            return ran ? Bien(new { map = match.Map.MapId, now = session.MapId }) : Mal(503, "busy");
        }
    }
}
