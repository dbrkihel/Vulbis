using System;
using System.IO;

namespace Vulbis.Launcher
{
    /// <summary>
    /// Centralized resolution of the emulator's paths.
    ///
    /// Every file used to carry absolute paths to C:\Vulbis scattered all over the code (28 of
    /// them in total). Now everything the emulator needs lives inside the emulator folder and the
    /// root is derived at run time from the assembly directory.
    ///
    /// The root keeps no loose files: whoever downloads the emulator has to see the .exe and little
    /// else, without doubting what to open. The data goes in <c>imported/</c> and the databases in <c>data/</c>.
    /// The search looks in those folders first and the root afterwards, so a half-moved
    /// installation still starts the same; and if it is not there either, it falls back to the historical path.
    /// </summary>
    public static class Paths
    {
        /// <summary>Where each file is looked for, in this order.</summary>
        private static readonly string[] SubFolders = { DataFolder, DatabaseFolder, "" };

        /// <summary>
        /// Data root of the emulator: the directory where the running assembly lives.
        /// With the current deployment that is the "Vulbis Unity Emulator" folder.
        /// </summary>
        public static string Root { get; } = ResolveRoot();

        /// <summary>Dofus client folder (it lives outside the emulator root).</summary>
        public static string ClientDir
        {
            get => ClientInstallation.Find()?.Root ?? ClientInstallation.DefaultDirectory;
        }

        /// <summary>
        /// The client's content folder: the texts, the icons, the maps.
        ///
        /// Everything the editor needs to show something presentable is already in there, and
        /// it is read from there instead of being copied: the client already takes up what it takes up on disk, and a
        /// copy of ours would go stale the day of the next patch without anyone noticing.
        /// </summary>
        public static string ClientContentDir
            => Path.Combine(ClientDir, "Dofus_Data", "StreamingAssets", "Content");

        /// <summary>
        /// The client's text table in one language, with the game's 339,342 texts inside.
        ///
        /// They are the names of the NPCs, the monsters, the items and the spells, and the
        /// dialogues' sentences. The language goes in the file name: es, en, fr, de, pt.
        /// </summary>
        public static string ClientTextFile(string language)
            => Path.Combine(ClientContentDir, "I18n", language + ".bin");

        /// <summary>The monsters' icons, 64 px, inside a Unity bundle.</summary>
        public static string MonsterIconsBundle
            => Path.Combine(ClientContentDir, "Picto", "Monsters", "monster_assets_1x.bundle");

        public static string ClientUiIconsBundle
            => Path.Combine(ClientDir, "Dofus_Data", "StreamingAssets", "aa",
                (ClientInstallation.Find()?.IsWindows ?? OperatingSystem.IsWindows())
                    ? "StandaloneWindows64" : "StandaloneLinux64", "icons_assets_1x.bundle");

        // ─── Databases ──────────────────────────────────────────────────────────
        // The databases create themselves the first time, so they go through ResolveWritable: if they do not
        // exist yet, the path that comes out is that of data/ and not that of the root.
        /// <summary>
        /// What the game is: items, monsters, spells, maps. Made from imported/world.zip and only read once the
        /// server has started, so it can be made again at any time. The players are in <see cref="PlayersDb"/>.
        /// </summary>
        public static string WorldDb => ResolveWritable("world.db", DatabaseFolder);

        /// <summary>What belongs to the players: characters, items, guilds, houses, the market. Always beside the world.</summary>
        public static string PlayersDb => Path.Combine(Path.GetDirectoryName(WorldDb)!, "players.db");
        public static string AuthDb => SharedAccounts ?? ResolveWritable("auth.db", DatabaseFolder);

        /// <summary>
        /// The name of the file, beside the databases, that says where another installation's accounts are.
        /// </summary>
        /// <remarks>
        /// The launcher writes it for a second version of the game: each keeps its own world -- the characters of
        /// one client mean nothing to the other -- and both know the same accounts. A path from the root.
        /// </remarks>
        public const string SharedAccountsFile = "accounts.path";

        private static string SharedAccounts { get; } = ReadSharedAccounts(Root);

