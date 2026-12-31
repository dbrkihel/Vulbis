using System;
using System.Threading;
using System.Threading.Tasks;

namespace Vulbis.Server.Network;

internal static class CharacterAutosave
{
    internal static async Task RunUntilAsync(Task shutdown)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(5));
        while (!shutdown.IsCompleted)
        {
            var tick = timer.WaitForNextTickAsync().AsTask();
            if (await Task.WhenAny(tick, shutdown).ConfigureAwait(false) == shutdown) break;
            foreach (var session in SessionRegistry.InWorld())
            {
                if (shutdown.IsCompleted) return;
                await SaveAsync(session).ConfigureAwait(false);
            }
        }
    }

    internal static async Task SaveAsync(GameSession session)
    {
        // Quiet is assigned by GameServerProxy from the simulated player's socket.
        if (session.Quiet) return;
        try
        {
            using var turn = await session.TryEnterTurnAsync(TimeSpan.FromMilliseconds(100)).ConfigureAwait(false);
            if (turn == null || !session.IsInWorld || !session.HasCharacter ||
                !SessionRegistry.TryGet(session.Id, out var current) || current != session) return;
            using var actor = SessionContext.Push(session);
            DatabaseManager.SaveCharacter(session.State, timeoutSeconds: 1);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[Autosave] Could not save character {session.CharacterId}: {ex.Message}");
        }
    }
}
