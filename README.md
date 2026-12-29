> **Moved:** Dynamic Names now lives in the shared [Kenshi Mods by Jame](https://github.com/teppuM/Kenshi-Mods-by-Jame/tree/main/dynamic-names) repository. Please report new issues on the [shared issue tracker](https://github.com/teppuM/Kenshi-Mods-by-Jame/issues) and find future releases on the [shared releases page](https://github.com/teppuM/Kenshi-Mods-by-Jame/releases).

# Dynamic Names

A MeitouClient code mod that replaces Kenshi's flat random name lists (`namesM.txt` / `namesF.txt` / `namesMF.txt`) with a deterministic, culture- and faction-aware procedural name generator driven by JSON packs.

## Features
- **8 cultures with inheritance:** Wasteland Drifter, United Cities, Holy Nation, Shek, Hiver (base), Western Hive, Southern Hive, and Skeleton.
- **Character editor new-name button (`0.39.0+`):** Replaces the character editor's ~190-name stock pool (`namesM.txt` / `namesF.txt` / `namesMF.txt`) when clicking the new-name button during character creation, recruiting, or plastic surgery, matching the character's currently selected race, subrace, gender, and active game language without repeating recent rolls or colliding with unique characters.
- **5 stackable modifiers:** Outlaw / Bandit, Swamper, Slave, Noble, and Veteran / Boss Epithet.
- **3-tier spawn router:** Exact race and faction matches, keyword fallbacks for modded races and factions, and safe defaults.
- **Canon protection:** Ships with a vanilla unique blocklist, per-culture blocked pairs, near-canon edit-distance filtering, and automatic blocklisting of every `unique = true` character in the active load order.
- **Deterministic simulation:** Seeded from `world.Seed` and character identity via `SplitMix64`, with `IModSaveData` and `IStateHashed` support. Existing characters in loaded saves and player-edited names are never overwritten.
- **Extensible and setting-neutral JSON packs:** Drop additional `.json` packs into the mod's `packs/` folder (loaded alphabetically after `base-pack.json`), or register packs from another code mod via `DynamicNamesMod.RegisterPack` / `RegisterPackJson`. A total conversion can set `"replaceAll": true` to wipe the vanilla base pack, set `"defaultCulture"` / `"defaultRaceGroup"` in `"routing"`, and use generic `"groupBases": { "<raceGroup>": "<cultureId>" }` on faction rules (with `humanBase` / `hiveBase` kept as v1 aliases).
- **In-game console preview:** Run `dynnames <race> [faction|--editor] [any|female|male] [count]` in the dev console to test spawn routing, character editor routing, and sample names.

- **Names in the active language's script:** In a Russian game the names are written in Cyrillic, and in a Simplified Chinese game in Chinese characters, matching stock Kenshi's localized name lists. French, Spanish, and every other language use the English pack, again matching stock Kenshi.

## Name packs and languages
A pack can name the game language it is for. Without `"language"` it loads in every language.

- `"language": "ru_RU"` loads the pack only when the game runs in that language. A code without a country (`"ru"`) loads for every variant of it. Packs for the game's language load after the general ones, so they win over what they translate: redefine the same culture and modifier ids and leave the routing out, as `packs/base-pack.ru_RU.json` and `packs/base-pack.zh_CN.json` do.
- `"blockedParts": ["..."]` lists letters no generated name may hold anywhere, for words that joined syllables spell by accident. `"blocklist"` refuses whole names.
- `"compound": { "head": "...", "tail": "...", "sep": " " }` writes `sep` between the two words (empty by default).
- The seam rules know Latin and Cyrillic vowels and consonants. Chinese, Japanese, and Korean characters join freely, except that a name never repeats a character of its first part.

## Settings (Mods page)
- **Enabled:** Master switch (default: On).
- **Character editor name rolls:** Uses Dynamic Names when clicking the new-name button in the character editor (default: On).
- **Auto slave modifier:** Applies the `slave` modifier when a spawned character starts enslaved (default: On).
- **Veteran leader threshold:** Minimum melee attack for a squad leader to receive the `veteran` epithet modifier; `0` disables (default: `0`).
- **Outsource titles:** When `Unintrusive Character Titles` (`>=0.2.0`) is active, applies patterns marked `"asTitle": true` (such as `Lord`/`Lady` and veteran epithets) as display titles instead of baking them into the character's base name. Falls back to regular baked-in names when Unintrusive Character Titles is inactive or this switch is off (default: On).
- **Log generated names:** Logs every generated name and its culture route (default: Off).