        internal static string ReadSharedAccounts(string root)
        {
            string link = Path.Combine(root, DatabaseFolder, SharedAccountsFile);
            if (!File.Exists(link)) return null;
            string named = File.ReadAllText(link).Trim();
            if (named.Length == 0) return null;
            string accounts = Path.GetFullPath(Path.Combine(root, named));
            if (Directory.Exists(Path.GetDirectoryName(accounts))) return accounts;
            Console.WriteLine($"[Paths][WARNING] {link} names accounts in a folder that is gone ({accounts}); using this folder's own.");
            return null;
        }
        public static string WorldZip => Resolve("world.zip");
        public static string DatabaseBackupsDir => Path.Combine(Root, DatabaseFolder, "backups");

        /// <summary>
        /// The server's settings, the ones its Settings window edits: inside the emulator's own
        /// folder, in config\, which each server keeps for itself (it is not in the repository).
        /// </summary>
        public static string ServerSettingsFile => Path.Combine(Root, "config", "server_settings.json");

        /// <summary>
        /// Characters this server alone puts in the world, or takes from it, on top of content/. Written like
        /// content/npcs/spawns.json, and optional.
        /// </summary>
        public static string ServerNpcSpawnsFile => Path.Combine(Root, "config", "npc_spawns.json");

        public static string ModsDirectory => Path.Combine(Root, "mods");

        public const string ModConfigFolder = "config";
        public const string ModDataFolder = "data";

        /// <summary>
        /// One settings file per server mod (mods\config\&lt;id&gt;.json), kept apart from the package so that
        /// updating or reinstalling a mod never touches what the server owner set.
        /// </summary>
        public static string ModConfigDirectory => Path.Combine(ModsDirectory, ModConfigFolder);

        public static string LegacyModConfigDirectory => Path.Combine(Root, "config", "mods");

        /// <summary>
        /// The yearly events as the server's Events page leaves them: each one on its calendar, held
        /// open or held shut, and whether its monsters come out. Read again whenever it changes.
        /// </summary>
        public static string EventsFile => Path.Combine(Root, "config", "events.json");

        /// <summary>
        /// The diagnostics database where the packets we do not know how to handle are recorded.
        ///
        /// It goes apart from world.db and auth.db on purpose: it carries nothing needed to play,
        /// it can be deleted to start from scratch and it can be copied to another machine to look at it without
        /// taking anyone's characters along.
        /// </summary>
        public static string PacketTelemetryDb => ResolveWritable("paquetes.db", DatabaseFolder);

        public static string WorldConnectionString => WorldWriteConnectionString + ";Mode=ReadOnly";

        /// <summary>Only for the start of the server, which prepares the world.</summary>
        public static string WorldWriteConnectionString => "Data Source=" + WorldDb.Replace('\\', '/');
        public static string PlayersConnectionString => "Data Source=" + PlayersDb.Replace('\\', '/');
        public static string AuthConnectionString => "Data Source=" + AuthDb.Replace('\\', '/');
        public static string PacketTelemetryConnectionString
            => "Data Source=" + PacketTelemetryDb.Replace('\\', '/');

        // ─── Game data ──────────────────────────────────────────────────────────
        public static string WalkableCellsJson => Resolve("map_walkable_cells.json");
        // FIGHT cells: walkable (mov=1, nonWalkableDuringFight=0) and opaque (los=0).
        public static string FightCellsJson => Resolve("map_fight_cells.json");
        // Standable border cells (mov=1, nonWalkableDuringRP=0) that map_walkable_cells.json trims.
        public static string EdgeCellsJson => Resolve("map_edge_cells.json");
        // Accumulated experience required for each character level.
        public static string CharacterXpJson => Resolve("character_xp.json");
        // Base look of each breed (bones, skins, scales and default colors).
        public static string BreedLooksJson => Resolve("breed_looks.json");
        // Character heads: the skin of each one and which is the default per breed and sex.
        public static string HeadsJson => Resolve("heads.json");
        // Character bodies: the base skin each one puts first in the look, per breed and sex.
        public static string BodiesJson => Resolve("bodies.json");
        // Idle animations: which each breed knows with nothing unlocked.
        public static string IdlesJson => Resolve("idles.json");
        // What a point of each characteristic costs, per breed and per band.
        public static string BreedStatsJson => Resolve("breed_stats.json");
        // The sets, and what wearing several pieces of one is worth.
        public static string ItemSetsJson => Resolve("item_sets.json");
        // The dungeons: their rooms, their entrance and their exit.
        public static string DungeonsJson => Resolve("dungeons.json");
        // The guild raids as the client's data has them: raids, groups, goals, the weekly frieze
        // and the ladder's rewards.
        public static string GuildRaidsJson => Resolve("guild_raids.json");
        // The guild missions as the client's data has them: the weekly activity tiers and their
        // milestones, the missions and their objectives.
        public static string GuildMissionsJson => Resolve("guild_missions.json");
        // The guild halls as the client's data has them: the halls, their rooms, the looks.
        public static string GuildHallsJson => Resolve("guild_halls.json");
        // What a box's effect 222 can give: the client's random drop groups, by weight.
        public static string RandomDropGroupsJson => Resolve("random_drop_groups.json");
        // The alliances as the client's data has them: the default ranks, the rights and their
        // groups, the recruitment tags and the tax collectors' names.
        public static string AlliancesJson => Resolve("alliances.json");
        // Where the travel items go: the client's map references (a map and a cell per id, what
        // effects 826 and 1155 carry) and its choices (an ankla's dungeons).
        public static string TravelJson => Resolve("travel.json");
        // The client's breeding data: the six paddocks with their gates, the paddock gauges and
        // the rides.
        public static string BreedingJson => Resolve("breeding.json");

