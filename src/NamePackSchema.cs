using System.Text.Json;

namespace DynamicNames;

public enum NameGender
{
    Any,
    Female,
    Male,
}

public sealed class PoolDef
{
    public bool IsGendered { get; init; }
    public List<string> Flat { get; init; } = [];
    public List<string> Female { get; init; } = [];
    public List<string> Male { get; init; } = [];
    public List<string> Neutral { get; init; } = [];

    public PoolDef Clone() => new()
    {
        IsGendered = IsGendered,
        Flat = [.. Flat],
        Female = [.. Female],
        Male = [.. Male],
        Neutral = [.. Neutral],
    };
}

public sealed class MashupSpec
{
    public List<string> A { get; init; } = [];
    public List<string>? Mid { get; init; }
    public List<string> B { get; init; } = [];
    public bool Raw { get; init; }
    public bool Harsh { get; init; }
    public int? MinLen { get; init; }
    public int? MaxLen { get; init; }
}

public sealed class AffixSpec
{
    public List<string> A { get; init; } = [];
    public List<string> B { get; init; } = [];
    public string Sep { get; init; } = "-";
    public bool KeepCase { get; init; }
}

public sealed class CompoundSpec
{
    public List<string> Head { get; init; } = [];
    public List<string> Tail { get; init; } = [];
    public bool Collapse { get; init; }
    /// <summary>Written between head and tail ("Red", " ", "stone"); empty joins them into one word.</summary>
    public string Sep { get; init; } = "";
}

public sealed class ComponentDef
{
    public string? Literal { get; init; }
    public List<string>? Draw { get; init; }
    public string? Sub { get; init; }
    public MashupSpec? Mashup { get; init; }
    public AffixSpec? Affix { get; init; }
    public CompoundSpec? Compound { get; init; }
}

public sealed class PatternDef
{
    public double Weight { get; init; } = 1.0;
    public bool NoSurname { get; init; }
    public bool AsTitle { get; init; }
    public List<ComponentDef> Build { get; init; } = [];
}

public sealed class PatternGroupDef
{
    public double? Chance { get; init; }
    public List<PatternDef> Patterns { get; init; } = [];

    public PatternGroupDef Clone() => new()
    {
        Chance = Chance,
        Patterns = [.. Patterns],
    };
}

public sealed class AcceptsModifiersSpec
{
    public bool? All { get; init; }
    public HashSet<string>? Allowed { get; init; }

    public bool Accepts(string modId)
    {
        if (All.HasValue) return All.Value;
        if (Allowed is not null) return Allowed.Contains(modId);
        return true;
    }

    public AcceptsModifiersSpec Clone() => new()
    {
        All = All,
        Allowed = Allowed is null ? null : new HashSet<string>(Allowed, StringComparer.OrdinalIgnoreCase),
    };
}

public sealed class CultureOverlayDef
{
    public string Id { get; init; } = "";
    public string? DisplayName { get; init; }
    public string? Extends { get; init; }
    public bool Abstract { get; init; }
    public Dictionary<string, PoolDef>? Pools { get; init; }
    public Dictionary<string, PoolDef>? PoolsAdd { get; init; }
    public Dictionary<string, string>? Replaces { get; init; }
    public PatternGroupDef? Given { get; init; }
    public PatternGroupDef? GivenAdd { get; init; }
    public PatternGroupDef? Surname { get; init; }
    public PatternGroupDef? SurnameAdd { get; init; }
    public bool ForceSurname { get; init; }
    public List<(string Head, string Tail)>? BlockedPairs { get; init; }
    public AcceptsModifiersSpec? AcceptsModifiers { get; init; }
}

public sealed class RaceExactRule
{
    public string Culture { get; init; } = "drifter";
    public string RaceGroup { get; init; } = "human";
}

public sealed class RaceKeywordRule
{
    public List<string> Match { get; init; } = [];
    public string Culture { get; init; } = "drifter";
    public string RaceGroup { get; init; } = "human";
}

