using Vulbis.Protocol.Game;
using Vulbis.Server.Managers;

namespace Vulbis.Server.Network;

internal static class CharacterSelectionMessages
{
    internal static CharacterSelectionEventCaseSuccess Selected(GameSession owner, DbCharacter character)
        => Success(character, CharacterLookBuilder.SemanticLook(owner, character));

    internal static CharacterSelectionEventCaseSuccess Success(DbCharacter character, EntityLook look)
    {
        var identity = new CharacterBaseInformation(character.Sex == 1 ? Gender.Female : Gender.Male,
            new CharacterBaseInformationComplementCaseNone());
        var appearance = new CharacterLook(look, character.Breed, character.LastConnection, "",
            new CharacterLookComplementCaseBaseInformation(identity));
        var basic = new CharacterBasicInformation(character.Name, character.Level == 0 ? null : character.Level,
            new CharacterBasicInformationComplementCaseCharacterLook(appearance));
        return new(new CharacterSelectionSuccess(new Character(character.Id,
            new CharacterComplementCaseCharacterBasicInformation(basic))));
    }
}