        // The pets' growth: their levels and their characteristics by level.
        public static string PetsJson => Resolve("pets.json");
        // Which treasure hunt landmarks each map shows: the ones whose drawings (content/hunts) it has.
        public static string HuntLandmarksJson => Resolve("hunt_landmarks.json");
        public static string RaidStagingsJson => Resolve("raid_stagings.json");
        // The client's alterations (what a candy, an oracle or the Trool fair's potion sets), with
        // their category tree and effects.
        public static string AlterationsJson => Resolve("alterations.json");
        // The client's legendary treasure hunts: level, final monster, chest and map item -- the
        // divine dimensions' fissures among them.
        public static string LegendaryHuntsJson => Resolve("legendary_hunts.json");
        // The wanted posters: each criminal, its quest and zone, and the jailers it is handed to,
        // with their bribe's replies.
        public static string WantedJson => Resolve("wanted.json");
        // Osavora's maps' sequences for its seasons and its parasite, by name.
        public static string OsavoraSeasonsJson => Resolve("osavora_seasons.json");
        // The veteran rewards: an account's days of subscription and the item each earns.
        public static string VeteranRewardsJson => Resolve("veteran_rewards.json");
        // The guidebook's activity suggestions and their categories.
        public static string ActivitySuggestionsJson => Resolve("activity_suggestions.json");
        // Every item type with its family (super type) and category, as the client sorts them.
        public static string ItemTypesJson => Resolve("item_types.json");
        // The spell states that change the rules of a fight: invulnerable, cannot be moved,
        // incurable... Only the flagged ones, 103 of the client's 6,375.
        public static string SpellStatesJson => Resolve("spell_states.json");
        // The zones a fighter carries around with him, a Beliade's belaura: their shapes and the spells
        // they cast on whoever comes in or goes out. Empty for a client without them (3.6).
        public static string SpellHalosJson => Resolve("spell_halos.json");
        // The lineages of a class that picks one, the Beliade's six: the companion's look, the experience
        // each level asks for and the spells it gives. Empty for a client without them (3.6).
        public static string BreedLineagesJson => Resolve("breed_lineages.json");
        // What smithmagic needs of every effect: its weight (effectPowerRate), its category, whether
        // it rolls, and its opposite.
        public static string EffectWeightsJson => Resolve("effect_weights.json");
        // The zone each weapon type hits in: a hammer's cross, a staff's bar, a lance's line.
        public static string WeaponZonesJson => Resolve("weapon_zones.json");
        // What can be clicked on each map, with its cell and its drawing.
        public static string InteractiveElementsJson => Resolve("interactive_elements.json");

        /// <summary>The passages between maps of the client's own world graph, with each one's criterion.</summary>
        public static string TeleportsJson => Resolve("teleports.json");

        /// <summary>The same graph's cells that lead elsewhere with no element: stairs, holes and thresholds.</summary>
        public static string FloorPassagesJson => Resolve("floor_passages.json");

