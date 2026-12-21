#version 450
// IMAGES and CUBES must match maxImages and maxCubes in gpu.cpp.
#define IMAGES 16384
#define CUBES 1024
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
layout(location=12) flat in uint record;
layout(location=0) out vec4 result;
struct Stage {vec4 x,y,bump;};
struct Material {vec4 fog,params; Stage stage[8];};
layout(set=0,binding=1,std430) readonly buffer Materials {Material materials[];};
// textures[i] packs stage i's 2D image index (low 16 bits) and cube map index (high 16 bits);
// samplers packs each stage's clamp mode in 2 bits.
layout(push_constant) uniform Draw {uint record,samplers,stageCount,vertexFlags; uvec4 textures[2];} draw;
layout(set=1,binding=0) uniform texture2D images[IMAGES];
layout(set=1,binding=1) uniform textureCube cubes[CUBES];
layout(set=1,binding=2) uniform sampler samplers[4];
#define M materials[record]
// The clamp mode picks one of four immutable samplers. Each branch names its sampler with a constant: indexing
// the sampler array with a variable reads the wrong sampler on some drivers (AMD on Windows samples point-filtered).
vec4 sample2D(uint image,uint mode,vec2 uv,float bias) {
    if(bias!=0.0) {
        if(mode==0u) return texture(sampler2D(images[image],samplers[0]),uv,bias);
        if(mode==1u) return texture(sampler2D(images[image],samplers[1]),uv,bias);
        if(mode==2u) return texture(sampler2D(images[image],samplers[2]),uv,bias);
        return texture(sampler2D(images[image],samplers[3]),uv,bias);
    }
    if(mode==0u) return texture(sampler2D(images[image],samplers[0]),uv);
    if(mode==1u) return texture(sampler2D(images[image],samplers[1]),uv);
    if(mode==2u) return texture(sampler2D(images[image],samplers[2]),uv);
    return texture(sampler2D(images[image],samplers[3]),uv);
}
vec4 sampleCube(uint cube,uint mode,vec3 direction,float bias) {
    if(bias!=0.0) {
        if(mode==0u) return texture(samplerCube(cubes[cube],samplers[0]),direction,bias);
        if(mode==1u) return texture(samplerCube(cubes[cube],samplers[1]),direction,bias);
        if(mode==2u) return texture(samplerCube(cubes[cube],samplers[2]),direction,bias);
        return texture(samplerCube(cubes[cube],samplers[3]),direction,bias);
    }
    if(mode==0u) return texture(samplerCube(cubes[cube],samplers[0]),direction);
    if(mode==1u) return texture(samplerCube(cubes[cube],samplers[1]),direction);
    if(mode==2u) return texture(samplerCube(cubes[cube],samplers[2]),direction);
    return texture(samplerCube(cubes[cube],samplers[3]),direction);
}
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
void applyLayer(int i,float bias) {
    Stage s=M.stage[i];
    int rawMode=int(s.y.w);
    bool alphaOnly=rawMode>=10;
    int mode=alphaOnly?rawMode-10:abs(rawMode);
    if(mode==0) return;
    uint packed=draw.textures[i>>2][i&3];
    uint image=packed&0xffffu,cube=packed>>16,clampMode=(draw.samplers>>(2*i))&3u;
    int coords=int(s.x.w);
    int generator=coords>>1;
    vec4 v;
    if(generator>=2) v=sampleCube(cube,clampMode,cubeDirection(generator),bias);
    else if(generator==1) {
        v=sample2D(image,clampMode,vec2(viewNormal.x*0.5+0.5,-viewNormal.y*0.5+0.5),bias);
    } else {
        vec3 p=vec3((coords&1)==0?tex.xy:tex.zw,1);
        v=sample2D(image,clampMode,vec2(dot(p,s.x.xyz),dot(p,s.y.xyz))+offset,bias);
    }
    offset=vec2(0);
    if(alphaOnly) v.rgb=vec3(1);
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
    vec4 fog=M.fog,params=M.params;
    int fx=int(params.z);
    bool flatShading=(fx&4)!=0;
    result=flatShading?flatColor:diffuse;
    for(int i=0;i<int(draw.stageCount);i++) applyLayer(i,params.w);
    if(result.a<=params.y) discard;
    result.rgb=clamp(result.rgb+(flatShading?flatSpec:specular),0,1);
    // Bit 16 (0x10000) flags active fog so negative FogStart values work identically to D3D11.
    if((fx&0x10000)!=0) {
        float d=params.x-fog.w;
        float visibility=abs(d)>1e-20?clamp((params.x-depth)/d,0,1):float(depth<params.x);
        result.rgb=mix(fog.rgb,result.rgb,visibility);
    }
}
