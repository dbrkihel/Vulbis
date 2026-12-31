using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Vulbis.Server.Handlers;
using Vulbis.Server.Managers;
using Vulbis.Server.Network;
using Vulbis.ServerMods;
using Game = Vulbis.Protocol.Game;

namespace Vulbis.Server.Bots;

/// <summary>
/// The bots' guilds. Some have it in them to found one: they save for the guildalogem, name the
/// guild, say whom it is for and how big it may grow. The rest look at the guilds that take people
/// in and ask to join the one that suits them best, as a player reads the guild list.
/// </summary>
internal sealed partial class SimulatedPlayer
{
    /// <summary>The level somebody new starts looking for a guild at, and the one it may found its own.</summary>
    private const int GuildAgeLevel = 10, GuildFounderLevel = 20;

    /// <summary>One bot in so many would rather lead a guild than join one.</summary>
    private const int FoundersOneIn = 19;

    private const int SmallestGuild = 8, LargestGuild = 45;

    /// <summary>What a guild is about, and how it presents itself.</summary>
    internal sealed record GuildTheme(string Title, string Text);

    internal static readonly IReadOnlyList<GuildTheme> GuildThemes =
    [
        new("Missões e exploração", "Guilda para quem gosta de completar missões e conhecer o mundo. Sem pressa, com companhia."),
        new("Masmorras toda semana", "Fazemos masmorras em grupo e ajudamos quem precisa de um chefe. Venha com vontade de jogar junto."),
        new("Ofícios e mercado", "Artesãos, magos e coletores: trocamos recursos e encomendas entre membros."),
        new("Coliseu e duelos", "Para quem gosta de PvP e quer treinar com gente do seu nível."),
        new("Amigos e boa conversa", "Guilda tranquila, de todos os níveis. O importante é ajudar e se divertir."),
    ];

    private static readonly string[] GuildNames =
    [
        "Lobos de Cania", "Os Andarilhos", "Punho de Bonta", "Sombras de Brakmar", "Ordem do Dofus", "Filhos de Astrub",
        "Vento do Norte", "Cavaleiros de Sidimote", "Os Teimosos", "Lua de Amakna", "Guardiões do Zaap", "Corvos de Frigost",
        "Martelo e Bigorna", "Taverna do Bouftou", "Os Sem Pressa", "Aurora", "Dentes de Dragão", "Coração Valente",
        "Herdeiros de Otomai", "Nação Tofu", "Lendas Esquecidas", "Os Imprevisíveis", "Fortuna de Enutrof", "Última Rodada",
        "Clube do Koalak", "Exílio", "Raízes Antigas", "Os Doze e Meio", "Maré Alta", "Irmandade do Trigo",
        "Tempestade", "Pé na Estrada", "Asas de Pandala", "Os Colecionadores", "Meia-Noite", "Pacto de Ferro",
        "Os Vizinhos", "Chama Eterna", "Rota das Especiarias", "Bando do Craqueleur", "Horizonte", "Os Persistentes",
        "Estrela Cadente", "Contos de Taverna", "Névoa de Moon", "Só Mais Uma Masmorra", "Trovão", "Velha Guarda",
    ];

    internal static bool FoundsGuilds(int number) => number % FoundersOneIn == 7;

    /// <summary>What it looks for in a guild; a founder's guild is about the same.</summary>
    internal static int GuildTasteOf(int number) => (number * 7 + number / FoundersOneIn) % GuildThemes.Count;

    internal static string GuildNameOf(int founder, int attempt = 0)
    {
        int n = founder / FoundersOneIn + attempt * 11;
        string name = GuildNames[n % GuildNames.Length];
        return n < GuildNames.Length ? name : $"{name} {(n / GuildNames.Length + 1)}";
    }

    /// <summary>How many a founder wants around at most: some like it small.</summary>
    internal static int GuildSizeOf(int founder) => SmallestGuild + (int)((uint)(founder * 2654435761L) % (LargestGuild - SmallestGuild + 1));

