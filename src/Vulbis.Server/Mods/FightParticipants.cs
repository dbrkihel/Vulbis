using Vulbis.ServerMods;

namespace Vulbis.Server.Mods;

internal static class FightParticipants
{
    internal static IFightParticipantPolicy? Policy => ServerModHooks.Get<IFightParticipantPolicy>();
}
