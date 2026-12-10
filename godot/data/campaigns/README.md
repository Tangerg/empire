# Three opening slices

The approved medieval fantasy opening remains `c01-01` in the Gray Flag
campaign. Do not modify later chapters to extend this initiative.

The original TypeScript main branch at `bfe9334a` has two additional campaign
contracts, not concrete native levels: `candidate-02-stellar-chronicle` starts
at `c02-sector-1`; `candidate-03-founding-reign` branches at the oath into
`c03-northern-road` or `c03-stone-pass`. This first-opening slice focuses on the
northern road; the subsequent branching structure is not implemented or
replaced here.

Each new directory contains the authoritative native opening level and its
theme-owned content pack. Both compose with the existing common and ancient
empires rules independently rather than adding their terrain character
mappings to the Gray Flag composition. Their first layouts are deliberately
different: a built star-station deck with a raised energy concourse, and a
river valley with a settlement, roads and two crossings.

`Scenes/CampaignOpeningChecks.tscn` verifies the real engine composes each
opening and commits a legal move. These are initial playable *rules* slices,
not finished game screens: independent localized narrative, actor art, map
materials, HUD theme, campaign selection and end-to-end native 1080p
interaction still need integration. The current C01 application and save
paths are unaffected. Share the battle engine and presentation composition,
not C01-specific story policy or medieval art.

The terrain preview now accepts an isolated campaign opening using
`--opening=candidate-02 --ground-only` (the latter explicitly suppresses
actors). C02 has a first original alloy-deck material set, a non-symmetric
station footprint and a raised concourse with designed access ramps;
`runtimeReady` remains false. C01 and C02 share the pixel renderer, which
resolves material roles from each scene's ground document and rejects an
outside role inconsistent with canonical terrain. C03 now extends to a 34×28 river valley with scenic margins, widened bends,
two road causeways and an independent bamboo/grass/slate material set. Both
scenes remain ground-only; localized characters, architecture/props, backgrounds,
HUD and the actual playable campaign entries are outstanding.
