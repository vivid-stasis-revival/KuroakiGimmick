# 6222: room glow and posterize

Input verified read-only with UndertaleModCli: `6222.ios`, 2,764,969,219 bytes,
SHA-256 `73e98f6c77f66675af9ce5cc52e4710457e4eefc82e91ef245b7d9ba12c15e45`.
This is not the current desktop data file used to generate the general asset catalog.

| ROOM | FX_glow (instance, depth) | FX_posterize (filter, depth) | visibility / levels |
|---|---|---|---|
| scene_gameplay_angelstar | obj_optimized_glow_141, -1800 | _filter_posterise, -2100 | fx_posterize_vis / fx_posterize |
| scene_gameplay_scarletdeath | obj_optimized_glow_141, -1800 | _filter_posterise, -2100 | fx_posterize_vis / fx_posterize |
| scene_gameplay_extendnova | obj_optimized_glow_141, -1800 | _filter_posterise, -1900 | en_posterize_vis / en_posterize |

These are all the gameplay ROOM records with that named filter in this file.
Plain scene_gameplay has FX_glow at -1700 and the separate particle glow at
500, with no serialized FX_posterize layer. Its Room Create does not install one.

Evidence chain (ROOM layer metadata and CODE entries from the same input):

- cc Step_1 writes mod_fx_glow to the 141 instance; mod_fx_particleglow
  independently controls the 256 instance. The 141 Draw_0 samples the application
  surface, chains five blur targets and blends them back with bm_max.
- The three gimmick Step_1 entries bind visibility and g_ColourLevels as above.
  Descending room depth puts Glow before Posterize. This does *not* move the
  filter past intervening or later room layers.
- The objects' Draw_74 entries set their own shader and draw application_surface.
  Consequently they may produce off-palette colours **after** the room filter.
  An application proxy configured to capture the pre-object-shader image must
  still see the room filter.
- The terminal CGMK/fallback rule is a separate editor compatibility path, not
  a claim about the render order of these native rooms. Independent GUI passes
  remain outside common scene post-processing.

Regression: the SDL/Metal glow smoke test uses the shipped KG profiles for all
three rooms, isolates the two effects, checks the scene-shader input palette
and verifies that a later object colour is not quantized a second time. The
CGMK tests separately exercise terminal ordering. Neither test is a captured
frame of the original GameMaker runtime.

### Particle halo versus jacket multiply

In the same 6222 file, plain `scene_gameplay` draws the particle system at 800,
`o_gameplay_jacketoverlay` at 700, `Effect_1` at 600 and the 256 glow instance
at 500. The jacket Draw event multiplies the existing RGB by the cover colour.
Putting that multiply *after* the blur makes the jacket's lettering and hard
silhouettes visible inside the halo. KG uses the 6222 ordering when no
`JACKET_GLOW` choice is supplied. This is a compatibility default: CGMK 1.14's
own default is false. Explicit false still selects CGMK's late LBG (490);
explicit true selects 700. No alpha threshold or glow-strength adjustment is needed.
