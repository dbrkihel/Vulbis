using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Vulbis.Server.Managers;
using Vulbis.Server.Network;
using Vulbis.ServerMods;
using Game = Vulbis.Protocol.Game;

namespace Vulbis.Server.Bots;

/// <summary>
/// A managed bot's working life. It makes something because it will wear it, because it sells for
/// more than it costs or because the trade is behind the rest of it; it mages what it wears short of
/// what it could be, or what a better roll sells dearer. Every step is a client's own request at a
/// real bench; nothing is conjured and the ordinary rolls and level requirements apply.
/// </summary>
internal sealed partial class SimulatedPlayer
{
    private const int CraftsAtOnce = 10, RunesPerSitting = 25, BrokenAtOnce = 6, GatheredAtOnce = 5;

    private PlayerbotCharacter.Vocation MyVocation => PlayerbotCharacter.VocationOf(_number);

    /// <summary>A bot born experienced has worked too: its professions at its own level.</summary>
    internal static void RaiseVocationOffline(long character, int number, int level)
    {
        var owner = DatabaseManager.GetCharacterById(character);
        if (owner == null || level <= 1) return;
        long floor = JobExperience.Floor(Math.Clamp(level, 1, JobExperience.MaxLevel));
        foreach (int job in PlayerbotCharacter.VocationOf(number).Jobs)
            DatabaseManager.SaveJobExperience(owner.AccountId, owner.ServerId, job, floor, allowDecrease: false);
    }

    // ─── Making things ───────────────────────────────────────────────────

    /// <summary>Something it has set out to make, and why.</summary>
    private sealed record Project(RecipeDefinition Recipe, int Count, double Need, string Motive, DateTime Until);

    private const int RecipesWeighed = 24, RecipesPlanned = 4;
    private const double WorthTheUpgrade = 1.1, WorthSelling = 1.2;
    private static readonly TimeSpan ProjectLasts = TimeSpan.FromMinutes(40), BetweenProjects = TimeSpan.FromMinutes(6);

    private Project? _project;
    private DateTime _nextProject;

    /// <summary>What its quests will ask for, as last read under its session: never used up for anything else.</summary>
    private IReadOnlyDictionary<int, int> _reserved = new Dictionary<int, int>();

    /// <summary>How many of an item it can use up freely.</summary>
    private int Spare(GameSession session, int item) => Math.Max(0, HowMany(session, item) - _reserved.GetValueOrDefault(item));

    private IEnumerable<Intent> CraftIntents(GameSession session)
    {
        if (PlayerbotOptions?.EnableCrafting != true) yield break;
        var now = DateTime.UtcNow;
        if (_project?.Until < now) _project = null;
        if (_project == null && now >= _nextProject)
        {
            _nextProject = now + BetweenProjects;
            _project = ProjectFor(session, now);
        }
        if (_project is { } project)
            yield return Wants(PlayerbotActivity.Craft, $"craft:{project.Recipe.ResultId}", project.Need, project.Motive,
                stop => WorkOnAsync(session, project, stop));
    }

    private async Task<bool> WorkOnAsync(GameSession session, Project project, CancellationToken stop)
    {
        int had = HowMany(session, project.Recipe.ResultId);
        if (!await MakeAsync(session, project.Recipe, project.Count, stop)) return false;
        if (HowMany(session, project.Recipe.ResultId) > had) _project = null;
        return true;
    }

    /// <summary>
    /// The recipe of its trades it has the best reason to make among a handful it thinks of: to
    /// wear it, to sell it at a profit, or to get better at the trade. Null when none is in reach.
    /// </summary>
    private Project? ProjectFor(GameSession session, DateTime now)
    {
        var jobs = new[] { MyVocation.Craft, MyVocation.Gathering };
        var plans = RecipeManager.All
            .Where(r => jobs.Contains(r.JobId) && r.Ingredients.Count > 0 && session.State.JobLevel(r.JobId) >= r.ResultLevel)
            .OrderBy(_ => _dice.Next()).Take(RecipesWeighed)
            .Select(r => ReasonToMake(session, r, now)).OfType<Project>()
            .OrderByDescending(p => p.Need).ToArray();
        // Whether it can get the ingredients is the dear question: asked of the best few only.
        return plans.Take(RecipesPlanned).FirstOrDefault(p => MinutesToMake(session, p.Recipe, p.Count, 0) is <= PatienceMinutes);
    }

