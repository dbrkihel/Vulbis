using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Game = Vulbis.Protocol.Game;
using Vulbis.Server.Handlers;
using Vulbis.Server.Managers;
using Vulbis.Server.Network;

namespace Vulbis.Server.Bots;

internal sealed partial class SimulatedPlayer
{
    private DateTime _nextSocialAt;
    private DateTime _nextChatAt;
    private DateTime _nextFriendAt;
    private DateTime _nextKeyShoppingAt;
    private int _guildAnswerPending;
    private int _chatAnswerPending;
    private volatile string _lastWhisper = "";
    private static readonly ConcurrentDictionary<long, DateTime> MapGreetings = new();
    private static readonly object GreetingGate = new();
    private bool OnSocialFrame(Game.GamePayload content)
    {
        if (content is Game.GuildInvitedEvent)
        {
            if (Interlocked.CompareExchange(ref _guildAnswerPending, 1, 0) == 0)
                _ = AnswerGuildInvitationAsync();
            return true;
        }
        // What it writes itself comes back to it the same way, under the other's name: that is no message to answer.
        if (content is Game.ChatPrivateCopyMessageEvent whisper)
        {
            if (LeadsAnOuting && SessionRegistry.FindByCharacter(whisper.TargetCharacterId) is { } volunteer && PlayerbotDungeonReserve.IsHuman(volunteer)
                && whisper.Content != _lastWhisper && Interlocked.CompareExchange(ref _chatAnswerPending, 1, 0) == 0)
                _ = AnswerVolunteerAsync(volunteer);
            return true;
        }
        if (content is not Game.ChatChannelMessageEvent { Channel: Game.ChatChannel.General } chat
            || PlayerbotOptions?.EnableChat != true || DateTime.UtcNow < _nextChatAt) return false;
        long who = chat.SenderCharacterId;
        if (who == 0 || who == _characterId) return false;
        var sender = SessionRegistry.FindByCharacter(who);
        var me = Session;
        if (sender == null || me == null || sender.State.MapId != me.State.MapId
            || IsEconomicActor(sender.AccountId) || me.State.IsInFight
            || Contacts.Shuts(sender.AccountId, _accountId) || Contacts.Shuts(_accountId, sender.AccountId))
            return false;
        if (!IsGreeting(chat.Content, me.State.CharacterName)) return false;
        var now = DateTime.UtcNow;
        lock (GreetingGate)
        {
            if (MapGreetings.TryGetValue(me.State.MapId, out var until) && until > now) return false;
            if (Interlocked.CompareExchange(ref _chatAnswerPending, 1, 0) != 0) return false;
            _nextChatAt = now.AddMinutes(Math.Max(5, PlayerbotOptions?.SocialCooldownMinutes ?? 15));
            if (MapGreetings.Count >= 2048) MapGreetings.Clear();
            MapGreetings[me.State.MapId] = now.AddMinutes(1);
        }
        _ = GreetAsync(sender.CharacterId, me.State.MapId);
        return true;
    }

    private static readonly string[] Greetings =
        ["salut", "bonjour", "hello", "hola", "olá", "ola ", "oi ", "bom dia", "boa tarde", "boa noite", "eai", "e aí"];

    internal static bool IsGreeting(string text, string name)
        => !string.IsNullOrEmpty(name) && text.Contains(name, StringComparison.OrdinalIgnoreCase)
            && Greetings.Any(hello => text.Contains(hello, StringComparison.OrdinalIgnoreCase));

    private async Task AnswerGuildInvitationAsync()
    {
        try
        {
            await Task.Delay(Random.Shared.Next(1000, 3001));
            if (_closed) return;
            bool accept = PlayerbotOptions?.EnableGuilds == true && GuildStore.GuildOf(_characterId) == null;
            await SendAsync(new Game.GuildInvitationAnswerRequest(accept));
        }
        catch (Exception ex) { SimulatedPlayers.Journal($"{_name}'s guild invitation: {ex.Message}"); }
        finally { Interlocked.Exchange(ref _guildAnswerPending, 0); }
    }

    private async Task GreetAsync(long character, long map)
    {
        try
        {
            await Task.Delay(Random.Shared.Next(1200, 3501));
            var me = Session;
            var other = SessionRegistry.FindByCharacter(character);
            if (_closed || me == null || other == null || me.State.IsInFight
                || me.State.MapId != map || other.State.MapId != map || PlayerbotOptions?.EnableChat != true
                || Contacts.Shuts(other.AccountId, _accountId) || Contacts.Shuts(_accountId, other.AccountId))
                return;
            string greeting = MyLanguage == "pt" ? $"Olá, {other.State.CharacterName}!" : $"Hello {other.State.CharacterName}!";
            await SendAsync(new Game.ChatChannelMessageRequest(greeting, Game.ChatChannel.General));
        }
        catch (Exception ex) { SimulatedPlayers.Journal($"{_name}'s greeting: {ex.Message}"); }
        finally { Interlocked.Exchange(ref _chatAnswerPending, 0); }
    }

    private async Task RememberCompanionAsync(GameSession other)
    {
        if (!IsPlayerbotManaged || other.AccountId == _accountId || DateTime.UtcNow < _nextFriendAt) return;
        _nextFriendAt = DateTime.UtcNow.AddMinutes(5);
        if (Contacts.Shuts(_accountId, other.AccountId) || Contacts.Shuts(other.AccountId, _accountId)
            || Contacts.IsContact(_accountId, other.AccountId) || Contacts.ContactsOf(_accountId).Count >= 32)
            return;
        await SendAsync(new Game.FriendAddRequest(new(new Game.PlayerSearchCaseSearchByCharacterName(
            new(other.State.CharacterName)))));
    }

    private async Task<bool> TryAcquireDungeonKeyAsync(GameSession session, int templateId, int count, CancellationToken stop)
    {
        // A reserved party needs this purchase; it must not preempt itself as an idle errand.
        using var activity = BeginPlayerbotActivity(autonomous: false);
        if (templateId <= 0 || count <= 0 || count > 10) return false;
        if (HowMany(session, templateId) >= count) return true;
        if (!IsPlayerbotManaged || PlayerbotOptions?.EnableEconomy != true || session.State.IsInFight
            || DateTime.UtcNow < _nextKeyShoppingAt) return false;
        _nextKeyShoppingAt = DateTime.UtcNow.AddMinutes(2);
        BeginMarketVisit(session);
        int house = HouseFor(templateId);
        if (house != 0)
            await AtCounterAsync(session, house,
                async () => { await BuyLotsAsync(session, house, templateId, count - HowMany(session, templateId), stop); }, stop);
        if (HowMany(session, templateId) >= count) return true;
        if (RecipeManager.TryGetByResult(templateId, out var recipe)
            && session.State.JobLevel(recipe.JobId) >= recipe.ResultLevel)
        {
            int missing = Math.Min(3, count - HowMany(session, templateId));
            await CraftEachAsync(session, Enumerable.Repeat(templateId, missing).ToList(), stop);
        }
        return HowMany(session, templateId) >= count;
    }
}
