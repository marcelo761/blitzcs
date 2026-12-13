#version 450
layout(set=2,binding=0) uniform sampler2D image;
layout(location=0) in vec2 uv;
layout(location=1) in vec4 tint;
layout(location=2) in vec4 clampUV;
layout(location=0) out vec4 result;
void main(){result=tint*texture(image,clamp(uv,clampUV.xy,clampUV.zw));}
