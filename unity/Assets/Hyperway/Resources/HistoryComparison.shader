Shader "Hyperway/HistoryComparison"
{
    Properties
    {
        _Color ("Epoch tint", Color) = (0.19, 0.81, 1, 0.65)
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent" "RenderType"="Transparent" }
        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Offset -1, -1
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes { float3 positionOS : POSITION; float3 normalOS : NORMAL; };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3 normalWS : TEXCOORD1;
            };
            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
            CBUFFER_END

            Varyings Vert(Attributes v)
            {
                Varyings o;
                o.positionWS = TransformObjectToWorld(v.positionOS);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                half3 normal = normalize(i.normalWS);
                half rim = 1 - saturate(abs(dot(normal, GetWorldSpaceNormalizeViewDir(i.positionWS))));
                half light = 0.66h + 0.34h * saturate(dot(normal, normalize(half3(0.3h, 0.8h, -0.5h))));
                return half4(_Color.rgb * light, _Color.a * (0.52h + 0.48h * rim));
            }
            ENDHLSL
        }
    }
}
