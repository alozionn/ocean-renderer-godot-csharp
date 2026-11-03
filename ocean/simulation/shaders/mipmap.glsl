#[compute]
#version 450

// 2x2 box downsample of one mip level into the next, for a cascade's three outputs in one dispatch.
layout(local_size_x = 8, local_size_y = 8) in;

layout(set = 0, binding = 0, rgba16f) restrict readonly uniform image2D src_displacement;
layout(set = 0, binding = 1, rgba16f) restrict readonly uniform image2D src_slope;
layout(set = 0, binding = 2, rgba16f) restrict readonly uniform image2D src_partials;
layout(set = 0, binding = 3, rgba16f) restrict writeonly uniform image2D dst_displacement;
layout(set = 0, binding = 4, rgba16f) restrict writeonly uniform image2D dst_slope;
layout(set = 0, binding = 5, rgba16f) restrict writeonly uniform image2D dst_partials;

layout(push_constant, std430) uniform Params {
	ivec2 dst_size;
	float pad0;
	float pad1;
} p;

#define BOX(src, s) ((imageLoad(src, s) + imageLoad(src, s + ivec2(1, 0)) + imageLoad(src, s + ivec2(0, 1)) + imageLoad(src, s + ivec2(1, 1))) * 0.25)

void main() {
	ivec2 id = ivec2(gl_GlobalInvocationID.xy);
	if (any(greaterThanEqual(id, p.dst_size))) return;
	ivec2 s = id * 2;
	imageStore(dst_displacement, id, BOX(src_displacement, s));
	imageStore(dst_slope, id, BOX(src_slope, s));
	imageStore(dst_partials, id, BOX(src_partials, s));
}
