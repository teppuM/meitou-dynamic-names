using System.Runtime.CompilerServices;
using Meitou.Data;
using Meitou.Data.Fcs;
using Meitou.Data.Gameplay;
using Meitou.Data.Gameplay.Bodies;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Population;
using Meitou.Simulation.Saving;

namespace DynamicNames;

public sealed class DynamicNamesSettings
{
    [Setting("Enabled", Hint = "Generate culture- and faction-aware names for newly spawned named characters.")]
    public bool Enabled { get; set; } = true;

    [Setting("Auto slave modifier", Hint = "Apply the slave naming modifier when a spawned character starts enslaved.")]
    public bool AutoSlaveModifier { get; set; } = true;

    [Setting("Veteran leader threshold", Hint = "Minimum melee attack for a squad leader to receive the veteran epithet modifier (0 disables).", Min = 0, Max = 100, Step = 5)]
    public int VeteranLeaderThreshold { get; set; } = 0;

    [Setting("Outsource titles", Hint = "When Unintrusive Character Titles is active, apply titles (such as Lord/Lady or veteran epithets) as display titles instead of baking them into the character's base name.")]
    public bool OutsourceTitles { get; set; } = true;

    [Setting("Log generated names", Hint = "Write each generated name and its culture route to the game log.")]
    public bool LogGeneratedNames { get; set; } = false;
}

sealed class ExternalTitlesBridge(Func<World, CharacterId, string, string, bool> setTitle, Action<World> flush)
{
    public bool SetTitle(World world, CharacterId id, string prefix, string suffix) => setTitle(world, id, prefix, suffix);
    public void Flush(World world) => flush(world);

    public static ExternalTitlesBridge? TryConnect(ModContext context)
    {
        const string depId = "unintrusive-character-titles";
        if (!context.HasDependency(depId)) return null;

        try
        {
            var entry = context.Dependency<object>(depId);
            if (entry is null) return null;

            var type = entry.GetType();
            var setMethod = type.GetMethod("SetCharacterTitle", [typeof(World), typeof(CharacterId), typeof(string), typeof(string)]);
            var flushMethod = type.GetMethod("FlushTitles", [typeof(World)]);
            if (setMethod is null || flushMethod is null) return null;

            var setDel = (Func<World, CharacterId, string, string, bool>)Delegate.CreateDelegate(
                typeof(Func<World, CharacterId, string, string, bool>), entry, setMethod);
            var flushDel = (Action<World>)Delegate.CreateDelegate(
                typeof(Action<World>), entry, flushMethod);

            context.Log("Connected optional title bridge to Unintrusive Character Titles.");
            return new ExternalTitlesBridge(setDel, flushDel);
        }
        catch (Exception ex)
        {
            context.Log($"Could not connect to Unintrusive Character Titles ({ex.Message}); using baked-in titles.");
            return null;
        }
    }
}

public sealed class DynamicNamesMod : IMod
{
    public const string ModId = "dynamic-names";

    readonly NameRegistry _registry = new();
    readonly string _language = Meitou.Localisation.Loc.Language.Code;
    Action<string>? _log;
    GameDatabase? _db;

    public NameRegistry Registry => _registry;

    public void Initialize(ModContext context)
    {
        _log = context.Log;
        _db = context.Data;
        context.AddTranslations("dynamic_names");
        var settings = new DynamicNamesSettings();
        context.AddSettings(settings);

        LoadPacksFromFolder(Path.Combine(context.Folder, "packs"), context.Log, context.LogError);
        SeedUniqueCharactersBlocklist(context.Data, context.Log);

        var db = context.Data;
        var pop = context.Population;
        var purpose = context.RngPurpose;
        var log = context.Log;
        var titleBridge = ExternalTitlesBridge.TryConnect(context);

        context.AddSystem(
            ModId,
            _ => new DynamicNamesSystem(_registry, settings, db, pop, purpose, log, titleBridge),
            SystemAnchor.End);

        context.AddConsoleCommand(
            "dynnames",
            "dynnames <race> [faction] [any|female|male] [count]",
            "Preview Dynamic Names routing and generated names (use quotes for multi-word race/faction).",
            cmd => RunPreviewCommand(cmd.Arguments));
    }

