# SEAF Weapons Lite changelog

## 0.14.0 RC8 · RimWorld 1.7

- Replaced the standard and Experimental Infusion stim sprites with slimmer field injectors. The standard dose has teal markings. The experimental dose has gold markings and a second band.
- Both combat backends keep the same item IDs, draw size, crafting costs, prices, sounds and effects. The in-game version remains 0.14.0. The Workshop variant retains the January 1 license and third-party notices.

## 0.14.0 RC7 · RimWorld 1.7

- Updated the license to [CC BY-NC-ND 4.0 with additional permissions](LICENSE) on 1 January 2027. The game files are unchanged.
- Gave CE's weapon labels, caliber readouts, cartridges, projectiles and ammunition recipes consistent names and units. The APW-1 and MG-206 now show SEAF 12.5×100 mm.
- Distinguished previously ambiguous reload choices such as FMJ-I and AP-I, subsonic and standard FMJ, and the Dominator's two explosive loads. Grouped SEAF rounds under their own calibers and grouped plasma charges and fuel under advanced ammunition. Restrictive filters or external patches keyed to the old categories may need adjustment.
- Shortened the planted One True Flag description and corrected both planting tooltips. Corrected the vanilla Laser Cannon's cooling description.
- Preserved weapon, projectile and supply identifiers, load mappings, ballistics, recipes' inputs and output counts, art and sound files. RC7 remains version 0.14.0 in game.

## 0.14.0 RC6 · RimWorld 1.7

- Removed the redundant firing event names from four ODST SoundDefs. The MA5C, M6C/SOCOM, M90A and M7S retain their existing firing and handling sounds.
- Moved CE's shotgun shadow tint allocation to RimWorld startup. Pellet opacity, projection, slug rendering and shared materials keep their existing behavior.
- Preserved RC5's optional Cinematic Combat Effects handoff, all weapon assets, gameplay settings and save identifiers. The in-game version stays at 0.14.0. The two build manifests identify the RC6 archives.

## 0.14.0 RC5 · RimWorld 1.7

- Added optional Cinematic Combat Effects support to the vanilla and CE adapters for both Lite package IDs. Confirmed conventional detonations can hand off their presentation once. Without support, standard RimWorld or CE explosion visuals remain visible.
- Excluded shield contacts, high and proximity bursts, expired time fuses and CE GR-8 HE's native blast mark from the handoff. Smoke, stun, EMP and incendiary cues keep their existing handlers.
- Kept the Quasar, Scorcher and Punisher Plasma effects in Lite. The shared library, all runtime XML, textures and sounds are unchanged within each package variant.
- Retained in-game version 0.14.0 and the existing save identities. The RC5 manifests identify the exact local and Workshop-ID archives.

## 0.14.0-rc4 Workshop packaging

- Added the Workshop package ID, author credit, concise description, icon and preview. Both adapters now use the public ID.

## 0.14.0 RC4 · RimWorld 1.7

- Added a curved metal trigger inside the LAS-13 Trident’s existing lever guard. The SG-225 Breaker, every other texture, all XML, sounds and assemblies remain byte-identical to RC3.
- Verified the Trident in separate Vanilla and Combat Extended firing sessions. The heat bar and six beam origins stayed aligned.
- Updated the player ZIP hash in the build manifest. This artwork-only candidate keeps the in-game version at 0.14.0.

## 0.14.0 RC3 · RimWorld 1.7

- Reillustrated the 39 firearms, six grenades and the CQC-1 One True Flag. The flag uses the larger, straight-edged navy cloth and the revised staff. Equipment scale and pivots stay the same.
- Updated the front and rear heat layers on the MG-43, M-105 and MG-206 for both Vanilla and Combat Extended. The Stalwart shroud and HMG fittings stay cool. The MG-43 and MG-206 glow centers now sit farther inside the muzzle.
- Kept the RC2 gameplay code, XML, Core and audio intact. Continuous fire remains optional and exclusive to CE. This candidate keeps the in-game version at 0.14.0.
- Package media remains outside Git. The portable build manifest identifies the matching player archive and assemblies.

## 0.14.0 RC2 · RimWorld 1.7

This source snapshot matches the second 0.14.0 test candidate. The in-game version is 0.14.0.

- Restrict the optional Continuous firing mode to Combat Extended. The mode starts disabled and retains the selected sector for each weapon.
- Keep the trigger and order controls on the MG-206, MG-43, M-105, AR-23, AR-23P, AR-23C, MA5C, SMG-37, M7S, P-19, SG-225, SG-225SP and LAS-16. The Sickle still obeys its thermal limit.
- Preserve normal vanilla attacks. Loading an earlier test save clears a held trigger and its matching warmup, retires legacy orders and allows unrelated jobs and ordinary bursts to continue.
- Retain the first candidate’s CE adapter, shared definitions and Core assembly. The vanilla adapter is the only changed player file since that candidate.

## 0.14.0 first test candidate

- Introduced the Continuous mode experiment on both backends with sector selection, target redirection and manual cease fire. RC2 supersedes this implementation for vanilla.

## 0.13.1

- Updated the LAS-98 Laser Cannon sustain mix and kept the loop active through missed display updates. Audio recordings are distributed separately from the source tree.

## 0.13.0

- Updated weapon presentation across the arsenal, including machine-gun heat, launcher exhaust, guided rocket trails and discarded tubes.
- Updated the Combat Extended adapter for 17.8 and repaired serialization of expiring arc victim references.

## 0.12 series

- Added standard and experimental combat stims, then revised their crafting costs, market values and audio.
- Updated the LAS-99 Quasar Cannon visuals, grenade arcs and muzzle registration.

## 0.11.0

- Separated the SEAF faction into its own companion and continued the weapons-only branch.
