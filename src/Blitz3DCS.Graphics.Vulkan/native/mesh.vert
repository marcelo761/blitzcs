#version 450
layout(location=0) in vec3 pos;
layout(location=1) in vec4 color;
layout(location=2) in vec3 normal;
layout(location=3) in vec2 uv;
layout(location=4) in vec2 uv2;
struct Light {vec4 dir,position,color,cone;};
struct Scene {
    mat4 wvp,world,view,normalMatrix;
    vec4 material,ambient,eye,params;
    Light lights[8];
    vec4 condAmbient;
};
// Every draw of a frame writes its record into one buffer; the push constant selects it.
layout(set=0,binding=0,std430) readonly buffer Scenes {Scene scenes[];};
layout(push_constant) uniform Draw {uint record,samplers,stageCount,vertexFlags; uvec4 textures[2];} draw;
#define S scenes[record]
layout(location=0) out vec4 diffuse;
layout(location=1) out vec4 tex;
layout(location=2) out float depth;
layout(location=3) out vec3 specular;
layout(location=4) flat out vec4 flatColor;
layout(location=5) flat out vec3 flatSpec;
// Sphere and cube map texture coordinates (texgen) need camera and world space normals and positions.
layout(location=6) out vec3 viewNormal;
layout(location=7) out vec3 viewPosition;
layout(location=8) out vec3 worldNormal;
layout(location=9) out vec3 worldFromEye;
layout(location=10) out vec3 viewReflection;
layout(location=11) out vec3 worldReflection;
layout(location=12) flat out uint record;
vec3 safeNormalize(vec3 v) { float l=length(v); return l>1e-20?v/l:vec3(0); }
// Fixed-function D3D transforms normals by the inverse transpose: the cofactor matrix, signed by the determinant.
vec3 inverseTransposeNormal(mat3 m,vec3 n) {
    vec3 c0=cross(m[1],m[2]),c1=cross(m[2],m[0]),c2=cross(m[0],m[1]);
    return (n.x*c0+n.y*c1+n.z*c2)*(dot(m[0],c0)<0?-1.0:1.0);
}
void main() {
    record=draw.record+uint(gl_InstanceIndex);
    vec4 params=S.params,eye=S.eye;
    int fx=int(params.x);
    gl_Position=S.wvp*vec4(pos,1);
    depth=(draw.vertexFlags&1u)!=0u?abs((S.view*vec4(pos,1)).z):0.0;
    tex=vec4(uv,uv2);
    diffuse=S.material*vec4((fx&2)!=0?color.rgb:vec3(1),(fx&32)!=0?color.a:1);
    specular=vec3(0);
    // D3D7 texgen runs per vertex on the NORMALIZENORMALS normal. The normal matrix is only meaningful for lit
    // draws; texgen also runs on fullbright ones.
    // The matrices arrive row-major, so column i of mat3(view) is the image of basis vector i.
    if ((draw.vertexFlags&2u)!=0u) {
        mat4 view=S.view,world=S.world;
        viewNormal=safeNormalize(inverseTransposeNormal(mat3(view),normal));
        viewPosition=(view*vec4(pos,1)).xyz;
        worldNormal=safeNormalize(inverseTransposeNormal(mat3(world),normal));
        worldFromEye=(world*vec4(pos,1)).xyz-eye.xyz;
        viewReflection=reflect(safeNormalize(viewPosition),viewNormal);
        worldReflection=reflect(safeNormalize(worldFromEye),worldNormal);
    } else {
        viewNormal=viewPosition=worldNormal=worldFromEye=viewReflection=worldReflection=vec3(0);
    }
    if ((fx&1)==0) {
        vec3 p=(S.world*vec4(pos,1)).xyz,n=safeNormalize(mat3(S.normalMatrix)*normal);
        // FX_CONDLIGHT (16384) lights with point and spot lights over a second ambient (BSPAmbientLight).
        vec3 illumination=(fx&16384)!=0?S.condAmbient.rgb:S.ambient.rgb;
        for(int i=0;i<int(params.z);i++) {
            Light l=S.lights[i];
            int kind=int(l.dir.w);
            if(kind==1 && (fx&16384)!=0) continue;
            vec3 v=kind==1?-l.dir.xyz:l.position.xyz-p;
            float a=kind==1?1.0:l.position.w/max(length(v),1e-10);
            v=safeNormalize(v);
            if(kind==3) {
                vec2 c=cos(l.cone.xy*0.5);
                a*=clamp((dot(-v,safeNormalize(l.dir.xyz))-c.y)/max(c.x-c.y,1e-7),0.0,1.0);
            }
            float ndl=max(dot(n,v),0.0);
            illumination+=l.color.rgb*ndl*a;
            // gxScene: specular colour clamp(shininess,0,1) and power shininess*128, enabled when shininess > 0.
            if(params.y>0 && ndl>0) specular+=vec3(pow(max(dot(n,safeNormalize(v+safeNormalize(eye.xyz-p))),0.0),128.0*params.y)*a*min(params.y,1.0));
        }
        diffuse.rgb=clamp(diffuse.rgb*illumination,vec3(0.0),vec3(1.0));
        // FX_EMISSIVE (32768), the Quake 3 BSP mode: the vertex colour is emitted on top of the lit material.
        if((fx&32768)!=0) diffuse.rgb=clamp(diffuse.rgb+color.rgb,vec3(0.0),vec3(1.0));
        // Clamp specular per vertex to match D3D11 (saturate before interpolation).
        specular=clamp(specular,vec3(0.0),vec3(1.0));
    }
    flatColor=diffuse; flatSpec=specular;
}
