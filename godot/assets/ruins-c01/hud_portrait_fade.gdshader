shader_type canvas_item;

// Composite an existing authored portrait; no screen sample or blur.
void fragment() {
    vec4 portrait = texture(TEXTURE, UV);
    float edges = smoothstep(0.0, 0.08, UV.x)
        * smoothstep(0.0, 0.035, UV.y)
        * smoothstep(0.0, 0.21, 1.0 - UV.x)
        * smoothstep(0.0, 0.16, 1.0 - UV.y);
    COLOR = vec4(portrait.rgb, portrait.a * edges);
}