    private IEnumerable<Intent> GuildIntents(GameSession session)
    {
        if (PlayerbotOptions?.EnableGuilds != true || DateTime.UtcNow < _nextSocialAt) yield break;
        int level = session.State.CharacterLevel;
        if (GuildStore.GuildOf(_characterId) is { } guild)
            yield return Wants(PlayerbotActivity.Social, "guild", 0.22, $"sees how «{guild.Name}» is doing", _ => LookAfterGuildAsync(session, guild));
        else if (FoundsGuilds(_number))
        {
            if (level >= GuildFounderLevel)
                yield return Wants(PlayerbotActivity.Social, "guild:found", 0.46, $"wants to found a guild of its own, «{GuildNameOf(_number)}»",
                    stop => FoundGuildAsync(session, stop));
        }
        else if (level >= GuildAgeLevel && GuildSought(level) is { } home)
            yield return Wants(PlayerbotActivity.Social, "guild:join", 0.42, $"asks to join «{home.Name}»", stop => JoinGuildAsync(home, stop));
    }

    private void PutOffSocial()
    {
        int minutes = Math.Max(1, PlayerbotOptions?.SocialCooldownMinutes ?? 15);
        _nextSocialAt = DateTime.UtcNow.AddMinutes(minutes * (0.8 + _dice.NextDouble() * 0.4));
    }

    // ─── Joining ─────────────────────────────────────────────────────────

    private GuildStore.Guild? _guildSought;
    private DateTime _nextGuildLook;

    /// <summary>The guild it has its eye on; it goes through the list only every few minutes.</summary>
    private GuildStore.Guild? GuildSought(int level)
    {
        if (DateTime.UtcNow < _nextGuildLook) return _guildSought;
        _nextGuildLook = DateTime.UtcNow.AddMinutes(4 + 4 * _dice.NextDouble());
        return _guildSought = GuildToJoin(level);
    }

    /// <summary>
    /// Of the bots' guilds with room that take people in on their own, the one that suits it best:
    /// about what it likes, near its level and neither empty nor crowded. A guild led by a person is
    /// only joined when that person asks.
    /// </summary>
    private GuildStore.Guild? GuildToJoin(int level)
    {
        GuildStore.Guild? best = null;
        double most = 0;
        foreach (var guild in GuildStore.AllGuilds())
        {
            if (GuildStore.ProfileOf(guild.Id)?.F5 != GuildHandler.AutomaticRecruitment || GuildStore.LeaderOf(guild.Id) is not { } leader
                || SimulatedPlayers.ManagedBot(leader.CharacterId)?._number is not { } founder) continue;
            int members = GuildStore.Members(guild.Id).Count;
            if (members >= GuildSizeOf(founder)) continue;
            int leads = DatabaseManager.GetCharacterById(leader.CharacterId)?.Level ?? level;
            double suits = (GuildTasteOf(founder) == GuildTasteOf(_number) ? 1.0 : 0.4)
                * (1.2 - Math.Min(1, Math.Abs(leads - level) / 150.0))
                * (0.7 + 0.3 * Math.Min(1, members / 10.0))
                * (0.8 + 0.4 * new Random(HashCode.Combine(_number, founder)).NextDouble());
            if (suits > most) (best, most) = (guild, suits);
        }
        return best;
    }

    private async Task<bool> JoinGuildAsync(GuildStore.Guild home, CancellationToken stop)
    {
        PutOffSocial();
        _nextGuildLook = default;
        await SendAsync(new Game.GuildJoinAutomaticallyRequest(checked((int)home.Id)));
        await Task.Delay(600, stop);
        if (GuildStore.GuildOf(_characterId)?.Id != home.Id) return false;
        PlayerbotTally.Count("guild members");
        return true;
    }

    // ─── Founding ────────────────────────────────────────────────────────