    private Project? ReasonToMake(GameSession session, RecipeDefinition recipe, DateTime now)
    {
        int job = session.State.JobLevel(recipe.JobId), level = session.State.CharacterLevel;
        string name = NameOf(recipe.ResultId);
        var piece = Outfitter.PieceOf(recipe.ResultId);
        if (piece != null && piece.Level <= level && HowMany(session, piece.Gid) == 0
            && GainFrom(session, piece) is var gain && gain >= WorthTheUpgrade)
            return new(recipe, 1, 0.44 + 0.16 * Math.Min(1, gain - 1), $"makes itself {name}, better than what it wears", now + ProjectLasts);

        long price = ReferencePrice(recipe.ResultId), cost = recipe.Ingredients.Sum(i => ReferencePrice(i.ItemId) * i.Quantity);
        double margin = cost > 0 ? price / (double)cost : 0;
        int behind = Math.Min(level + 10, JobExperience.MaxLevel) - job;
        int batch = piece != null ? 1 : Math.Clamp(1 + job / 10, 3, CraftsAtOnce);
        if (margin >= WorthSelling)
            return new(recipe, batch, 0.30 + 0.12 * Math.Min(1, margin - 1) + 0.12 * Poverty(session),
                $"{name} sells for {price}, the ingredients cost {cost}", now + ProjectLasts);
        if (behind > 0 && JobExperience.Craft(job, recipe.ResultLevel) > 0 && job - recipe.ResultLevel <= 25)
            return new(recipe, batch, 0.28 + 0.12 * Math.Min(1, behind / 60.0), $"practises on {name}: level {job} in the trade, {level} in all", now + ProjectLasts);
        return null;
    }

    /// <summary>How many times better a piece is than what it wears in its place; a large number over an empty slot.</summary>
    private double GainFrom(GameSession session, Outfitter.Piece piece)
    {
        double score = Outfitter.Score(piece, MyElement);
        if (score <= 0) return 0;
        double worst = Outfitter.SlotsOf(piece.Type).Min(slot => WornIn(session, slot) is { } worn && Outfitter.PieceOf(worn.Template) is { } on
            ? Math.Max(1, Outfitter.Score(on, MyElement)) : 1);
        return score / worst;
    }

    /// <summary>From 0, comfortable for its level, to 1, nearly broke.</summary>
    private static double Poverty(GameSession session)
    {
        double comfortable = 500 + 60.0 * session.State.CharacterLevel * session.State.CharacterLevel;
        return Math.Clamp(1 - session.State.Kamas / comfortable, 0, 1);
    }

    private static string NameOf(int item) => PlayerbotTexts.ItemName(item);

    private async Task<bool> CraftBatchAsync(GameSession session, RecipeDefinition recipe, int count, CancellationToken stop)
    {
        long before = session.State.JobLevel(recipe.JobId);
        int had = HowMany(session, recipe.ResultId);
        await AtBenchAsync(session, recipe.SkillId, async () =>
        {
            await SendAsync(new Game.ExchangeSetCraftRecipeRequest(recipe.ResultId));
            await Task.Delay(400, stop);
            if (count > 1)
            {
                await SendAsync(new Game.ExchangeCraftCountRequest(count));
                await Task.Delay(300, stop);
            }
            ThrowIfAutonomousPartyPriority();
            await SendAsync(new Game.ExchangeReadyRequest(true));
            for (int waited = 0; waited < 30 && HowMany(session, recipe.ResultId) <= had; waited++) await Task.Delay(100, stop);
        }, stop);
        int made = HowMany(session, recipe.ResultId) - had;
        if (made > 0) JournalCraft(session, recipe, made, before);
        return made > 0;
    }

    private void JournalCraft(GameSession session, RecipeDefinition recipe, int made, long before)
    {
        PlayerbotTally.Count("items crafted", made);
        SimulatedPlayers.Journal($"{_name} crafted {made} x {recipe.ResultId} (job {recipe.JobId}, level {before} -> " +
                                 $"{session.State.JobLevel(recipe.JobId)}).");
    }

    // ─── Gathering ───────────────────────────────────────────────────────

    private (int Item, DateTime Until, long Pays)? _harvest;

    /// <summary>Of ten gatherers, how many mind what things sell for. The rest go for what they like.</summary>
    private const int MindThePrice = 4;

