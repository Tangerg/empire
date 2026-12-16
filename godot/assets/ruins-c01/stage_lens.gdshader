shader_type canvas_item;
render_mode unshaded, blend_disabled;

// A shallow optical plane behind the units. The order overlay, reticle, speech,
// card rail and all other UI are drawn AFTER this pass at their native resolution.
uniform sampler2D scene_color : hint_screen_texture, filter_linear_mipmap, repeat_disable;
uniform vec2 subjects[16];
uniform int subject_count;
uniform float stage_scale;
uniform vec4 action_frame = vec4(-100000.);

float clear_foot(vec2 pixel, vec2 contact) {
    return smoothstep(15., 31., length((pixel - contact) / stage_scale));
}

void fragment() {
    vec2 uv = SCREEN_UV;
    vec2 q = uv - vec2(.5, .468);
    float slope = abs(q.y + .08 * q.x);
    float behind = smoothstep(.238, .525, slope);
    float side = smoothstep(.335, .555, abs(q.x));
    float defocus = min(1., behind + side * (.23 + .72 * behind));
    // Keep moving silhouettes sharp, even when the player manually drags
    // the camera to the edge or the game focusses a character at the rear.
    float guard = 1.;
    if (defocus > .001) {
        vec2 pixel = uv / SCREEN_PIXEL_SIZE;
        guard = min(clear_foot(pixel, action_frame.xy), clear_foot(pixel, action_frame.zw));
        for (int i = 0; i < 16; ++i) {
            if (i >= subject_count) break;
            vec2 d = abs((pixel - subjects[i]) / stage_scale - vec2(0., -13.));
            guard = min(guard, smoothstep(1., 14., length(max(d - vec2(12., 17.), vec2(0.)))));
        }
    }
    float opening = guard * defocus;
    float aperture = clamp(2.83 + log2(stage_scale / 2.5), .0, 1.35);
    vec3 color = textureLod(scene_color, uv, aperture * opening).rgb;

    // Diffusion belongs to the luminous stone, foam and foliage only.
    // Preserve the black key lines around the characters and the deep pool.
    vec3 diffuser = textureLod(scene_color, uv, 3.65).rgb;
    float sheen = smoothstep(.595,.91,dot(diffuser, vec3(.299,.587,.114)));
    color += sheen * diffuser * vec3(.043,.033,.023) * (1.0 - .62 * color);
    float mist = smoothstep(.685,1.,1. - uv.y) * guard;
    color = mix(color, vec3(.812,.888,.889), mist * .145);
    float vignette = smoothstep(.31,.69,length(q * vec2(.96,1.04)));
    color *= mix(vec3(1.),vec3(.80,.842,.853),vignette * (.62 + .38 * guard));
    COLOR = vec4(color, 1.);
}