        /// <summary>The same graph's map borders that lead somewhere other than the map next door, or not from all their cells.</summary>
        public static string BorderPassagesJson => Resolve("border_passages.json");

        public static string WaypointsJson => Resolve("waypoints.json");
        public static string ZaapOverridesJson => Resolve("zaap_overrides.json");
        public static string HavenBagJson => Resolve("havenbag.json");
        public static string TitlesOrnamentsJson => Resolve("titles_ornaments.json");
        public static string CosmeticsJson => Resolve("cosmetics.json");
        // What each worn item looks like, worked out from the client's pictures by tools/importer/looks.py.
        public static string ItemLooksJson => Resolve("item_looks.json");
        // The looks put right by hand, in the same form: they win over the imported ones.
        public static string WrittenItemLooksJson => ContentFile("items/looks.json");

        // The koliseo arenas with their placement cells per side, taken from the client
        // with tools/importer. The three koliseo subareas and nothing else.
        public static string KoliseoMapsJson => Resolve("kolossium_maps.json");
        // The dungeon rooms' placement cells per side, the red and blue flags the client marks
        // in each room's cellsData[], read with tools/importer.
        public static string DungeonPlacementsJson => Resolve("dungeon_boards.json");
        // Every map that flags its own placement, the same red and blue flags of cellsData[],
        // read with tools/importer.
        public static string MapPlacementsJson => Resolve("map_placements.json");
        // Each mount's look, indexed by the item that gives it. Generated by
        // tools/importer/places.py from the client's tables.
        public static string MountsJson => Resolve("mounts.json");
        /// <summary>The stalls of Amakna Village: where they stand and the kinds of item they sell.</summary>
        public static string StallsJson => ContentFile("npcs/stalls.json");

        /// <summary>The shops paid in an item instead of kamas.</summary>
        public static string TokenShopsJson => ContentFile("npcs/token_shops.json");

        /// <summary>Where the client's quests say each NPC is; content/npcs/spawns.json goes on top.</summary>
        public static string NpcSpawnsJson => Resolve("npc_spawns.json");

        /// <summary>
        /// The quest catalogue: 1,976 quests, 2,225 steps, 15,547 objectives, 6,707 rewards.
        /// </summary>
        /// <remarks>
        /// Flattened by tools/importer out of the six files the client keeps quests in,
        /// which are 11.4 MB of Unity serialisation scaffolding in a folder the repository does
        /// not carry. Text is left as translation keys so the editor can show it in any of the
        /// three languages.
        /// </remarks>
        public static string QuestsJson => Resolve("quests.json");

        /// <summary>
        /// The achievement catalogue: 2,780 of them, 8,946 objectives, 6,394 rewards.
        /// </summary>
        /// <remarks>
        /// Flattened by tools/importer from four files the client keeps them in.
        /// 259 of the achievements are earned by finishing quests, which is what ties this to the
        /// quest engine; the rest are exploring, fighting and job levels, and this emulator can
        /// only judge some of those.
        /// </remarks>
        public static string AchievementsJson => Resolve("achievements.json");

        /// <summary>The 324 emotes: animation, cooldown, mount rule and criterion.</summary>
        /// <remarks>Generated by tools/importer from the client's emoticon table.</remarks>
        public static string EmotesJson => Resolve("emotes.json");

        /// <summary>The Almanax calendar: 376 days, each with its saint, its offering quest and its bonuses.</summary>
        /// <remarks>Generated by tools/importer from the client's calendar table.</remarks>
        public static string AlmanaxJson => Resolve("almanax.json");

        /// <summary>
        /// The authored content layer: the only files a person edits by hand.
        ///
        /// It sits next to the emulator and it is versioned in git, unlike <c>imported/</c> and
        /// <c>bases/</c>, which are generated. That is the whole point of it being text and being
        /// small: a diff anybody can review, and two people can edit different maps without
        /// colliding. Nothing regenerates this folder, so nothing can quietly wipe it.
        ///
        /// VULBIS_CONTENT_ROOT, when given, is read instead: the test harness runs a server built
        /// from a branch's checkout against the data root's databases, and the branch's content
        /// goes with its code -- a fight's «solo» tried without copying npc_fights.json over the
        /// data root's and back.
        /// </summary>
        public static string ContentDir { get; } =
            Environment.GetEnvironmentVariable("VULBIS_CONTENT_ROOT") is { Length: > 0 } content && Directory.Exists(content)
                ? Path.GetFullPath(content)
                : Path.Combine(Root, "content");

