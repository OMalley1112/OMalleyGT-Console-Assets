# OMALLEYGT CONSOLE ASSETS

Every **Console Asset** from the RIFTIX menu - the exact bundles the game
downloads, the Unity builder code that makes them, and the plugin code that
spawns them. Admin-only assets for **OMALLEYGT**.

**Live menu:** [RIFTIX-Menu](https://github.com/OMalley1112/RIFTIX-Menu) -
this repo is the self-contained copy of the assets and their code.

<img src="Assets/logo.jpg" alt="RIFTIX logo" width="256" />

## What is in here

| Folder | Contents |
| --- | --- |
| `bundles/` | The 19 console asset bundles, exactly as the game downloads them |
| `builders/` | Unity editor scripts - one per bundle - that build every asset |
| `media/` | Media streamed at runtime (the 2026 Peak video + song) |
| `Menu/`, `Classes/`, `Mods/`, `Patches/` | The RIFTIX plugin source that spawns the assets in game |
| `docs/` | The menu website |

## The bundles

| Bundle | What it is |
| --- | --- |
| `cowboy_set` | Cowboy hat on your head, Schofield on your right hand - pull the trigger to fire |
| `hell domain` | Demon Domain: red-black arena, spinning sigil, obsidian pillars, ember light - plus devil horns and a crucible sword for you |
| `logo_joind` | Jurassic-style logo that rides your hand with its song |
| `mahoraga` | Mahoraga stands behind you; punch its body and the wheel spins up and rings |
| `peak2026` | The 2026 Peak portrait screen: streams its song video with sixteen poster cards orbiting it |
| `riftix_cats` | Two spinning cats - one on your hand, one on your head - with the cat song |
| `riftix_kbsword` | U MAD BRO keyboard sword on your left hand; swing it at a player to knock them back (admin) |
| `riftix_memorial` | A grave for OMALLEY: his name, your words, a cat beside it and a sad song |
| `riftix_minos` | King Minos with his 63 second song |
| `riftix_portalgun` | Rick & Morty portal gun on your left hand; grip to open and close the green portal |
| `riftix_scythe` | Scythe of the Dark Doom on your left hand; swing it at a player's head to kick them (admin moderation) |
| `riftix_ssg` | DOOM Super Shotgun on your right hand: recoil, muzzle flash, baked bang, twin tracers that fly and hit - and three shots kill a demon (it gets shoved back too) |
| `riftix_bfg` | BFG-9000 on your right hand: slow green energy ball with a comet trail, Doom-style detonation (shock sphere, sparks, light spike) and zap beams that fry every demon near the blast - a direct hit kills outright |
| `riftix_shield` | DOOM - The Dark Ages saw shield holstered on your BACK (behind the shoulders, plate against you, head-yaw tracking, re-fitted every frame so it lands the same place in VR): left grip pulls it off into the lock - the handle latches open, your palm wraps the grip bar, and the green face points exactly where you point on the game's own corrected hand aim (throw straight down, straight up, any angle - no more sailing up), let the grip go and it shoots out along your aim, bounds off up to three hard surfaces with hot spark bursts and a light flash, boomerangs back and eases onto your back mount; while you hold it, the left trigger spins both blade rings and loops a real chainsaw sample (pressed into a wall, the spinning disc crackles sparks out of its middle, not the floor contact), release to stop; the game's own colors (olive-green face plate, red sigil, dark metal rim), spark FX warmed at spawn so the first bounce costs no frame |
| `steamicon` | The Steam icon on your hand with sparks and a trail |
| `thor_hammer` | Thor hammer on your left hand; raise it up to call lightning |
| `three_bros` | Cartoon cat, Slender Man and Siren Head standing together |
| `tornado` | A fire tornado plants itself behind you, spins, slow-roams the map and pulls you in |
| `wendigo` | A wendigo three metres ahead that cycles idle, walk, run and chase - it wears 3 HP for the shotgun |

Every asset on that page is admin-gated: the menu refuses to spawn one for a
non-admin before the bundle is even requested.

## How the menu loads them

Bundles are fetched raw from GitHub, in order, first hit wins:

1. Seralyth's `ServerData` (stock console assets)
2. OMMALLEYGT's own Console fork `ServerData`
3. `https://raw.githubusercontent.com/OMalley1112/RIFTIX-Menu/main/bundles`

So anything committed to `bundles/` in **RIFTIX-Menu** is live for the game
after GitHub finishes serving it - no release needed.

## Rebuilding the bundles

1. Install **Unity 6000.2.9f1** (every bundle carries that version in its
   UnityFS header; the staging gate rejects anything else)
2. Copy the scripts from `builders/` into the `Assets/Editor/` folder of a
   bundle project (the models and textures the builders reference live in
   that project, not this repo)
3. Run one builder headless, for example:

   ```
   Unity.exe -batchmode -quit -projectPath <bundle project> ^
     -executeMethod BuildShotgunBundle.BuildBatch -logFile build.log
   ```

   Or run the whole set with `rebuild_all.ps1`'s pattern - a dictionary of
   `builder.method` -> expected output files, each run through
   `Start-Process -Wait` because Unity.exe is a GUI app.
4. Output lands in `<bundle project>/Assets/AssetBundleOutput/<name>` -
   check the log for the `VERIFY` marker, confirm the header version is
   `6000.2.9f1`, then copy it into `bundles/`.

Unity exits non-zero on licensing warnings even when the build succeeded -
judge by the log markers, not the exit code.

## Building the plugin

1. Clone this repository
2. Open `Directory.Build.props` and set `<GamePath>` to your Gorilla Tag
   install directory (default: `C:\Program Files (x86)\Steam\steamapps\common\Gorilla Tag`)
3. Build:

   ```
   dotnet build RIFTIX.csproj -c Release
   ```

   The DLL is copied to `BepInEx/plugins/RIFTIX/` automatically.

If Visual Smart App Control blocks the build (`An Application Control policy
has blocked this file`), build from a terminal instead of Visual Studio's
Build button, or add exclusions in Windows Security.

## Credits

- Original template by [@goldentrophy](https://github.com/goldentrophy) and [@zlothyy](https://github.com/zlothyy)
- Console assets built and wired by OMMALLEYGT
