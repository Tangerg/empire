shader_type canvas_item;
render_mode blend_premul_alpha;

#include "res://assets/ruins-c01/valley_light.gdshaderinc"

#include "res://assets/ruins-c01/pixel_coverage.gdshaderinc"

uniform sampler2D water_mask : filter_nearest, repeat_disable;
uniform sampler2D river_course : filter_linear, repeat_disable;
uniform sampler2D river_foam : source_color, filter_nearest, repeat_enable;
uniform bool has_course = false;
uniform vec2 mirror_axis;
uniform vec2 plane_origin;
uniform vec2 plane_axis_x;
uniform vec2 plane_axis_y;
uniform vec2 plane_tangent;
uniform vec2 lantern = vec2(-500.,-500.);
uniform bool under_bridge = false;
varying float height;
varying vec2 point;

void vertex() {
    // The terrain draw is partitioned at actors' feet. Reconstruct each cut
    // vertex in the same oblique world, not by guessing its tile or screen row.
    vec2 logical = UV * logical_size;
    vec2 base = plane_origin + vec2(dot(plane_axis_x, logical), dot(plane_axis_y, logical));
    height = base.y - VERTEX.y;
    point = logical + plane_tangent * (VERTEX.x - base.x);
}

float shelter(vec2 uv, float h) {
    return smoothstep(1.5, 15.0, texture(relief, uv).b * 255.0 - h);
}

vec3 pasture(vec3 base, vec2 p, float altitude, float sun, float occlusion) {
    float green = smoothstep(-0.03, 0.06, base.g - base.r)
                * smoothstep(0.02, 0.16, base.g - base.b);
    vec3 mint = vec3(base.r * 0.57, base.g * 0.845, base.b * 0.88 + base.g * 0.31);
    vec3 meadow = vec3(base.r * 0.92, base.g * 0.97, base.b * 0.70 + base.g * 0.07);
    float swath = 0.56 * sin(p.x * 0.038 - p.y * 0.027)
                + 0.25 * sin(p.y * 0.049 + p.x * 0.025) + 0.19 * sin(p.y * 0.093);
    vec3 blades = mix(mint, meadow, smoothstep(-0.50, 0.86, swath + altitude * 0.51 - 0.19));
    vec3 stone = base * vec3(0.99, 0.94, 0.88);
    vec3 earth = mix(stone, blades, green);
    vec3 sky = earth * vec3(0.43, 0.58, 0.82) + vec3(0.022, 0.024, 0.080);
    vec3 gold = earth * vec3(1.11, 1.045, 0.91) + vec3(0.043, 0.024, 0.008);
    return mix(sky, gold, sun) * (1.0 - occlusion * 0.42);
}

// Resolve coverage only along the direction the authored foam travels.
// Cross-stream texels and the pixelated river course stay crisp.
vec3 flowing_foam(vec2 uv) {
    float rows = float(textureSize(river_foam, 0).y);
    float coordinate = uv.y * rows - .5;
    vec2 row = vec2(uv.x, (floor(coordinate) + .5) / rows);
    vec4 a = texture(river_foam, row);
    vec4 b = texture(river_foam, row + vec2(0., 1. / rows));
    return mix(a.rgb * a.a, b.rgb * b.a, fract(coordinate));
}

float reflected_bank_depth(vec2 uv, float h) {
    return smoothstep(1.7, 8.0, texture(relief, uv).g * 255.0 - h);
}

float reflected_bank_coverage(vec2 uv, float h) {
    // Resolve only the surveyed edge of the reflected silhouette. Comparing
    // each depth before mixing keeps rock sticking out of the water from
    // producing a bright in-between height or smearing the authored foamy texels.
    vec2 size = vec2(textureSize(relief, 0));
    vec2 q = uv * size - .5;
    vec2 origin = (floor(q) + .5) / size;
    vec2 dx = vec2(1. / size.x, 0.);
    vec2 dy = vec2(0., 1. / size.y);
    vec2 weight = coverage_weight(q);
    return mix(mix(reflected_bank_depth(origin, h), reflected_bank_depth(origin + dx, h), weight.x),
               mix(reflected_bank_depth(origin + dy, h), reflected_bank_depth(origin + dx + dy, h), weight.x), weight.y);
}

// Sample reflected relief across a small roughness footprint. This only
// diffuses optical shapes, not the real shore, water mask or pixel foam art.
float rough_bank(vec2 uv, vec2 texel, float h) {
    vec2 diagonal = texel * vec2(4.2, 2.9);
    return reflected_bank_coverage(uv, h) * .32
        + (reflected_bank_depth(uv + diagonal, h) + reflected_bank_depth(uv - diagonal, h)) * .17
        + (reflected_bank_depth(uv + vec2(diagonal.x, -diagonal.y), h)
            + reflected_bank_depth(uv - vec2(diagonal.x, -diagonal.y), h)) * .17;
}

