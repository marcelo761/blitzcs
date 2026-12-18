#version 450
layout(set=1,binding=0,std140) uniform Rect {vec4 dst,src,color,bounds;};
layout(location=0) out vec2 uv;
layout(location=1) out vec4 tint;
layout(location=2) out vec4 clampUV;
void main() {
    vec2 c=vec2(gl_VertexIndex&1,(gl_VertexIndex>>1)&1);
    // Blits disable depth. The viewport clear uses the far plane to reset it.
    gl_Position=vec4((dst.xy+c*dst.zw)*vec2(2,-2)+vec2(-1,1),1,1);
    uv=src.xy+c*src.zw;
    tint=color; clampUV=bounds;
}
