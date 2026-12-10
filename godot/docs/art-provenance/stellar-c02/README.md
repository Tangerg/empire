# C02 Stellar Chronicle opening: asset origin

This is a provenance record, not a rights determination.

2026-12-10, original built-in image generation
`exec-73475094-772b-4a0a-b87b-691931fe7a39.png`:
four orthographic top-down materials (warm composite deck, teal service
grating, blue-gray alloy concourse with subdued yellow accents, and pale
maintenance panels). The prompt requested original science-fiction materials,
no existing game artwork, branding or figures, and fine readable pixel
clusters rather than photographic noise.

Derived: `deck.png`, `service.png`, `concourse.png`, `maintenance.png`
(quadrant crop, resampled to 256×256, opposing edge blend, 128-color palette),
and `bulkhead-face.png` (cropped alloy side-face, 224×48). All live in
`godot/assets/stellar-c02/`. Git records their actual bytes.

The canonical authored terrain is `c02-sector-1`; its ground document selects
the shared pixel projection and independent material roles. This is the
first ground pass, not an approved game screen. Character, prop, background,
HUD and final scene integration are pending.

## Opening facility props (2026-12-10)
Original generated raster sheet `exec-2d9c81e3-9ea3-41c7-8bdc-2e23576d8968.png`: fictional civilian energy relay, maintenance workshop, cargo stack, cooling station. Cropped, edge-connected white background removed, resampled to authored 2× pixel density. Four unique catalog cells in the shared environment resolver; relay art is bound to canonical `c02.relay` terrain, not a decorative duplicate. Workshop and service props are grouped by the facility deck. Reference is visual only; no external game imagery is shipped. Rights clearance has not been independently determined.

## Distant colony (2026-12-10)
Original generated background sheet `exec-8ab1e944-66be-44af-82f9-164fe3330f1c.png` (civilian colony, light deck and connected facilities), registered as the C02 scene backdrop. Reference only in prompt, no third-party game imagery shipped. Rights clearance not independently determined.

## Scenic colony continuation (2026-12-10)
Original generated sheet `exec-4702bc19-281c-4b36-aeab-8967d4529831.png`: greenhouse, wastewater recycler, pedestrian transit corridor and solar battery housing. Cropped, background removed and resized into unique 2× environment assets. Their noninteractive scenic placement extends the canonical deck's existing roads through a 32×28 scene extent without changing its original playable footprint.

## Opening character studies (2026-12-10)
Original generated character sheet `exec-69c0fb07-b949-4e81-87ea-55177fc8ed24.png`: three expedition roles and three rival counterparts. Authored cropped body sprites, ground contacts, distinct rival variants and portraits; registered in the theme actor manifest. At this stage only the standing frame and idle clip are authored, not a finished gait or action animation. No third-party game art shipped; rights clearance is not independently determined.

## Inhabited colony district (2026-12-10)
Original generated transparent sheet `exec-3291d0ed-7b3b-4dd1-9a9a-0c0e542a7429.png`: research hall with occupied windows and entrance, habitat module, pedestrian access gateway, planted courtyard. Cropped, alpha cleaned and resized to theme-owned 2× sprites; separately registered actual facility footprints and street connections. The central relay remains canonical; three raised platforms and secondary roads replace the empty symmetrical cross layout. The original panel material and maintenance tile receive cool blue-gray color variants derived locally from the original generated assets. No third-party game art shipped; rights clearance not independently determined.

## First authored gait clips (2026-12-10)
Generated reference-guided original movement sheet `exec-bc7502e8-7350-40d9-aa03-5ae067165750.png`: two distinct stride poses for each of six original faction/type bodies. Retain original idle frame byte content, crop and resize stride frames, register per-frame ground contacts and use a cell-distance walk clip. Standing and gait exist; action/reaction/celebration still need distinct authored poses. No third-party art shipped.
