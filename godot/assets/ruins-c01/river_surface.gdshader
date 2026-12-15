shader_type canvas_item;
render_mode blend_premul_alpha;
uniform sampler2D water_mask : filter_nearest, repeat_disable;
uniform vec2 logical_size;
uniform bool under_bridge = false;

// A high meadow catches the last light while the gorge stays in cool shade.
// Grade the painted fibres, not the tile id: moss, paving and ochre paths can
// feather through one another without bringing back a hard diamond grid.
vec3 hillside(vec3 base, vec2 p, float altitude) {
    float pasture = smoothstep(-0.015, 0.06, base.g - base.r)
                  * smoothstep(0.03, 0.18, base.g - base.b);
    float sun = 0.48 * sin(p.x * 0.014 - p.y * 0.019)
              + 0.32 * sin(p.x * 0.031 + p.y * 0.012)
              + 0.20 * sin(p.y * 0.042 + 0.9);
    float warmth = smoothstep(-0.48, 0.72, sun + altitude * 0.68 - 0.20);
    vec3 sage = vec3(base.r * 0.69, base.g * 0.91, base.b * 0.81 + base.g * 0.32);
    vec3 straw = vec3(base.r * 0.98, base.g * 1.01, base.b * 0.97 + base.g * 0.12);
    vec3 limestone = base * mix(vec3(0.88, 0.92, 0.99), vec3(1.0, 0.98, 0.94), warmth);
    return mix(limestone, mix(sage, straw, warmth), pasture);
}

vec3 stream(vec3 painted, vec2 p, float shallows, float contact) {
    float t = floor(TIME * 8.0) / 8.0;
    float threads = sin((p.y - t * 5.0) * 0.16 + sin(p.x * 0.085) * 1.2);
    float breaks = sin(p.x * 0.23 + sin(p.y * 0.06));
    float reach = sin(p.x * 0.047 + p.y * 0.11);
    float crest = step(0.94, threads) * smoothstep(0.2, 0.86, breaks + reach * 0.48);
    float light = dot(painted, vec3(0.17, 0.67, 0.16));
    vec3 current = mix(vec3(0.045, 0.225, 0.34), vec3(0.18, 0.64, 0.70),
                       smoothstep(0.16, 0.54, light));
    if (under_bridge) {
        return current * vec3(0.66, 0.71, 0.78);
    }
    vec3 water = mix(current, vec3(0.39, 0.76, 0.73), shallows * 0.54);
    float edge = smoothstep(0.45, 0.88, shallows) * (1.0 - contact);
    water = mix(water, vec3(0.04, 0.16, 0.23), contact * 0.78);
    return mix(water, vec3(0.82, 0.97, 0.94), 0.19 * crest + edge * (0.15 + 0.14 * threads));
}

void fragment() {
    if (COLOR.a > 0.0) {
        // The logical viewport is premultiplied, including its distant feather.
        vec3 source = COLOR.rgb / COLOR.a;
        vec3 mask = under_bridge ? vec3(1.0, 0.0, 0.0) : texture(water_mask, UV).rgb;
        vec2 world = under_bridge ? UV / TEXTURE_PIXEL_SIZE * 0.5 : UV * logical_size;
        vec2 p = floor(world * 0.5) * 2.0;
        if (mask.r > 0.5) {
            COLOR.rgb = stream(source, p, mask.g, mask.b) * COLOR.a;
        } else if (mask.b < 0.5) {
            COLOR.rgb = hillside(source, p, mask.g) * COLOR.a;
        }
    }
}
