// World-anchored hand-painted current. The static mask shares the authored channel
// and bridge deck geometry; only projected water pixels receive moving highlights.
shader_type canvas_item;
uniform sampler2D water_mask : filter_linear, repeat_disable;
uniform vec2 logical_size;

void fragment() {
    float mask = texture(water_mask, UV).r;
    if (mask > 0.005) {
        vec2 p = UV * logical_size;
        vec2 flow = vec2(p.x + 1.8 * sin(p.y * 0.055), p.y - TIME * 3.0);
        float wave = sin(flow.y * 0.18 + 0.8 * sin(flow.x * 0.12));
        float crest = smoothstep(0.87, 0.985, wave);
        float broken = smoothstep(0.1, 0.69, sin(flow.x * 0.29 + sin(flow.y * 0.04)));
        float rim = smoothstep(0.02, 0.25, mask) * (1.0 - smoothstep(0.25, 0.82, mask));
        float edge_noise = 0.65 + 0.35 * sin(p.y * 0.22 + sin(p.x * 0.19));
        COLOR.rgb = mix(COLOR.rgb, vec3(0.22, 0.52, 0.63), rim * edge_noise * 0.44);
        float pool = smoothstep(-0.5, 0.7, sin(p.y * 0.021 + sin(p.x * 0.033) * 0.75));
        COLOR.rgb = mix(COLOR.rgb, vec3(0.12, 0.28, 0.42), mask * pool * 0.20);
        float band = sin(flow.y * 0.08 + sin(flow.x * 0.11)) * 0.018;
        COLOR.rgb = mix(COLOR.rgb, vec3(0.82, 0.91, 0.98), mask * crest * broken * 0.07);
        COLOR.rgb += vec3(0.45, 0.65, 0.85) * band * mask * 0.4;
    }
}
