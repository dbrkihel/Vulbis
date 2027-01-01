# Bots

**English** · [Português (Brasil)](../pt-BR/bots.md)

Bots are characters the server plays by itself: they do quests, gather, craft, fight and join players' groups. They are an
optional module. It comes with the server and is **off** until you turn it on.

## Turn them on

`sudo vulbis module playerbots on`, then `sudo systemctl restart vulbis`. Or by hand:

In `/var/lib/vulbis/config/server_settings.json`:

```json
"ServerMods": ["playerbots"],
"playerbots": {
  "Enabled": true,
  "Population": 100,
  "QuietPopulation": 30
}
```

Then `sudo systemctl restart vulbis`. What you do not write keeps its default.

Start with few. On the computer we test on, the server used about 850 MB without bots and 1.5 GB in the first minute with
100. How many yours can hold has to be measured on it.

## Turn them off

Set `"Enabled": false`, or take `"playerbots"` out of `ServerMods`, and restart. No bot comes in any more. Their characters
stay saved with what they own, and come back if you turn them on again.

To leave no trace of them, make a [backup](installation.md) before you turn them on for the first time.

## Settings

### How many

| Setting | Default | What it does |
|---|---|---|
| `Population` | 700 | The most bots in the world at a time, 1 to 10,000 |
| `QuietPopulation` | 0 | How many at the quietest hour. 0: as many at any hour |
| `Roster` | 0 | How many characters take turns. 0: half as many again as `Population` when the hour counts, otherwise as many |
| `SpawnIntervalMilliseconds` | 500 | Time between one bot coming in and the next |

### Who they are

| Setting | Default | What it does |
|---|---|---|
| `InitialMinimumLevel` | 1 | Lowest level a bot is created at |
| `InitialMaximumLevel` | 200 | Highest level a bot is created at |
| `SpawnInAstrub` | true | Those created above level 1 begin around Astrub. Level 1 always begins in Incarnam |
| `EnableStarterEquipment` | true | One set of gear per bot, which it never sells |

### What they do

| Setting | Default | What it does |
|---|---|---|
| `EnableQuests` | true | Quests |
| `EnableWorldTravel` | true | Exploring the world |
| `EnableGathering` | true | Gathering |
| `EnableCrafting` | true | Levelling professions and crafting |
| `EnableSmithmagic` | true | Smithmagic |
| `EnableEconomy` | false | Buying and selling on the marketplace. It puts kamas in circulation |
| `EnableExpeditions` | true | Groups of bots for dungeons and bosses |
| `EnableAlmanax` | true | Daily Almanax offerings |
| `EnableTreasureHunts` | true | Daily treasure hunts |
| `EnableBreeding` | true | Mount breeding |
| `EnableGuilds` | true | Guilds |
| `EnableDuels` | true | Duels between bots |
| `EnableKoliseum` | true | Koliseum |
| `EnableChat` | false | Talking in the chat |
| `SocialCooldownMinutes` | 15 | Minutes between one social initiative and the next |

### Playing with people

| Setting | Default | What it does |
|---|---|---|
| `EnableDungeonReserve` | true | Keep some bots free to join a player who looks for a group |
| `DungeonReservePercent` | 20 | How many of them, in % |
| `DungeonResponseSeconds` | 10 | Seconds in which they try to complete the group |
| `FollowChallenges` | true | Companions play for the fight's challenges |

### Marketplace

| Setting | Default | What it does |
|---|---|---|
| `MarketBudgetPercent` | 25 | Share of its own kamas a bot may spend on a visit, in % |
| `MaxSalesPerVisit` | 3 | Lots put on sale on a visit |
| `MarketVisitMinutes` | 30 | Minutes between visits |
| `MarketActionsPerMinute` | 90 | Actions per minute, all bots together |

### Load on the computer

| Setting | Default | What it does |
|---|---|---|
| `DecisionsPerSecond` | 24 | Decisions per second, all bots together |
| `ConcurrentActivities` | 32 | Bots doing something at the same time |
| `AutonomousFights` | 16 | Bots fighting on their own at the same time |
| `MinimumThinkMilliseconds` | 5000 | Pause between decisions near a player |
| `DistantThinkMilliseconds` | 30000 | Pause between decisions far from every player |
| `KeepDiary` | false | Write what each bot decides, and why, to `logs/playerbots_diary.log` |

### Written by hand only

`TimeZone` (default `"America/Sao_Paulo"`) is the time zone whose evening is the busiest hour, when `QuietPopulation` is
not 0.

`LevelTiers` takes the place of the two initial levels. Each part has a share of the bots, the levels they are created at
and, if you want, the savings of its highest level:

```json
"LevelTiers": [
  { "Share": 3, "Minimum": 1, "Maximum": 1 },
  { "Share": 1, "Minimum": 60, "Maximum": 130 },
  { "Share": 1, "Minimum": 170, "Maximum": 200, "Kamas": 1500000 }
]
```

Here, of every 5 bots, 3 begin at level 1, one between 60 and 130 and one between 170 and 200. Levels only count when a
character is created: a bot that already exists keeps its own.
