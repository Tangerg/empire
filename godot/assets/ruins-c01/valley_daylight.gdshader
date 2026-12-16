shader_type canvas_item;
render_mode unshaded;

void fragment() {
    vec4 source = texture(TEXTURE, UV);
    vec3 color = source.rgb;
    float land = smoothstep(.105, .245, UV.y);
    float cyan = smoothstep(.004, .075, color.g - color.r)
        * smoothstep(-.030, .048, color.b - color.g);
    float luminance = dot(color, vec3(.2126, .7152, .0722));
    float mids = smoothstep(.10, .29, luminance) * (1.0 - smoothstep(.56, .80, luminance));

    vec3 woodland = color + vec3(.028, .047, -.099);
    color = mix(color, woodland, land * cyan * mids);
    COLOR = vec4(color, source.a);
}
