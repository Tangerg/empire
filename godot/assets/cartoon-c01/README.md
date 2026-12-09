# C01 cartoon visual rebuild

Original AI-assisted concept and sprite art, produced for Empire on 2026-12-05 UTC.
These are independent RGBA environment illustrations, independent actor strips, a
repeatable grass ground texture, and a small authored earth-side material. The
concept image is an art target, not a screenshot and is never used as the battle
background. Connected-component extraction removes the chroma field from the
source sprite sheets. Every one of the 19 actually deployed C01 units now uses a twelve-pose illustrated action sheet. Eleven distinct role sheets use the same twelve-pose visual vocabulary. The shared allied knight geometry has one source for its three canonical unit topics.

The scenario stays the canonical C01 36×30 board. `data/scenes/c01-01.json`
places props, `cartoon-c01-ground.json` selects the ground materials and illustration
paths, `cartoon-c01-actors.json` selects the battle actor appearances and portrait
framing, and `cartoon-c01-board-decorations.json` selects range art. None owns
movement, combat, objectives, map elevation, or campaign rules.

The current river occupies the playable map and is derived from canonical water and bridge cells. The renderer draws the same course in the scenery margin. Site art is derived from the canonical mounted tiles; other scenery uses independent authored props rather than a baked scene bitmap.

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

## Composition revision

After the user rejected the scattered first-pass placement, the scene replaces 191 scattered props with 79 intentionally grouped placements: a wooded frame, connected ridge rock masses, a central market district, an eastern outpost and a single southern grove. The playable C01 board remains unchanged. The decorative river uses a dedicated water texture clipped to an irregular bank ribbon; path intersections and clearings share an organic continuous surface. Cartoon elevation step is 20 presentation pixels while canonical state retains its original height values.

The revised composition was built in Godot 4.6.3 .NET and observed through the
same real campaign entry. At 1280×720 all 19 actors appeared; Torren's actual
selection, movement and Wait changed the captured contact from (320, 380) to
(360, 380), then Undo restored the opening contact. The water and terrain
textures persisted during the selected frame; no runtime error was logged.

The next material pass uses a dedicated hand-drawn earth path texture, broad
forest-floor color patches, and environment sprites sampled at their authored
2× logical density with linear filtering rather than shrinking full source
images by a second presentation scale. The original tactical layout remains
intact. The same normal native entry, 19 opening figures, select, Wait and Undo
were verified again at 1280×720.

## River valley revision

The former three-tier hillside map is replaced by a continuous river valley, three playable bridges, open western clearing, and a clustered eastern village. Gameplay and the market/vanguard objective remain unchanged. Canonical terrain owns crossing topology; a row-monotone shoreline projection and bridge deck derive from it. Both recorded first-command choices were regenerated from legal actions and live opponent decisions.

The latest native 1280×720 capture entered C01 through ordinary campaign
staging; all 19 actors were displayed. The western archer selected with the
pointer, previewed a three-cell path over the middle bridge, executed Wait
and then Undo (screen contact 480,348 → 600,348 → 480,348).
The newly illustrated horizontal bridge and textured bank follow the
canonical crossings. The .NET build passed with zero warnings and errors;
the mission harness passed all 14 objective contracts and both recorded
victories, including save/reload and C02 entry. The native display used
software OpenGL, with dummy audio due to the isolated desktop. This is an
intermediate art milestone; visual acceptance and further detailed polish
remain separate.

## Coherent village and riverbank pass

Original modular painted village and riverbank sheets replace eight existing
prop bodies and add four independent pieces. A continuous palisade with an
open gate, watchtower and grouped cottages now occupies the eastern village.
Mossy rocks, bank ledges, cattails, broad leaves, lilies and flowers frame the
river in deliberate clusters. All props are independent contact-anchored
sprites; the renderer's smoother river centerline retains exact bridge
centers derived from canonical terrain. Quiet teal water, shallow edge color,
irregular path edges and clearer aqua movement highlights improve readability.

The final desktop capture was made through ordinary C01 staging at 1280×720.
All 19 units remained present, including the enemy archer formerly obscured by
the palisade. The player's archer selected by pointer, moved across the middle
bridge and waited, then Undo restored the original contact
(480,348 → 600,348 → 480,348). The final .NET build and asset import passed;
14 objective contracts and both unchanged primary-victory hashes were
confirmed, and PresentationChecks passed the 16 scene resource/terrain
contracts. No canonical level, actor roster, combat or objective changed.


