# Dynamic Names

A MeitouClient code mod that replaces Kenshi's flat random name lists (`namesM.txt` / `namesF.txt` / `namesMF.txt`) with a deterministic, culture- and faction-aware procedural name generator driven by JSON packs.

## Features
- **8 cultures with inheritance:** Wasteland Drifter, United Cities, Holy Nation, Shek, Hiver (base), Western Hive, Southern Hive, and Skeleton.
- **5 stackable modifiers:** Outlaw / Bandit, Swamper, Slave, Noble, and Veteran / Boss Epithet.
- **3-tier spawn router:** Exact race and faction matches, keyword fallbacks for modded races and factions, and safe defaults.
- **Canon protection:** Ships with a vanilla unique blocklist, per-culture blocked pairs, near-canon edit-distance filtering, and automatic blocklisting of every `unique = true` character in the active load order.
- **Deterministic simulation:** Seeded from `world.Seed` and character identity via `SplitMix64`, with `IModSaveData` and `IStateHashed` support. Existing characters in loaded saves and player-edited names are never overwritten.
- **Extensible and setting-neutral JSON packs:** Drop additional `.json` packs into the mod's `packs/` folder (loaded alphabetically after `base-pack.json`), or register packs from another code mod via `DynamicNamesMod.RegisterPack` / `RegisterPackJson`. A total conversion can set `"replaceAll": true` to wipe the vanilla base pack, set `"defaultCulture"` / `"defaultRaceGroup"` in `"routing"`, and use generic `"groupBases": { "<raceGroup>": "<cultureId>" }` on faction rules (with `humanBase` / `hiveBase` kept as v1 aliases).
- **In-game console preview:** Run `dynnames <race> [faction] [any|female|male] [count]` in the dev console to test routing and sample names.

## Settings (Mods page)
- **Enabled:** Master switch (default: On).
- **Auto slave modifier:** Applies the `slave` modifier when a spawned character starts enslaved (default: On).
- **Veteran leader threshold:** Minimum melee attack for a squad leader to receive the `veteran` epithet modifier; `0` disables (default: `0`).
- **Outsource titles:** When `Unintrusive Character Titles` (`>=0.2.0`) is active, applies patterns marked `"asTitle": true` (such as `Lord`/`Lady` and veteran epithets) as display titles instead of baking them into the character's base name. Falls back to regular baked-in names when Unintrusive Character Titles is inactive or this switch is off (default: On).
- **Log generated names:** Logs every generated name and its culture route (default: Off).
