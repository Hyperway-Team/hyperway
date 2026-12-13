Shader "Hyperway/DestinationLandscape"
{
    Properties { _Site ("Place", Float) = 0 _Foliage("Vegetation",Float)=0 }
    SubShader {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" }
        Pass {
            Tags { "LightMode"="UniversalForward" }
            Cull Back
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            float _Site, _Foliage; float4 _RoomOrigin; float4x4 _GateWorldToLocal;
            struct Vertex { float3 position:POSITION; float3 normal:NORMAL; };
            struct Pixel { float4 pos:SV_POSITION; float3 world:TEXCOORD0; float3 local:TEXCOORD1; float3 normal:TEXCOORD2; };
            Pixel Vert(Vertex v) {
                Pixel o; o.world=TransformObjectToWorld(v.position); o.local=(_Site < .5) ? mul(_GateWorldToLocal,float4(o.world,1)).xyz : v.position;
                o.pos=TransformWorldToHClip(o.world); o.normal=TransformObjectToWorldNormal(v.normal); return o;
            }
            float hash(float2 p){ return frac(52.9829*frac(dot(p,float2(.0671106,.00583715)))); }
            float noise(float2 p){
                float2 i=floor(p),f=frac(p); f=f*f*(3-2*f);
                return lerp(lerp(hash(i),hash(i+float2(1,0)),f.x),lerp(hash(i+float2(0,1)),hash(i+1),f.x),f.y);
            }
            half4 Frag(Pixel p):SV_Target {
                float2 x=p.local.xz; float distanceToEye=distance(p.world,_WorldSpaceCameraPos);
                float grain=noise(x*.68)*.32+noise(x*.065)*.43+noise(x*.012)*.25;
                Light sun=GetMainLight(TransformWorldToShadowCoord(p.world));
                float3 n=normalize(p.normal),v=GetWorldSpaceNormalizeViewDir(p.world),albedo;
                if (_Site>.5 && _Site<1.5) {
                    float3 at=p.world-_RoomOrigin.xyz, axis=abs(n);
                    float2 st=axis.y>.8?at.xz:(axis.x>.8?at.zy:at.xy);
                    float2 tile=st/float2(2.4,1.2), edge=abs(frac(tile+.5)-.5);
                    float seam=smoothstep(.008,.030,min(edge.x,edge.y));
                    float3 base=axis.y>.8 && n.y>.5?float3(.13,.15,.17):float3(.37,.41,.43);
                    float inset=step(.80,frac(tile.x))*step(.32,frac(tile.y))*step(frac(tile.y),.52);
                    float stripe=(1-smoothstep(.012,.030,abs(frac(st.y/3.2)-.78)))*step(.12,frac(tile.x))*(1-step(.86,frac(tile.x)));
                    return half4(base*(.40+.53*seam)*(1-.37*inset) + stripe*float3(.51,.62,.63),1);
                }
                float fresnel=0,glint=0;
                if(_Site<.5) {
                    float3 earth=lerp(float3(.145,.13,.073),float3(.39,.32,.16),grain);
                    float road=1-smoothstep(6.8,9.7,abs(x.x)+1.6*(noise(x*.22)-.5));
                    float2 blocks=x/float2(1.24,.81); blocks.x+=.5*fmod(floor(blocks.y),2);
                    float2 mortar=smoothstep(.018,.075,min(frac(blocks),1-frac(blocks)));
                    float paving=lerp(.72,1,min(mortar.x,mortar.y));
                    albedo=lerp(earth,lerp(float3(.26,.23,.18),float3(.45,.39,.30),grain)*paving,road);
                } else {
                    float swell=sin(dot(x,float2(.23,.13))+_Time.y*.75);
                    float ripple=sin(x.y*1.16-x.x*.45-_Time.y*1.35+2*noise(x*.15));
                    n=normalize(float3(.08*swell,1,.06*ripple+.035*swell));
                    fresnel=pow(1-saturate(dot(n,v)),3);
                    float shoal=noise(x*.047);
                    albedo=lerp(float3(.018,.094,.105),float3(.075,.205,.207),shoal);
                    float crest=smoothstep(.948,.997,.55+.28*swell+.17*ripple)*smoothstep(.43,.76,shoal);
                    albedo+=crest*float3(.18,.25,.24);
                    glint=pow(saturate(dot(n,normalize(v+sun.direction))),68)*.95;
                }
                if (_Foliage > .5) albedo=lerp(float3(.078,.099,.061),float3(.176,.194,.123),grain);
                if (_Foliage > 1.5) albedo=lerp(float3(.072,.049,.032),float3(.17,.122,.075),grain);
                float diffuse=saturate(dot(n,sun.direction))*sun.shadowAttenuation;
                float3 color=albedo*(.38+sun.color*diffuse)+sun.color*glint;
                float3 haze=_Site<.5?float3(.71,.63,.46):float3(.34,.48,.49);
                color=lerp(color,haze,fresnel*.46);
                return half4(lerp(color,haze,1-exp(-distanceToEye*(_Site<.5?.0018:.0030))),1);
            }
            ENDHLSL
        }
    }
}