    /// <summary>
    /// What it goes to gather next, of what its profession reaches. Most like the newest best, which
    /// teaches the most. Some go where the money is, to which even a common plant can lead on the
    /// right day, and look at the market more the shorter of kamas they are.
    /// </summary>
    private (int Item, long Pays)? NextHarvest(GameSession session, int job, int reached)
    {
        var open = QuestResources.Value.Where(r => r.Value[0].JobId == job && r.Value[0].LevelMin <= reached)
            .OrderByDescending(r => r.Value[0].LevelMin).Select(r => r.Key).ToArray();
        if (open.Length == 0) return null;
        bool minds = PlayerbotOptions?.EnableEconomy == true && _dice.NextDouble() < (_number % 10 < MindThePrice ? 0.75 : 0.10) + 0.25 * Poverty(session);
        if (!minds) return (open[_dice.Next(Math.Min(4, open.Length))], 0);
        // Not all the same one: what a whole population gathers is soon worth nothing.
        var paid = open.Select(item => (Item: item, Pays: ReferencePrice(item))).OrderByDescending(p => p.Pays).Take(3).ToArray();
        return paid[_dice.Next(paid.Length)];
    }

    private IEnumerable<Intent> GatheringIntents(GameSession session)
    {
        if (PlayerbotOptions?.EnableGathering != true) yield break;
        int job = MyVocation.Gathering, reached = session.State.JobLevel(job);
        var now = DateTime.UtcNow;
        if (_harvest is not { } harvest || harvest.Until < now)
        {
            if (NextHarvest(session, job, reached) is not { } next) yield break;
            _harvest = harvest = (next.Item, now.AddMinutes(25), next.Pays);
        }
        int behind = Math.Min(session.State.CharacterLevel + 10, JobExperience.MaxLevel) - reached;
        double need = 0.24 + 0.10 * Math.Clamp(behind / 60.0, 0, 1) + 0.14 * Poverty(session);
        string motive = harvest.Pays > 0 ? $"gathers {NameOf(harvest.Item)}, which sells for {harvest.Pays} each"
            : Poverty(session) > 0.5 ? $"gathers {NameOf(harvest.Item)} to earn some kamas"
            : behind > 0 ? $"gathers {NameOf(harvest.Item)}: level {reached} in the profession" : $"stocks up on {NameOf(harvest.Item)}";
        yield return Wants(PlayerbotActivity.Gather, $"gather:{harvest.Item}", need, motive,
            stop => GatherItemAsync(session, harvest.Item, GatheredAtOnce * 8, stop));
    }

    // ─── Magesmithing ────────────────────────────────────────────────────

    /// <summary>Below this share of its best weight, a piece it wears deserves runes.</summary>
    private const double WearsShortOf = 0.75;

    /// <summary>A piece to work on: worn by it, or to be sold for more.</summary>
    private sealed record SmithWork(Equipment.Item Item, Forgemagic.Template Template, SkillDefinition Skill, double Share, bool Worn);

    private IEnumerable<Intent> SmithIntents(GameSession session)
    {
        int magus = MyVocation.Magus;
        if (PlayerbotOptions?.EnableSmithmagic != true || magus == 0) yield break;
        if (WorkFor(session, magus) is { } work)
        {
            string name = NameOf(work.Item.Template);
            yield return work.Worn
                ? Wants(PlayerbotActivity.Smith, $"mage:{work.Item.Uid}", 0.46 + 0.2 * (WearsShortOf - work.Share),
                    $"its {name} is at {work.Share:P0} of what it could be", stop => SmithAsync(session, work, stop))
                : Wants(PlayerbotActivity.Smith, $"mage:{work.Item.Uid}", 0.42 + 0.1 * Poverty(session),
                    $"improves {name} to sell it for more", stop => SmithAsync(session, work, stop));
            yield break;
        }
        var spare = SpareGear(session).Where(i => i.Template != Breaking.Chacha && Breaking.Breakable(i.Template, i.Effects)).ToArray();
        if (spare.Length >= BrokenAtOnce)
            yield return Wants(PlayerbotActivity.Smith, "break", 0.42, $"has {spare.Length} pieces nobody needs and wants their runes",
                stop => BreakAsync(session, spare.Take(BrokenAtOnce).ToArray(), stop));
        else if (Poverty(session) < 0.6 && session.State.JobLevel(magus) < session.State.CharacterLevel)
            yield return Wants(PlayerbotActivity.Smith, "mage:buy", 0.36, $"looks for a piece to practise its smithmagic on: level {session.State.JobLevel(magus)}",
                stop => BuyPieceToMageAsync(session, magus, stop));
    }

