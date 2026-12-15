uniform sampler2D relief : filter_nearest, repeat_disable;
uniform vec2 logical_size;
uniform vec2 cast_axis;
uniform float light_border;
uniform float height_bias;

// Compare depths before averaging: filtering the heights themselves produces
// bright fringes at the very places where wood meets water or a wall meets soil.
float shadow(vec2 uv, float h) {
    return smoothstep(1.45, 4.3, texture(relief, uv).r * 255.0 - h);
}
float cast_shadow(vec2 uv, vec2 unit, float h) {
    vec2 arm = unit * 1.4;
    float cast = shadow(uv, h) * 0.28;
    cast += (shadow(uv + arm, h) + shadow(uv - arm, h)
           + shadow(uv + vec2(arm.x,-arm.y), h) + shadow(uv - vec2(arm.x,-arm.y), h)) * 0.18;
    return cast;
}

float sunshine(vec2 point, float cast) {
    // A moving break in the cloud, in world units. Not tied to the viewport.
    float cloud = 0.53 * sin(point.x * .020 + point.y * .003 + .062 * TIME)
        + 0.29 * sin(point.x * .012 - point.y * .021 + .036 * TIME)
        + 0.18 * sin(point.y * .029 - .039 * TIME);
    return (0.39 + 0.61 * smoothstep(-.76,.44,cloud)) * (1.0 - 0.86 * cast);
}
