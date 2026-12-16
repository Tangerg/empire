shader_type canvas_item;

#include "res://assets/ruins-c01/valley_light.gdshaderinc"

#include "res://assets/ruins-c01/pixel_coverage.gdshaderinc"

uniform vec2 horizontal_axis;
instance uniform vec4 foot;
instance uniform vec2 source_scale;
varying vec3 location;
varying vec2 planar;
varying float is_actor;
varying vec4 vertex_tint;

void vertex() {
    vertex_tint = COLOR;
    planar = VERTEX * source_scale;
    location = vec3(foot.xy + horizontal_axis * planar.x, foot.z - planar.y);
    is_actor = foot.w;
}

void fragment() {
    vec2 texel = TEXTURE_PIXEL_SIZE;
    vec2 q = UV / texel - .5;
    vec2 p = (floor(q) + .5) * texel;
    vec2 dx = vec2(texel.x, 0.);
    vec2 dy = vec2(0., texel.y);
    COLOR = cutout_coverage(texture(TEXTURE, UV), texture(TEXTURE, p),
        texture(TEXTURE, p + dx), texture(TEXTURE, p + dy), texture(TEXTURE, p + dx + dy),
        coverage_weight(q)) * vertex_tint;
    if (COLOR.a > .02) {
        // Receive the same moving sunlight as the ground. Vertical cut-outs
        // use their true projected footprint; no camera-relative colour wash.
        vec2 texel = 1. / (logical_size + 2. * light_border);
        vec2 shadow_uv = (location.xy + light_border + cast_axis * location.z) * texel;
        float cast = cast_shadow(shadow_uv,texel,location.z + height_bias);
        float sun = sunshine(location.xy,cast);
        float rise = smoothstep(.5,22.,-planar.y);
        vec3 shade = vec3(.55,.674,.858);
        vec3 honey = vec3(1.092,1.027,.95);
        vec3 tinted = COLOR.rgb * mix(shade,honey,sun) * mix(.788,1.025,rise);
        // Key side and reflected stream light stay INSIDE the cut-out. A
        // silhouette never gains a fringe and therefore retains its pick mask.
        vec2 dx = vec2(sign(source_scale.x),0.) * TEXTURE_PIXEL_SIZE;
        vec2 dy = vec2(0.,1.) * TEXTURE_PIXEL_SIZE;
        float cut = 1. - min(texture(TEXTURE,UV-dx).a,texture(TEXTURE,UV-dy).a);
        float strength = cut * smoothstep(.048,.44,dot(COLOR.rgb,vec3(.28,.58,.14)));
        tinted += strength * vec3(.27,.19,.081) * sun * rise;
        float cool = (1.-rise) * (1.-sun);
        tinted += vec3(.018,.045,.066) * cool;
        // Never bury a team silhouette in a tree shadow, or relight the
        // contact ring and shadows composited beneath a character.
        float body = mix(1., .67 * smoothstep(.54,.985,COLOR.a), is_actor);
        COLOR.rgb = mix(COLOR.rgb, tinted, body);
    }
}
