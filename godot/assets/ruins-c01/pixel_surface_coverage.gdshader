shader_type canvas_item;
render_mode unshaded;
#include "res://assets/ruins-c01/pixel_coverage.gdshaderinc"

uniform bool opaque_stone = false;
varying vec4 vertex_tint;

void vertex() {
    vertex_tint = COLOR;
}

void fragment() {
    vec2 texel = TEXTURE_PIXEL_SIZE;
    vec2 q = UV / texel - .5;
    vec2 p = (floor(q) + .5) * texel;
    vec2 dx = vec2(texel.x, 0.);
    vec2 dy = vec2(0., texel.y);
    vec4 a = texture(TEXTURE, p);
    vec4 b = texture(TEXTURE, p + dx);
    vec4 c = texture(TEXTURE, p + dy);
    vec4 d = texture(TEXTURE, p + dx + dy);
    vec2 blend = coverage_weight(q);
    if (opaque_stone) {
        // Limit filtering to actual texel transitions across this projected,
        // opaque wall material. The geometry stays closed at the wall foot.
        COLOR = coverage_mix(a, b, c, d, blend) * vertex_tint;
    } else {
        COLOR = cutout_coverage(texture(TEXTURE, UV), a, b, c, d, blend) * vertex_tint;
    }
}
