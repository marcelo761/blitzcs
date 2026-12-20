#version 450
// One rectangle per draw, entirely in push constants.
layout(push_constant) uniform Rect {vec4 dst,src,color,bounds; uint image;} rect;
layout(location=0) out vec2 uv;
layout(location=1) out vec4 tint;
layout(location=2) out vec4 clampUV;
void main() {
    vec2 c=vec2(gl_VertexIndex&1,(gl_VertexIndex>>1)&1);
    // Blits disable depth. The viewport clear uses the far plane to reset it.
    gl_Position=vec4((rect.dst.xy+c*rect.dst.zw)*vec2(2,-2)+vec2(-1,1),1,1);
    uv=rect.src.xy+c*rect.src.zw;
    tint=rect.color; clampUV=rect.bounds;
}
