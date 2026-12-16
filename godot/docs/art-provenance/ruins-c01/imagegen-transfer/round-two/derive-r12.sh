#!/bin/bash
set -eu
s="${EMPIRE_R12_ORIGINALS:?Set this to the extracted ImageGen archive directory}"
out="${1:-godot/assets/ruins-c01/imagegen}"
mkdir -p "$out"
crop() {
    local spill=()
    if [[ "$1" == r12scenery ]]; then
        # Remove saturated chroma-key spill from antialiased twig/stone boundaries.
        # Only alpha changes; no RGB pixels are painted onto the generated crop.
        spill=(-channel A -fx 'u.r>.33 && u.b>u.g+.09 && u.r>u.g+.13 && u.b>u.r*.48 ? 0 : u.a' +channel)
    fi
    convert "$s/$1/source.png" -crop "$2" +repage -alpha on -fuzz 17% -transparent '#ff00ff' "${spill[@]}" -filter point -resize "$3" -strip "PNG32:$out/$4.png"
}
crop r12ui 436x208+38+162 113x54\! campaign-slate-panel
crop r12ui 436x192+550+170 109x48\! campaign-blue-button
# Slightly darken gold for the existing light text at button size.
crop r12ui 436x192+1062+170 109x48\! campaign-gold-button
convert "$out/campaign-gold-button.png" -channel RGB -evaluate Multiply .77 +channel -strip "PNG32:$out/campaign-gold-button.png"
crop r12ui 436x192+38+681 109x48\! campaign-pressed-button
crop r12ui 260x260+638+642 24x24\! campaign-close
crop r12ui 406x141+1077+703 116x40\! campaign-order-plate
if test -s "$s/r12pins/source.png"; then
    crop r12pins 210x210+151+164 32x32\! marker-done
    crop r12pins 268x109+633+213 42x17\! marker-facing
    crop r12pins 210x210+1174+164 42x42\! marker-objective
    crop r12pins 336x173+89+693 72x37\! marker-evidence
    crop r12pins 354x180+591+684 72x37\! marker-fallen
    crop r12pins 356x237+1088+636 72x48\! marker-transport
fi
if test -s "$s/r12hud/source.png"; then
    names=(attack bow capture heal hold-line rally shield soul-flame spear staff sword wait)
    for i in "${!names[@]}"; do
        x=$((44 + 384 * (i%4))); y=$((28 + 336 * (i/4)))
        crop r12hud "296x296+${x}+${y}" 48x48\! "icon-${names[i]}"
    done
fi
if test -s "$s/r12scenery/source.png"; then
    # Preserve registered dimensions and land foot; only replace source pixels.
    crop r12scenery 475x277+15+137 78x56\! scenery-boulders
    crop r12scenery 230x352+649+75 44x46\! scenery-cattails
    crop r12scenery 465x341+1045+77 74x90\! scenery-cliff-rock
    crop r12scenery 388x243+64+723 64x46\! scenery-coral-shrub
    crop r12scenery 411x452+560+521 128x124\! scenery-red-maple
    crop r12scenery 439x456+1060+519 122x126\! scenery-oak
fi
if test -s "$s/r12title/source.png"; then
    convert "$s/r12title/source.png" -strip -sampling-factor 4:4:4 -quality 93 "$out/twin-hills-title.jpg"
fi
