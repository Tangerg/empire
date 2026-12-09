shader_type canvas_item;
render_mode unshaded;

void fragment() {
    // Two-dimensional peripheral atmosphere. The playable art and tactical
    // overlay remain sharp; this pass never changes the input geometry.
    vec2 p = abs(UV - vec2(0.5)) * 2.0;
    float edge = smoothstep(0.55, 1.20, length(vec2(p.x * 0.84, p.y)));
    COLOR = vec4(0.12, 0.13, 0.12, edge * 0.10);
}
