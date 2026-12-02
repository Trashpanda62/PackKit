# PackKit API (version 1)

All types are `internal` and live in namespace `PackKit`. You compile them into your own DLL, so nothing here is a public assembly reference.

## Lifecycle
```
Load():
  Core.Begin(plugin, ns, name, version, minApi)   // who you are
  Core.Add(...)                                   // content, any number of calls
  Core.OnCalcStats(handler)  Core.OnBattleReset(handler)   // optional handlers
  (your own Harmony patches, your Runner)
  Core.End()                                      // hands everything to PackKit
```
Then, once the game builds its info database, PackKit elects a host (see Election), assigns ids, creates the game objects and installs the shared patches. Your content is live from the main menu on.

## Calls
| Call | Meaning |
|---|---|
| `Core.Begin(BasePlugin p, string ns, string name, string version, int minApi = 1)` | `ns` is your key namespace, lowercase `a-z0-9.` only. `minApi` is the lowest PackKit API you need (this document is API 1). |
| `Core.Add(BallDef)` | A ball. Fusion balls are offered on level-up cards after the player has made them once. `EvolutionOnly = true` balls are made only on the evolution screen. |
| `Core.Add(PassiveDef)` | A passive with 3 levels. `Apply(UpgradeMgr, level)` runs at the end of the game's stat calculation (level 0 to 2). |
| `Core.Add(CharDef)` | A playable character with a starter ball and damage, reload and fire-rate multipliers. Special firing patterns are your own Harmony patches. |
| `Core.Add(BuildingDef)` | A town building. `Kind` is `rerolls`, `firerate`, `gold`, `xp` (applied for you) or `custom` (read the total with `Content.BuildingBonus(fullKey)` in your own code). |
| `Core.Add(PairDef)` | Hold two passives (yours or `vanilla.passive.<name>`), get an extra effect that scales with the lower level. |
| `Core.OnCalcStats(Action<UpgradeMgr>)` | Runs after all passives are applied. |
| `Core.OnBattleReset(Action)` | A run ended or a new one started: clear your per-run state. |
| `Core.PackActive(ns)` | True once the host has accepted your pack. Check before your own patches act. |
| `Core.Legacy(oldPluginId, dataFolder, sidePrefix, oldCfgFile, minMajor, minMinor)` | Optional. Only for a pack that existed before it used PackKit: lets the host copy its old side file (`<sidePrefix>_slot<N>.txt` in `dataFolder`) and old config values once, and switch other packs off while an older release is installed. |
| `Core.End()` | Call last. |

## Definition fields (most used)
`BallDef`: `Key`, `Name`, `CloneFrom` (a vanilla HeroType whose look and base behavior you copy), `DmgType`, `Color`, `HitEffects`, `Lvl[]` (card text per level), `BonusMin/BonusMax` (damage), `DmgMult`, `Poison`, `Burn`, `CandidateRecipes` (vanilla pairs for fusion balls), `Recipes` (hard rows of `HeroType`), `KeyRecipes` (soft rows by key), `Configure` (extra property edits), `TierStep` (per level-up property steps), `EvolutionOnly`.
`PassiveDef`: `Key`, `Name`, `CloneFrom` (a vanilla PassiveType index for the card look), `Lvl[3]`, `Apply`, `Late` (curse or boss grade, offered after 3 other passives).
`CharDef`: `Key`, `Name`, `Flavor`, `Gameplay`, `StarterBallKey`, `DmgMult`, `ReloadMult`, `FireRateMult`, `Color`.
`BuildingDef`: `Key`, `Name`, `Desc`, `CloneFrom`, `BonusByLvl[3]`, `Kind`, `Color`.
Art: put `Art\<key>.png` in your project as embedded resource `LogicalName="Art.%(Filename).png"`. Without a file PackKit draws a plain colored disc.

## Keys
Full key = `<ns>.<kind>.<key>` where kind is `ball`, `passive`, `char` or `building`. Vanilla parts: `vanilla.ball.<name>` and `vanilla.passive.<name>` where `<name>` is the game enum name without the leading `k`, case insensitive (`vanilla.ball.freeze`, `vanilla.passive.magnet`).
Recipe rows have exactly two parts. A row whose part is unknown is dropped and the pair is also dropped when it equals a vanilla pair or another pack's pair. A ball with no usable row cannot be made. Up to 4 rows per ball.
Keys are permanent. Do not rename them after release.

## Ids
You do not choose ids. The host assigns them in sorted key order the first time a key is seen and saves them. An id is never reused, even if you uninstall the pack. Unused ids become hidden filler entries.
Legacy: ids 114 to 124 (balls), 117 to 132 (passives), 31 (character) and 125 to 128 (buildings) belong to the Expansion Pack (keys `bxp.expansionpack.*`).

## Election and versions
Every pack DLL joins a shared slot (`AppDomain` data `packkit.bridge.v1`). When the game builds `InfoDB`, the copy with the highest core version (then the earliest loaded) becomes the host. The host runs ids, registry, level-up pool, saves and shared patches. The other copies only provide content. A pack whose `minApi` is above the host's API level is switched off with a log line asking the player to update that pack.
Versioning: core `major.minor.patch`. Minor and patch changes are additive. A major change keeps a compatibility path for the previous major.

## Handlers and your own patches
Your effect code (what a ball does when it hits) is normal Harmony code in your own plugin, under your own Harmony id. Test for your balls with `HeroInst.HasType((HeroType)id)`. Get a ball's id after startup with `Content.ResolveBall(fullKey)` (host copy) or keep the key and look it up lazily. Do not patch the shared systems; the host owns them.

## Saves
PackKit writes `PackKit\Packs_slot<N>.txt` and `PackKit\PackIds.json` in the game's persistent data folder. Unknown lines are kept, so removing a pack and adding it back restores its unlocks.

## Not covered in API 1
Custom enemies, levels, audio, UI. Per-pack saved state helpers (`PKS`/`PKR` lines) are planned for API 2.

## Run helpers (`Held`)
`Held.Level(fullKey)` level 0 to 2 of a held passive or -1. `Held.CountOfPack(ns)` how many different passives of one pack the run holds. `Held.Grant(fullKey, lvl)` gives the run a passive (or raises it) and recalculates stats; use it for starting kits, run rewards and building bonuses. `Content.BuildingBonus(fullKey)` total level bonus of a `custom` building. `Content.ResolveBall/ResolvePassive(fullKey)` give the id (or -1).

## Effects are your own Harmony patches
PackKit has no hit, kill, bounce, boss, tick or damage events. Effects work the way the Expansion Pack does them: patch the game's own methods with your own Harmony instance, test for your ball with `HeroInst.HasType`, and clear state in an `OnBattleReset` handler. For a timer, register a uniquely named `MonoBehaviour` (like the Runner in `SamplePack\Plugin.cs`) and read your run state in `Update`. Passive numbers go through the `Apply(UpgradeMgr, level)` delegate, which runs at the end of every stat calculation: it must be repeatable (set values, never add to a counter you keep).
Passives have 3 levels. A one-level item gives the same text three times and ignores the level in `Apply`; PackKit cannot cap the level yet.
A pair whose passive key is unknown never applies.
