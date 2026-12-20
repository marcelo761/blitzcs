#version 450
// IMAGES must match maxImages in gpu.cpp.
#define IMAGES 16384
layout(push_constant) uniform Rect {vec4 dst,src,color,bounds; uint image;} rect;
layout(set=1,binding=0) uniform texture2D images[IMAGES];
layout(set=1,binding=2) uniform sampler samplers[4];
layout(location=0) in vec2 uv;
layout(location=1) in vec4 tint;
layout(location=2) in vec4 clampUV;
layout(location=0) out vec4 result;
void main(){result=tint*texture(sampler2D(images[rect.image],samplers[3]),clamp(uv,clampUV.xy,clampUV.zw));}
