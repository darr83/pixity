// The countryside: grass with patches of light and dark, crops in rows, woodland floor, sand and rock.
// Vertex alpha says how much of a crop field a point is (1 grass, 0 crops).
shader_type spatial;
render_mode cull_back, diffuse_lambert_wrap, specular_schlick_ggx;

#include "res://shaders/detail.gdshaderinc"

uniform vec3 tint : source_color = vec3(1.0);
uniform float snow = 0.0;
uniform float wet = 0.0;
uniform float autumn = 0.0;
uniform float winter = 0.0;

varying vec3 world_n;
varying vec3 wpos;

void vertex() {
	world_n = normalize((MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz);
	wpos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

void fragment() {
	vec3 c = to_srgb(COLOR.rgb);   // vertex colours arrive in linear light; the mixing below is done by eye
	float crop = 1.0 - COLOR.a;
	float px = max(length(dFdx(wpos)), length(dFdy(wpos)));
	vec2 p = wpos.xz;
	float green = clamp((c.g - max(c.r, c.b)) * 8.0, 0.0, 1.0);

	// broad patches of lusher and drier grass, then tufts, then blades
	float broad = fbm(p * 0.013), mid = vnoise(p * 0.11), tuft = vnoise(p * 0.9), blade = vnoise(p * 5.0);
	vec3 lush = c * vec3(0.84, 0.95, 0.86), dry = c * vec3(1.06, 1.02, 0.92);
	c = mix(c, mix(lush, dry, smoothstep(0.3, 0.7, broad)), green * (1.0 - crop));
	c *= 0.93 + 0.12 * mid + 0.12 * (tuft - 0.5) * visible_at(px, 1.6) + 0.14 * (blade - 0.5) * visible_at(px, 0.35);

	// daisies and buttercups here and there in the grass
	vec2 cell = floor(p * 1.1);
	float h = hash21(cell);
	vec2 at = vec2(hash21(cell + 3.7), hash21(cell + 9.1)) * 0.6 + 0.2;
	float dot_ = 1.0 - smoothstep(0.05, 0.10, distance(fract(p * 1.1), at));
	float meadow = smoothstep(0.55, 0.7, vnoise(p * 0.05 + 11.0));
	c = mix(c, h > 0.75 ? vec3(0.96, 0.95, 0.88) : vec3(0.95, 0.83, 0.25), dot_ * step(0.45, h) * meadow * green * (1.0 - crop) * visible_at(px, 0.5) * (1.0 - max(autumn, winter)));

	// crops stand in rows, with tramlines where the tractor drives
	float rows = sin(p.x * 3.6 + p.y * 1.5);
	c *= 1.0 + crop * (0.10 * rows * visible_at(px, 1.6) - 0.10 * step(0.94, fract((p.x * 0.92 + p.y * 0.38) / 18.0)) * visible_at(px, 2.5));

	c = mix(c, vec3(c.g * 1.05, c.g * 0.92, c.b * 0.7), green * autumn * 0.22);
	c = mix(c, vec3(dot(c, vec3(0.3, 0.59, 0.11))) * vec3(1.05, 1.0, 0.92), green * winter * 0.35);
	c *= 1.0 - 0.14 * wet;
	float up = clamp(world_n.y, 0.0, 1.0);
	c = mix(c, vec3(0.93, 0.95, 0.98), snow * smoothstep(0.55, 0.85, up) * (0.86 + 0.14 * tuft));
	ALBEDO = to_linear(c) * tint;
	ROUGHNESS = mix(0.95, 0.6, wet * 0.6);
	SPECULAR = 0.12;
}
