shader_type spatial;

// Height colour bands, ported from Mushrook's terrain.gdshader. Band edges are in band units; band_scale (metres per
// unit, set by IslandTerrain) maps world height onto them. The underwater bands are muddy sand on purpose: the water's own
// scatter colours them, and the water draws the caustics (ocean.gdshader), only where it actually covers the ground.
uniform float band_scale = 3.0;
uniform float roughness = 0.95;

const vec3 deep_water = vec3(0.35, 0.30, 0.20);
const vec3 water = vec3(0.55, 0.50, 0.35);
const vec3 sand = vec3(0.76, 0.70, 0.50);
const vec3 grass = vec3(0.3, 0.7, 0.2);
const vec3 hill = vec3(0.6, 0.5, 0.3);
const vec3 mountain = vec3(0.5, 0.5, 0.5);
const vec3 mountain_top = vec3(0.9, 0.9, 0.9);

varying vec3 v_world;

vec3 color_from_height(float height) {
	if (height <= -2.0) return deep_water;
	else if (height <= 0.0) return mix(deep_water, water, (height + 2.0) / 2.0);
	else if (height <= 1.0) return mix(water, sand, height);
	else if (height <= 3.0) return mix(sand, grass, (height - 1.0) / 2.0);
	else if (height <= 5.0) return mix(grass, hill, (height - 3.0) / 2.0);
	else if (height <= 8.0) return mix(hill, mountain, (height - 5.0) / 3.0);
	else return mix(mountain, mountain_top, clamp((height - 8.0) / 4.0, 0.0, 1.0));
}

void vertex() {
	v_world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

void fragment() {
	// Mushrook's colours read as display values; decode the land so it keeps its saturation under this scene's sun and
	// ACES. The seabed stays as authored (light sand): decoded it turns dark brown and the shallows read as deep water.
	float h = v_world.y / band_scale;
	vec3 band = color_from_height(h);
	ALBEDO = mix(band, pow(band, vec3(2.2)), smoothstep(0.0, 1.0, h));
	ROUGHNESS = roughness;
}