public sealed class FactionRule
{
    public List<string>? Match { get; init; }
    public Dictionary<string, string> GroupBases { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> Mods { get; init; } = [];
}

public sealed class RoutingDef
{
    public string? DefaultCulture { get; set; }
    public string? DefaultRaceGroup { get; set; }
    public Dictionary<string, RaceExactRule> RaceExact { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public List<RaceKeywordRule> RaceKeywords { get; init; } = [];
    public Dictionary<string, FactionRule> FactionExact { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public List<FactionRule> FactionKeywords { get; init; } = [];
}

public sealed class NamePack
{
    public int SchemaVersion { get; init; } = 1;
    public string PackId { get; init; } = "custom";
    public string PackName { get; init; } = "";
    public bool ReplaceAll { get; init; }
    /// <summary>The game language this pack is for ("ru_RU", or "ru" for any Russian); null loads in every language.</summary>
    public string? Language { get; init; }
    public List<string> Blocklist { get; init; } = [];
    /// <summary>Letters no generated name may hold anywhere, for words that joined syllables spell by accident.</summary>
    public List<string> BlockedParts { get; init; } = [];
    public Dictionary<string, List<string>> Categories { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, CultureOverlayDef> Cultures { get; init; } = new(StringComparer.Ordinal);
    public Dictionary<string, CultureOverlayDef> Modifiers { get; init; } = new(StringComparer.Ordinal);
    public List<string> ModifierOrder { get; init; } = [];
    public RoutingDef Routing { get; init; } = new();
}

public static class NamePackParser
{
    /// <summary>
    /// Whether a pack for <paramref name="packLanguage"/> loads in a game showing <paramref name="gameLanguage"/>: always without a language,
    /// else on the same code, or on the same language when the pack names no country ("zh" loads in "zh_CN").
    /// </summary>
    public static bool LanguageMatches(string? packLanguage, string gameLanguage)
    {
        if (string.IsNullOrEmpty(packLanguage)) return true;
        string pack = packLanguage.Replace('-', '_');
        string game = gameLanguage.Replace('-', '_');
        if (string.Equals(pack, game, StringComparison.OrdinalIgnoreCase)) return true;
        return !pack.Contains('_') && game.StartsWith(pack + "_", StringComparison.OrdinalIgnoreCase);
    }

    static readonly JsonDocumentOptions DocOptions = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip,
    };

    public static NamePack Parse(string json)
    {
        using var doc = JsonDocument.Parse(json, DocOptions);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
            throw new FormatException("Name pack root must be a JSON object.");

        var pack = new NamePack
        {
            SchemaVersion = GetInt(root, "schemaVersion", 1),
            PackId = GetString(root, "packId") ?? "custom",
            PackName = GetString(root, "packName") ?? "",
            ReplaceAll = GetBool(root, "replaceAll", false),
            Language = GetString(root, "language") is { Length: > 0 } lang ? lang : null,
        };

        if (root.TryGetProperty("blocklist", out var bl) && bl.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in bl.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String && item.GetString() is { Length: > 0 } s)
                    pack.Blocklist.Add(s);
            }
        }

        if (root.TryGetProperty("blockedParts", out var bp))
            pack.BlockedParts.AddRange(ReadStringList(bp).Where(s => s.Length > 0));

        if (root.TryGetProperty("categories", out var cats) && cats.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in cats.EnumerateObject())
            {
                if (prop.Value.ValueKind != JsonValueKind.Array) continue;
                var list = ReadStringList(prop.Value);
                pack.Categories[prop.Name] = list;
            }
        }

        if (root.TryGetProperty("cultures", out var cults) && cults.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in cults.EnumerateObject())
            {
                if (prop.Value.ValueKind != JsonValueKind.Object) continue;
                pack.Cultures[prop.Name] = ParseOverlay(prop.Name, prop.Value);
            }
        }

