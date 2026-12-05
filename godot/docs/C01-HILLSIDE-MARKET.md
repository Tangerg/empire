# C01: Twin Hills river valley

## Presentation and rules

The first battle uses a layered 2D cartoon environment. The level owns terrain,
occupancy, bridge crossing and objectives; the renderer projects that state
through the same board projection used by pointer picking and orders. The
river's continuous shoreline and bridge decks are derived from the canonical
water and bridge cells. Independent props and repeatable materials supply
the forest and clustered village scenery. Later levels remain unchanged.

The choice at the end of the briefing still sets the opening deployment.
Steady advance preserves the western formation. Sending Torren to the north
starts him injured near the scouts. Three crossings lead to the eastern
market and village. Controlling the market and defeating the three vanguard
units completes the primary objective while Laiya survives; pursuing the
rest is not required.

## Save boundary

The replaced terrain yields a different battle-source hash. The application
rejects a mid-battle or suspended old-map C01 save without overwriting it or
loading mismatched state. Use a checkpoint before C01 begins or finish C01
with the old build. No compatibility renderer or second tactical map is used.

## Verification

The [route witnesses](../tests/native/c01-steady-victory.md) exercise both
opening choices through the actual campaign and live AI. The mission harness
checks the objective contracts, checkpoint reload and carried C02 entry.
Desktop composition and tactical pointer input are separate acceptance gates.
