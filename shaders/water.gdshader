// River and lake: a calm blue with soft moving ripples and the sun's glint.
shader_type spatial;
render_mode cull_back, specular_schlick_ggx;

uniform vec3 deep : source_color = vec3(0.30, 0.55, 0.72);
uniform vec3 light : source_color = vec3(0.52, 0.74, 0.86);
uniform vec3 tint : source_color = vec3(1.0);
varying vec3 wpos;

void vertex() { wpos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz; }

float wave(vec2 p, float t) {
	return sin(p.x * 0.11 + t * 0.7) * sin(p.y * 0.13 - t * 0.5) + 0.5 * sin((p.x + p.y) * 0.21 + t);
}

void fragment() {
	float w = wave(wpos.xz, TIME);
	vec3 c = mix(deep, light, smoothstep(0.6, 1.4, w) * 0.5);
	ALBEDO = c * tint;
	ROUGHNESS = 0.12;
	SPECULAR = 0.6;
	float e = 0.06;
	NORMAL_MAP = normalize(vec3(0.5 + (wave(wpos.xz + vec2(e, 0.0), TIME) - w) * 0.4, 0.5 + (wave(wpos.xz + vec2(0.0, e), TIME) - w) * 0.4, 1.0));
}
