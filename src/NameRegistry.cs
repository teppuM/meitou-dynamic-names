namespace DynamicNames;

public sealed class ResolvedCulture
{
    public string Id { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public Dictionary<string, PoolDef> Pools { get; set; } = new(StringComparer.Ordinal);
    public PatternGroupDef Given { get; set; } = new();
    public List<PatternDef> BasePatterns { get; set; } = [];
    public PatternGroupDef? Surname { get; set; }
    public List<(string Head, string Tail)> BlockedPairs { get; set; } = [];
    public AcceptsModifiersSpec? AcceptsModifiers { get; set; }
    public List<string> AppliedModifiers { get; set; } = [];
    public List<HashSet<string>> CategorySets { get; set; } = [];

    public bool Accepts(string modId) => AcceptsModifiers is null || AcceptsModifiers.Accepts(modId);

    public bool IsPairBlocked(string head, string tail)
    {
        for (int i = 0; i < BlockedPairs.Count; i++)
        {
            var (h, t) = BlockedPairs[i];
            if (string.Equals(h, head, StringComparison.OrdinalIgnoreCase)
                && string.Equals(t, tail, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    public List<string> UnionPool(List<string> names, NameGender gender)
    {
        var bag = new List<string>();
        for (int i = 0; i < names.Count; i++)
        {
            if (!Pools.TryGetValue(names[i], out var pool)) continue;
            if (!pool.IsGendered)
            {
                bag.AddRange(pool.Flat);
            }
            else
            {
                if (gender == NameGender.Female) bag.AddRange(pool.Female);
                else if (gender == NameGender.Male) bag.AddRange(pool.Male);
                else
                {
                    bag.AddRange(pool.Female);
                    bag.AddRange(pool.Male);
                }
                bag.AddRange(pool.Neutral);
            }
        }
        return bag;
    }
}

public readonly record struct SpawnRoute(
    string CultureId,
    string RaceGroup,
    IReadOnlyList<string> Modifiers,
    string RaceTrace,
    string FactionTrace);

public sealed class NameRegistry
{
    readonly HashSet<string> _blockSet = new(StringComparer.OrdinalIgnoreCase);
    readonly List<string> _canonWords = [];
    readonly List<string> _blockedParts = [];
    readonly Dictionary<string, HashSet<string>> _categories = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, CultureOverlayDef> _cultures = new(StringComparer.Ordinal);
    readonly Dictionary<string, CultureOverlayDef> _modifiers = new(StringComparer.Ordinal);
    readonly List<string> _modifierOrder = [];
    readonly RoutingDef _routing = new();
    readonly Dictionary<string, ResolvedCulture> _cache = new(StringComparer.Ordinal);
    readonly object _cacheLock = new();
    List<HashSet<string>> _categorySets = [];

    public IReadOnlySet<string> BlockSet => _blockSet;
    public IReadOnlyList<string> CanonWords => _canonWords;
    public IReadOnlyList<string> BlockedParts => _blockedParts;
    public int CultureCount => _cultures.Count;
    public int ModifierCount => _modifiers.Count;

    public void Clear()
    {
        _blockSet.Clear();
        _canonWords.Clear();
        _blockedParts.Clear();
        _categories.Clear();
        _categorySets = [];
        _cultures.Clear();
        _modifiers.Clear();
        _modifierOrder.Clear();
        _routing.DefaultCulture = null;
        _routing.DefaultRaceGroup = null;
        _routing.RaceExact.Clear();
        _routing.RaceKeywords.Clear();
        _routing.FactionExact.Clear();
        _routing.FactionKeywords.Clear();
        lock (_cacheLock)
            _cache.Clear();
    }

    public void MergePack(NamePack pack)
    {
        if (pack.ReplaceAll) Clear();

        AddBlocklistWords(pack.Blocklist);
        _blockedParts.AddRange(pack.BlockedParts);

        foreach (var (key, words) in pack.Categories)
        {
            if (!_categories.TryGetValue(key, out var set))
            {
                set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                _categories[key] = set;
            }
            foreach (var w in words)
            {
                if (!string.IsNullOrWhiteSpace(w)) set.Add(w.ToLowerInvariant());
            }
        }
        _categorySets = [.. _categories.Values];

        foreach (var (id, def) in pack.Cultures)
            _cultures[id] = def;

        foreach (var id in pack.ModifierOrder)
        {
            if (pack.Modifiers.TryGetValue(id, out var mod))
            {
                _modifiers[id] = mod;
                if (!_modifierOrder.Contains(id)) _modifierOrder.Add(id);
            }
        }

        if (!string.IsNullOrEmpty(pack.Routing.DefaultCulture))
            _routing.DefaultCulture = pack.Routing.DefaultCulture;
        if (!string.IsNullOrEmpty(pack.Routing.DefaultRaceGroup))
            _routing.DefaultRaceGroup = pack.Routing.DefaultRaceGroup;

        foreach (var (race, rule) in pack.Routing.RaceExact)
            _routing.RaceExact[race] = rule;

        // Later packs' keyword rules take precedence over earlier packs' keyword rules.
        if (pack.Routing.RaceKeywords.Count > 0)
            _routing.RaceKeywords.InsertRange(0, pack.Routing.RaceKeywords);

        foreach (var (faction, rule) in pack.Routing.FactionExact)
            _routing.FactionExact[faction] = rule;

        if (pack.Routing.FactionKeywords.Count > 0)
            _routing.FactionKeywords.InsertRange(0, pack.Routing.FactionKeywords);

        lock (_cacheLock)
            _cache.Clear();
    }

    public void AddBlocklistWords(IEnumerable<string> words)
    {
        foreach (var raw in words)
        {
            string w = raw.Trim();
            if (w.Length == 0) continue;
            if (_blockSet.Add(w))
                _canonWords.Add(w);
        }
    }

    public SpawnRoute ResolveSpawn(string? raceName, string? factionName, IReadOnlyList<string>? extraMods = null) =>
        ResolveSpawn(raceName, factionName, extraMods, null, null, null, null);

    public IReadOnlyList<string> ResolveEditorCultures(string? raceName, string? raceId = null, string? fallbackRaceName = null)
    {
        var route = ResolveSpawn(raceName, null, null, raceId, fallbackRaceName, null, null);
        if (string.IsNullOrEmpty(route.CultureId))
            return [];

        var list = new List<string> { route.CultureId };
        if (_cultures.TryGetValue(route.CultureId, out var primary) && IsRootCulture(primary))
        {
            foreach (var rule in _routing.FactionExact.Values)
                AddRootGroupCulture(list, rule, route.RaceGroup);
            for (int i = 0; i < _routing.FactionKeywords.Count; i++)
                AddRootGroupCulture(list, _routing.FactionKeywords[i], route.RaceGroup);
        }

        return list;
    }

    bool IsRootCulture(CultureOverlayDef def) =>
        string.IsNullOrEmpty(def.Extends)
        || (_cultures.TryGetValue(def.Extends, out var parent) && parent.Abstract);

    void AddRootGroupCulture(List<string> list, FactionRule rule, string raceGroup)
    {
        if (!rule.GroupBases.TryGetValue(raceGroup, out var altId) || string.IsNullOrEmpty(altId))
            return;
        if (!_cultures.TryGetValue(altId, out var altDef) || altDef.Abstract || !IsRootCulture(altDef))
            return;
        if (!list.Contains(altId))
            list.Add(altId);
    }

    public SpawnRoute ResolveSpawn(
        string? raceName,
        string? factionName,
        IReadOnlyList<string>? extraMods,
        string? raceId,
        string? fallbackRaceName,
        string? factionId,
        string? fallbackFactionName)
    {
        string rId = string.IsNullOrWhiteSpace(raceId) ? "" : raceId.Trim();
        string race = string.IsNullOrWhiteSpace(raceName) ? "" : raceName.Trim();
        string rAlt = string.IsNullOrWhiteSpace(fallbackRaceName) ? "" : fallbackRaceName.Trim();
        string fId = string.IsNullOrWhiteSpace(factionId) ? "" : factionId.Trim();
        string faction = string.IsNullOrWhiteSpace(factionName) ? "" : factionName.Trim();
        string fAlt = string.IsNullOrWhiteSpace(fallbackFactionName) ? "" : fallbackFactionName.Trim();

        string defaultCulture = PickDefaultCulture();
        string defaultGroup = string.IsNullOrEmpty(_routing.DefaultRaceGroup) ? "default" : _routing.DefaultRaceGroup;

        string cultureId = defaultCulture;
        string raceGroup = defaultGroup;
        string raceTrace = $"default -> {cultureId} ({raceGroup})";

        if (rId.Length > 0 && _routing.RaceExact.TryGetValue(rId, out var rById))
        {
            if (!string.IsNullOrEmpty(rById.Culture)) cultureId = rById.Culture;
            raceGroup = rById.RaceGroup;
            raceTrace = $"id \"{rId}\" -> {cultureId} ({raceGroup})";
        }
        else if (race.Length > 0 && _routing.RaceExact.TryGetValue(race, out var rEx))
        {
            if (!string.IsNullOrEmpty(rEx.Culture)) cultureId = rEx.Culture;
            raceGroup = rEx.RaceGroup;
            raceTrace = $"exact \"{race}\" -> {cultureId} ({raceGroup})";
        }
        else if (rAlt.Length > 0 && !string.Equals(rAlt, race, StringComparison.OrdinalIgnoreCase) && _routing.RaceExact.TryGetValue(rAlt, out var rAltEx))
        {
            if (!string.IsNullOrEmpty(rAltEx.Culture)) cultureId = rAltEx.Culture;
            raceGroup = rAltEx.RaceGroup;
            raceTrace = $"exact \"{rAlt}\" -> {cultureId} ({raceGroup})";
        }
        else if (race.Length > 0 || rAlt.Length > 0)
        {
            for (int i = 0; i < _routing.RaceKeywords.Count; i++)
            {
                var rule = _routing.RaceKeywords[i];
                string? hit = (race.Length > 0 ? FindKeyword(race, rule.Match) : null)
                    ?? (rAlt.Length > 0 && !string.Equals(rAlt, race, StringComparison.OrdinalIgnoreCase) ? FindKeyword(rAlt, rule.Match) : null);
                if (hit is not null)
                {
                    if (!string.IsNullOrEmpty(rule.Culture)) cultureId = rule.Culture;
                    raceGroup = rule.RaceGroup;
                    raceTrace = $"keyword \"{hit}\" -> {cultureId} ({raceGroup})";
                    break;
                }
            }
        }

        FactionRule? fRule = null;
        string factionLabel = faction.Length > 0 ? faction : (fAlt.Length > 0 ? fAlt : fId);
        string factionTrace = factionLabel.Length > 0 ? $"unmapped \"{factionLabel}\"" : "none";
        if (fId.Length > 0 && _routing.FactionExact.TryGetValue(fId, out var fById))
        {
            fRule = fById;
            factionTrace = $"id \"{fId}\"";
        }
        else if (faction.Length > 0 && _routing.FactionExact.TryGetValue(faction, out var fEx))
        {
            fRule = fEx;
            factionTrace = $"exact \"{faction}\"";
        }
        else if (faction.StartsWith("The ", StringComparison.OrdinalIgnoreCase) && _routing.FactionExact.TryGetValue(faction[4..].TrimStart(), out var fNoThe))
        {
            fRule = fNoThe;
            factionTrace = $"exact \"{faction}\"";
        }
        else if (fAlt.Length > 0 && !string.Equals(fAlt, faction, StringComparison.OrdinalIgnoreCase) && _routing.FactionExact.TryGetValue(fAlt, out var fAltEx))
        {
            fRule = fAltEx;
            factionTrace = $"exact \"{fAlt}\"";
        }
        else if (faction.Length > 0 || fAlt.Length > 0)
        {
            for (int i = 0; i < _routing.FactionKeywords.Count; i++)
            {
                var rule = _routing.FactionKeywords[i];
                if (rule.Match is null) continue;
                string? hit = (faction.Length > 0 ? FindKeyword(faction, rule.Match) : null)
                    ?? (fAlt.Length > 0 && !string.Equals(fAlt, faction, StringComparison.OrdinalIgnoreCase) ? FindKeyword(fAlt, rule.Match) : null);
                if (hit is not null)
                {
                    fRule = rule;
                    factionTrace = $"keyword \"{hit}\"";
                    break;
                }
            }
        }

        if (fRule is not null && fRule.GroupBases.TryGetValue(raceGroup, out var groupOverride) && !string.IsNullOrEmpty(groupOverride))
            cultureId = groupOverride;

        if (!_cultures.ContainsKey(cultureId))
            cultureId = PickDefaultCulture();

        var baseCulture = ResolveCultureBase(cultureId);
        var mods = new List<string>();
        if (fRule is not null)
        {
            for (int i = 0; i < fRule.Mods.Count; i++)
                TryAddMod(mods, baseCulture, fRule.Mods[i]);
        }
        if (extraMods is not null)
        {
            for (int i = 0; i < extraMods.Count; i++)
                TryAddMod(mods, baseCulture, extraMods[i]);
        }

        return new SpawnRoute(cultureId, raceGroup, mods, raceTrace, factionTrace);
    }

    string PickDefaultCulture()
    {
        if (!string.IsNullOrEmpty(_routing.DefaultCulture) && _cultures.ContainsKey(_routing.DefaultCulture))
            return _routing.DefaultCulture;
        foreach (var (key, def) in _cultures)
        {
            if (!def.Abstract) return key;
        }
        foreach (var key in _cultures.Keys)
            return key;
        return "";
    }

    void TryAddMod(List<string> mods, ResolvedCulture baseCulture, string modId)
    {
        if (_modifiers.ContainsKey(modId) && baseCulture.Accepts(modId) && !mods.Contains(modId))
            mods.Add(modId);
    }

    static string? FindKeyword(string haystack, List<string> needles)
    {
        for (int i = 0; i < needles.Count; i++)
        {
            string w = needles[i];
            if (w.Length > 0 && haystack.Contains(w, StringComparison.OrdinalIgnoreCase))
                return w;
        }
        return null;
    }

    public ResolvedCulture PrepareCulture(string cultureId, IReadOnlyList<string> modIds)
    {
        string key = modIds.Count == 0 ? cultureId : $"{cultureId}|{string.Join(",", modIds)}";
        lock (_cacheLock)
        {
            if (_cache.TryGetValue(key, out var cached))
                return cached;

            var culture = ResolveCultureBase(cultureId);
            culture.BasePatterns = [.. culture.Given.Patterns];
            culture.AppliedModifiers = [];

            if (modIds.Count > 0)
            {
                for (int i = 0; i < _modifierOrder.Count; i++)
                {
                    string mid = _modifierOrder[i];
                    if (!modIds.Contains(mid)) continue;
                    if (!culture.Accepts(mid)) continue;
                    if (!_modifiers.TryGetValue(mid, out var mod)) continue;
                    ApplyOverlay(culture, mod);
                    culture.AppliedModifiers.Add(mod.DisplayName ?? mid);
                }
            }

            culture.CategorySets = _categorySets;
            _cache[key] = culture;
            return culture;
        }
    }

    ResolvedCulture ResolveCultureBase(string id, HashSet<string>? seen = null)
    {
        if (!_cultures.TryGetValue(id, out var c))
            throw new InvalidOperationException($"Unknown culture '{id}'.");

        if (string.IsNullOrEmpty(c.Extends))
        {
            var fresh = new ResolvedCulture
            {
                Id = c.Id,
                DisplayName = c.DisplayName ?? c.Id,
            };
            ApplyOverlay(fresh, c);
            return fresh;
        }

        seen ??= new HashSet<string>(StringComparer.Ordinal);
        if (!seen.Add(id))
            throw new InvalidOperationException($"Culture extends cycle at '{id}'.");

        var parent = ResolveCultureBase(c.Extends, seen);
        parent.Id = c.Id;
        if (!string.IsNullOrEmpty(c.DisplayName))
            parent.DisplayName = c.DisplayName;
        ApplyOverlay(parent, c);
        return parent;
    }

    static void ApplyOverlay(ResolvedCulture target, CultureOverlayDef overlay)
    {
        if (overlay.Pools is not null)
        {
            foreach (var (k, v) in overlay.Pools)
                target.Pools[k] = v.Clone();
        }

        if (overlay.PoolsAdd is not null)
        {
            foreach (var (k, add) in overlay.PoolsAdd)
            {
                if (!target.Pools.TryGetValue(k, out var existing))
                {
                    target.Pools[k] = add.Clone();
                }
                else
                {
                    target.Pools[k] = MergePool(existing, add);
                }
            }
        }

        if (overlay.Replaces is not null && overlay.Replaces.Count > 0)
        {
            foreach (var pool in target.Pools.Values)
            {
                if (!pool.IsGendered) ReplaceInList(pool.Flat, overlay.Replaces);
                else
                {
                    ReplaceInList(pool.Female, overlay.Replaces);
                    ReplaceInList(pool.Male, overlay.Replaces);
                    ReplaceInList(pool.Neutral, overlay.Replaces);
                }
            }
        }

        if (overlay.Given is not null)
            target.Given = overlay.Given.Clone();

        if (overlay.GivenAdd is not null && overlay.GivenAdd.Patterns.Count > 0)
            target.Given.Patterns.AddRange(overlay.GivenAdd.Patterns);

        if (overlay.Surname is not null)
            target.Surname = overlay.Surname.Clone();

        if (overlay.SurnameAdd is not null && (target.Surname is not null || overlay.ForceSurname))
        {
            target.Surname ??= new PatternGroupDef { Chance = 1.0 };
            if (overlay.SurnameAdd.Chance.HasValue)
                target.Surname = new PatternGroupDef { Chance = overlay.SurnameAdd.Chance, Patterns = [.. target.Surname.Patterns] };
            if (overlay.SurnameAdd.Patterns.Count > 0)
                target.Surname.Patterns.AddRange(overlay.SurnameAdd.Patterns);
        }

        if (overlay.BlockedPairs is not null && overlay.BlockedPairs.Count > 0)
            target.BlockedPairs.AddRange(overlay.BlockedPairs);

        if (overlay.AcceptsModifiers is not null)
            target.AcceptsModifiers = overlay.AcceptsModifiers.Clone();
    }

    static PoolDef MergePool(PoolDef basePool, PoolDef add)
    {
        var outPool = basePool.Clone();
        if (!outPool.IsGendered)
        {
            if (!add.IsGendered) outPool.Flat.AddRange(add.Flat);
        }
        else
        {
            outPool.Female.AddRange(add.Female);
            outPool.Male.AddRange(add.Male);
            outPool.Neutral.AddRange(add.Neutral);
        }
        return outPool;
    }

    static void ReplaceInList(List<string> list, Dictionary<string, string> map)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        int write = 0;
        for (int i = 0; i < list.Count; i++)
        {
            string val = map.TryGetValue(list[i], out var swapped) ? swapped : list[i];
            if (seen.Add(val)) list[write++] = val;
        }
        if (write < list.Count) list.RemoveRange(write, list.Count - write);
    }
}