    public bool RegisterPack(string jsonPath)
    {
        try
        {
            string json = File.ReadAllText(jsonPath);
            return RegisterPackJson(json, Path.GetFileName(jsonPath));
        }
        catch (Exception ex)
        {
            _log?.Invoke($"Failed to load pack '{jsonPath}': {ex.Message}");
            return false;
        }
    }

    public bool RegisterPackJson(string json, string sourceLabel = "external")
    {
        try
        {
            var pack = NamePackParser.Parse(json);
            if (!NamePackParser.LanguageMatches(pack.Language, _language))
            {
                _log?.Invoke($"Skipped pack '{pack.PackId}' from {sourceLabel}: it is for {pack.Language}, and the game shows {_language}.");
                return true;
            }
            _registry.MergePack(pack);
            if (pack.ReplaceAll && _db is not null && _log is not null)
                SeedUniqueCharactersBlocklist(_db, _log);
            _log?.Invoke($"Merged pack '{pack.PackId}' from {sourceLabel}{(pack.ReplaceAll ? " (replaceAll)" : "")} (cultures={_registry.CultureCount}, modifiers={_registry.ModifierCount}, blocklist={_registry.BlockSet.Count}).");
            return true;
        }
        catch (Exception ex)
        {
            _log?.Invoke($"Failed to parse pack ({sourceLabel}): {ex.Message}");
            return false;
        }
    }

