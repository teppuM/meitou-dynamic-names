using System.Text;

namespace DynamicNames;

public struct SplitMix64(ulong seed)
{
    ulong _state = seed == 0 ? 0x9E3779B97F4A7C15UL : seed;

    public ulong NextU64()
    {
        ulong z = _state += 0x9E3779B97F4A7C15UL;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }

    public int NextInt(int bound) => bound <= 1 ? 0 : (int)(NextU64() % (ulong)bound);

    public double NextDouble() => (NextU64() >> 11) * (1.0 / (1UL << 53));
}

public readonly record struct GeneratedName(
    string Display,
    NameGender Gender,
    string CultureId,
    string BaseName,
    string TitlePrefix,
    string TitleSuffix)
{
    public bool HasTitle => TitlePrefix.Length > 0 || TitleSuffix.Length > 0;
}

public sealed class NameGenerator
{
    static bool IsVowel(char c) => c is 'a' or 'e' or 'i' or 'o' or 'u' or 'y'
        or 'а' or 'е' or 'ё' or 'и' or 'о' or 'у' or 'ы' or 'э' or 'ю' or 'я';
    static bool IsHard(char c) => c is 'b' or 'c' or 'd' or 'g' or 'k' or 'p' or 'q' or 't'
        or 'б' or 'г' or 'д' or 'к' or 'п' or 'т' or 'ц' or 'ч';

    // Chinese characters, kana and hangul: each is a syllable of its own, so the letter rules (vowels, clusters) say nothing about them.
    static bool IsSyllable(char c) => c is >= '\u3040' and <= '\u9FFF' or >= '\uAC00' and <= '\uD7AF';

    static bool HasTripleLetter(ReadOnlySpan<char> s)
    {
        for (int i = 2; i < s.Length; i++)
        {
            char c = char.ToLowerInvariant(s[i]);
            if (char.ToLowerInvariant(s[i - 1]) == c && char.ToLowerInvariant(s[i - 2]) == c)
                return true;
        }
        return false;
    }

    static bool SeamOk(string a, string b, bool harsh)
    {
        string j = (a + b).ToLowerInvariant();
        int i = a.Length;

        int start = Math.Max(1, i - 2);
        int end = Math.Min(j.Length - 2, i + 1);
        for (int k = start; k <= end; k++)
        {
            if (j[k - 1] == j[k] && j[k] == j[k + 1]) return false;
        }

        if (i <= 0 || i >= j.Length) return true;
        if (IsSyllable(j[i - 1]) || IsSyllable(j[i])) return b.AsSpan().IndexOfAny(a) < 0;
        if (!harsh && IsHard(j[i - 1]) && IsHard(j[i])) return false;
        if (j[i - 1] == j[i] && j[i] is 'i' or 'u' or 'y' or 'и' or 'у' or 'ы' or 'а' or 'е' or 'о' or 'э' or 'ю' or 'я') return false;

        if (!IsVowel(j[i - 1]) && !IsVowel(j[i]))
        {
            int l = i - 1;
            while (l >= 0 && !IsVowel(j[l])) l--;
            int r = i;
            while (r < j.Length && !IsVowel(j[r])) r++;
            if (r - (l + 1) > 3) return false;
        }

        if (IsVowel(j[i - 1]) && IsVowel(j[i]))
        {
            int l = i - 1;
            while (l >= 0 && IsVowel(j[l])) l--;
            int r = i;
            while (r < j.Length && IsVowel(j[r])) r++;
            if (r - (l + 1) > 2) return false;
        }

        return true;
    }

    static bool WithinEdit(ReadOnlySpan<char> a, ReadOnlySpan<char> b, int max)
    {
        int la = a.Length, lb = b.Length;
        if (Math.Abs(la - lb) > max) return false;
        if (lb > 64) return false;

        Span<int> prev = stackalloc int[lb + 1];
        Span<int> cur = stackalloc int[lb + 1];
        for (int j = 0; j <= lb; j++) prev[j] = j;

        for (int x = 1; x <= la; x++)
        {
            cur[0] = x;
            int best = x;
            char ca = char.ToLowerInvariant(a[x - 1]);
            for (int y = 1; y <= lb; y++)
            {
                int cost = ca == char.ToLowerInvariant(b[y - 1]) ? 0 : 1;
                int v = Math.Min(Math.Min(prev[y] + 1, cur[y - 1] + 1), prev[y - 1] + cost);
                cur[y] = v;
                if (v < best) best = v;
            }
            if (best > max) return false;
            cur.CopyTo(prev);
        }
        return prev[lb] <= max;
    }

    static bool NearCanon(string token, IReadOnlyList<string> canonWords)
    {
        if (token.Length < 5) return false;
        int thr = token.Length >= 8 ? 2 : 1;
        for (int i = 0; i < canonWords.Count; i++)
        {
            string c = canonWords[i];
            if (c.Length < 5 || c.IndexOf(' ') >= 0) continue;
            if (Math.Abs(c.Length - token.Length) > thr) continue;
            if (WithinEdit(token, c, thr)) return true;
        }
        return false;
    }