## Illustrated action and HUD pass

Three shared C01 character appearances (Torren, blue archer and field cleric)
each have twelve distinct, contact-registered frames, including breathing,
walking, preparation, release, recovery, hit, fallen and celebration poses.
The scoped scene actor manifest owns the new clip schedules; normal event
playback still owns the committed action, movement and impact. No changes to
gameplay or other campaign levels are required. Archer and cleric release at
320 ms in their action clips; Torren releases at 140 ms in the illustrated
slash pose. Actual pose intervals and per-frame ground contact are checked.

The scene HUD now stacks the compact objective and progress under the battle
header, leaving the village unobstructed. The shorter portrait and command
trays, pine-green surfaces and gold end-turn button retain the existing
native controls, keyboard focus, objective disclosure and revision-bound
intents. The default HUD remains unchanged. The compact header checks
passed 214 assertions across 960, 968 and 1180 pixel layouts.

In the actual 1280×720 native C01 gameplay, the archer selected, crossed the
middle bridge and attacked the vanguard. The final motion capture recorded
18 real rendered frames and distinct walk, prepare, draw, release, recovery
and idle indices; damage appeared after release. The new art is in the real
runtime, not a composed concept image. The other two new roles have verified
clip and resource contracts; a full native action walkthrough for those roles
and the remaining actor appearances is not yet claimed.


## Full deployed-roster action pass

Seven additional original sheets supply 84 independently illustrated poses:
Laiya, blue flag guard, heavy blue knight, imperial shield guard, imperial
swordsman, imperial archer and Cain. Together with Torren, blue archer and
cleric, the 19 deployed units share ten distinct 12-pose illustration sets
(120 poses). Common scene-local clip schedules remain authoritative; the
knight sheet owns pose geometry once through explicit same-sheet
appearance bindings that retain distinct unit topics and footprints.

A genuine deterministic C01 route was replayed to native manual checkpoints
before orders 45, 69 and 74, verifying the opponent's live decisions and
unchanged final victory hash. With the real game loaded via F9, the player
selected and committed the guard melee attack, Torren's sword attack and
cleric heal using actual pointer input. The native captures show attack
release, recoil and counterattack frames, 17 damage from Torren and 30
healing from the cleric. The captures are native viewport frames, not
concept art or fabricated battle states. The cleric's destination initially
could not be clicked because an opaque decorative rock blocked ground
picking: the C01 scene now uses noninteractive standing art for decorations,
while actor and site picking remain explicit. The same legal ground cell
was retested successfully through real mouse input. Transient battle log
and artwork notices are moved into the clear center lane of the compact
HUD instead of covering objective text. Later-level HUD layouts and scenery
pointer policy remain unchanged.

## Moving river and painted combat feedback

The river surface now moves continuously in the real scene. A static,
render-once mask is drawn from the same row-derived river ribbon and
bridge deck geometry as the ground art. The already-projected depth
strips share a single canvas shader material. The shader animates only
the masked water pixels in world-anchored logical coordinates; it does
not redraw the ground or alter the canonical board, hit tests, bridges,
depth partitions or rules. Clay facets and a mossy lip break up the
uniform banks. The existing impact and healing nodes gain a C01-only
painted silhouette (inked golden strike rays and rising green/gold
recovery stars), sampled by their unchanged committed event clocks.
Other chapters retain their existing materials and effect appearance.

Native settled-board capture recorded 36 actual frames. Comparing
the first and last frame, the sampled river patch changed by up to
26 color levels while the sampled grass and bridge-deck patches were
pixel-identical. These are visual witnesses, not a GPU performance
benchmark. The 14 mission contracts, both deterministic winning routes
with unchanged victory hashes, and all sixteen presentation projections
passed. Normal build and editor import succeeded.

## Character-to-world integration pass

The woodland composition was reviewed using three original internal
overpaints of the real game layout. The chosen direction is a warm
grass clearing framed by shaded woodland and connected rocky banks;
the studies are design references only, not backgrounds used by the
game. The actual grass is a new standalone seamless painted texture.
Two independent foreground bank outcrops replace four repeated
foreground tree placements; six isolated flower props were removed
from the quiet interior lanes. The cottages and village watchtower
are larger relative to the human figures.

