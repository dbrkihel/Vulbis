using Vulbis.Server.Handlers;
using Vulbis.Server.Network;
using Vulbis.ServerMods;

namespace Vulbis.Server.Mods;

internal sealed partial class CharacterWorld
{
    public void Refresh(ICharacterSession controller)
    {
        if (controller is GameSession session)
            _ = FightHandler.RefreshCompanionAutomationAsync(session);
    }
}
