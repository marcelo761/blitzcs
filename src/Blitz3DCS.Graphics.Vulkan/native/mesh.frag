#version 450
layout(location=0) in vec4 diffuse;
layout(location=1) in vec4 tex;
layout(location=2) in float depth;
layout(location=3) in vec3 specular;
layout(location=4) flat in vec4 flatColor;
layout(location=5) flat in vec3 flatSpec;
layout(location=0) out vec4 result;
struct Stage {vec4 x,y,bump;};
layout(set=3,binding=0,std140) uniform Material {
    vec4 fog,params;
    Stage stage[8];
};
layout(set=2,binding=0) uniform sampler2D tex0;
layout(set=2,binding=1) uniform sampler2D tex1;
layout(set=2,binding=2) uniform sampler2D tex2;
layout(set=2,binding=3) uniform sampler2D tex3;
layout(set=2,binding=4) uniform sampler2D tex4;
layout(set=2,binding=5) uniform sampler2D tex5;
layout(set=2,binding=6) uniform sampler2D tex6;
layout(set=2,binding=7) uniform sampler2D tex7;
vec2 offset=vec2(0);
void applyLayer(int i,sampler2D t) {
    Stage s=stage[i];
    int mode=int(abs(s.y.w));
    if(mode==0) return;
    vec3 p=vec3(s.x.w==0?tex.xy:tex.zw,1);
    vec4 v=texture(t,vec2(dot(p,s.x.xyz),dot(p,s.y.xyz))+offset,params.w);
    offset=vec2(0);
    if(mode==6) {offset=mat2(s.bump.xy,s.bump.zw)*(2*v.rg-1); return;}
    if(mode==1) result.rgb=mix(result.rgb,v.rgb,v.a);
    if(mode==2) result.rgb*=v.rgb;
    if(mode==3) result.rgb=min(result.rgb+v.rgb,vec3(1));
    if(mode==5) result.rgb=min(result.rgb*v.rgb*2,vec3(1));
    if(s.y.w>0) result.a*=v.a;
}
void main() {
    bool flatShading=(int(params.z)&4)!=0;
    result=flatShading?flatColor:diffuse;
    applyLayer(0,tex0);applyLayer(1,tex1);applyLayer(2,tex2);applyLayer(3,tex3);
    applyLayer(4,tex4);applyLayer(5,tex5);applyLayer(6,tex6);applyLayer(7,tex7);
    if(result.a<=params.y) discard;
    result.rgb=clamp(result.rgb+(flatShading?flatSpec:specular),0,1);
    if(fog.w>=0) {
        float d=params.x-fog.w;
        float visibility=abs(d)>1e-10?clamp((params.x-depth)/d,0,1):float(depth<params.x);
        result.rgb=mix(fog.rgb,result.rgb,visibility);
    }
}
