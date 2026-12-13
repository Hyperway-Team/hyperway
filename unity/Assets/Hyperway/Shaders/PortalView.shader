Shader "Hyperway/PortalView"
{
    Properties {
        _PortalTexture ("Entrance view", 2D) = "black" {}
        [HideInInspector] _BundleA ("First strand direction", Vector) = (1,0,0,0)
        [HideInInspector] _BundleB ("Second strand direction", Vector) = (0,1,0,0)
        [HideInInspector] _BoxSize ("Crossing size in metres", Vector) = (1,1,1,0)
        [HideInInspector] _StrandMix ("Strand visibility and reflected scene colour", Vector) = (1,1,1,0)
        [HideInInspector] _FaceCull ("Face culling", Float) = 0
        [HideInInspector] _CrossedVolume ("History volume", Float) = 0
        [HideInInspector] _FacePX ("World face PX", 2D) = "black" {}
        [HideInInspector] _FaceNX ("World face NX", 2D) = "black" {}
        [HideInInspector] _FacePY ("World face PY", 2D) = "black" {}
        [HideInInspector] _FaceNY ("World face NY", 2D) = "black" {}
        [HideInInspector] _FacePZ ("World face PZ", 2D) = "black" {}
        [HideInInspector] _FaceNZ ("World face NZ", 2D) = "black" {}
        [HideInInspector] _CutGrade ("Local road elevation", Float) = -10000
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Opaque" }
        Pass
        {
            Cull [_FaceCull]
            Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "HistoryBeam.hlsl"
            float _CrossedVolume, _CutGrade;
            TEXTURE2D(_PortalTexture);
            SAMPLER(sampler_PortalTexture);
            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 obj:TEXCOORD0; };
            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.obj=input.positionOS.xyz;
                return output;
            }
            float3 _BoxSize, _BundleA, _BundleB, _BeamOrigin, _SliceHalf;
            float4 _StrandMix;
            TEXTURE2D(_FacePX);
            TEXTURE2D(_FaceNX);
            TEXTURE2D(_FacePY);
            TEXTURE2D(_FaceNY);
            TEXTURE2D(_FacePZ);
            TEXTURE2D(_FaceNZ);

            half3 FaceColour(int axis, float sign, float2 uv)
            {
                if (axis == 0)
                    return sign > 0 ? SAMPLE_TEXTURE2D(_FacePX, sampler_PortalTexture, uv).rgb
                                    : SAMPLE_TEXTURE2D(_FaceNX, sampler_PortalTexture, uv).rgb;
                if (axis == 1)
                    return sign > 0 ? SAMPLE_TEXTURE2D(_FacePY, sampler_PortalTexture, uv).rgb
                                    : SAMPLE_TEXTURE2D(_FaceNY, sampler_PortalTexture, uv).rgb;
                return sign > 0 ? SAMPLE_TEXTURE2D(_FacePZ, sampler_PortalTexture, uv).rgb
                                : SAMPLE_TEXTURE2D(_FaceNZ, sampler_PortalTexture, uv).rgb;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float2 uv = GetNormalizedScreenSpaceUV(input.positionCS);
                if (_CrossedVolume < .5)
                    return half4(SAMPLE_TEXTURE2D(_PortalTexture, sampler_PortalTexture, uv).rgb, 1);
                half4 scene = half4(0, 0, 0, 1);
                if(_CrossedVolume>.5) {
                    float3 eye = TransformWorldToObject(_WorldSpaceCameraPos) * _BoxSize;
                    float3 delta = input.obj * _BoxSize - eye;
                    float limit = max(length(delta), .0001);
                    float3 ray = delta / limit;
                    float3 safeDir = lerp(-1.0, 1.0, step(0.0, ray)) * max(abs(ray), .00001);
                    float3 nearT = min((-.5 * _BoxSize - eye) / safeDir,
                                       (.5 * _BoxSize - eye) / safeDir);
                    float entry = max(nearT.x, max(nearT.y, nearT.z));
                    float3 at = entry > 0 ? eye + ray * entry : input.obj * _BoxSize;
                    float3 local = at / _BoxSize;
                    float3 edges = abs(local);
                    int axis = edges.x >= edges.y && edges.x >= edges.z ? 0 : edges.y >= edges.z ? 1 : 2;
                    float side = local[axis] >= 0 ? 1 : -1;
                    float2 faceUV = .5 + (axis == 0 ? float2(side * local.z, local.y)
                        : axis == 1 ? float2(local.x, side * local.z) : float2(-side * local.x, local.y));
                    if (entry <= 0)
                        faceUV.x = 1 - faceUV.x;
                    scene.rgb = FaceColour(axis, side, saturate(faceUV));
                    if (_CutGrade > -.5 * _BoxSize.y)
                    {
                        float depth = _CutGrade - at.y;
                        float grain = .5 + .5 * sin(depth * 3.2 + .36 * sin(at.x*.15+at.z*.14));
                        float3 soil = lerp(float3(.105,.083,.054), float3(.21,.163,.098), grain);
                        scene.rgb = lerp(scene.rgb, soil, smoothstep(-.025,.045,depth));
                    }
                    float3 sourceA, sourceB;
                    float veilA, veilB;
                    float3 beam = _StrandMix.x * HistoryBeam(eye, ray, _BeamOrigin, _SliceHalf, _BundleA, limit, 1.0, sourceA, veilA)
                                + _StrandMix.y * HistoryBeam(eye, ray, _BeamOrigin, _SliceHalf, _BundleB, limit, 1.0, sourceB, veilB);
                    // Local scene light joins the common beam colour gradually inside the aperture.
                    float2 inset = min(faceUV, 1.0 - faceUV);
                    float tintWeight = .54 * _StrandMix.z * smoothstep(0.0, .15, min(inset.x, inset.y));
                    float2 tap = float2(.009, .012);
                    float3 nearby = .5 * (FaceColour(axis, side, saturate(faceUV + tap))
                                        + FaceColour(axis, side, saturate(faceUV - tap)));
                    float luminance = dot(nearby, float3(.2126,.7152,.0722));
                    float3 tint = clamp((nearby + .12) / (luminance + .12), .50, 1.65);
                    if (_StrandMix.z < .5) beam = dot(beam, float3(.2126,.7152,.0722)).xxx;
                    beam *= lerp(1.0, tint * (.86 + .42 * sqrt(saturate(luminance))), tintWeight);
                    // Forward scattering follows each bundle. Sample the world immediately
                    // behind the filaments so its depth cues survive even where both overlap.
                    float veil = 1.0 - (1.0 - _StrandMix.x * veilA) * (1.0 - _StrandMix.y * veilB);
                    float2 blurUV = min(float2(.008,.008), 2.6 * fwidth(faceUV));
                    float3 diffuse = .25 * (FaceColour(axis, side, saturate(faceUV + float2(blurUV.x, 0)))
                                         + FaceColour(axis, side, saturate(faceUV - float2(blurUV.x, 0)))
                                         + FaceColour(axis, side, saturate(faceUV + float2(0, blurUV.y)))
                                         + FaceColour(axis, side, saturate(faceUV - float2(0, blurUV.y))));
                    scene.rgb = lerp(scene.rgb, lerp(diffuse, nearby, .32), veil);
                    scene.rgb += (1.0 - saturate(scene.rgb)) * beam * BeamTransmission(entry > 0 ? entry : limit);
                }
                return scene;
            }
            ENDHLSL
        }
    }
}