        /// <summary>
        /// The missing hop to read an NPC dialogue: message id -> translation key.
        ///
        /// An NPC's template brings in dialogData a messageId that is NOT a translation, but an
        /// NpcMessageData id; one has to go through NpcMessagesDataRoot, which is 16.8 MB of the client
        /// dump, to get to the real key. This file is that hop distilled into one
        /// number per entry.
        ///
        /// The replies do not need it: dialogReplies already brings the key next to the id.
        /// </summary>
        public static string NpcDialoguesJson => Resolve("npc_messages.json");

        /// <summary>One file of the authored layer, by its path relative to the content root.</summary>
        public static string ContentFile(string relative)
            => Path.Combine(ContentDir, relative.Replace('/', Path.DirectorySeparatorChar));

        // The base/variant spell pairs, one for each bar slot. From the client
        // dump; the character carries one of each pair, not both.
        public static string SpellVariantsJson => Resolve("spell_variants.json");

        /// <summary>
        /// What each bomb does: its explosion, what it casts at the target and its chain. It comes from the
        /// client with tools/importer, from the SpellBombData class.
        /// </summary>
        public static string BombsJson => Resolve("bombs.json");

        public static string LogsDir
        {
            get
            {
                string dir = Path.Combine(Root, "logs");
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                return dir;
            }
        }

        // ─── Logs ───────────────────────────────────────────────────────────────
        // Logs are ALWAYS written inside the logs/ folder to keep the root clean.
        public static string DebugLog => Path.Combine(LogsDir, "emulator_debug.log");
        public static string ConsoleLog => Path.Combine(LogsDir, "emulator_console.log");
        public static string TrafficLog => Path.Combine(LogsDir, "gameserver_traffic.log");
        public static string ActivityLog => Path.Combine(LogsDir, "activity.jsonl");

        /// <summary>
        /// File that marks which folder is the emulator's data root.
        ///
        /// Deliberately NOT world.db: there are 0-byte copies of world.db inside bin\Debug,
        /// bin\Release and the project folder, and the upward search would have stopped at them,
        /// taking a build folder with an empty database as the root. This marker only exists in
        /// the real root.
        /// </summary>
        private const string RootMarker = ".vulbis-root";

        /// <summary>
        /// Locates the data root by walking up from the assembly directory until the marker file
        /// shows up. That way it works the same running the deployment
        /// (...\Vulbis Unity Emulator\) as with `dotnet run` (...\bin\Debug\net10.0\), which would
        /// otherwise take the build folder as the root and never find the data.
        /// </summary>
        private static string ResolveRoot()
        {
            string configured = Environment.GetEnvironmentVariable("VULBIS_ROOT");
            if (!string.IsNullOrWhiteSpace(configured))
            {
                string root = Path.GetFullPath(configured);
                if (!File.Exists(Path.Combine(root, RootMarker)))
                    throw new DirectoryNotFoundException($"VULBIS_ROOT has no {RootMarker}: {root}");
                return root;
            }
            foreach (string start in new[] { SafeBaseDirectory(), SafeCurrentDirectory() })
            {
                string found = SearchUpwards(start);
                if (found != null) return found;
            }

            // No marker: fall back to the assembly directory, and failing that, to the historical path.
            string fallback = SafeBaseDirectory();
            return string.IsNullOrEmpty(fallback) ? Directory.GetCurrentDirectory() : fallback;
        }

        private static string SearchUpwards(string start)
        {
            if (string.IsNullOrEmpty(start)) return null;
            try
            {
                var dir = new DirectoryInfo(start);
                // 8 levels cover the deployment and bin/<config>/<tfw>/ of a mod test under ModSources/<mod>/Tests/.
                for (int i = 0; i < 8 && dir != null; i++, dir = dir.Parent)
                {
                    if (File.Exists(Path.Combine(dir.FullName, RootMarker)))
                    {
                        return dir.FullName.TrimEnd(Path.DirectorySeparatorChar);
                    }
                }
            }
            catch { }
            return null;
        }

        private static string SafeBaseDirectory()
        {
            try
            {
                string d = AppContext.BaseDirectory;
                return Directory.Exists(d) ? d.TrimEnd(Path.DirectorySeparatorChar) : null;
            }
            catch { return null; }
        }