vec3 stream(vec3 painted, vec2 p, vec2 mirror, float h, float shallows, float contact, float sun, vec2 course) {
    float t = TIME;
    vec2 screen = vec2(dot(plane_axis_x, p), dot(plane_axis_y, p));
    // The scalar is distance to the river mouth, so +time moves each crest
    // toward the mouth. A same-direction fine ripple rides on larger waves.
    float march = has_course ? course.r * 255.0 : -screen.y / 8.0;
    float ripple = sin(march * 2.7 + t * 2.8 + sin(screen.x * 0.17)) +
                   sin(march * 4.3 + t * 3.2 + screen.x * 0.097);
    float islands = sin(screen.x * 0.23 + screen.y * 0.04 + t * 0.64) + sin(p.x * 0.43 + p.y * 0.27);
    float light = dot(painted, vec3(0.17,0.67,0.16));
    // Compress the source albedo response so bright water does not expose the ground patches below.
    vec3 current = mix(vec3(.052,.146,.200),vec3(.128,.365,.383),smoothstep(.08,.69,light));
    vec2 foam_uv = vec2(screen.x / 61.0 + 0.05 * sin(p.y * .025), march / 5.8 + t * .24);
    vec3 foam = flowing_foam(foam_uv);
    if (under_bridge) {
        return current * vec3(.54, .61, .74) + foam * vec3(.062, .10, .13);
    }
    vec2 warp = ripple * vec2(1.9,2.7) + vec2(islands, -islands);
    vec2 texel = 1. / (logical_size + light_border * 2.0);
    vec2 reflected_position = mirror + warp * texel;
    float bank = rough_bank(reflected_position, texel, h);
    vec3 sky = vec3(0.42,0.73,0.84) + vec3(.31,.15,.05) * smoothstep(-0.3,0.9, sin(p.x * 0.017 - p.y * 0.016));
    vec3 reflected = mix(sky,vec3(.028,.126,.202),bank);
    float reflected_strength = mix(.136, .23, smoothstep(.17, .76, shallows));
    vec3 water = mix(current, reflected * vec3(.86, .85, .82), reflected_strength);
    water = mix(water,vec3(.196,.55,.50),shallows * (.32 + .15 * sun));
    water *= mix(vec3(.61,.74,.82),vec3(1.04,1.02,.96),sun);
    // Only the source PNG supplies the silhouette of the white water.
    // Route phase transports the art while existing elevation/lighting determine intensity.
    vec3 bank_foam = flowing_foam(foam_uv * vec2(1.0, .76) + vec2(.31, .22));
    float bank_gate = clamp(shallows * 1.6 - .45, 0.0, 1.0) * (1.0 - contact);
    // Keep fast local currents and shore-white water; ordinary deep water
    // should not wear the same long white marks as a rock or a fall.
    float active_water = max(smoothstep(.22, .68, shallows), smoothstep(.37, .83, course.g));
    float foam_strength = (.36 + .89 * course.g) * mix(.35, 1., active_water);
    water += (foam * foam_strength + bank_foam * bank_gate * .48) * (.17 + .79 * sun);
    // Preserve open-water exposure when reducing the contrast of reflections.
    float open_water = 1. - smoothstep(.15, .72, shallows);
    water += vec3(.011, .023, .027) * open_water;
    return mix(water,vec3(.035,.124,.161),contact * .76);
}

float water_coverage(vec2 uv) {
    // R is the wet boundary; G and B remain discrete material data. Resolve
    // the wet/dry join without smearing depth, reflection, foam, or the deck.
    vec2 size = vec2(textureSize(water_mask, 0));
    vec2 q = uv * size - .5;
    vec2 p = (floor(q) + .5) / size;
    vec2 dx = vec2(1. / size.x, 0.);
    vec2 dy = vec2(0., 1. / size.y);
    vec2 t = coverage_weight(q);
    return mix(mix(texture(water_mask, p).r, texture(water_mask, p + dx).r, t.x),
               mix(texture(water_mask, p + dy).r, texture(water_mask, p + dx + dy).r, t.x), t.y);
}

void fragment() {
    if (COLOR.a > 0.0) {
        vec3 base = COLOR.rgb / COLOR.a;
        if (under_bridge) {
            vec2 bridge_point = floor(UV / TEXTURE_PIXEL_SIZE * .5);
            vec2 course = has_course ? texture(river_course, bridge_point / logical_size).rg : vec2(0.0);
            COLOR.rgb = stream(base, bridge_point, vec2(0.0), 0., 0., 0., 0., course) * COLOR.a;
        } else {
            vec3 mask = texture(water_mask, UV).rgb;
            vec2 texel = 1.0 / (logical_size + 2.0 * light_border);
            vec2 centre = (point + light_border) * texel;
            float encoded = height + height_bias;
            float cast = cast_shadow(centre + cast_axis * height * texel, texel, encoded);
            vec2 step_uv = texel * 8.0;
            float alcove = shelter(centre + step_uv, encoded) + shelter(centre - step_uv, encoded)
                          + shelter(centre + vec2(step_uv.x,-step_uv.y), encoded)
                          + shelter(centre - vec2(step_uv.x,-step_uv.y), encoded);
            float sun = sunshine(point, cast);
            float wet = water_coverage(UV);
            vec3 dry = mask.r > .5 || mask.b >= .5
                ? base * mix(vec3(.58,.69,.88),vec3(1.08,1.01,.92),sun)
                : pasture(base,point,mask.g,sun,alcove * .25);
            if (wet > 0.) {
                vec2 mirror = centre + mirror_axis * height * texel;
                vec2 course = has_course ? texture(river_course, floor(point) / logical_size).rg : vec2(0.0);
                vec2 contact = mask.r > .5 ? mask.gb : vec2(0.);
                vec3 flowing = stream(base, floor(point), mirror, encoded, contact.x, contact.y, sun, course);
                dry = mix(dry, flowing, wet);
            }
            COLOR.rgb = dry * COLOR.a;
            vec2 lamp = point - lantern;
            float radius2 = dot(lamp,lamp);
            if (radius2 < 2304.) {
                float pulse = .96 + .04 * sin(TIME * 5.1);
                float falloff = 1.0 - smoothstep(0., 47., sqrt(radius2));
                float waterlight = .7 + .32 * sin(floor(point.x + point.y) * 1.23 + TIME * 2.6);
                COLOR.rgb += vec3(1.,.55,.16) * pulse * falloff * falloff
                    * mix(.49,waterlight,wet) * COLOR.a;
            }
        }
    }
}
