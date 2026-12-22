// River and lake: shallow and sandy at the edge, deep blue in the middle, with a lapping line at the
// bank, soft ripples and the sun's glint. The bed's height comes in as a texture.
shader_type spatial;
render_mode cull_back, specular_schlick_ggx;

#include "res://shaders/detail.gdshaderinc"

uniform vec3 deep : source_color = vec3(0.13, 0.33, 0.47);
uniform vec3 mid : source_color = vec3(0.24, 0.50, 0.61);
uniform vec3 shallow : source_color = vec3(0.52, 0.68, 0.64);
uniform vec3 tint : source_color = vec3(1.0);
uniform sampler2D bed : filter_linear, repeat_disable;
uniform float size = 2048.0;
uniform float level = 0.0;
varying vec3 wpos;

void vertex() { wpos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz; }

float wave(vec2 p, float t) {
	return vnoise(p * 0.35 + vec2(t * 0.35, t * 0.22)) + 0.5 * vnoise(p * 0.9 - vec2(t * 0.4, t * 0.3)) + 0.25 * vnoise(p * 2.3 + vec2(t * 0.5, -t * 0.6));
}

void fragment() {
	float depth = level - texture(bed, wpos.xz / size).r;
	float px = max(length(dFdx(wpos)), length(dFdy(wpos)));
	float w = wave(wpos.xz, TIME);
	vec3 c = mix(shallow, mid, smoothstep(0.0, 1.2, depth));
	c = mix(c, deep, smoothstep(1.0, 3.6, depth));
	c *= 0.92 + 0.12 * vnoise(wpos.xz * 0.03 + TIME * 0.02);
	c += vec3(0.10, 0.12, 0.12) * smoothstep(1.15, 1.45, w) * visible_at(px, 3.0);
	// water laps at the bank
	float lap = 0.10 + 0.07 * sin(TIME * 0.9 + vnoise(wpos.xz * 0.2) * 9.0);
	float foam = (1.0 - smoothstep(lap, lap + 0.10, depth)) * smoothstep(0.35, 0.6, vnoise(wpos.xz * 1.4 + TIME * 0.12));
	c = mix(c, vec3(0.90, 0.95, 0.95), foam * 0.7);
	float far = beyond(wpos.xz);
	ALBEDO = c * tint * (1.0 - far);
	EMISSION = haze * far;
	ALPHA = smoothstep(-0.02, 0.45, depth) * 0.35 + 0.62 * smoothstep(0.02, 0.9, depth) + foam * 0.3;
	ROUGHNESS = 0.10;
	SPECULAR = 0.6;
	const float e = 0.4;
	float k = 0.55 * visible_at(px, 4.0);
	NORMAL_MAP = vec3(0.5 + (wave(wpos.xz + vec2(e, 0.0), TIME) - w) * k, 0.5 + (wave(wpos.xz + vec2(0.0, e), TIME) - w) * k, 1.0);
}
