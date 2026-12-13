Shader "Hyperway/DestinationSky"
{
    Properties { _Site("Place",Float)=0 _CloudOffset("Epoch cloud cover",Float)=0 _SunDir("Direction to sun",Vector)=(0,1,0,0) }
    SubShader {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Background" "RenderType"="Background" }
        Pass {
            Cull Front ZWrite Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            float _Site, _CloudOffset; float3 _SunDir;
            struct Varyings {float4 pos:SV_POSITION; float3 world:TEXCOORD0;};
            Varyings Vert(float3 p:POSITION) { Varyings o;o.world=TransformObjectToWorld(p);o.pos=TransformWorldToHClip(o.world);return o; }
            float hash(float2 p){float3 a=frac(float3(p.xyx)*.1031);a+=dot(a,a.yzx+33.33);return frac((a.x+a.y)*a.z);}
            float noise(float2 p){float2 i=floor(p),f=frac(p);f=f*f*(3-2*f);
                return lerp(lerp(hash(i),hash(i+float2(1,0)),f.x),lerp(hash(i+float2(0,1)),hash(i+1),f.x),f.y);}
            float clouds(float2 p){return .51*noise(p)+.27*noise(p*2.11+31)+.145*noise(p*4.3+7)+.075*noise(p*8.7);}
            half4 Frag(Varyings p):SV_Target {
                float3 d=normalize(p.world-_WorldSpaceCameraPos);
                float h=saturate(d.y),s=saturate(dot(d,_SunDir));
                if(_Site>.5 && _Site<1.5) {
                    float2 sphere=float2(atan2(d.z,d.x),asin(clamp(d.y,-1,1)))*400;
                    float2 cell=floor(sphere);float seed=hash(cell);
                    float star=step(.983,seed)*exp(-20*dot(frac(sphere)-.5,frac(sphere)-.5));
                    float3 night=float3(.0009,.002,.005)+star*lerp(.12,.84,hash(cell+14));
                    return half4(night+float3(1,.90,.69)*(pow(s,1050)*.47+smoothstep(.99997,.999986,s)*3),1);
                }
                bool land=_Site<.5;
                float3 horizon=land?float3(.71,.63,.46):float3(.34,.48,.49);
                float3 zenith=land?float3(.09,.25,.45):float3(.060,.135,.19);
                float3 sky=lerp(horizon,zenith,pow(h,.55));
                float2 uv=d.xz/(h+.12)*1.12+float2(_Time.y*.0015,0);
                float cloud=clouds(uv*float2(.95,1.6));
                float cover=smoothstep(land?.49:.33,land?.74:.69,cloud + _CloudOffset)*smoothstep(0,.11,h);
                float lit=clouds(uv*float2(.95,1.6)+_SunDir.xz*.25)-cloud;
                float3 body=land?lerp(float3(.55,.51,.43),float3(.98,.87,.69),saturate(.68+lit*3)):
                    lerp(float3(.10,.17,.20),float3(.65,.72,.69),saturate(.52+lit*3.8));
                sky=lerp(sky,body,cover*(land?.72:.94));
                sky+=float3(1,.73,.41)*(pow(s,22)*.24+pow(s,380)*.62+smoothstep(.99988,.99996,s)*2.1)*(1-cover*.86);
                return half4(sky,1);
            }
            ENDHLSL
        }
    }
}