        if (root.TryGetProperty("modifiers", out var mods) && mods.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in mods.EnumerateObject())
            {
                if (prop.Value.ValueKind != JsonValueKind.Object) continue;
                pack.Modifiers[prop.Name] = ParseOverlay(prop.Name, prop.Value);
                pack.ModifierOrder.Add(prop.Name);
            }
        }

        if (root.TryGetProperty("routing", out var rt) && rt.ValueKind == JsonValueKind.Object)
            ParseRouting(rt, pack.Routing);

        return pack;
    }

    static CultureOverlayDef ParseOverlay(string key, JsonElement el)
    {
        Dictionary<string, PoolDef>? pools = null;
        if (el.TryGetProperty("pools", out var pEl) && pEl.ValueKind == JsonValueKind.Object)
            pools = ParsePools(pEl);

        Dictionary<string, PoolDef>? poolsAdd = null;
        if (el.TryGetProperty("poolsAdd", out var paEl) && paEl.ValueKind == JsonValueKind.Object)
            poolsAdd = ParsePools(paEl);

        Dictionary<string, string>? replaces = null;
        if (el.TryGetProperty("replaces", out var repEl) && repEl.ValueKind == JsonValueKind.Object)
        {
            replaces = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var prop in repEl.EnumerateObject())
            {
                if (prop.Value.ValueKind == JsonValueKind.String && prop.Value.GetString() is { } v)
                    replaces[prop.Name] = v;
            }
        }

        List<(string, string)>? blockedPairs = null;
        if (el.TryGetProperty("blockedPairs", out var bpEl) && bpEl.ValueKind == JsonValueKind.Array)
        {
            blockedPairs = [];
            foreach (var item in bpEl.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.Array && item.GetArrayLength() >= 2)
                {
                    string? a = item[0].GetString();
                    string? b = item[1].GetString();
                    if (!string.IsNullOrEmpty(a) && !string.IsNullOrEmpty(b))
                        blockedPairs.Add((a, b));
                }
            }
        }

        AcceptsModifiersSpec? accepts = null;
        if (el.TryGetProperty("acceptsModifiers", out var amEl))
        {
            if (amEl.ValueKind is JsonValueKind.True or JsonValueKind.False)
                accepts = new AcceptsModifiersSpec { All = amEl.GetBoolean() };
            else if (amEl.ValueKind == JsonValueKind.Array)
                accepts = new AcceptsModifiersSpec { Allowed = new HashSet<string>(ReadStringList(amEl), StringComparer.OrdinalIgnoreCase) };
        }

        return new CultureOverlayDef
        {
            Id = GetString(el, "id") ?? key,
            DisplayName = GetString(el, "displayName"),
            Extends = GetString(el, "extends"),
            Abstract = GetBool(el, "abstract", false),
            Pools = pools,
            PoolsAdd = poolsAdd,
            Replaces = replaces,
            Given = el.TryGetProperty("given", out var gEl) && gEl.ValueKind == JsonValueKind.Object ? ParsePatternGroup(gEl) : null,
            GivenAdd = el.TryGetProperty("givenAdd", out var gaEl) && gaEl.ValueKind == JsonValueKind.Object ? ParsePatternGroup(gaEl) : null,
            Surname = el.TryGetProperty("surname", out var sEl) && sEl.ValueKind == JsonValueKind.Object ? ParsePatternGroup(sEl) : null,
            SurnameAdd = el.TryGetProperty("surnameAdd", out var saEl) && saEl.ValueKind == JsonValueKind.Object ? ParsePatternGroup(saEl) : null,
            ForceSurname = GetBool(el, "forceSurname", false),
            BlockedPairs = blockedPairs,
            AcceptsModifiers = accepts,
        };
    }

    static Dictionary<string, PoolDef> ParsePools(JsonElement obj)
    {
        var dict = new Dictionary<string, PoolDef>(StringComparer.Ordinal);
        foreach (var prop in obj.EnumerateObject())
        {
            if (prop.Value.ValueKind == JsonValueKind.Array)
            {
                dict[prop.Name] = new PoolDef { IsGendered = false, Flat = ReadStringList(prop.Value) };
            }
            else if (prop.Value.ValueKind == JsonValueKind.Object)
            {
                dict[prop.Name] = new PoolDef
                {
                    IsGendered = true,
                    Female = prop.Value.TryGetProperty("female", out var f) ? ReadStringList(f) : [],
                    Male = prop.Value.TryGetProperty("male", out var m) ? ReadStringList(m) : [],
                    Neutral = prop.Value.TryGetProperty("neutral", out var n) ? ReadStringList(n) : [],
                };
            }
        }
        return dict;
    }

    static PatternGroupDef ParsePatternGroup(JsonElement el)
    {
        double? chance = el.TryGetProperty("chance", out var ch) && ch.ValueKind == JsonValueKind.Number ? ch.GetDouble() : null;
        var patterns = new List<PatternDef>();
        if (el.TryGetProperty("patterns", out var ps) && ps.ValueKind == JsonValueKind.Array)
        {
            foreach (var pEl in ps.EnumerateArray())
            {
                if (pEl.ValueKind != JsonValueKind.Object) continue;
                var build = new List<ComponentDef>();
                if (pEl.TryGetProperty("build", out var bEl) && bEl.ValueKind == JsonValueKind.Array)
                {
                    foreach (var cEl in bEl.EnumerateArray())
                    {
                        if (cEl.ValueKind == JsonValueKind.Object)
                            build.Add(ParseComponent(cEl));
                    }
                }
                patterns.Add(new PatternDef
                {
                    Weight = GetDouble(pEl, "weight", 1.0),
                    NoSurname = GetBool(pEl, "noSurname", false),
                    AsTitle = GetBool(pEl, "asTitle", false),
                    Build = build,
                });
            }
        }
        return new PatternGroupDef { Chance = chance, Patterns = patterns };
    }

    static ComponentDef ParseComponent(JsonElement el)
    {
        if (el.TryGetProperty("literal", out var lit) && lit.ValueKind == JsonValueKind.String)
            return new ComponentDef { Literal = lit.GetString() ?? "" };

        if (el.TryGetProperty("draw", out var draw))
            return new ComponentDef { Draw = ReadStringOrList(draw) };

        if (el.TryGetProperty("sub", out var sub) && sub.ValueKind == JsonValueKind.String)
            return new ComponentDef { Sub = sub.GetString() };

        if (el.TryGetProperty("mashup", out var m) && m.ValueKind == JsonValueKind.Object)
        {
            return new ComponentDef
            {
                Mashup = new MashupSpec
                {
                    A = m.TryGetProperty("a", out var a) ? ReadStringOrList(a) : [],
                    Mid = m.TryGetProperty("mid", out var mid) ? ReadStringOrList(mid) : null,
                    B = m.TryGetProperty("b", out var b) ? ReadStringOrList(b) : [],
                    Raw = GetBool(m, "raw", false),
                    Harsh = GetBool(m, "harsh", false),
                    MinLen = GetNullableInt(m, "minLen"),
                    MaxLen = GetNullableInt(m, "maxLen"),
                }
            };
        }

        if (el.TryGetProperty("affix", out var af) && af.ValueKind == JsonValueKind.Object)
        {
            return new ComponentDef
            {
                Affix = new AffixSpec
                {
                    A = af.TryGetProperty("a", out var a) ? ReadStringOrList(a) : [],
                    B = af.TryGetProperty("b", out var b) ? ReadStringOrList(b) : [],
                    Sep = GetString(af, "sep") ?? "-",
                    KeepCase = GetBool(af, "keepCase", false),
                }
            };
        }

        if (el.TryGetProperty("compound", out var cp) && cp.ValueKind == JsonValueKind.Object)
        {
            return new ComponentDef
            {
                Compound = new CompoundSpec
                {
                    Head = cp.TryGetProperty("head", out var h) ? ReadStringOrList(h) : [],
                    Tail = cp.TryGetProperty("tail", out var t) ? ReadStringOrList(t) : [],
                    Collapse = GetBool(cp, "collapse", false),
                    Sep = GetString(cp, "sep") ?? "",
                }
            };
        }

        return new ComponentDef();
    }

    static void ParseRouting(JsonElement rt, RoutingDef dest)
    {
        if (GetString(rt, "defaultCulture") is { Length: > 0 } dc)
            dest.DefaultCulture = dc;
        if (GetString(rt, "defaultRaceGroup") is { Length: > 0 } dg)
            dest.DefaultRaceGroup = dg;

        if (rt.TryGetProperty("raceExact", out var re) && re.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in re.EnumerateObject())
            {
                if (prop.Value.ValueKind != JsonValueKind.Object) continue;
                dest.RaceExact[prop.Name] = new RaceExactRule
                {
                    Culture = GetString(prop.Value, "culture") ?? "",
                    RaceGroup = GetString(prop.Value, "raceGroup") ?? "default",
                };
            }
        }

        if (rt.TryGetProperty("raceKeywords", out var rk) && rk.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in rk.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object) continue;
                dest.RaceKeywords.Add(new RaceKeywordRule
                {
                    Match = item.TryGetProperty("match", out var m) ? ReadStringList(m) : [],
                    Culture = GetString(item, "culture") ?? "",
                    RaceGroup = GetString(item, "raceGroup") ?? "default",
                });
            }
        }

        if (rt.TryGetProperty("factionExact", out var fe) && fe.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in fe.EnumerateObject())
            {
                if (prop.Value.ValueKind != JsonValueKind.Object) continue;
                dest.FactionExact[prop.Name] = ParseFactionRule(prop.Value, includeMatch: false);
            }
        }

        if (rt.TryGetProperty("factionKeywords", out var fk) && fk.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in fk.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object) continue;
                dest.FactionKeywords.Add(ParseFactionRule(item, includeMatch: true));
            }
        }
    }

    static FactionRule ParseFactionRule(JsonElement el, bool includeMatch)
    {
        var groupBases = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        // Backwards-compatible v1 aliases.
        if (GetString(el, "humanBase") is { Length: > 0 } hb) groupBases["human"] = hb;
        if (GetString(el, "hiveBase") is { Length: > 0 } hv) groupBases["hiver"] = hv;

        // Generic setting-neutral map: { "<raceGroup>": "<cultureId>" }.
        if (el.TryGetProperty("groupBases", out var gb) && gb.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in gb.EnumerateObject())
            {
                if (prop.Value.ValueKind == JsonValueKind.String && prop.Value.GetString() is { Length: > 0 } target)
                    groupBases[prop.Name] = target;
            }
        }

        return new FactionRule
        {
            Match = includeMatch && el.TryGetProperty("match", out var m) ? ReadStringList(m) : null,
            GroupBases = groupBases,
            Mods = el.TryGetProperty("mods", out var mods) ? ReadStringList(mods) : [],
        };
    }

    static List<string> ReadStringList(JsonElement el)
    {
        var list = new List<string>();
        if (el.ValueKind != JsonValueKind.Array) return list;
        foreach (var item in el.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String && item.GetString() is { } s)
                list.Add(s);
        }
        return list;
    }

    static List<string> ReadStringOrList(JsonElement el)
    {
        if (el.ValueKind == JsonValueKind.String && el.GetString() is { } s)
            return [s];
        return ReadStringList(el);
    }

    static string? GetString(JsonElement el, string prop) =>
        el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    static int GetInt(JsonElement el, string prop, int fallback) =>
        el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int n) ? n : fallback;

    static int? GetNullableInt(JsonElement el, string prop) =>
        el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int n) ? n : null;

    static double GetDouble(JsonElement el, string prop, double fallback) =>
        el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out double d) ? d : fallback;

    static bool GetBool(JsonElement el, string prop, bool fallback) =>
        el.TryGetProperty(prop, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : fallback;
}
