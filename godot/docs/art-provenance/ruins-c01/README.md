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
