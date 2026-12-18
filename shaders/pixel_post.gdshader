// Pixel post-process on the low-resolution 3D view: a 1-pixel outline where brightness
// jumps, then every pixel snapped to the fixed modern palette.
shader_type canvas_item;

uniform vec3 palette[192];
uniform int palette_size = 0;
uniform float outline = 0.28;
uniform bool use_palette = true;

float lum(vec3 c) { return dot(c, vec3(0.299, 0.587, 0.114)); }

void fragment() {
	vec2 px = TEXTURE_PIXEL_SIZE;
	vec3 c = texture(TEXTURE, UV).rgb;
	float l = lum(c);
	float e = max(l - lum(texture(TEXTURE, UV + vec2(0.0, -px.y)).rgb), l - lum(texture(TEXTURE, UV + vec2(-px.x, 0.0)).rgb));
	if (e < -0.09) c *= 1.0 - outline;
	if (use_palette && palette_size > 0) {
		float best = 1e9; vec3 bc = c;
		for (int i = 0; i < palette_size; i++) {
			vec3 d = c - palette[i];
			float dd = dot(d, d * vec3(0.9, 1.2, 0.7));
			if (dd < best) { best = dd; bc = palette[i]; }
		}
		c = bc;
	}
	COLOR = vec4(c, 1.0);
}
