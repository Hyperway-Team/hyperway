Shader "Hyperway/TidalWater"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent" "RenderType"="Transparent" }
        Pass
        {
            Tags { "LightMode"="UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            struct Vertex { float3 pos:POSITION; };
            struct Pixel { float4 clip:SV_POSITION; float3 world:TEXCOORD0; float3 local:TEXCOORD1; };
            Pixel Vert(Vertex v)
            {
                Pixel o;
                o.world=TransformObjectToWorld(v.pos);
                o.clip=TransformWorldToHClip(o.world);
                o.local=v.pos;
                return o;
            }
            half4 Frag(Pixel p):SV_Target
            {
                float2 xy=p.local.xz;
                float time=_Time.y;
                float current=dot(xy,float2(.73,.91));
                float phase=current*2.9-.77*time+.91*sin(.63*xy.x-.43*xy.y);
                float crossWave=3.9*xy.x-1.9*xy.y-.51*time;
                float ripple=cos(phase)*saturate(1-fwidth(phase)/3.14);
                float capillary=cos(crossWave)*saturate(1-fwidth(crossWave)/3.14);
                float3 n=normalize(float3(.065*ripple+.026*capillary,1,.080*ripple-.031*capillary));
                float3 v=GetWorldSpaceNormalizeViewDir(p.world);
                Light sun=GetMainLight(TransformWorldToShadowCoord(p.world));
                float fresnel=.04+.74*pow(1-saturate(abs(dot(n,v))),4);
                float3 estuary=float3(.023,.103,.103);
                float3 sky=float3(.30,.39,.44);
                float highlight=pow(saturate(dot(n,normalize(v+sun.direction))),112);
                float light=sun.shadowAttenuation*sun.distanceAttenuation;
                float3 colour=lerp(estuary*(.52+.52*light),sky,fresnel)+light*highlight*.38*sun.color;
                return half4(colour,.50+.39*fresnel);
            }
            ENDHLSL
        }
    }
}
