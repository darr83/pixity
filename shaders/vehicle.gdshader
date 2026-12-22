// Vehicles, people and props drawn with MultiMeshes. Vertex alpha says which colour a part takes:
// 1 = the instance colour (paint, line colour, clothes), 0.8 = skin, 0.7 = hair, 0.3 = glows at night,
// 0.9 = its own fixed colour. The instance alpha picks a skin tone and hair colour for people;
// an instance alpha of 2 makes the part glow (traffic-light lamps, blue lights).
shader_type spatial;
render_mode cull_back, diffuse_lambert_wrap, specular_schlick_ggx;

#include "res://shaders/detail.gdshaderinc"

uniform vec3 tint : source_color = vec3(1.0);
uniform float night = 0.0;
varying vec4 inst;
varying vec4 vcol;

const vec3 SKINS[5] = vec3[5](vec3(0.96, 0.80, 0.69), vec3(0.89, 0.68, 0.53), vec3(0.76, 0.55, 0.40), vec3(0.55, 0.38, 0.26), vec3(0.36, 0.24, 0.17));
const vec3 HAIRS[6] = vec3[6](vec3(0.16, 0.11, 0.08), vec3(0.30, 0.20, 0.13), vec3(0.55, 0.38, 0.22), vec3(0.85, 0.70, 0.45), vec3(0.62, 0.30, 0.16), vec3(0.75, 0.75, 0.74));

void vertex() { inst = INSTANCE_CUSTOM; vcol = COLOR; }

void fragment() {
	vec3 base = vcol.rgb;
	int k = int(clamp(inst.a, 0.0, 1.0) * 29.99);
	if (vcol.a > 0.95) base = inst.rgb;
	else if (vcol.a > 0.75 && vcol.a < 0.85) base = SKINS[k % 5];
	else if (vcol.a > 0.65 && vcol.a < 0.75) base = HAIRS[(k / 5) % 6];
	bool own = !(vcol.a > 0.65 && vcol.a < 0.85 || vcol.a > 0.95);   // a fixed colour from the model
	vec3 c = to_linear(own ? vertex_srgb(base) : base);
	ALBEDO = c * tint;
	ROUGHNESS = vcol.a > 0.95 ? 0.35 : 0.6;   // paint shines a little
	SPECULAR = 0.45;
	if (vcol.a < 0.5) EMISSION = mix(c * 0.25, c * 2.5, night);
	// instance alpha above 1.5 marks a signal lamp or a beacon: it glows, more so at night
	if (inst.a > 1.5) EMISSION = c * (0.8 + 2.0 * night);
}
