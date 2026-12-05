# C01 cartoon visual rebuild

Original AI-assisted concept and sprite art, produced for Empire on 2026-12-05 UTC.
These are independent RGBA environment illustrations, independent actor strips, a
repeatable grass ground texture, and a small authored earth-side material. The
concept image is an art target, not a screenshot and is never used as the battle
background. Connected-component extraction removes the chroma field from the
source sprite sheets. The actor strips currently use one illustrated standing pose
with subtle presentation-only body motion; fully authored action poses are a
separate work item.

The scenario stays the canonical C01 36×30 board. `data/scenes/c01-01.json`
places props, `cartoon-c01-ground.json` selects the ground materials and illustration
paths, `cartoon-c01-actors.json` selects the battle actor appearances and portrait
framing, and `cartoon-c01-board-decorations.json` selects range art. None owns
movement, combat, objectives, map elevation, or campaign rules.

The decorative river occupies the existing noninteractive scenery margin. It is
not a new terrain rule. Site art is derived from the canonical mounted tiles;
other scenery uses independent authored props rather than a baked scene bitmap.

## First playable checkpoint

Godot 4.6.3 .NET, 1280×720 real X11/llvmpipe viewport; entered through
normal campaign staging. All 19 opening actors rendered. Selected Torren via
pointer, previewed a one-cell movement, executed Wait, then Undo. Native actor
traces record screen contact (320, 380) → (360, 380) → (320, 380), with the
same scene appearance ID and actor count. No runtime errors were observed in
that final capture sequence. Native C01 mission checks passed fourteen objective
contracts and both existing recorded routes (92 and 93 orders). No core or
canonical campaign-level data changed. Full presentation-suite, native Mac,
new action-pose art and comprehensive visual acceptance remain outstanding.
