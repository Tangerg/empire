# C01 fortress ruins: asset origin and release review

This is a provenance record, not a license determination. The shipped file paths
below are relative to `godot/assets/ruins-c01/`. Asset registration and runtime
identity remain owned by the relevant catalogs and manifests; Git tracks the
actual bytes and their subsequent modifications.

| Original generated source (2026-12-09) | Derived game assets | First integration |
| --- | --- | --- |
| OpenAI image generation, exec-5c14dbbe-a742-4ae7-9bb9-77d47d016a41.png | stone-lip-worn.png, stone-lip-chipped.png, stone-lip-moss.png, stone-foot-rubble.png | 672815a |
| OpenAI image generation, exec-159a958b-47d9-4689-9a5e-5e45f03f7e3c.png | capture-shrine.png, supply-station.png, supply-cache.png, ruin-workbench.png | f79d9b5 |
| OpenAI image generation, exec-a3566995-1b1e-499d-9cce-d4cb4d3b56eb.png | grass.png, forest.png, earth.png, stone.png (seam blending and palette processing) | 746f891 |
| OpenAI image generation, exec-069100d7-8b6d-43ad-9970-251f7eee6ef3.png (2026-12-10) | guardhouse.png, watchpost.png, roadside-altar.png, arch-wall.png (alpha cleanup, crop and isometric sprite registration) | current architecture pass |

The existing commander.png and enemy-commander.png sheets had edge matte removed
in 746f891. Their source and usage rights still require verification. The entries
above are a partial record; do not treat unlisted assets as cleared or infer
their origin.