    void LoadPacksFromFolder(string packsDir, Action<string> log, Action<string> logError)
    {
        if (!Directory.Exists(packsDir))
        {
            logError($"Packs folder missing: {packsDir}");
            return;
        }

        var files = Directory.GetFiles(packsDir, "*.json", SearchOption.TopDirectoryOnly)
            .OrderBy(p => !string.Equals(Path.GetFileName(p), "base-pack.json", StringComparison.OrdinalIgnoreCase))
            .ThenBy(p => Path.GetFileName(p), StringComparer.OrdinalIgnoreCase)
            .ToList();

        var packs = new List<(string File, NamePack Pack)>();
        foreach (var file in files)
        {
            try
            {
                var pack = NamePackParser.Parse(File.ReadAllText(file));
                if (NamePackParser.LanguageMatches(pack.Language, _language)) packs.Add((Path.GetFileName(file), pack));
            }
            catch (Exception ex)
            {
                logError($"Failed to load pack '{Path.GetFileName(file)}': {ex.Message}");
            }
        }

        // The mod's own packs, then other packs, and in each group the ones for the game's language last, so they win over what they translate.
        int loaded = 0;
        foreach (var (file, pack) in packs
            .OrderBy(p => p.File.StartsWith("base-pack.", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenBy(p => p.Pack.Language is null ? 0 : 1))
        {
            _registry.MergePack(pack);
            loaded++;
            if (pack.Language is not null) log($"Names are in {pack.Language}, from {file}.");
        }

        log($"Loaded {loaded} name pack(s): {_registry.CultureCount} cultures, {_registry.ModifierCount} modifiers, {_registry.BlockSet.Count} blocked names.");
    }

    void SeedUniqueCharactersBlocklist(GameDatabase db, Action<string> log)
    {
        int before = _registry.BlockSet.Count;
        var names = new List<string>();
        foreach (var rec in db.OfType(FcsRecordType.Character))
        {
            if (!rec.GetBool("unique")) continue;
            if (!string.IsNullOrWhiteSpace(rec.Name))
                names.Add(rec.Name);
            if (!string.IsNullOrWhiteSpace(rec.BaseName) && !string.Equals(rec.BaseName, rec.Name, StringComparison.Ordinal))
                names.Add(rec.BaseName);
        }
        _registry.AddBlocklistWords(names);
        int added = _registry.BlockSet.Count - before;
        if (added > 0)
            log($"Added {added} unique character name(s) from active load order to blocklist.");
    }

    string RunPreviewCommand(IReadOnlyList<string> args)
    {
        if (args.Count == 0)
            return "Usage: dynnames <race> [faction] [any|female|male] [count]";

        string race = args[0];
        string faction = args.Count >= 2 ? args[1] : "";
        var gender = NameGender.Any;
        if (args.Count >= 3)
        {
            if (args[2].Equals("female", StringComparison.OrdinalIgnoreCase) || args[2].Equals("f", StringComparison.OrdinalIgnoreCase))
                gender = NameGender.Female;
            else if (args[2].Equals("male", StringComparison.OrdinalIgnoreCase) || args[2].Equals("m", StringComparison.OrdinalIgnoreCase))
                gender = NameGender.Male;
        }

        int count = 8;
        if (args.Count >= 4 && int.TryParse(args[3], out int parsed))
            count = Math.Clamp(parsed, 1, 32);

        var route = _registry.ResolveSpawn(race, faction);
        var culture = _registry.PrepareCulture(route.CultureId, route.Modifiers);
        var rng = new SplitMix64((ulong)Environment.TickCount64 ^ 0x517CC1B727220A95UL);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var samples = new List<string>(count);

        for (int i = 0; i < count; i++)
        {
            var g = NameGenerator.Generate(_registry, culture, gender, ref rng, seen);
            if (g is { } res)
            {
                seen.Add(res.Display);
                samples.Add(res.Display);
            }
        }

        string modStr = route.Modifiers.Count > 0 ? string.Join(", ", route.Modifiers) : "none";
        return $"Route: {culture.DisplayName} [{route.CultureId}] (mods: {modStr}) | race: {route.RaceTrace} | faction: {route.FactionTrace}\n"
            + string.Join(", ", samples);
    }
}

sealed class DynamicNamesSystem(
    NameRegistry registry,
    DynamicNamesSettings settings,
    GameDatabase db,
    PopulationData population,
    RngPurpose rngPurpose,
    Action<string> log,
    ExternalTitlesBridge? titleBridge)
    : ITickSystem, IWorldReady, IModSaveData, IStateHashed
{
    const int SaveVersion = 1;

    readonly HashSet<string> _usedNames = new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<ulong> _seenOnLastTick = [];
    readonly ConditionalWeakTable<CharacterCold, object> _processedCold = new();
    static readonly object ProcessedMarker = new();
    long _lastProcessedTick = -1;

    static ulong PackId(CharacterId id) => (ulong)(uint)id.Slot | ((ulong)(uint)id.Generation << 32);

    public string Name => DynamicNamesMod.ModId;

    public void Ready(World world, bool loaded)
    {
        RebuildUsedNames(world);

        if (loaded || world.Start.FromSave)
        {
            _lastProcessedTick = world.Tick;
            _seenOnLastTick.Clear();
            var table = world.Characters;
            for (int slot = 0; slot < table.HighWater; slot++)
            {
                if (!table.Next[slot].Alive) continue;
                if (table.Cold(slot) is not { } cold) continue;
                _processedCold.AddOrUpdate(cold, ProcessedMarker);
                if (cold.SpawnedTick == world.Tick)
                    _seenOnLastTick.Add(PackId(table.IdOf(slot)));
            }
            return;
        }

        _lastProcessedTick = -1;
        _seenOnLastTick.Clear();
        ProcessNewSpawns(world);
    }

    public void SlowWorld(World world)
    {
        ProcessNewSpawns(world);
    }

    void ProcessNewSpawns(World world)
    {
        if (!settings.Enabled || registry.CultureCount == 0) return;

        long now = world.Tick;
        if (now > _lastProcessedTick && _lastProcessedTick >= 0)
        {
            // Keep processing characters spawned on _lastProcessedTick that may have been spawned after us,
            // then advance _lastProcessedTick once we finish this pass.
        }

        var table = world.Characters;
        long minTick = _lastProcessedTick < 0 ? 0 : _lastProcessedTick;
        List<string>? extraMods = null;
        bool titlesApplied = false;

        for (int slot = 0; slot < table.HighWater; slot++)
        {
            if (!table.Next[slot].Alive) continue;
            if (table.Cold(slot) is not { } cold) continue;
            if (cold.SpawnedTick < minTick || cold.SpawnedTick > now) continue;

            var id = table.IdOf(slot);
            ulong packedId = PackId(id);
            if (cold.SpawnedTick == _lastProcessedTick && _seenOnLastTick.Contains(packedId))
                continue;

            if (cold.SpawnedTick == now)
                _seenOnLastTick.Add(packedId);

            // Never rename characters loaded from a save file or respawned from an unloaded platoon.
            if (cold.Save is not null || _processedCold.TryGetValue(cold, out _))
                continue;
            _processedCold.AddOrUpdate(cold, ProcessedMarker);

            if (!ShouldRename(world, cold, out var record)) continue;

            string? raceId = cold.Race?.StringId;
            string? raceBaseName = !string.IsNullOrEmpty(raceId) ? db.Find(raceId)?.BaseName : null;
            string? raceName = cold.Race?.Name;
            string? factionId = FactionId(cold.Faction);
            string? factionBaseName = !string.IsNullOrEmpty(factionId) ? db.Find(factionId)?.BaseName : null;
            string? factionName = FactionName(cold.Faction);
            var gender = cold.Appearance?.Female == true ? NameGender.Female : NameGender.Male;

            extraMods?.Clear();
            if (settings.AutoSlaveModifier && cold.SlaveState != 0)
            {
                extraMods ??= [];
                extraMods.Add("slave");
            }
            if (settings.VeteranLeaderThreshold > 0
                && cold.Role == (int)SquadRole.Leader
                && cold.Stats is { } st
                && st[StatsEnumerated.MeleeAttack] >= settings.VeteranLeaderThreshold)
            {
                extraMods ??= [];
                extraMods.Add("veteran");
            }

            var route = registry.ResolveSpawn(raceBaseName ?? raceName, factionBaseName ?? factionName, extraMods, raceId, raceName, factionId, factionName);
            var culture = registry.PrepareCulture(route.CultureId, route.Modifiers);
            ulong seed = Rng.Hash(world.Seed, packedId ^ ((ulong)cold.SpawnedTick * 0x9E3779B97F4A7C15UL), rngPurpose);
            var rng = new SplitMix64(seed);

            if (NameGenerator.Generate(registry, culture, gender, ref rng, _usedNames) is { } generated)
            {
                bool outsourced = false;
                if (settings.OutsourceTitles && titleBridge is not null && generated.HasTitle)
                {
                    outsourced = titleBridge.SetTitle(world, id, generated.TitlePrefix, generated.TitleSuffix);
                    if (outsourced) titlesApplied = true;
                }

                cold.Name = outsourced ? generated.BaseName : generated.Display;
                _usedNames.Add(generated.Display);

                if (settings.LogGeneratedNames)
                {
                    string modTag = route.Modifiers.Count > 0 ? $" +{string.Join("+", route.Modifiers)}" : "";
                    string titleTag = outsourced ? $" [title: '{generated.TitlePrefix}' / '{generated.TitleSuffix}']" : "";
                    log($"Named #{id.Slot}:{id.Generation} ({raceName ?? "?"}, {factionName ?? "?"}, {gender}) -> '{cold.Name}'{titleTag} [{route.CultureId}{modTag}]");
                }
            }
        }

        if (titlesApplied)
            titleBridge?.Flush(world);

        if (now > _lastProcessedTick)
        {
            _lastProcessedTick = now;
            _seenOnLastTick.Clear();

            // Record every character spawned on this exact tick so the next tick won't re-roll them.
            for (int slot = 0; slot < table.HighWater; slot++)
            {
                if (!table.Next[slot].Alive) continue;
                if (table.Cold(slot) is { } cold && cold.SpawnedTick == now)
                    _seenOnLastTick.Add(PackId(table.IdOf(slot)));
            }
        }
    }

    static readonly System.Reflection.PropertyInfo? s_worldPlayers =
        typeof(World).GetProperty("Players", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
    static readonly System.Reflection.MethodInfo? s_rosterOf =
        s_worldPlayers?.PropertyType.GetMethod("Of", [typeof(int)]);
    static readonly System.Reflection.PropertyInfo? s_pfExists =
        typeof(World).Assembly.GetType("Meitou.Simulation.Player.PlayerFaction")?.GetProperty("Exists");

    static bool IsHumanFaction(World world, int factionIndex)
    {
        if (factionIndex < 0 || s_worldPlayers is null || s_rosterOf is null || s_pfExists is null) return false;
        var roster = s_worldPlayers.GetValue(world);
        if (roster is null) return false;
        var pf = s_rosterOf.Invoke(roster, [factionIndex]);
        return pf is not null && s_pfExists.GetValue(pf) is true;
    }

    bool ShouldRename(World world, CharacterCold cold, out GameRecord? record)
    {
        record = null;
        // Never rename player characters or anyone in any human player faction (protects custom starts, existing saves, imports, and Free Clans).
        int playerFaction = world.Player.Faction >= 0 ? world.Player.Faction : population.PlayerFaction;
        if (cold.IsPlayer || (playerFaction >= 0 && cold.Faction == playerFaction) || IsHumanFaction(world, cold.Faction))
            return false;

        if (cold.Fighter?.IsAnimal == true || cold.Appearance?.Animal is not null)
            return false;

        if (string.IsNullOrEmpty(cold.RecordId))
            return false;

        record = db.Find(cold.RecordId);
        if (record is null) return false;
        if (!record.GetBool("named")) return false;
        if (record.GetBool("unique")) return false;

        // Preserve custom template names that expand /GENNAME/ tokens (e.g. "Trader /GENNAME/") without tripping on translation word-swaps.
        if (record.BaseName.Contains('/') || record.Name.Contains("/GENNAME/", StringComparison.OrdinalIgnoreCase)) return false;

        return true;
    }

    string? FactionId(int factionIndex) =>
        (uint)factionIndex < (uint)population.Factions.Count ? population.Factions[factionIndex].Id : null;

    string? FactionName(int factionIndex) =>
        (uint)factionIndex < (uint)population.Factions.Count ? population.Factions[factionIndex].Name : null;

    void RebuildUsedNames(World world)
    {
        _usedNames.Clear();
        var table = world.Characters;
        for (int slot = 0; slot < table.HighWater; slot++)
        {
            if (!table.Next[slot].Alive) continue;
            if (table.Cold(slot) is { Name.Length: > 0 } cold)
                _usedNames.Add(cold.Name);
        }
    }

    public void Write(Stream stream)
    {
        using var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        writer.Write(SaveVersion);
        writer.Write(_lastProcessedTick);
        var sorted = _seenOnLastTick.OrderBy(x => x).ToList();
        writer.Write(sorted.Count);
        for (int i = 0; i < sorted.Count; i++)
            writer.Write(sorted[i]);
    }

    public void Read(Stream stream)
    {
        using var reader = new BinaryReader(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        int version = reader.ReadInt32();
        if (version != SaveVersion)
            throw new InvalidDataException($"Unknown dynamic-names save version {version}.");
        _lastProcessedTick = reader.ReadInt64();
        int count = reader.ReadInt32();
        _seenOnLastTick.Clear();
        for (int i = 0; i < count; i++)
            _seenOnLastTick.Add(reader.ReadUInt64());
    }

    public void Hash(ref StateHasher hasher)
    {
        hasher.Add(_lastProcessedTick);
        hasher.Add(_seenOnLastTick.Count);
        if (_seenOnLastTick.Count > 0)
        {
            var sorted = _seenOnLastTick.OrderBy(x => x).ToList();
            for (int i = 0; i < sorted.Count; i++)
                hasher.Add(sorted[i]);
        }
    }
}
