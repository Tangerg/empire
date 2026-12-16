shader_type canvas_item;

uniform sampler2D cascade_foam : source_color, filter_linear, repeat_enable;
instance uniform float cascade_length = 24.;
instance uniform vec2 source_phase;

void fragment() {
    // Stable authored water silhouette. Only existing foam texels travel
    // downward inside it, with a comparable world speed for different drops.
    vec2 reading = vec2(UV.x * .72 + source_phase.x * .21,
        UV.y * cascade_length / 23.0 + source_phase.y * .17 - TIME * .44);
    vec4 foam = texture(cascade_foam, reading);
    float ribbon = smoothstep(.3, .85, COLOR.a) * smoothstep(.23, .76, COLOR.b);
    COLOR.rgb *= .96 + foam.rgb * foam.a * ribbon * .22;
}
