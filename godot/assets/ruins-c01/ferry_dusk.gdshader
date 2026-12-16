shader_type canvas_item;
render_mode unshaded;

// The original illustration is the daylight key. Day and evening are lighting
// states on one continuous crossing, not unrelated images for each ending.
uniform vec4 window_uv;
uniform bool evening;
uniform bool beacon;

void fragment() {
    vec3 base = texture(TEXTURE, UV).rgb;
    vec2 local = (UV - window_uv.xy) / window_uv.zw;
    float radius = length(local);
    float edge = max(abs(local.x), abs(local.y));
    float value = dot(base, vec3(0.24, 0.62, 0.14));
    float glass = (1.0 - smoothstep(0.88, 1.07, edge)) * smoothstep(0.37, 0.86, value);
    // Cool, cloudy mica before the player makes a decision. Do not dim the
    // bronze bars or light the road merely because it is a post-battle scene.
    vec3 reflected = vec3(0.16, 0.25, 0.32) + vec3(0.22, 0.26, 0.28) * value;
    vec3 color = mix(base, reflected, glass);
    if (evening) {
        float warm = smoothstep(0.32, 0.96, value);
        float horizon = exp(-pow(abs(UV.y - 0.15) * 6.0, 2.0));
        vec3 sunset = vec3(1.05, 0.70, 0.49);
        vec3 dusk = color * mix(vec3(0.53, 0.66, 0.74), sunset, warm);
        float foliage = smoothstep(.015, .13, base.g - base.r) * smoothstep(-.11, .02, base.g - base.b);
        vec3 foliageFill = foliage * (1.0 - warm) * vec3(.012, .040, .003);
        vec3 horizonLight = horizon * warm * vec3(0.22, 0.048, 0.015);
        vec3 balanced = dusk + mix(vec3(.061, .047, .057), vec3(.065, .028, .092), warm) + foliageFill + horizonLight;

        float lampHousing = 1.0 - smoothstep(1.02, 1.42, edge);
        vec3 originalLamp = color * mix(vec3(0.40, 0.52, 0.78), sunset, warm) + vec3(.065, .028, .092) + horizonLight;
        color = mix(balanced, originalLamp, lampHousing);
    }
    if (beacon) {
        float heartbeat = 0.915 + 0.048 * sin(TIME * 3.4) + 0.026 * sin(TIME * 8.6);
        float wick = exp(-4.0 * dot(local * vec2(1.6, 1.0), local * vec2(1.6, 1.0)));
        color = mix(color, base * vec3(1.14, 1.04, 0.90), glass);
        color += vec3(0.54, 0.345, 0.102) * (wick + 0.58 * exp(-radius * 0.82)) * heartbeat;
        // The flag and the bridge cheek beneath the lantern pick up the warm bounce.
        vec2 pool = (local - vec2(-1.25, 2.9)) * vec2(0.49, 0.82);
        color += vec3(0.092, 0.054, 0.019) * exp(-dot(pool,pool)) * heartbeat;
    }
    COLOR = vec4(color, 1.0);
}