    private async Task<bool> FoundGuildAsync(GameSession session, CancellationToken stop)
    {
        if (HowMany(session, GuildHandler.GuildalogemTemplate) == 0
            && !await ProcureAsync(session, GuildHandler.GuildalogemTemplate, 1, stop)) { PutOffSocial(); return false; }
        if (!await GoToAsync(session, map => map == GuildHandler.FoundingMap, stop, ManagedErrandSearchLimit)) { PutOffSocial(); return false; }
        var altar = InteractiveRegistry.OnMap(session.State.MapId).FirstOrDefault(i => i.Element.Id == GuildHandler.FoundingAltar);
        if (altar?.Actions.FirstOrDefault(a => a.SkillId == GuildHandler.FoundingSkill) is not { } action) return false;
        await WalkNextToAsync(session, altar.Element.Cell, stop);
        await UseInteractiveAsync(action.SkillInstanceId, altar.Element.Id);
        await Task.Delay(_dice.Next(1500, 4000), stop);

        string name = GuildNameOf(_number);
        for (int attempt = 1; GuildStore.ByName(name) != null && attempt < 5; attempt++) name = GuildNameOf(_number, attempt);
        ThrowIfAutonomousPartyPriority();
        await SendAsync(new Game.GuildCreationValidRequest(EmblemOf(_number), name));
        for (int wait = 0; wait < 15 && GuildStore.GuildOf(_characterId) == null; wait++) await Task.Delay(200, stop);
        PutOffSocial();
        if (GuildStore.GuildOf(_characterId) is not { } guild) return false;
        PlayerbotTally.Count("guilds founded");
        SimulatedPlayers.Journal($"{session.State.CharacterName} (level {session.State.CharacterLevel}) founded «{guild.Name}».");
        await LookAfterGuildAsync(session, guild);
        return true;
    }

    /// <summary>An emblem of the client's symbols, in two colours that can be told apart.</summary>
    private static Game.SocialEmblem EmblemOf(int number)
    {
        var dice = new Random(number * 4421);
        int symbol;
        do symbol = dice.Next(1, 400); while (AllianceData.SkinOfSymbol(symbol) == 0);
        double hue = dice.NextDouble() * 360;
        return new(symbol, dice.Next(1, 16), PlayerbotCharacter.Colour(hue, 0.55, 0.3), PlayerbotCharacter.Colour((hue + 180) % 360, 0.6, 0.72));
    }

    // ─── Belonging ───────────────────────────────────────────────────────

    /// <summary>A look at the guild: its leader keeps the door open and picks the week's activity; members give what they can spare.</summary>
    private async Task<bool> LookAfterGuildAsync(GameSession session, GuildStore.Guild guild)
    {
        PutOffSocial();
        var now = DateTimeOffset.UtcNow;
        if (GuildStore.RankOf(_characterId) == GuildStore.RankLeader)
        {
            if (GuildStore.ProfileOf(guild.Id) is not { WhenMs: not 0 })
            {
                var theme = GuildThemes[GuildTasteOf(_number)];
                await SendAsync(new Game.GuildRecruitmentUpdateRequest(new(
                    LastEditDate: 0, Text: theme.Text, MinLevel: GuildAgeLevel, SelectedCriterion: [],
                    RecruitmentType: Game.SocialRecruitmentType.Automatic, SelectedLanguages: [], AutoLocked: false,
                    LastEditPlayerName: "", MinSuccess: 0, SocialId: 0, MinSuccessFacultative: true,
                    MinLevelFacultative: false, Title: theme.Title, TextInError: false)));
            }
            if (!GuildActivity.Of(guild.Id, now).HasActivity
                && GuildActivity.Tiers.Where(t => t.Level <= guild.Level).MinBy(t => t.RecommendedPlayers) is { } tier)
                await SendAsync(new Game.GuildActivityTierSelectRequest(tier.Id, new([], [])));
        }
        if (session.State.Kamas >= GuildStore.ContributionKamas * 20L && GuildStore.ContributionsLeft(_characterId) > 0
            && GuildActivity.Of(guild.Id, now).HasActivity && _number % 4 == 0)
        {
            await SendAsync(new Game.GuildContributionRequest(1));
            PlayerbotTally.Count("guild contributions");
        }
        return true;
    }
}