Figures retain their authored per-pose foot registration and team
colors. C01 now uses a shared woodland color grade, two-layer foot
contact, and a flattened silhouette projected along one fixed sun
direction from each actual pose. The mirrored case corrects the local
projection so the world-space shadow does not reverse. Scenery
uses the same silhouette projection plus an authored-anchor contact
shadow, baked into the existing render-once logical ground viewport;
no extra live scenery-shadow draws or rules. Broad feathered grass
value masses establish the same light hierarchy without angular
concentric rings. Later levels retain their original composition and
shadow behavior.

Build and imports passed; both C01 mission routes retained their
original victory hashes, all sixteen presentation resource projections
passed, and a real mouse-directed archer move/attack was captured
in the new map.

## Unified illustrated actor roster and framing

The remaining visual mismatch was not solved by tinting the old
high-contrast character art alone. All ten appearances used by the
19 deployed actors were redrawn as 120 independent transparent poses
with the same warm, rounded, matte woodland style. The original
identities, blue/red teams, per-role equipment and exact semantic
frame order remain; each role keeps its prior game-world idle
height after re-registering frame-local feet. Detached drawn arrows
were not baked into the actor strip because the existing projectile
effect owns launch and flight. The direct knight sheet remains the
sole owner of the shared knight appearance.

C01 uses a .72 vertical projection factor (approximately 46 degrees)
and a 1.35 initial camera scale, with the initial focus one row
northward. Other scenes keep their original projection and default
camera. The opening view, actual archer movement/release, guard
attack/counter and cleric movement/heal were verified through mouse
input on the current native runtime; the isolated mid-battle saves
were derived from the unchanged legal steady route. The native
captures recorded 15, 14 and 18 frames of the real committed
transitions. Both full C01 victory routes retained the same hashes
and all 16 presentation projections passed.

The native navigation test's older pointer helper incorrectly assumed
the first level was still miniature 3D. It now searches for a real
hit on whichever presentation is mounted, using the actual 2D board
projection and pick implementation when the cartoon scene is visible.
This is a test utility, not a second source of runtime interaction.

## Organic bank and woodland value hierarchy

