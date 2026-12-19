// Clean lit look for everything in the world: vertex colours (sRGB) lit by the sun and sky.
// Vertex alpha below 0.5 marks parts that glow at night (lit windows, lamps).
shader_type spatial;
render_mode cull_back, diffuse_lambert_wrap, specular_schlick_ggx;

uniform vec3 tint : source_color = vec3(1.0);
uniform float night = 0.0;

void fragment() {
	vec3 c = COLOR.rgb; // vertex colours arrive in linear space
	ALBEDO = c * tint;
	ROUGHNESS = 0.88;
	SPECULAR = 0.25;
	if (COLOR.a < 0.5) EMISSION = mix(c * 0.0, vec3(1.0, 0.78, 0.42) * 1.6, night);
}