    static bool IsBlocked(IReadOnlySet<string> blockSet, IReadOnlyList<string> parts, string full, List<string> tokens)
    {
        for (int i = 0; i < parts.Count; i++)
        {
            if (full.Contains(parts[i], StringComparison.OrdinalIgnoreCase)) return true;
        }
        if (blockSet.Contains(full)) return true;
        for (int i = 0; i < tokens.Count; i++)
        {
            if (blockSet.Contains(tokens[i])) return true;
        }
        return false;
    }

    static string Capitalize(string s) =>
        s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    static PatternDef WeightedPick(List<PatternDef> patterns, ref SplitMix64 rng)
    {
        double total = 0;
        for (int i = 0; i < patterns.Count; i++)
            total += patterns[i].Weight > 0 ? patterns[i].Weight : 1.0;

        double r = rng.NextDouble() * total;
        for (int i = 0; i < patterns.Count; i++)
        {
            r -= patterns[i].Weight > 0 ? patterns[i].Weight : 1.0;
            if (r <= 0) return patterns[i];
        }
        return patterns[^1];
    }

    static bool RunComponent(
        ResolvedCulture culture,
        ComponentDef comp,
        NameGender gender,
        ref SplitMix64 rng,
        int depth,
        StringBuilder sb,
        List<string> tokens,
        List<string> emergent)
    {
        if (depth > 4) return false;

        if (comp.Literal is not null)
        {
            sb.Append(comp.Literal);
            return true;
        }

        if (comp.Draw is not null)
        {
            var bag = culture.UnionPool(comp.Draw, gender);
            if (bag.Count == 0) return false;
            string t = bag[rng.NextInt(bag.Count)];
            sb.Append(t);
            tokens.Add(t);
            return true;
        }

        if (string.Equals(comp.Sub, "base", StringComparison.Ordinal))
        {
            if (culture.BasePatterns.Count == 0) return false;
            var sp = WeightedPick(culture.BasePatterns, ref rng);
            return RunPattern(culture, sp, gender, ref rng, depth + 1, sb, tokens, emergent);
        }

        if (comp.Mashup is { } m)
        {
            var aList = culture.UnionPool(m.A, gender);
            var mList = m.Mid is not null ? culture.UnionPool(m.Mid, gender) : null;
            var bList = culture.UnionPool(m.B, gender);
            if (aList.Count == 0 || bList.Count == 0 || (m.Mid is not null && (mList is null || mList.Count == 0)))
                return false;

            int minLen = m.MinLen ?? 4;
            int maxLen = m.MaxLen ?? (m.Raw ? 15 : 12);

            for (int i = 0; i < 65; i++)
            {
                string a = aList[rng.NextInt(aList.Count)];
                string b = bList[rng.NextInt(bList.Count)];
                string name;

                if (mList is not null)
                {
                    string mid = mList[rng.NextInt(mList.Count)];
                    if (!m.Raw && (!SeamOk(a, mid, m.Harsh) || !SeamOk(a + mid, b, m.Harsh))) continue;
                    if (string.Equals(a, mid, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(mid, b, StringComparison.OrdinalIgnoreCase)) continue;
                    name = a + mid.ToLowerInvariant() + b.ToLowerInvariant();
                }
                else
                {
                    if (!m.Raw && !SeamOk(a, b, m.Harsh)) continue;
                    if (culture.IsPairBlocked(a, b)) continue;
                    if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase)) continue;
                    name = a + b.ToLowerInvariant();
                }

                if (name.Length < minLen || name.Length > maxLen) continue;
                if (HasTripleLetter(name)) continue;

                string cap = Capitalize(name);
                sb.Append(cap);
                tokens.Add(cap);
                emergent.Add(cap);
                return true;
            }
            return false;
        }

        if (comp.Affix is { } af)
        {
            var aList = culture.UnionPool(af.A, gender);
            var bList = culture.UnionPool(af.B, gender);
            if (aList.Count == 0 || bList.Count == 0) return false;

            for (int i = 0; i < 60; i++)
            {
                string a = aList[rng.NextInt(aList.Count)];
                string b = bList[rng.NextInt(bList.Count)];
                if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase)) continue;
                if (culture.IsPairBlocked(a, b)) continue;
                string root = af.KeepCase ? b : b.ToLowerInvariant();
                string t = a + af.Sep + root;
                if (HasTripleLetter(t)) continue;

