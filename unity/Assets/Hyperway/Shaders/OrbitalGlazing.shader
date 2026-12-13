Shader "Hyperway/OrbitalGlazing"
{
    Properties {
        _ShowEarth("Earth through glass",Float)=1
        _EarthCentre("Planet position",Vector)=(0,0,0,0)
        _EarthRadius("Planet radius",Float)=1
        _Axis0("Axis0",Vector)=(0,0,0,0)
        _U0("U0",Vector)=(0,0,0,0)
        _V0("V0",Vector)=(0,0,0,0)
        _Axis1("Axis1",Vector)=(0,0,0,0)
        _U1("U1",Vector)=(0,0,0,0)
        _V1("V1",Vector)=(0,0,0,0)
        _Axis2("Axis2",Vector)=(0,0,0,0)
        _U2("U2",Vector)=(0,0,0,0)
        _V2("V2",Vector)=(0,0,0,0)
        _Axis3("Axis3",Vector)=(0,0,0,0)
        _U3("U3",Vector)=(0,0,0,0)
        _V3("V3",Vector)=(0,0,0,0)
        _Axis4("Axis4",Vector)=(0,0,0,0)
        _U4("U4",Vector)=(0,0,0,0)
        _V4("V4",Vector)=(0,0,0,0)
        _Axis5("Axis5",Vector)=(0,0,0,0)
        _U5("U5",Vector)=(0,0,0,0)
        _V5("V5",Vector)=(0,0,0,0)

        _Face0("Earth face 0",2D)="black" {}
        _Face1("Earth face 1",2D)="black" {}
        _Face2("Earth face 2",2D)="black" {}
        _Face3("Earth face 3",2D)="black" {}
        _Face4("Earth face 4",2D)="black" {}
        _Face5("Earth face 5",2D)="black" {}
    }
    SubShader { Tags {"RenderPipeline"="UniversalPipeline" "RenderType"="Opaque"}
        Pass { Cull Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            float _ShowEarth; float3 _WorldOrigin; float3 _EarthCentre; float _EarthRadius;
            float3 _Axis0,_U0,_V0; TEXTURE2D(_Face0);
            float3 _Axis1,_U1,_V1; TEXTURE2D(_Face1);
            float3 _Axis2,_U2,_V2; TEXTURE2D(_Face2);
            float3 _Axis3,_U3,_V3; TEXTURE2D(_Face3);
            float3 _Axis4,_U4,_V4; TEXTURE2D(_Face4);
            float3 _Axis5,_U5,_V5; TEXTURE2D(_Face5);
            SAMPLER(sampler_Face0);
            struct Pixel {float4 pos:SV_POSITION;float3 world:TEXCOORD0;float3 norm:TEXCOORD1;};
            Pixel Vert(float3 v:POSITION,float3 n:NORMAL) {Pixel p;p.world=TransformObjectToWorld(v);p.norm=TransformObjectToWorldNormal(n);p.pos=TransformWorldToHClip(p.world);return p;}
            half4 Frag(Pixel p):SV_Target {
                float3 ray=normalize(p.world-_WorldSpaceCameraPos),to=_EarthCentre+_WorldOrigin-_WorldSpaceCameraPos;
                float depth=dot(to,ray),impact=length(to-depth*ray);
                float altitude=(impact-_EarthRadius)/_EarthRadius;
                float rim=exp(-abs(altitude)*110);
                float3 color=float3(.001,.006,.015);
                if(depth>0 && altitude<0){
                    float3 n=normalize(ray*(depth-sqrt(max(0,_EarthRadius*_EarthRadius-impact*impact)))-to);
                    float best=-2;float2 uv;float alignment;
                    alignment=dot(n,_Axis0); if(alignment>best){best=alignment;uv=.5+.5*float2(dot(n,_U0),dot(n,_V0))/max(.01,alignment);color=SAMPLE_TEXTURE2D_LOD(_Face0,sampler_Face0,saturate(uv),1).rgb;}
                    alignment=dot(n,_Axis1); if(alignment>best){best=alignment;uv=.5+.5*float2(dot(n,_U1),dot(n,_V1))/max(.01,alignment);color=SAMPLE_TEXTURE2D_LOD(_Face1,sampler_Face0,saturate(uv),1).rgb;}
                    alignment=dot(n,_Axis2); if(alignment>best){best=alignment;uv=.5+.5*float2(dot(n,_U2),dot(n,_V2))/max(.01,alignment);color=SAMPLE_TEXTURE2D_LOD(_Face2,sampler_Face0,saturate(uv),1).rgb;}
                    alignment=dot(n,_Axis3); if(alignment>best){best=alignment;uv=.5+.5*float2(dot(n,_U3),dot(n,_V3))/max(.01,alignment);color=SAMPLE_TEXTURE2D_LOD(_Face3,sampler_Face0,saturate(uv),1).rgb;}
                    alignment=dot(n,_Axis4); if(alignment>best){best=alignment;uv=.5+.5*float2(dot(n,_U4),dot(n,_V4))/max(.01,alignment);color=SAMPLE_TEXTURE2D_LOD(_Face4,sampler_Face0,saturate(uv),1).rgb;}
                    alignment=dot(n,_Axis5); if(alignment>best){best=alignment;uv=.5+.5*float2(dot(n,_U5),dot(n,_V5))/max(.01,alignment);color=SAMPLE_TEXTURE2D_LOD(_Face5,sampler_Face0,saturate(uv),1).rgb;}
                    color=lerp(color,float3(.20,.47,.82),.36*exp(altitude*15));
                }
                float fresnel=pow(1-abs(dot(normalize(p.norm),ray)),4);
                color+=float3(.13,.46,.91)*rim*step(0,depth)+float3(.025,.054,.07)*(.18+fresnel);
                return half4(lerp(float3(.016,.027,.033),color,_ShowEarth),1);
            }
            ENDHLSL
        }
    }
}
