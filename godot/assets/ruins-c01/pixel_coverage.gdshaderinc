// Widen the nearest transition only by the projected pixel footprint.
// This is a compositor for authored texels, not a new outline.
vec2 coverage_weight(vec2 q) {
    vec2 half_pixel = clamp(fwidth(q) * .44, vec2(.02), vec2(.5));
    return smoothstep(vec2(.5) - half_pixel, vec2(.5) + half_pixel, fract(q));
}

vec4 coverage_mix(vec4 a, vec4 b, vec4 c, vec4 d, vec2 t) {
    return mix(mix(a, b, t.x), mix(c, d, t.x), t.y);
}

vec4 premultiply_pixel(vec4 pixel) {
    return vec4(pixel.rgb * pixel.a, pixel.a);
}

vec4 cutout_coverage(vec4 nearest, vec4 a, vec4 b, vec4 c, vec4 d, vec2 t) {
    // No interpolation through solid armor, roof tiles or the face of a sprite.
    float low = min(min(a.a, b.a), min(c.a, d.a));
    float high = max(max(a.a, b.a), max(c.a, d.a));
    if (low >= .94 || high - low < .16) return nearest;
    vec4 edge = coverage_mix(premultiply_pixel(a), premultiply_pixel(b),
        premultiply_pixel(c), premultiply_pixel(d), t);
    return vec4(edge.rgb / max(.0001, edge.a), edge.a);
}