                sb.Append(t);
                tokens.Add(t);
                emergent.Add(t);
                return true;
            }
            return false;
        }

        if (comp.Compound is { } cp)
        {
            var hList = culture.UnionPool(cp.Head, gender);
            var tList = culture.UnionPool(cp.Tail, gender);
            if (hList.Count == 0 || tList.Count == 0) return false;

            for (int i = 0; i < 65; i++)
            {
                string h = hList[rng.NextInt(hList.Count)];
                string t = tList[rng.NextInt(tList.Count)];
                string hl = h.ToLowerInvariant();
                string tl = t.ToLowerInvariant();
                if (hl == tl) continue;
                if (culture.IsPairBlocked(h, t)) continue;
                if (SameCategory(culture.CategorySets, hl, tl)) continue;

                string word = cp.Collapse && hl.Length > 0 && tl.Length > 0 && hl[^1] == tl[0]
                    ? h + tl[1..]
                    : h + cp.Sep + tl;
                if (HasTripleLetter(word)) continue;

                sb.Append(word);
                tokens.Add(word);
                emergent.Add(word);
                return true;
            }
            return false;
        }

        return false;
    }

    static bool SameCategory(List<HashSet<string>> cats, string hl, string tl)
    {
        for (int i = 0; i < cats.Count; i++)
        {
            if (cats[i].Contains(hl) && cats[i].Contains(tl)) return true;
        }
        return false;
    }

    static bool RunPattern(
        ResolvedCulture culture,
        PatternDef pattern,
        NameGender gender,
        ref SplitMix64 rng,
        int depth,
        StringBuilder sb,
        List<string> tokens,
        List<string> emergent,
        out int baseStart,
        out int baseLen)
    {
        baseStart = -1;
        baseLen = 0;
        for (int i = 0; i < pattern.Build.Count; i++)
        {
            var comp = pattern.Build[i];
            int before = sb.Length;
            if (!RunComponent(culture, comp, gender, ref rng, depth, sb, tokens, emergent))
                return false;
            if (depth == 0 && pattern.AsTitle && string.Equals(comp.Sub, "base", StringComparison.Ordinal))
            {
                baseStart = before;
                baseLen = sb.Length - before;
            }
        }
        return true;
    }

    static bool RunPattern(
        ResolvedCulture culture,
        PatternDef pattern,
        NameGender gender,
        ref SplitMix64 rng,
        int depth,
        StringBuilder sb,
        List<string> tokens,
        List<string> emergent) =>
        RunPattern(culture, pattern, gender, ref rng, depth, sb, tokens, emergent, out _, out _);

    public static GeneratedName? Generate(
        NameRegistry registry,
        ResolvedCulture culture,
        NameGender genderChoice,
        ref SplitMix64 rng,
        HashSet<string>? usedNames = null)
    {
        var gender = genderChoice == NameGender.Any
            ? (rng.NextDouble() < 0.5 ? NameGender.Female : NameGender.Male)
            : genderChoice;

        var patterns = culture.Given.Patterns;
        if (patterns.Count == 0) return null;

        GeneratedName? fallback = null;
        var sb = new StringBuilder(32);
        var tokens = new List<string>(4);
        var emergent = new List<string>(4);

        for (int attempt = 0; attempt < 65; attempt++)
        {
            sb.Clear();
            tokens.Clear();
            emergent.Clear();

            var gp = WeightedPick(patterns, ref rng);
            if (!RunPattern(culture, gp, gender, ref rng, 0, sb, tokens, emergent, out int baseStart, out int baseLen))
                continue;

            int givenLen = sb.Length;
            if (culture.Surname is { Patterns.Count: > 0 } surGroup && !gp.NoSurname)
            {
                double chance = surGroup.Chance ?? 1.0;
                if (chance >= 1.0 || rng.NextDouble() < chance)
                {
                    sb.Append(' ');
                    var sp = WeightedPick(surGroup.Patterns, ref rng);
                    if (!RunPattern(culture, sp, gender, ref rng, 0, sb, tokens, emergent))
                        continue;
                }
            }

            string full = sb.ToString();
            if (IsBlocked(registry.BlockSet, registry.BlockedParts, full, tokens)) continue;

            bool near = false;
            for (int i = 0; i < emergent.Count; i++)
            {
                if (NearCanon(emergent[i], registry.CanonWords))
                {
                    near = true;
                    break;
                }
            }
            if (near) continue;

            string baseName = full;
            string titlePrefix = "";
            string titleSuffix = "";
            if (baseStart >= 0 && baseLen > 0)
            {
                titlePrefix = full[..baseStart];
                string givenBase = full.Substring(baseStart, baseLen);
                string givenSuffix = full.Substring(baseStart + baseLen, givenLen - (baseStart + baseLen));
                string surnamePart = full.Length > givenLen ? full[givenLen..] : "";
                baseName = givenBase + surnamePart;
                titleSuffix = givenSuffix;
            }

            var candidate = new GeneratedName(full, gender, culture.Id, baseName, titlePrefix, titleSuffix);
            if (usedNames is not null && usedNames.Contains(full))
            {
                fallback ??= candidate;
                continue;
            }

            return candidate;
        }

        return fallback;
    }
}
