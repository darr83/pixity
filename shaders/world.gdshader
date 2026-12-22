// The clean lit look for everything built: vertex colours lit by the sun and sky, with a little surface
// detail drawn in when the camera is close enough to see it (brick courses, roof tiles, worn tarmac, grass).
// Vertex alpha carries the surface: below 0.5 glows at night (lit windows, lamps), 0.96 brick, 0.85 roof
// tiles or slates, 0.75 glass, anything else plain.
// The weather and the seasons: snow settles on upward faces, rain darkens and shines, leaves turn in autumn
// and the grass dulls in winter.
shader_type spatial;
render_mode cull_back, diffuse_lambert_wrap, specular_schlick_ggx;

#include "res://shaders/detail.gdshaderinc"

uniform vec3 tint : source_color = vec3(1.0);
uniform float night = 0.0;
uniform float snow = 0.0;     // 0..1 lying snow
uniform float wet = 0.0;      // 0..1 rain falling
uniform float autumn = 0.0;   // 0..1 how far the leaves have turned
uniform float winter = 0.0;   // 0..1 midwinter
uniform vec3 sky : source_color = vec3(0.72, 0.84, 0.95);

varying vec3 world_n;
varying vec3 wpos;

void vertex() {
	world_n = normalize((MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz);
	wpos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

void fragment() {
	vec3 c = to_srgb(COLOR.rgb);   // vertex colours arrive in linear light; the mixing below is done by eye
	float a = COLOR.a;
	float up = clamp(world_n.y, 0.0, 1.0);
	float px = max(length(dFdx(wpos)), length(dFdy(wpos)));   // metres covered by one pixel
	float lum = dot(c, vec3(0.3, 0.59, 0.11));

	// greens: leaves (not flat) turn orange and brown; flat grass yellows a little; everything green dulls in winter
	float green = clamp((c.g - max(c.r, c.b)) * 8.0, 0.0, 1.0);
	float leafy = 1.0 - smoothstep(0.6, 0.8, up);
	vec3 turned = vec3(c.g * 1.25, c.g * 0.62, c.b * 0.4);
	c = mix(c, turned, green * autumn * (0.75 * leafy + 0.18));
	c = mix(c, vec3(dot(c, vec3(0.3, 0.59, 0.11))) * vec3(1.05, 1.0, 0.92), green * winter * 0.35);

	// roads and tarmac: dark, colourless and flat
	float sat = max(max(c.r, c.g), c.b) - min(min(c.r, c.g), c.b);
	float dark = (1.0 - smoothstep(0.035, 0.07, sat)) * (1.0 - smoothstep(0.4, 0.5, lum));

	float rough = 0.88, spec = 0.25;
	if (role(a, 0.96) && up < 0.5) {
		// brick: courses with staggered joints, and a slightly different bake for each brick
		vec2 q = vec2(dot(wpos.xz, normalize(vec2(-world_n.z, world_n.x))) / 0.44, wpos.y / 0.15);
		float row = floor(q.y);
		q.x += mod(row, 2.0) * 0.5;
		vec2 cell = vec2(floor(q.x), row), f = fract(q);
		float joint = max(step(f.y, 0.13), step(f.x, 0.045));
		float see = visible_at(px, 0.15);
		c *= 1.0 + (hash21(cell) - 0.5) * 0.22 * see;
		c = mix(c, vec3(0.80, 0.76, 0.69), joint * 0.55 * see);
		c *= 0.97 + 0.05 * vnoise(wpos.xz * 0.7 + wpos.y * 0.5);
	} else if (role(a, 0.85) && up > 0.2) {
		// slates and tiles: overlapping rows, each casting a thin shadow on the one below
		float run = wpos.y / max(0.2, sqrt(max(0.0, 1.0 - up * up)));
		vec2 q = vec2(dot(wpos.xz, normalize(vec2(-world_n.z, world_n.x))) / 0.36, run / 0.3);
		float row = floor(q.y);
		q.x += mod(row, 2.0) * 0.5;
		float f = fract(q.y), see = visible_at(px, 0.3);
		c *= 1.0 + see * ((hash21(vec2(floor(q.x), row)) - 0.5) * 0.18 - 0.28 * (1.0 - smoothstep(0.0, 0.2, f)));
		c *= 0.95 + 0.09 * vnoise(wpos.xz * 0.45);
		rough = 0.7;
	} else if (role(a, 0.75)) {
		// glass picks up the sky, more towards the top of the pane
		c = mix(c, sky, 0.22 * (1.0 - night) * (0.6 + 0.4 * hash21(floor(wpos.xz * 0.5) + floor(wpos.y * 0.36))));
		rough = 0.08; spec = 0.7;
	} else if (up > 0.9) {
		if (green > 0.4) {
			// lawns and verges
			c *= 0.93 + 0.14 * vnoise(wpos.xz * 0.35) + 0.10 * (vnoise(wpos.xz * 3.1) - 0.5) * visible_at(px, 0.5);
		} else if (dark > 0.5) {
			// tarmac: aggregate, patches of wear
			c *= 0.95 + 0.08 * vnoise(wpos.xz * 0.21) + 0.10 * (hash21(floor(wpos.xz * 6.0)) - 0.5) * visible_at(px, 0.24);
			rough = 0.95;
		} else {
			c *= 0.96 + 0.07 * vnoise(wpos.xz * 0.6) + 0.05 * (hash21(floor(wpos.xz * 1.6)) - 0.5) * visible_at(px, 0.7);
		}
	} else if (green > 0.4) {
		// leaves and hedges: dappled
		c *= 0.90 + 0.22 * vnoise(wpos.xz * 1.7 + wpos.y * 1.3);
	}

	// rain: darker, a touch glossier
	c *= 1.0 - 0.14 * wet;
	// snow lies on anything facing up, thinner on dark roads (they're gritted and driven on)
	float lying = snow * smoothstep(0.55, 0.85, up) * (1.0 - 0.85 * dark);
	c = mix(c, vec3(0.93, 0.95, 0.98), lying * 0.92);

	vec3 lin = to_linear(c);
	ALBEDO = lin * tint;
	ROUGHNESS = mix(rough, 0.35, wet * up);
	SPECULAR = spec + 0.25 * wet;
	if (a < 0.5) EMISSION = vec3(1.0, 0.70, 0.34) * 1.5 * night;
}