    /// <summary>The equipment of its bag that is neither borrowed for the start nor wanted by a quest.</summary>
    private IEnumerable<Equipment.Item> SpareGear(GameSession session)
        => Bag(session).Where(i => !_starterItemUids.Contains(i.Uid) && _reserved.GetValueOrDefault(i.Template) == 0
            && Outfitter.SlotsOf(Forgemagic.TemplateOf(i.Template)?.Type ?? -1).Count > 0);

    /// <summary>What its magus' trade has to do: what it wears short of its best first, then what it can sell.</summary>
    private SmithWork? WorkFor(GameSession session, int magus)
    {
        SmithWork? Work(Equipment.Item item, bool worn)
        {
            if (item.Effects.Any(e => e.Effect is Forgemagic.NoMoreSmithmagic or Forgemagic.DraconicMark)
                || Forgemagic.TemplateOf(item.Template) is not { } template || Forgemagic.MaxWeightOf(template) is not (> 0 and var best)) return null;
            var skill = SkillManager.ForJob(magus).FirstOrDefault(s => s.IsForgemagus && s.ModifiableItemTypeIds.Contains(template.Type));
            return skill == null ? null : new(item, template, skill, Forgemagic.WeightOfItem(item.Effects) / best, worn);
        }
        bool Workable(SmithWork work) => NextRune(session, work.Template, work.Item) != null || CanBuyRunes(session, work.Template, work.Item);

        return Items(session).Where(i => i.Position is >= 0 and not Equipment.Bag).Select(i => Work(i, worn: true)).OfType<SmithWork>()
                   .Where(w => w.Share < WearsShortOf && !_magedEnough.Contains(w.Item.Uid)).OrderBy(w => w.Share).FirstOrDefault(Workable)
            ?? SpareGear(session).Select(i => Work(i, worn: false)).OfType<SmithWork>()
                   .Where(w => !_magedEnough.Contains(w.Item.Uid)).OrderByDescending(w => w.Template.Level).FirstOrDefault(Workable);
    }

    /// <summary>The pieces it has sat down to and got no further with: worn as they are, or sold.</summary>
    private readonly HashSet<long> _magedEnough = new();

    private async Task<bool> SmithAsync(GameSession session, SmithWork work, CancellationToken stop)
    {
        // Runes first, with the piece still on: the market comes before the bench.
        if (NextRune(session, work.Template, work.Item) == null
            && (!await BuyRunesAsync(session, work.Template, work.Item, stop) || NextRune(session, work.Template, work.Item) == null))
        {
            _magedEnough.Add(work.Item.Uid);
            return false;
        }
        int slot = work.Item.Position;
        double before = Forgemagic.WeightOfItem(work.Item.Effects);
        int used = 0;
        try
        {
            await AtBenchAsync(session, work.Skill.Id, async () => used = await LayRunesAsync(session, work, stop), stop,
                beforeUse: work.Worn ? () => TakeOffAsync(session, work.Item.Uid, stop) : null);
        }
        finally
        {
            if (work.Worn && !_closed && Items(session).FirstOrDefault(i => i.Uid == work.Item.Uid)?.Position == Equipment.Bag)
                await EquipAsync(work.Item.Uid, slot);
        }
        if (used == 0)
        {
            _magedEnough.Add(work.Item.Uid);
            return false;
        }
        var after = Items(session).FirstOrDefault(i => i.Uid == work.Item.Uid)?.Effects ?? work.Item.Effects;
        double weight = Forgemagic.WeightOfItem(after);
        if (weight <= before) _magedEnough.Add(work.Item.Uid);
        bool over = after.GroupBy(e => e.Effect).Any(g => Forgemagic.WeightOf(g.Key) > 0
            && g.Sum(e => (long)e.Value) > Math.Max(0, work.Template.MaxOf(g.Key) ?? 0));
        PlayerbotTally.Count(over ? "overmages" : "mage sessions");
        SimulatedPlayers.Journal($"{_name} maged {(work.Worn ? "its own" : "for sale")} {work.Item.Template} with {used} rune(s): weight {before:0} -> " +
                                 $"{weight:0} of {Forgemagic.MaxWeightOf(work.Template):0}{(over ? ", overmaged" : "")} " +
                                 $"(job {work.Skill.ParentJobId} at {session.State.JobLevel(work.Skill.ParentJobId)}).");
        return true;
    }

