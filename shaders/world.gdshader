// Clean lit look for everything in the world: vertex colours (sRGB) lit by the sun and sky.
// Vertex alpha below 0.5 marks parts that glow at night (lit windows, lamps).
// The weather and the seasons: snow settles on upward faces, rain darkens and shines, leaves turn in autumn
// and the grass dulls in winter.
shader_type spatial;
render_mode cull_back, diffuse_lambert_wrap, specular_schlick_ggx;

uniform vec3 tint : source_color = vec3(1.0);
uniform float night = 0.0;
uniform float snow = 0.0;     // 0..1 lying snow
uniform float wet = 0.0;      // 0..1 rain falling
uniform float autumn = 0.0;   // 0..1 how far the leaves have turned
uniform float winter = 0.0;   // 0..1 midwinter

varying vec3 world_n;

void vertex() {
	world_n = normalize((MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz);
}

void fragment() {
	vec3 c = COLOR.rgb; // vertex colours arrive in linear space
	float up = clamp(world_n.y, 0.0, 1.0);
	// greens: leaves (not flat) turn orange and brown; flat grass yellows a little; everything green dulls in winter
	float green = clamp((c.g - max(c.r, c.b)) * 8.0, 0.0, 1.0);
	float leafy = 1.0 - smoothstep(0.6, 0.8, up);   // hillsides stay green; foliage has steep faces
	vec3 turned = vec3(c.g * 1.25, c.g * 0.62, c.b * 0.4);
	c = mix(c, turned, green * autumn * (0.75 * leafy + 0.18));
	float lum = dot(c, vec3(0.3, 0.59, 0.11));
	c = mix(c, vec3(lum) * vec3(1.05, 1.0, 0.92), green * winter * 0.35);
	// rain: darker, a touch glossier
	c *= 1.0 - 0.18 * wet;
	// snow lies on anything facing up, thinner on dark roads (they're gritted and driven on)
	// roads and tarmac: dark, colourless surfaces (works whether the colours arrive linear or not)
	float sat = max(max(c.r, c.g), c.b) - min(min(c.r, c.g), c.b);
	float dark = (1.0 - smoothstep(0.035, 0.07, sat)) * (1.0 - smoothstep(0.4, 0.5, lum));
	float lying = snow * smoothstep(0.55, 0.85, up) * (1.0 - 0.85 * dark);
	c = mix(c, vec3(0.86, 0.89, 0.94), lying * 0.92);
	ALBEDO = c * tint;
	ROUGHNESS = mix(0.88, 0.45, wet * up);
	SPECULAR = 0.25 + 0.25 * wet;
	if (COLOR.a < 0.5) EMISSION = mix(c * 0.0, vec3(1.0, 0.78, 0.42) * 1.6, night);
}
