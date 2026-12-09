shader_type canvas_item;
render_mode blend_premul_alpha;
uniform sampler2D water_mask : filter_nearest, repeat_disable;
uniform vec2 logical_size;

void fragment() {
    float mask = texture(water_mask, UV).r;
    if (mask > 0.5 && COLOR.a > 0.0) {
        // Quantized world-space clusters shift downstream, not with the camera.
        vec2 p = floor(UV * logical_size * 0.5) * 2.0;
        float t = floor(TIME * 8.0) / 8.0;
        float wave = sin((p.y - t * 5.0) * 0.16 + sin(p.x * 0.085) * 1.2);
        float fragments = sin(p.x * 0.23 + sin(p.y * 0.06));
        float crest = step(0.94, wave) * smoothstep(0.15, 0.85, fragments);
        float shimmer = sin((p.y - t * 3.0) * 0.11 + p.x * 0.07) * 0.013;
        COLOR.rgb = mix(COLOR.rgb, vec3(0.45, 0.74, 0.65) * COLOR.a, crest * 0.20);
        COLOR.rgb += vec3(0.2, 0.65, 0.55) * shimmer * COLOR.a;
    }
}
