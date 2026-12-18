// Cars and signal heads: parts with vertex alpha 1 take the per-instance colour (custom data).
shader_type spatial;
render_mode unshaded, cull_back;

uniform vec3 sun_dir = vec3(-0.45, 0.8, -0.35);
uniform vec3 tint : source_color = vec3(1.0);
varying vec3 wnormal;
varying vec4 inst;

void vertex() {
	wnormal = (MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz;
	inst = INSTANCE_CUSTOM;
}

void fragment() {
	float d = max(dot(normalize(wnormal), normalize(sun_dir)), 0.0);
	float band = d > 0.8 ? 1.0 : d > 0.5 ? 0.86 : d > 0.2 ? 0.72 : 0.6;
	vec3 base = COLOR.a > 0.95 ? inst.rgb * COLOR.rgb : COLOR.rgb;
	ALBEDO = pow(base * band * tint, vec3(2.2));
}