    private async Task TakeOffAsync(GameSession session, long uid, CancellationToken stop)
    {
        await EquipAsync(uid, Equipment.Bag);
        for (int waited = 0; waited < 20 && Items(session).FirstOrDefault(i => i.Uid == uid)?.Position != Equipment.Bag; waited++) await Task.Delay(100, stop);
    }

    /// <summary>Lays the runes it has one by one while there is a good one to lay; how many went in.</summary>
    private async Task<int> LayRunesAsync(GameSession session, SmithWork work, CancellationToken stop)
    {
        int used = 0;
        await SendAsync(new Game.ExchangeObjectMoveRequest(1, checked((int)work.Item.Uid)));
        await Task.Delay(400, stop);
        for (; used < RunesPerSitting; used++)
        {
            ThrowIfAutonomousPartyPriority();
            var item = Bag(session).FirstOrDefault(i => i.Uid == work.Item.Uid);
            if (item == null || NextRune(session, work.Template, item) is not { } rune) break;
            int had = HowMany(session, rune.Template);
            await SendAsync(new Game.ExchangeSmithMagicRuneRequest(checked((int)rune.Uid)));
            for (int waited = 0; waited < 20 && HowMany(session, rune.Template) >= had; waited++) await Task.Delay(100, stop);
            if (HowMany(session, rune.Template) >= had) break;   // refused: not tried again
            await Task.Delay(_dice.Next(300, 700), stop);
        }
        return used;
    }

    private async Task<bool> BuyPieceToMageAsync(GameSession session, int magus, CancellationToken stop)
    {
        if (PlayerbotOptions?.EnableEconomy != true) return false;
        BeginMarketVisit(session);
        long most = Budget(session) / 2;
        int level = session.State.JobLevel(magus);
        if (most <= 0) return false;
        var types = SkillManager.ForJob(magus).Where(s => s.IsForgemagus).SelectMany(s => s.ModifiableItemTypeIds).ToHashSet();
        var piece = Outfitter.Craftable.Value
            .Where(p => types.Contains(p.Type) && p.Level <= level && level - p.Level <= 80)
            .OrderBy(_ => _dice.Next()).Take(16)
            .FirstOrDefault(p => CheapestOffer(EquipmentHouse, p.Gid, 1, most) != null);
        if (piece == null) return false;
        int had = HowMany(session, piece.Gid);
        await AtCounterAsync(session, EquipmentHouse, () => BuyEachAsync(session, new[] { piece.Gid }, stop), stop);
        return HowMany(session, piece.Gid) > had;
    }

    /// <summary>The rune of its bag to lay next: see <see cref="PlayerbotSmithPolicy"/>.</summary>
    private static Equipment.Item? NextRune(GameSession session, Forgemagic.Template template, Equipment.Item item)
    {
        var runes = Bag(session).Where(i => i.Quantity > 0 && Forgemagic.RuneOf(i.Template) != null).ToList();
        var pick = PlayerbotSmithPolicy.Next(template, item.Effects, runes.Select(r => Forgemagic.RuneOf(r.Template)!.Value).Distinct());
        return pick == null ? null : runes.First(r => r.Template == pick.Value.Gid);
    }

    private async Task<bool> BreakAsync(GameSession session, IReadOnlyList<Equipment.Item> spare, CancellationToken stop)
    {
        bool broken = false;
        await AtBenchAsync(session, Breaking.Skill, async () =>
        {
            foreach (var item in spare)
            {
                await SendAsync(new Game.ExchangeObjectMoveRequest(1, checked((int)item.Uid)));
                await Task.Delay(250, stop);
            }
            ThrowIfAutonomousPartyPriority();
            await SendAsync(new Game.ExchangeDecraftRequest(true, 0, 0));
            for (int waited = 0; waited < 30 && !broken; waited++)
            {
                await Task.Delay(100, stop);
                broken = !Bag(session).Any(i => i.Uid == spare[0].Uid);
            }
        }, stop);
        if (broken)
        {
            PlayerbotTally.Count("items broken", spare.Count);
            SimulatedPlayers.Journal($"{_name} broke {spare.Count} item(s) into runes.");
        }
        return broken;
    }