The landscape revision follows the production principle described by
the [Crashlands developers](https://blog.bscotch.net/post/crashlands-environment-updates/):
the logical grid remains authoritative while organic terrain contours
and the continuous water surface are rendered separately. No reference
game assets are used. The C01 bank is derived from the same river
course, water edge and crossing rectangles as the static water mask.
The new soil material, broad differently lit facets, irregular moss
lip and attached grass shapes create a continuous shore. Repeated
floating-looking ledges were replaced by smaller bank-adjacent
boulders or removed. Authored RGB tint of distant trees and boundary
foliage reduces their visual dominance; the tactical clearing keeps
its previous light values. The [Frozenbyte art handbook](https://wiki.frozenbyte.com/index.php/Level_Art:_Color_and_Lighting)
describes this use of values and contrast to guide attention.

The detailed bank is baked into the existing render-once ground
viewport, not repeated on the distant backdrop. Native opening
observations were 1,405 draw calls on the initial detailed-bank
prototype and 423 on the final static interior version (the previous
woodland opening measured 727). These are one-frame diagnostic
observations on the isolated software renderer, not device FPS
benchmarks. Sampled right-forest luminance fell from 100.3 to 85.4
on a 0–255 scale while the sampled central clearing remained 164.7.

Both complete C01 victory paths and all sixteen presentation
projections passed; the latest native mouse interaction moved archer
9 across the center bridge, waited, undid back to the exact original
position, and committed a new move-and-attack. The actual motion
capture contains 19 consecutive observed rendered frames. No
canonical terrain, rules or later-level assets changed.

## Complete woodland environment style convergence

The 21 actually used environment illustrations (trees, undergrowth,
rock clusters, reeds, lily pads, cottages, lookout tower, market,
gate and palisade) and the independent bridge deck were redrawn
in the same rounded painterly, warm dark-ink visual language as
the ten character appearances. The earlier independently painted
foreground bank remains. The grass was repacked at 768×768 to
bring the scale of the painted grass marks closer to the figures.
Assets use natural proportions with re-registered ground contacts;
the palisade/gate spans and lily-pad center contact retain their
existing authored meaning. All 46 runtime art hashes match the
provenance record. No image is a monolithic battlefield.

The native opening and a closer player-controlled zoom were
captured in Godot at 1280×720, not composited mockups. The actual
bridge move/attack was again captured after the resource import.
The full native navigation suite first passed 9,671 assertions
after fixing the test-only assumption of unchanging screen pixels;
it now resolves real ground hits using the current visible camera
for each observation, retaining the canonical cell as the fact.
The final environment resource projections also passed all sixteen
levels; the final navigation rerun is separately recorded.

## December 8 world-coherence pass

The previous flat-cartoon composition made doors too small relative to actors,
used a noisy grass repeat, and gave props an extra silhouette drop shadow.
This pass replaces the cottage, lookout, market, three tree sprites, three
river rock/reed sprites, meadow texture and bridge with original coordinated
art. Site geometry and all tactical occupancy remain canonical. Foot contact
is the only scenery shadow; broad habitat-specific ground tints replace the
hard elliptical color patches, and the earth bank varies independently of
the water/crossing mask.

Godot 4.6.3 .NET compiled with zero warnings/errors, the resource/terrain
contracts passed across all 16 scenes, and the C01 mission contracts and
two established victory hashes were unchanged. Actual native 1280×720
campaign entry, archer selection, middle-bridge movement and zoom were
observed; this is an intermediate visual milestone, not user art approval.

## Organic material seams

Reference: the actual Crashlands artist's [Splatter Tiles
development article](https://blog.bscotch.net/post/splattertiles-or-how-to-tile-your-game-without-all-those-tiles/),
[environment update](https://blog.bscotch.net/post/crashlands-environment-updates/),
and [released gameplay screenshots](https://store.steampowered.com/app/391730/Crashlands/).
The target is a natural landscape assembled from independent assets, not a
baked image or reproduction of the reference game's content.

| Interface | Previous issue | Implementation |
| --- | --- | --- |
| Grass / path / clearing | Uniform round-ended ribbons and abruptly opaque outlines | Overlapping rounded soil splats and pointed turf splats, drawn from the original world-registered textures. Interior junctions are retained. |
| Grass / dry riverbank | Constant smooth ribbon edge | Irregular material spill on the dry bank only; the water mask and crossing cells retain their original owners. |
| Path / bridge / river | Floating rectangular deck/shadow; rigid abutment | Organic landing aprons connect the path to each bridge, while the water overlays the non-traversable portion. Narrow soft bearing shadow replaces a rectangle. |
| Tree, cottage, tower / ground | Contact estimated from the whole upright silhouette | Derive the lower contact span and horizontal offset from the actual visible alpha silhouette. Root/foundation soil uses the existing earth/path texture. |
| Figure / world | Floating sticker-like art | Preserve the existing independent actor, local foot anchor, compact ground contact, and canonical depth order; do not attach terrain material to the actor. |

The terrain spill and footprint patches are decorative only. They do not add
walkable cells, blockers, structures, or actions. The static seam triangles are
batched by material, including the continuously rendered backdrop. No imported
Crashlands art is used. Future work should further calibrate figure line weight,
material palette, ground variety, and habitat composition against actual
play rather than treating technical tests as aesthetic approval.

## River and village composition

The previous teal, constant-width river and line of repeating building sprites
read like an artificial canal and a miniature model row. The new original
sky-reflection water is less saturated and animated more gently. River half-width
and bank shape are sampled together with the canonical course: the decorative
margins widen into pools, while the registered bridges retain their exact
crossing centers. The shallow edge is blue-grey, without the former dark outline.

The village now uses distinct workshop, farmhouse, cottage and kitchen-garden
sprites around a shared open yard, with footpaths connecting the three blocked
building groups. The redundant decorative wall and tower were removed;
the two actual map outposts and market objectives remain canonical. New
material artwork and placement remain independent of gameplay.

## Connected woodland and scenic boundary pass

A single repeated yellow meadow made trees look like isolated icons, and
authored contact shadows were clipped at the playable rectangle. The
non-playable scenic margin now borrows the exact density-two logical ground
texture, including the same root/foundation contacts; canonical projected
ground strips still own playable depth and input. The outermost backdrop
continues to cover camera panning beyond the texture.

A distinct original fern-green woodland floor is placed in overlapping
habitat regions, blended visually with the yellow meadow via organic material
spill. Smaller fern, grass-tussock and wildflower sprites cluster around these
habitats instead of filling the main traverse lanes. These are visual
placements only; the C01 mission, occupancy and bridge geometry are preserved.

## Crashlands 1 + 2 reorientation

The user's December 8 reference screenshots show the second game's materially
richer, dimensional isometric environment, not only the original game's flat
cartoon style. Use both: [Crashlands](https://store.steampowered.com/app/391730/Crashlands/)
for organic material boundaries and [Crashlands 2](https://store.steampowered.com/app/1401730/Crashlands_2/)
for spatial framing, painted material depth and contextual interface balance.
The [developer's art/tool overview](https://www.bscotch.net/help/crashlands-2/how-made)
describes its 2D art workflow. Reference screenshots are not committed or used
as runtime artwork; all game sprites and materials are original.

The canonical C01 square grid now projects through the existing dimetric
plane, shared by picking, depth, ground, decorative backdrop and scenic
margin. River extensions continue beyond the rotated scene rather than
terminating at the screen edge; the replacement bridge deck is overhead
artwork projected by the same plane, without double perspective. Original
dense meadow, woodland, path, wet bank and water materials and the main
village/tree/rock assets have been redrawn together. The new slate HUD keeps
status and objectives on the edge, portrait on the left, turn controls on
the right, and contextual action tray in the center; long guidance remains
accessible as a tooltip. Site foundations receive clicks while overlying
roof silhouettes still take part in visual occlusion, preserving legal
ground picks behind a building.

This is an intermediate scene/HUD foundation; the actor roster is being
redrawn separately to match the richer material style. Core terrain,
occupancy, conditions and campaign rules are unchanged.

## Isometric painted production pass

The visual target is the actual second game, not a low-poly approximation.
The developer's [public artbook](https://blog.bscotch.net/post/crashlands-2-update-13/)
describes painted isometric assets, adjoining terrain and undertile layers,
small ecological accents, lighting, and purposeful world composition. Its
screenshots were used for reference only; the runtime artwork is original.

C01 keeps a registered base grass material, three original transparent
ground stamps (jade fern, sage meadow, violet soil) with their painted
undertiles, and an earth/path material for trails and cliff faces. Stamps
are authored at intentional habitat boundaries; smaller edge accents can
overlap a trail without changing traversal. Continuous path polygons
receive a feathered material edge before their opaque interiors. The quiet
river material, water animation mask, shaded shoreline and upright bridge
faces use the same surface geometry. Doorway light, root contact and visual
occlusion remain derived from the authored placements.

The artbook's rendering study (p. 29) provides the production grammar:
thin selective contours, large overhead-lit shadow planes, violet shadow
color, clear local colors, warm overhead highlights and a few vivid edge
accents. A representative scout, cottage, tree and terrain slice was
evaluated in the real Godot gameplay scene before expanding the treatment.
This is neither coarse 3D geometry nor desaturated realistic painting.
The roster's pose semantics and world-space contact scale are retained,
as are the simulation, movement geometry, site identities and all actor
clip schedules. The HUD uses a compact centered action tray, separate unit
portrait, dark indigo surfaces and restrained active-state accents.

## Temperate medieval illustration checkpoint (2026-12-08)

Original hand-inked warm limestone, wood, earth, moss, vegetation, eleven actor strips, local lights and warm HUD replace the extraterrestrial violet/blue pilot. Forest material and tree positions derive from canonical forest cells. The bridge rail bitmap has a registered foot axis; its strips participate in the same canonical depth ordering while remaining non-pickable. All three bridges retain canonical traversal. The floor rooms and walls cover the authored courtyard without changing tactical terrain.

Native 1280×720 ordinary staging / pointer movement on the middle bridge / panning and zooming were observed. Mission checks confirmed 14 contracts and both unchanged route hashes 86cd74e3 and 42329fb5; HUD, presentation, campaign navigation and animation checks passed before removal of unused discarded atlas entries. Further visual polish is distinct from this working checkpoint.

## Natural ground integration (2026-12-09)

The outdoor court now meets surrounding terrain at grade, with a weathered earth apron and hand-painted chipped stone and plant decals on exposed edges only. The meadow is a quiet sage turf material with sparse inked blade/pebble details, sampled at a world-space period shared by playable ground and scenic continuation. The forest floor, damp riverbank, trails and courtyard use separate illustrated materials with compatible scale and local palettes. River ripples are restrained and bridge geometry/clipping remain canonical. Meadow, forest and sedge patches are authored in habitat groups, not regularly scattered decorative props. No 3D models or baked complete scene are used; actors, structures, vegetation, ground material and tactical cues remain independently rendered.

Reference: official Crashlands 2 artbook, ground material layering and shape language; original medieval assets and palette, not game asset reuse. All generated material sheets have SHA-256 entries in provenance.json.
