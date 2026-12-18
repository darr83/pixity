// Flat "toon" lighting for everything in the world: vertex colours, 4 light bands,
// a day/night tint. Output is snapped to the palette by the pixel post shader.
shader_type spatial;
render_mode unshaded, cull_back;

uniform vec3 sun_dir = vec3(-0.45, 0.8, -0.35);
uniform vec3 tint : source_color = vec3(1.0);
uniform float night = 0.0;
varying vec3 wnormal;
varying vec3 wpos;

void vertex() {
	wnormal = (MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz;
	wpos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

void fragment() {
	float d = max(dot(normalize(wnormal), normalize(sun_dir)), 0.0);
	float band = d > 0.8 ? 1.0 : d > 0.5 ? 0.86 : d > 0.2 ? 0.72 : 0.6;
	vec3 c = COLOR.rgb * band * tint;
	// lit windows glow at night (alpha < 0.5 marks emissive pixels)
	if (COLOR.a < 0.5) c = mix(c, vec3(1.0, 0.85, 0.5), night);
	ALBEDO = pow(c, vec3(2.2));
}
