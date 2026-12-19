#version 450
layout(location=0) in vec4 diffuse;
layout(location=1) in vec4 tex;
layout(location=2) in float depth;
layout(location=3) in vec3 specular;
layout(location=4) flat in vec4 flatColor;
layout(location=5) flat in vec3 flatSpec;
layout(location=6) in vec3 viewNormal;
layout(location=7) in vec3 viewPosition;
layout(location=8) in vec3 worldNormal;
layout(location=9) in vec3 worldFromEye;
layout(location=10) in vec3 viewReflection;
layout(location=11) in vec3 worldReflection;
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
layout(set=2,binding=8) uniform samplerCube cube0;
layout(set=2,binding=9) uniform samplerCube cube1;
layout(set=2,binding=10) uniform samplerCube cube2;
layout(set=2,binding=11) uniform samplerCube cube3;
layout(set=2,binding=12) uniform samplerCube cube4;
layout(set=2,binding=13) uniform samplerCube cube5;
layout(set=2,binding=14) uniform samplerCube cube6;
layout(set=2,binding=15) uniform samplerCube cube7;
vec2 offset=vec2(0);
vec3 safeNormalize(vec3 v) { float l=length(v); return l>1e-20?v/l:vec3(0); }
// Stage x.w holds the coordinate set in bit 0 and the texgen mode above it: 1 sphere map, 2 + CubeMode cube map.
vec3 cubeDirection(int generator) {
    int mode=generator-2;
    bool cameraSpace=(mode&4)!=0;
    // The vectors come from the vertex shader, interpolated like D3D7 texture coordinates.
    if((mode&3)==2) return cameraSpace?viewNormal:worldNormal;
    if((mode&3)==3) return cameraSpace?viewPosition:worldFromEye;
    return cameraSpace?viewReflection:worldReflection;
}
void applyLayer(int i,sampler2D t,samplerCube c) {
    Stage s=stage[i];
    int mode=int(abs(s.y.w));
    if(mode==0) return;
    int coords=int(s.x.w);
    int generator=coords>>1;
    vec4 v;
    if(generator>=2) v=texture(c,cubeDirection(generator),params.w);
    else if(generator==1) {
        v=texture(t,vec2(viewNormal.x*0.5+0.5,-viewNormal.y*0.5+0.5),params.w);
    } else {
        vec3 p=vec3((coords&1)==0?tex.xy:tex.zw,1);
        v=texture(t,vec2(dot(p,s.x.xyz),dot(p,s.y.xyz))+offset,params.w);
    }
    offset=vec2(0);
    if(mode==6) {offset=mat2(s.bump.xy,s.bump.zw)*(2*v.rg-1); return;}
    if(mode==1) result.rgb=mix(result.rgb,v.rgb,v.a);
    if(mode==2) result.rgb*=v.rgb;
    if(mode==3) result.rgb=min(result.rgb+v.rgb,vec3(1));
    // D3DTOP_DOTPRODUCT3: both colours as signed vectors, the saturated dot product in every colour channel.
    if(mode==4) result.rgb=vec3(clamp(4*dot(v.rgb-0.5,result.rgb-0.5),0,1));
    if(mode==5) result.rgb=min(result.rgb*v.rgb*2,vec3(1));
    if(s.y.w>0) result.a*=v.a;
}
void main() {
    bool flatShading=(int(params.z)&4)!=0;
    result=flatShading?flatColor:diffuse;
    applyLayer(0,tex0,cube0);applyLayer(1,tex1,cube1);applyLayer(2,tex2,cube2);applyLayer(3,tex3,cube3);
    applyLayer(4,tex4,cube4);applyLayer(5,tex5,cube5);applyLayer(6,tex6,cube6);applyLayer(7,tex7,cube7);
    if(result.a<=params.y) discard;
    result.rgb=clamp(result.rgb+(flatShading?flatSpec:specular),0,1);
    if(fog.w>=0) {
        float d=params.x-fog.w;
        float visibility=abs(d)>1e-10?clamp((params.x-depth)/d,0,1):float(depth<params.x);
        result.rgb=mix(fog.rgb,result.rgb,visibility);
    }
}