    /// <summary>The runes of what a piece most lacks that somebody sells within its means.</summary>
    private List<(int Gid, int House)> RunesToBuy(GameSession session, Forgemagic.Template template, Equipment.Item item, long most)
        => template.Lines.Where(l => l.Max > 0 && Forgemagic.WeightOf(l.Effect) > 0)
            .Select(l => (Line: l, Rune: Breaking.BaseRuneOf(l.Effect),
                          Missing: l.Max - item.Effects.Where(e => e.Effect == l.Effect).Sum(e => (long)e.Value)))
            .Where(l => l.Rune != null && l.Missing > 0)
            .OrderByDescending(l => l.Missing * Forgemagic.WeightOf(l.Line.Effect)).Take(3)
            .Select(l => (l.Rune!.Value.Gid, House: HouseFor(l.Rune.Value.Gid)))
            .Where(l => l.House != 0 && CheapestOffer(l.House, l.Gid, 1, most) != null).ToList();

    private bool CanBuyRunes(GameSession session, Forgemagic.Template template, Equipment.Item item)
        => PlayerbotOptions is { EnableEconomy: true } options
            && RunesToBuy(session, template, item, PlayerbotEconomyPolicy.Allowance(session.State.Kamas, options.MarketBudgetPercent) / 4).Count > 0;

    private async Task<bool> BuyRunesAsync(GameSession session, Forgemagic.Template template, Equipment.Item item, CancellationToken stop)
    {
        if (PlayerbotOptions?.EnableEconomy != true) return false;
        BeginMarketVisit(session);
        var lacking = RunesToBuy(session, template, item, Budget(session) / 4);
        if (lacking.Count == 0) return false;
        foreach (var house in lacking.GroupBy(l => l.House))
            await AtCounterAsync(session, house.Key, async () =>
            {
                foreach (var rune in house) await BuyLotsAsync(session, house.Key, rune.Gid, 10, stop);
            }, stop);
        return true;
    }
}

/// <summary>Which rune a bot lays: it fills the item first, and overmages only what is already nearly perfect.</summary>
internal static class PlayerbotSmithPolicy
{
    /// <summary>From this share of its best natural weight an item is worth pushing past its maximum.</summary>
    internal const double NearlyPerfect = 0.92;

    /// <summary>A rune with worse odds than this of going in clean is not worth what it can take away.</summary>
    internal const double LeastCleanWhenOver = 0.05;

    internal static Forgemagic.Rune? Next(Forgemagic.Template template, IReadOnlyList<Equipment.ItemEffect> effects,
                                          IEnumerable<Forgemagic.Rune> runes)
    {
        var known = runes.Where(r => r.Weight > 0).ToList();
        long Has(int effect) => effects.Where(e => e.Effect == effect).Sum(e => (long)e.Value);

        var filling = known.Select(r => (Rune: r, Max: template.MaxOf(r.Effect) ?? 0, Odds: Forgemagic.OddsOf(template, effects, r)))
            .Where(r => r.Max > 0 && Has(r.Rune.Effect) + r.Rune.Points <= r.Max && r.Odds.Failure < 1)
            .OrderByDescending(r => (1 - (double)Has(r.Rune.Effect) / r.Max) * (r.Odds.Clean + r.Odds.Partial / 2))
            .ThenByDescending(r => r.Rune.Weight).ToList();
        if (filling.Count > 0) return filling[0].Rune;

        double best = Forgemagic.MaxWeightOf(template);
        if (best <= 0 || Forgemagic.WeightOfItem(effects) < best * NearlyPerfect) return null;
        // Overmaging, once: an item already past its maximum somewhere is left alone and sold.
        if (effects.GroupBy(e => e.Effect).Any(g => Forgemagic.WeightOf(g.Key) > 0
                && g.Sum(e => (long)e.Value) > Math.Max(0, template.MaxOf(g.Key) ?? 0))) return null;
        var over = known.Select(r => (Rune: r, Odds: Forgemagic.OddsOf(template, effects, r)))
            .Where(r => r.Odds.Clean >= LeastCleanWhenOver)
            .OrderByDescending(r => r.Rune.Weight * r.Odds.Clean).ToList();
        return over.Count > 0 ? over[0].Rune : null;
    }
}
