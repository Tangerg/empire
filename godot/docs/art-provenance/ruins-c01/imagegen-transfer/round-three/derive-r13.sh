#!/usr/bin/env bash
set -eu
s="${EMPIRE_R13_ORIGINALS:?Provide committed scene-art source archive}"
out="${1:-godot/assets/ruins-c01/imagegen}"
mkdir -p "$out"
cut() {
    local atlas="$1" rect="$2" size="$3" key="$4" name="$5" edge
    if [[ "$key" = '#00ffff' ]]; then
      edge='u.r<.48 && u.g-u.r>.30 && u.b-u.r>.30 ? 0 : u.a'
    else
      edge='u.r>.33 && u.b>u.g+.09 && u.r>u.g+.13 && u.b>u.r*.48 ? 0 : u.a'
    fi
    convert "$s/$atlas/source.png" -crop "$rect" +repage -alpha on -fuzz 13% -transparent "$key" -channel A -fx "$edge" +channel -filter point -resize "$size" -strip "PNG32:$out/$name.png"
}
if test -s "$s/r13atlas/source.png"; then
  cyan='#00ffff'
  cut r13atlas 429x412+56+56 126x132\! "$cyan" scenery-pines
  cut r13atlas 254x451+641+20 106x132\! "$cyan" scenery-gold-aspen
  cut r13atlas 344x352+1094+120 118x132\! "$cyan" scenery-spring-birch
  cut r13atlas 279x410+115+556 98x94\! "$cyan" scenery-waterfall
  cut r13atlas 413x165+549+739 68x38\! "$cyan" scenery-water-rock
  cut r13atlas 447x207+1048+703 52x34\! "$cyan" scenery-shore-ferns
fi
if test -s "$s/r13distant/source.png"; then
  convert "$s/r13distant/source.png" -crop 1190x670+65+270 +repage -resize 1120x630! -strip -sampling-factor 4:4:4 -quality 90 "$out/valley-distant.jpg"
fi
if test -s "$s/r13cues/source.png"; then
  mag='#ff00ff'
  cut r13cues 448x301+170+357 52x44\! "$mag" marker-move-stop
  cut r13cues 349x408+976+319 56x76\! "$mag" marker-unit-cue
fi
mag='#ff00ff'
if test -s "$s/r13props/source.png"; then
  cut r13props 223x237+144+66 54x38\! "$mag" scenery-crates
  cut r13props 394x151+570+122 80x52\! "$mag" scenery-fallen-log
  cut r13props 356x237+1097+54 50x30\! "$mag" scenery-ferns
  cut r13props 394x315+62+349 122x124\! "$mag" scenery-gold-maple
  cut r13props 328x138+605+438 44x26\! "$mag" scenery-lilies
  cut r13props 97x274+1218+371 42x68\! "$mag" scenery-pillar
  cut r13props 290x291+107+695 80x82\! "$mag" scenery-spires
  cut r13props 369x234+570+733 60x40\! "$mag" scenery-underbrush
  cut r13props 327x201+1109+758 64x34\! "$mag" scenery-wildflower-cluster
fi
if test -s "$s/r13site/source.png"; then
  cut r13site 431x395+225+453 86x80\! "$mag" scenery-vine-wall
  convert "$out/scenery-vine-wall.png" -flop -strip "PNG32:$out/scenery-vine-wall.png"
fi
split_portraits() {
  local pack="$1" left="$2" right="$3" width height half
  test -s "$s/$pack/source.png" || return 0
  read -r width height < <(identify -format '%w %h\n' "$s/$pack/source.png")
  half=$((width/2))
  if [[ "$half" -lt 400 || "$height" -lt 400 ]]; then return 1; fi
  convert "$s/$pack/source.png" -crop "${half}x${height}+0+0" +repage -gravity Center -resize '256x256^' -extent 256x256 -strip "PNG32:$out/redrawn-portrait-$left.png"
  convert "$s/$pack/source.png" -crop "${half}x${height}+${half}+0" +repage -gravity Center -resize '256x256^' -extent 256x256 -strip "PNG32:$out/redrawn-portrait-$right.png"
}
split_portraits r13cast laiya torren
split_portraits r13cast_elin elin roderick
split_portraits r13cast_cleric cleric guard
split_portraits r13cast_scout scout vanguard
if test -s "$s/r13laiya/source.png"; then
  stage=$(mktemp -d)
  (
    trap 'rm -rf "$stage"' EXIT
    # Atlas is 1448×1086, registration aligns all feet to (64,102).
    # Preserve a common physical scale; keep the center-of-body ahead of weapon width for the release.
    rects=(221x304+58+29 222x305+419+29 221x305+783+29 222x306+1147+29
           229x309+49+387 322x302+409+394 263x302+778+394 228x305+1143+390
           236x284+44+772 234x262+407+795 325x153+734+902 233x332+1141+724)
    centers=(64 64 63 64 65 70 69 64 58 63 64 63)
    for i in "${!rects[@]}"; do
      if [[ "$i" == 2 && -s "$s/r13walk/source.png" ]]; then
        cut r13walk 750x773+50+60 7.5% "$mag" "draft-frame-$i"
      elif [[ "$i" == 3 && -s "$s/r13walk/source.png" ]]; then
        cut r13walk 704x783+950+50 7.5% "$mag" "draft-frame-$i"
      else
        cut r13laiya "${rects[i]}" 19.6% "$mag" "draft-frame-$i"
      fi
      mv "$out/draft-frame-$i.png" "$stage/$i.raw.png"
      read -r w h < <(identify -format '%w %h\n' "$stage/$i.raw.png")
      x=$(( centers[i] - w/2 )); y=$(( 103 - h ))
      convert "$stage/$i.raw.png" -background None -gravity NorthWest -extent "128x112-${x}-${y}" -strip "PNG32:$stage/$i.png"
    done
    convert "$stage"/{0,1,2,3,4,5,6,7,8,9,10,11}.png +append -strip "PNG32:$out/redrawn-laiya-actor.png"
  )
fi
if test -s "$s/r13terrain/source.png"; then
  cut r13terrain 280x210+38+85 60x42\! "$mag" scenery-bank-corner
  cut r13terrain 288x153+393+121 68x34\! "$mag" scenery-bank-shelf
  cut r13terrain 173x189+809+87 48x38\! "$mag" scenery-reeds
  cut r13terrain 277x145+1117+122 68x36\! "$mag" scenery-bank-root-ledge
  cut r13terrain 273x236+40+400 52x52\! "$mag" scenery-cliff-corner
  cut r13terrain 276x254+398+389 54x46\! "$mag" scenery-cliff-knob
  cut r13terrain 261x220+762+411 46x46\! "$mag" scenery-cliff-lip
  cut r13terrain 267x214+1133+407 54x48\! "$mag" scenery-cliff-roots
  cut r13terrain 269x221+42+773 72x46\! "$mag" scenery-cliff-talus
  cut r13terrain 248x246+410+750 54x56\! "$mag" scenery-cliff-vines
  cut r13terrain 255x117+760+836 56x30\! "$mag" scenery-shore-stones
  cut r13terrain 285x306+1119+729 92x98\! "$mag" scenery-shelter
  # The shallows share the same generated shelf source but use just its flatter lower stretch.
  cut r13terrain 228x86+451+188 62x30\! "$mag" scenery-bank-shallows
fi
