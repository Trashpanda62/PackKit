# PackKit

A small, embeddable content-pack kit for BALL x PIT mods (BepInEx 6 IL2CPP). It lets several mods add balls, passives, characters and town buildings to the same game without clashing, and lets their evolutions use each other's balls.

You copy the PackKit source into your own mod. There is no extra download for players. Every pack DLL carries its own copy of PackKit. At game start the copies find each other, pick one to run the shared systems (the host), and the others simply hand over their content.

## What it does for you
- **Ids:** you never write a numeric id. You register content under a stable key such as `acme.dragonpack.ball.drake`. PackKit assigns ids at run time, saves the key-to-id map (`PackIds.json`), and never reuses an id.
- **Saves:** the game's own save files never hold your content. PackKit writes a side file per save slot and strips modded ids and arrays from the vanilla saves while they are written.
- **Level-up cards:** your balls and passives appear in level-up cards and starter picks with a shared limit so many packs do not crowd out vanilla cards.
- **Recipes:** write recipes by key. A recipe with a part that is not installed is dropped quietly, so your evolution can use balls from other packs when they are present.
- **Cheated flag:** runs that use pack content are marked cheated, so they stay off the vanilla leaderboards.

## Quick start (about five minutes)
1. Copy the `PackKit` folder next to your mod and link it in your `.csproj`:
   `<Compile Include="..\PackKit\*.cs" Link="PackKit\%(Filename)%(Extension)" />`
2. Make a normal BepInEx IL2CPP plugin. In `Load()` call `Core.Begin(...)`, `Core.Add(...)` for each item, patch your own effects if you have any, register a uniquely named `MonoBehaviour` that calls `Core.Tick()`, and finish with `Core.End()`.
3. See `SamplePack\Plugin.cs` for a complete working example and `API.md` for every call.

## Rules
- Use your own key namespace (`yourname.packname`). The names `bxp.` and `vanilla.` are reserved.
- Never rename or remove a key after release. Keys are your public promise to players and to other pack authors.
- Register everything inside `Load()`. Late registrations are ignored.
- Do not change the game's info arrays yourself (`InfoDB.Heroes`, `Passives`, `Chars`, `Buildings`). PackKit owns them.
- Make every ball obtainable without any other pack. Cross-pack recipes are extras.

## Files
- `API.md` the calls, key rules and version policy
- `KEYS.md` public keys of the packs that ship with PackKit
- `CHANGELOG.md`
- `LICENSE` MIT

PackKit is an unofficial modding aid and is not made by or endorsed by the makers or publisher of BALL x PIT.
