# SEAF Weapons Lite

**RimWorld 1.7 · 0.14.0 RC8 · Vanilla and Combat Extended**

[SEAF Weapons Lite](https://github.com/Masterofworlds22/SEAF-Weapons-Lite) by **Masterofworlds22** brings Helldivers equipment to RimWorld. Research and manufacture infantry weapons, manage laser heat, guide a Commando salvo or plant the One True Flag. The same mod selects a combat backend at load time.

**Source checkout only.** This repository builds the shared library and both combat adapters. The textures and sound recordings needed to play are excluded. Keep this checkout and its build output outside the active Mods folder.

**RC8 updates the two combat stim sprites.** The standard injector has teal markings. Experimental Infusion has gold markings and an extra band. Vanilla and Combat Extended use the same artwork. The [stim definitions](Mod/Common/Defs/Stims.xml), crafting costs, prices and effects are unchanged.

If you are upgrading from before RC7, check narrow stockpile filters, especially those that used real-world caliber categories for SEAF rounds. The APW-1 and MG-206 share **SEAF 12.5×100 mm** ammunition. The reload menu distinguishes similar loads, including FMJ-I and AP-I.

The planted One True Flag has a shorter description. The **Plant flag** command shows the 12-cell radius and the benefits for the active combat backend.

The optional [Cinematic Combat Effects handoff](Source/Waylith0140/Both/CinematicBlasts.cs) handles conventional ground explosions. A compatible provider can accept the actual detonation once and present its burst and eligible ground marks. If the provider is missing, incompatible or declines, RimWorld or Combat Extended shows its normal explosion. An error in the provider disables the handoff for the rest of the session.

The Quasar, Scorcher and Punisher Plasma keep their own impact effects. Intercepted projectiles, expired time fuses, proximity bursts and CE shells that request an existing blast mark stay out of the handoff. Both adapters retain RC4's 46 weapon sprites, including the Trident trigger, and the fitted [barrel heat overlays](Source/Waylith0140/Both/VentedBarrel.cs) for the MG-43, M-105 and MG-206.

## Workshop-ID candidate 0.14.0-rc8

The Workshop variant uses `mow.seafweapons.lite` for CE specialty supplies and vanilla cooling. Both variants share Core, gameplay definitions and the RC4 weapon art. Include the root license and third-party notices when distributing this variant.

After configuring the build environment below, run `python Workshop/build.py ../workshop-overlay` to compile both backends in a temporary copy. Apply the files from that new folder, including the current license and third-party notices, to a clean copy of the pinned player package. The default build still reproduces the original developer package.

[Workshop inputs and hashes](Workshop/manifest.json) identify the player ZIP and the changed files, including the external native icon and preview. The artwork is distributed separately.

## Equipment

Both backends define **39 firearms, six grenades, the CQC-1 One True Flag and two combat stims**. Eighteen guns and all six grenade types are craftable. The eight specialty guns and fourteen support items, including the Flag, have no production recipes.

| Research | Examples |
| --- | --- |
| SEAF field armaments | Liberator, Diligence, Peacemaker, Punisher, frag and high explosive grenades, standard stims |
| SEAF advanced field armaments | Liberator Penetrator, Breaker, Dominator, incendiary and stun grenades, experimental infusion stims |
| SEAF thermal systems | Scythe, Scorcher, Sickle, Dagger and Trident |

With **vanilla combat**, conventional guns use normal RimWorld ammunition rules. Lasers cool between attacks. Sealed launchers retain limited uses. **Combat Extended** adds its ammunition, inventory and reload systems. Thirteen eligible weapons offer an optional Continuous mode under CE. Draft a pawn, enable Continuous and use Fire on a hostile target. Right-click the toggle to select a sector. Redirect changes targets and Cease fire ends the order.

## Dependencies and saves

- RimWorld 1.7 and [Harmony](https://steamcommunity.com/sharedfiles/filedetails/?id=2009463077) are required. Load Harmony before Lite.
- [Combat Extended](https://steamcommunity.com/sharedfiles/filedetails/?id=2890901044) is optional. Load it before Lite when enabled. [LoadFolders.xml](Mod/LoadFolders.xml) selects Common plus exactly one adapter. Keep the same backend for an ongoing save.
- [Super Destroyer](https://github.com/Masterofworlds22/Super-Destroyer) handles orbital delivery. SEAF Faction handles settlements and traders. Both are separate companions. For an older save with SEAF settlements, enable the faction companion before loading.
- Cinematic Combat Effects is optional. Load it after Lite for conventional explosion effects. The handoff looks for `FieldEffects.ExplosionsV1.TryPresent(Verse.Explosion)` in the active `mow.fieldeffects` package.
- The local package ID is `seaf.helldivers2.lite`. Choose only one Lite variant and keep that ID when loading an existing save. The full SEAF arsenal shares definition names and must remain separate.

## Build from source

Use Python 3.11 or later and a .NET SDK with C# 10 support. The reference build used Windows, SDK **6.0.202**, RimWorld **1.7.5041 rev1065**, Harmony for 1.7 and Combat Extended **17.8.0.0**. The [build manifest](Build/manifest.json) records input hashes, ordered source lists and expected assemblies. No dependencies are downloaded or bundled.

Set these variables in the current shell. Point `RIMWORLD17` at the directory containing `Assembly-CSharp.dll` and `Version.txt`. Point `HARMONY17` at the DLL and `CE17` at the CE mod directory. Adjust the example paths for the local installation.

```powershell
$env:RIMWORLD17 = '<RimWorld 1.7 directory>'
$env:HARMONY17 = '<Harmony directory>/1.7/Assemblies/0Harmony.dll'
$env:CE17 = '<Combat Extended directory>'
python -B build.py --verify
```

| Command | Result |
| --- | --- |
| `python -B build.py` | Build Core and both adapters for development |
| `python -B build.py --backend vanilla` | Build Core and vanilla without a CE installation |
| `python -B build.py --backend ce` | Build Core and the CE adapter |
| `python -B build.py --verify` | Require the recorded compiler, dependency pins, C# and XML inputs and matching DLL hashes |
| `python -B build.py --compare-package "<player ZIP>"` | Verify the recorded player ZIP and directly compare all XML and selected assemblies |

Use a normal development build when editing source. Update the source lists when adding or removing C# files. Strict verification targets the exact snapshot. It can fail after a game, compiler or dependency update.

The builder writes only to `out/`. It compiles Core once and builds the two adapters separately. Both adapters retain the assembly identity `SEAFHD2.CE` for existing saves. Keep the outputs in their matching directories.

| Output | File version |
| --- | --- |
| `out/Common/Assemblies/SEAFHD2.Core.dll` | 0.12.4.0 |
| `out/Vanilla/Assemblies/SEAFHD2.CE.dll` | 0.14.0.0 |
| `out/CE/Assemblies/SEAFHD2.CE.dll` | 0.14.0.0 |

## Working with the source

- [Source](Source) contains the runtime C#, including the exact [generated adapter inputs](Source/Generated) and [assembly version files](Source/Versions). The build reproduces the original cooling-only heat-sink lookup guard in a temporary Core source file.
- [Mod](Mod) contains the package metadata, XML definitions, patches and English translation. Both adapters load the shared legacy job definitions for save compatibility. Vanilla retires old held-trigger orders on load.
- Keep the existing line endings. The compiler lists deliberately select different files for each backend. Compiling every C# file in one pass mixes incompatible implementations.

See the [changelog](CHANGELOG.md) and [bug report template](.github/ISSUE_TEMPLATE/bug_report.md).

## Credit and license

The original mod metadata credits **SEAF project**. [SEAF Weapons Lite](https://github.com/Masterofworlds22/SEAF-Weapons-Lite) by **Masterofworlds22** uses [CC BY-NC-ND 4.0 with additional permissions](LICENSE) for the original material covered by the license. You can share it unchanged for noncommercial purposes with credit and the required notices.

You can publish free translations, compatibility patches and original add-ons that require this mod. Freely accessible monetized gameplay videos, livestreams and voluntary tips are welcome. Paid copies, paywalls and paid early access are outside these permissions.

[Third-party notices](THIRD_PARTY_NOTICES.md) cover the game, dependencies, adapted descriptions, series references and media exclusions. [RimWorld’s terms](https://rimworldgame.com/eula/) also apply to mod distribution.
