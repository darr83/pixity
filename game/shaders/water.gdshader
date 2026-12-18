shader_type spatial;
render_mode unshaded;

uniform vec3 deep : source_color = vec3(0.23, 0.5, 0.8);
uniform vec3 light : source_color = vec3(0.43, 0.7, 0.92);
uniform vec3 tint : source_color = vec3(1.0);
varying vec3 wpos;

void vertex() { wpos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz; }

float hash(vec2 p) { return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453); }

void fragment() {
	vec2 cell = floor(wpos.xz / 2.0);
	float t = floor(TIME * 1.5);
	float s = hash(cell + vec2(t * 0.37, t * 0.11));
	vec3 c = s > 0.985 ? light : deep;
	ALBEDO = pow(c * tint, vec3(2.2));
}