        private static string SafeCurrentDirectory()
        {
            try { return Directory.GetCurrentDirectory().TrimEnd(Path.DirectorySeparatorChar); }
            catch { return null; }
        }

        /// <summary>
        /// Looks for a file in imported/, in data/ and in the root; if it is in none, in the historical
        /// path. When it does not show up anywhere it returns the <c>imported/</c> path, which is
        /// where it must be created.
        /// </summary>
        public static string Resolve(string filename)
        {
            foreach (string sub in SubFolders)
            {
                string candidate = Combine(Root, Path.Combine(sub, filename));
                if (File.Exists(candidate)) return candidate;
            }


            return Combine(Root, Path.Combine(DataFolder, filename));
        }

        /// <summary>Same as Resolve but for directories.</summary>
        public static string ResolveDir(string dirname)
        {
            foreach (string sub in SubFolders)
            {
                string candidate = Combine(Root, Path.Combine(sub, dirname));
                if (Directory.Exists(candidate)) return candidate;
            }

            return Combine(Root, Path.Combine(DataFolder, dirname));
        }

        /// <summary>Data folder. Whatever does not exist will be created here.</summary>
        public const string DataFolder = "imported";

        /// <summary>Folder of the databases, which are the ones the emulator writes.</summary>
        public const string DatabaseFolder = "data";

        /// <summary>
        /// Like Resolve but for files the emulator CREATES: if it does not exist yet, the
        /// path it returns is that of the folder it belongs in, not that of the root.
        /// </summary>
        /// <remarks>
        /// A database: it is looked for FIRST in its folder, data/, and only then in the rest.
        ///
        /// Before, it used the same order as the data —imported/ first— and that cost an afternoon. If for
        /// whatever reason a world.db shows up in imported/, the server starts writing there and stops
        /// seeing the one in data/: the character comes out where you did not leave it, the professions go back to level 1,
        /// and there is no code bug to find because each half is consistent with
        /// itself. A database is not game data: imported/ is read-only and comes from the client,
        /// data/ is what the server writes.
        ///
        /// If a loose copy is left somewhere else a warning goes to the console, because it is exactly the
        /// kind of thing that is not noticed until a game has been lost.
        /// </remarks>
        private static string ResolveWritable(string filename, string folder)
        {
            string propia = Combine(Root, Path.Combine(folder, filename));
            if (File.Exists(propia))
            {
                AvisarDeCopias(filename, propia);
                return propia;
            }

            foreach (string sub in SubFolders)
            {
                string candidate = Combine(Root, Path.Combine(sub, filename));
                if (File.Exists(candidate)) return candidate;
            }

            string destino = Combine(Root, folder);
            try { Directory.CreateDirectory(destino); } catch { }
            return Path.Combine(destino, filename);
        }

        /// <summary>The loose copies already warned about: WorldDb is resolved on every connection.</summary>
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> _warnedCopies =
            new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Warns, once per copy, if the same database exists in two places. See ResolveWritable.</summary>
        private static void AvisarDeCopias(string filename, string usada)
        {
            foreach (string sub in SubFolders)
            {
                string otra = Combine(Root, Path.Combine(sub, filename));
                if (!File.Exists(otra)) continue;
                if (string.Equals(otra, usada, StringComparison.OrdinalIgnoreCase)) continue;
                if (!_warnedCopies.TryAdd(otra, 0)) continue;

                Console.WriteLine($"[Paths] WATCH OUT: there is another {filename} in {otra}. {usada} is used " +
                                  "and that other one is left untouched; delete the one that is not needed.");
            }
        }

        private static string Combine(string a, string b) => Path.Combine(a, b);

        public static void LogResolvedPaths()
        {
            Console.WriteLine($"[Paths] emulator root     : {Root}");
            Console.WriteLine($"[Paths] world.db          : {WorldDb}");
            Console.WriteLine($"[Paths] players.db        : {PlayersDb}");
            Console.WriteLine($"[Paths] auth.db           : {AuthDb}");
            Console.WriteLine($"[Paths] walkable cells    : {WalkableCellsJson}");
            Console.WriteLine($"[Paths] client            : {ClientDir}");
        }
    }
}
