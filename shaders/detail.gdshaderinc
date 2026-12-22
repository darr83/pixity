// Shared helpers: colour space, cheap noise and patterns that fade out before they would shimmer.

vec3 to_linear(vec3 c) { return pow(max(c, vec3(0.0)), vec3(2.2)); }
vec3 to_srgb(vec3 c) { return pow(max(c, vec3(0.0)), vec3(1.0 / 2.2)); }

// Vertex colours as they were written (sRGB): the Compatibility renderer hands them over in linear light, the others don't.
vec3 vertex_srgb(vec3 c) {
#if CURRENT_RENDERER == RENDERER_COMPATIBILITY
	return to_srgb(c);
#else
	return c;
#endif
}

// Past the edge of the map the countryside carries on and fades into the haze.
uniform float land_size = 0.0;
uniform vec3 haze : source_color = vec3(0.8);
float beyond(vec2 p) {
	vec2 d = max(max(-p, p - vec2(land_size)), vec2(0.0));
	return land_size <= 0.0 ? 0.0 : smoothstep(20.0, 430.0, length(d));
}

float hash21(vec2 p) {
	p = fract(p * vec2(123.34, 456.21));
	p += dot(p, p + 45.32);
	return fract(p.x * p.y);
}

float vnoise(vec2 p) {
	vec2 i = floor(p), f = fract(p);
	f = f * f * (3.0 - 2.0 * f);
	return mix(mix(hash21(i), hash21(i + vec2(1.0, 0.0)), f.x), mix(hash21(i + vec2(0.0, 1.0)), hash21(i + vec2(1.0, 1.0)), f.x), f.y);
}

float fbm(vec2 p) { return vnoise(p) * 0.55 + vnoise(p * 2.13 + 7.7) * 0.3 + vnoise(p * 4.31 + 3.1) * 0.15; }

// 1 while a pattern of this size (metres) covers enough pixels to draw cleanly, 0 when it would shimmer
float visible_at(float pixel, float size) { return 1.0 - smoothstep(size * 0.18, size * 0.5, pixel); }

// Is this vertex alpha the given role? (Alpha is stored in 8 bits.)
bool role(float a, float want) { return abs(a - want) < 0.015; }
