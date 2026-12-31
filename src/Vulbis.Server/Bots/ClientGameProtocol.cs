using Vulbis.Protocol.Game;
using Vulbis.Protocol.Game.Wire;
using Vulbis.Server.Handlers;

namespace Vulbis.Server.Bots;

/// <summary>One Game socket's entry state and the replies required even from an idle client.</summary>
internal sealed class ClientGameProtocol(Func<byte[], Task> write, Action<long>? arrived = null)
{
    private static readonly GameCodec Codec = new();
    private int _selectionSent;
    private bool _fightMapComing;
    private TaskCompletionSource<List<(long Id, string Name)>> _list = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource<long> _selected = new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal Task<List<(long Id, string Name)>> Characters => _list.Task;
    internal Task<long> Selected => _selected.Task;

    internal Task SendAsync(GameRequest request) => write(Codec.Encode(new GameFrame(request, -1)));

    internal async Task BeginAsync(string ticket)
    {
        await SendAsync(new IdentificationRequest(ticket, "es"));
        await SendAsync(new ModdedClientFlagRequest());
        // Suppressed if the welcome included a list; required for a returning fighter.
        await SendAsync(new CharacterListRequest());
    }

    internal void ExpectNewList() => _list = new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal void Close()
    {
        _list.TrySetResult([]);
        _selected.TrySetResult(0);
    }

    internal Task SelectAsync(long characterId)
        => SelectOnceAsync(FightHandler.FightToRejoin(characterId) != null
            ? new CharacterForceSelectionReadyRequest() : new CharacterSelectionRequest(characterId));

    // The list continuation can race the force-selection event. Ordinary selection abandons a fight.
    private Task SelectOnceAsync(GameRequest request)
        => Selected.IsCompleted || Interlocked.Exchange(ref _selectionSent, 1) != 0
            ? Task.CompletedTask : SendAsync(request);

    /// <summary>The messages a simulated player reads, of all that a client is sent.</summary>
    private static readonly System.Collections.Generic.HashSet<string> Attended =
    [
        nameof(CharacterListEvent), nameof(CharacterListWithRemodelingEvent), nameof(CharacterCreationResultEvent),
        nameof(CharacterForceSelectionEvent), nameof(CharacterSelectionEvent), nameof(ContextCreationEvent),
        nameof(MapCurrentEvent), nameof(FightIsTurnReadyEvent), nameof(SequenceEndEvent), nameof(FightStartingEvent),
        nameof(FightTurnEvent), nameof(FightEndEvent), nameof(ChallengeResultEvent), nameof(PlayerFightFriendlyRequestedEvent),
        nameof(ArenaFightPropositionEvent), nameof(ArenaRegistrationStatusEvent), nameof(PartyInvitationEvent),
        nameof(PartyJoinEvent), nameof(PartyNewMemberEvent), nameof(PartyDeletedEvent),
        nameof(PartyInvitationCancelledForGuestEvent), nameof(DungeonMatchmakingReadyCheckEvent),
        nameof(DungeonMatchmakingResultEvent), nameof(DungeonMatchmakingSearchStartedEvent),
        nameof(DungeonMatchmakingStopSearchResponse), nameof(QuestObjectiveValidatedEvent), nameof(QuestStepValidatedEvent),
        nameof(QuestStartedEvent), nameof(QuestValidatedEvent), nameof(GuildInvitedEvent), nameof(ChatChannelMessageEvent),
        nameof(ChatPrivateCopyMessageEvent),
    ];

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<System.Type, bool> AttendedTypes = new();

    /// <summary>
    /// Whether a simulated player reads this. What none does -- who comes and goes on its map, what is
    /// drawn there -- need not be made up and sent to it, and with hundreds on a map that is nearly everything.
    /// </summary>
    internal static bool Attends(System.Type message) => AttendedTypes.GetOrAdd(message, type =>
    {
        for (var t = type; t != null; t = t.BaseType) if (Attended.Contains(t.Name)) return true;
        return false;
    });

    // Skip large snapshots (actors, inventory, combat actions) before materializing their payloads.
    // Headless diagnostics retain the original Any bytes, including unmapped messages and fields.
    internal static GamePayload? Read(byte[] bytes, Action<GameWireEnvelope>? capture = null)
    {
        var envelope = Codec.ReadEnvelope(bytes);
        capture?.Invoke(envelope);
        string alias = envelope.Alias;
        if (GameBindings.StableName(alias) is not { } name || !Attended.Contains(name)) return null;
        var content = GameBindings.DecodePayload(alias, envelope.Content.Value.Span);
        return GameBindings.Kind(content) == envelope.Kind ? content : null;
    }

    internal async Task HandleAsync(GamePayload content)
    {
        switch (content)
        {
            case CharacterListEvent list:
                ReceiveList(list.Characters);
                break;
            case CharacterListWithRemodelingEvent pending:
                ReceiveList(pending.Characters);
                break;
            case CharacterForceSelectionEvent:
                await SelectOnceAsync(new CharacterForceSelectionReadyRequest());
                break;
            case CharacterSelectionEventCaseSuccess success:
                _selected.TrySetResult(success.Value.Character.Id);
                break;
            case CharacterSelectionEventCaseError:
                _selected.TrySetResult(0);
                break;
            case ContextCreationEvent context:
                _fightMapComing = context.Context == GameContext.Fight;
                break;
            case MapCurrentEvent map:
                bool fight = _fightMapComing;
                _fightMapComing = false;
                if (fight) await SendAsync(new FightPingsRequest());
                await SendAsync(new ContextReadyRequest(map.MapId));
                if (!fight)
                {
                    await SendAsync(new MapInformationRequest(checked((int)map.MapId)));
                    arrived?.Invoke(map.MapId);
                }
                break;
            case FightIsTurnReadyEvent:
                await SendAsync(new FightTurnReadyRequest(true));
                break;
            case SequenceEndEvent end:
                await SendAsync(new GameActionAcknowledgementRequest(true, end.ActionId));
                break;
        }
    }

    private void ReceiveList(IReadOnlyList<Character> characters)
    {
        List<(long, string)> cards = new(characters.Count);
        foreach (var character in characters)
            if (character.ComplementCase is CharacterComplementCaseCharacterBasicInformation basic)
                cards.Add((character.Id, basic.Value.Name));
        _list.TrySetResult(cards);
    }
}