Metal Slug Tactics official [press screenshots](https://www.dotemu.com/PressKit/project/Games/MetalSlugTactics)
were visual references for terrain composition, color hierarchy and HUD
readability, not intended as shipped artwork. Maintain an independent medieval
fantasy visual identity.

Before commercial release, reconcile exported assets with verified origin and
usage rights, including fonts, audio and earlier generated assets, and complete
the Steam content survey accurately. See [Steam content survey](https://partner.steamgames.com/doc/gettingstarted/contentsurvey)
and [store asset requirements](https://partner.steamgames.com/doc/store/assets/standard).
This record neither authorizes publication nor establishes Steam approval.

Architecture atlas brief: four independent isometric sprites (ruined guardhouse,
collapsed watchpost, roadside altar, arch with low wall), consistent 2:1
projection, bright ivory limestone, terracotta roofing, olive shadows and
sparse moss. Fine hand-drawn pixel clusters; transparent background; no
existing game artwork, labels or platform. Generated with the built-in image
tool, then cropped and registered at two-pixel density.

Civilian cottage (2026-12-10): built-in OpenAI image generation,
`exec-c714bc4e-c1ee-42dd-869c-6a0f27b2df04.png`. Existing original guardhouse
used only as style and projection reference. Brief: ochre plaster and timber,
slate roof, rectangular door with step and stacked wood, daylight, isolated
2:1 dimetric fine pixel sprite. Cropped transparent margins and resampled to
two-pixel density as `cottage.png`; alpha cleanup. Rights review remains pending.
For street-facing homes and adjacent working yards, the spatial reference was
[English Heritage's Wharram Percy village description](https://www.english-heritage.org.uk/visit/places/wharram-percy-deserted-medieval-village/history/description),
not artwork or a map copied into the game.

## Named first-level actor sheets (2026-12-11)

Two original game sprite sheets were generated with the built-in OpenAI image
tool, using the existing project's knight sprite only as visual style/scale
reference and each established character portrait for identity. No external
game art was supplied for asset generation. Existing portrait and base-sheet
origin/usage-rights review is not resolved by this addition.

- `torren-foot.png` — young named foot swordsman: chestnut hair, blue scarf,
  lightweight armor. Original generated source SHA-256:
  `e054fc7894f850855fad6346093b93d85198067d1a4104ccf30822745eb04ab4`.
  The explicit wind-up and release frames are timed to their actual pose.
- `roderick-mounted.png` — veteran gray-haired reserve commander on a brown
  horse, blue/gold saddlecloth and cloak. Original generated source SHA-256:
  `a642cfa8cd1986a59a472e024e2c0bd138026aec9b1d001c9afcf806d4991f1e`.

Each brief requested twelve isolated transparent three-quarter-view poses:
idle, breath, two walk poses, four attack poses, hit, stagger, defeated and
celebrate. Twelve opaque connected components were isolated, resampled at a
single scale per actor and packed into 128×112 frames on a common (64,102)
contact. The resulting file checksums and frame geometry are owned by
`ruins-c01-actors.json`; this record does not duplicate runtime bindings.
The new PNGs were imported with Godot 4.6.3. Existing generic actor sheets and
all campaign rules are unchanged. Commercial-use rights review and actual
1920×1080 scene/animation acceptance remain pending.

Elin (2026-12-11): `elin-archer.png`, scene-only named archer appearance
following the existing chestnut-haired, freckled portrait, olive hood and golden
leaf ornament, with the original generic archer and Torren sheets as style and
scale references. Built-in OpenAI image generation, original 12-pose sheet
`exec-2a7e906d-0798-45c3-aa62-bc37ed43fb6c.png` (SHA-256
`9ac3e6c1ea236466b3e71bc631fa13301bbbd00d61f1e0d7b23dcf464b9ae3aa`).
The first walk frame was repaired to retain the held bow
(`exec-c3cf88db-90c1-4519-b2ea-2f80b1624369.png`, SHA-256
`f916a16c667e12b517a5d05804f77ec4eff8da49ddb2d09800c01c45ac579f39`);
a differentiated alternate walk pose was generated separately
(`exec-075b8697-d5be-4f39-b5ed-04219fb01532.png`, SHA-256
`fb3abb3f12f8a2b5b89eb0b11f25442dc1135631eebda9a678c60378b295dc44`).
Isolated alpha components, normalized standing height to 60 pixels, preserved
uniform sheet scale except the separately generated alternate walk pose, and
registered all twelve 128×112 frames at the common (64,102) ground contact.
The existing ranged clip fits the authored ready/windup/release/recover poses;
generic appearances and other scenes are untouched. Source images and packing
record archived privately. Rights review and native whole-scene acceptance
remain pending.

## Physically traversable architecture redesign (2026-12-11)

Original generated sources (built-in OpenAI image tool, using the project's
own earlier PNGs only as visual references, no third-party game artwork):

- `exec-9aacd46d-daa0-4ed3-85f6-bfd559b4f006.png`, SHA-256
  `8d4e1d7444220e00c1be0b9e6783f57e1da843eb22144937667b1e0102b61643`.
  Brief: tall open medieval limestone arch with two grounded piers, authentic
  arch masonry, no portcullis blocking the passage, transparent aperture,
  matching original bright refined pixel treatment and isometric direction.
  Derived `gatehouse.png` (152×152): high-confidence alpha crop, resample and
  register passage origin. Its new actual pier support cells own movement
  constraints through canonical map terrain, not a duplicated visual collision.
- `exec-6f9fc0fa-e456-4dda-a8c6-01d747b5fa8f.png`, SHA-256
  `d9b4f1f4b1d408dd117c42880faefd5def9bfc1c164e843465bb0e02ad72f33e`.
  Brief: one-story caretaker shop/home with adult-facing full-height wooden
  door, one window, warm timber/plaster, slate gable, stone footing and consistent
  light. Derived `cottage.png` (148×136): alpha crop, resample and re-register
  its physical foundation on the real terrace. Avoid miniature two-story
  facade with a door smaller than a standing character.

Rights review remains pending. Git tracks the exact derived PNGs. These are
original project asset redesigns, not copies of Sword of Convallaria, Tactics
Ogre or Metal Slug Tactics art.
