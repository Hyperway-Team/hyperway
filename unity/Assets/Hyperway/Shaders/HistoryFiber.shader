Shader "Hyperway/HistoryFiber"
{
    Properties
    {
        [HideInInspector] _Distant("Unresolved depth", Float) = 0
        [HideInInspector] _Cull("Cull faces", Float) = 2
        [HideInInspector] _Family("Beam direction", Float) = -1
        [HideInInspector] _SourceBlend("Source blend", Int) = 1
        [HideInInspector] _DestBlend("Destination blend", Int) = 0
        [HideInInspector] _DepthWrite("Write depth", Int) = 1
        [HideInInspector] _Veil("Transmitting surfaces", Int) = 0
        [HideInInspector] _RunHalfLength("Run half-length", Float) = 1000
        [HideInInspector] _CrossPeriod("Distance between recurring crossings", Float) = 0
        [HideInInspector] _Weave("Crossing transmission", Float) = 1
        [HideInInspector] _CrossCenters("Contact centers", Vector) = (0,0,0,0)
        [HideInInspector] _CrossWidths("Contact half widths", Vector) = (0,0,0,0)
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" }
        Pass
        {
            Cull [_Cull]
            ZWrite [_DepthWrite]
            Blend [_SourceBlend] [_DestBlend]
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "HistoryBeam.hlsl"

            float4 _CrossCenters, _CrossWidths;
            float _Distant, _Veil, _Weave, _RunHalfLength, _CrossPeriod;
            float _Family, _LayerSpacing, _LayerOffset;
            float3 _BasisAcross, _BasisUpright, _BasisNormal;
            float3 _StudyOrigin, _StudyPitch, _SliceHalf;
            float3 BeamFrame(float3 world)
            {
                return float3(dot(world, _BasisAcross), dot(world, _BasisUpright), dot(world, _BasisNormal));
            }

            float ExhibitEdge(float3 positionWS)
            {
                float3 v=positionWS-_StudyOrigin;
                float3 p=float3(dot(v,_BasisAcross),dot(v,_BasisUpright),dot(v,_BasisNormal));
                float layer=round(p.z/_StudyPitch.z);
                float2 xy=p.xy/_StudyPitch.xy-frac(layer*.5);
                float2 center=(xy-round(xy))*_StudyPitch.xy;
                float2 offset=(xy-.5-round(xy-.5))*_StudyPitch.xy;
                float z=p.z-layer*_StudyPitch.z;
                float3 boxes=float3(max(abs(center.x)-_SliceHalf.x,abs(center.y)-_SliceHalf.y),
                    max(abs(offset.x)-_SliceHalf.x,abs(center.y)-_SliceHalf.y),
                    max(abs(center.x)-_SliceHalf.x,abs(offset.y)-_SliceHalf.y));
                float edge=max(abs(z)-_SliceHalf.z,min(boxes.x,min(boxes.y,boxes.z)));
                // Original geometry takes over progressively across the tips, in world metres.
                return edge;
            }
            struct In
            {
                float4 p:POSITION; float3 n:NORMAL; float4 col:COLOR;
                float2 uv:TEXCOORD0; float2 ply:TEXCOORD1;
            };
            struct V
            {
                float4 clip:SV_POSITION; float3 p:TEXCOORD0; float3 n:TEXCOORD1;
                float4 col:COLOR; float2 uv:TEXCOORD2; float2 ply:TEXCOORD3;
                float cap:TEXCOORD4;
            };
            V Vert(In i)
            {
                V o;
                o.p=TransformObjectToWorld(i.p.xyz); o.clip=TransformWorldToHClip(o.p);
                o.n=TransformObjectToWorldNormal(i.n); o.col=i.col;
                o.uv=i.uv; o.ply=i.ply; o.cap=abs(i.n.z);
                return o;
            }
            half4 Frag(V i):SV_Target
            {
                if (_Distant>.5) return half4(.0008,.0014,.0020,1);
                float exhibit=0;
                if(_Family>=0 && _StudyPitch.z>0) {
                    float edge=ExhibitEdge(i.p);
                    // A ply on the common outer plane remains visibly transmitting.
                    // Carry its own grain a short distance past that plane into the solid run.
                    exhibit=(1-smoothstep(.20,1.6+1.5*i.ply.x,edge))*_Weave;
                }
                // Feather in metres along individual strands; no screen-space noise.
                float4 phase=i.uv.y-_CrossCenters;
                float4 delta=abs(phase-round(phase/max(.001,_CrossPeriod))*_CrossPeriod);
                // On a common outer plane only one grain owns its coplanar
                // faces. Inner plies of both directions keep their real depth.
                if(i.ply.y<.5 && _Family>=.5)
                {
                    float3 n=normalize(i.n);
                    if(_Family<1.5)
                    {
                        if(delta.x<_CrossWidths.x && abs(dot(n,_BasisNormal))>.9999) discard;
                    }
                    else if(delta.x<_CrossWidths.x)
                    {
                        float layer=round(dot(i.p,_BasisNormal)/max(_LayerSpacing,.001)-_LayerOffset);
                        bool even=frac(layer*.5)<.25;
                        bool meetsAcross=(_Family<2.5)==even;
                        float3 planeNormal=meetsAcross ? _BasisUpright : _BasisAcross;
                        if(abs(dot(n,planeNormal))>.9999) discard;
                    }
                }
                float4 width=_CrossWidths*(.88+.24*i.ply.x);
                float4 contacts=1-smoothstep(width*.56,max(width*1.18,.0001),delta);
                contacts*=step(.001,width);
                float contact=max(max(contacts.x,contacts.y),max(contacts.z,contacts.w))*_Weave;
                float strength=smoothstep(.45,.93,i.ply.x);
                float opacity=1-contact*lerp(.91,.21,strength);
                // Dense strands participate in the solid depth pass inside the joint.
                opacity=lerp(opacity,1,smoothstep(.68,.85,i.ply.x));
                float tip=smoothstep(_RunHalfLength-3.65,_RunHalfLength-.12,abs(i.uv.y)+.72*i.ply.x);
                opacity*=(1-contact*.90*tip)*(1-contact*.88*i.cap);
                // Faces below the crown emerge only in the actual overlap volume.
                if(i.ply.y>.5) opacity=contact*(.075+.22*strength)/(1+.45*i.ply.y);
                float transmitting=i.ply.y<.5 ? lerp(.013,.056,strength) : (.009+.015*strength)/(1+.3*i.ply.y);
                opacity=lerp(opacity,transmitting,exhibit);
                if(_Veil>.5){clip(.998-opacity);clip(opacity-.008);}
                else clip(opacity-.998);

                float3 n=normalize(i.n),v=normalize(_WorldSpaceCameraPos.xyz-i.p);
                float3 l=normalize(float3(-.51,.60,-.62));
                float3 r=reflect(-v,n);
                float broad = pow(saturate(dot(r,normalize(float3(-.43,.43,-.79)))),5.4);
                float narrow = pow(saturate(dot(r,normalize(float3(.72,.36,-.57)))),9.0);
                float polished = i.col.a;
                float grain = .94+.06*sin(i.uv.x*11.2+sin(i.uv.y*.48)*.7);
                float relief = dot(i.col.rgb,float3(.2126,.7152,.0722))*grain*(.31+.99*saturate(dot(n,l)));
                float glancing = pow(1-saturate(dot(n,v)),3);
                relief += polished*(.58*broad+.41*narrow+.035+.07*glancing);
                relief += contact*(.027+.095*polished)*(1+.3*i.ply.y);
                // A low neutral level defines the silhouette. Both the broad reflection
                // and the narrow continuous emission receive the same destination light.
                float3 darkStructure = float3(.0016,.0020,.0026) + relief*.051;
                if (_Family >= 0 && _StudyPitch.z > 0 && i.cap < .5)
                {
                    float3 centre = BeamFrame(TransformObjectToWorld(float3(0,0,0)));
                    float3 relativeEye = BeamFrame(_WorldSpaceCameraPos.xyz) - centre;
                    float3 ray = normalize(BeamFrame(i.p - _WorldSpaceCameraPos.xyz));
                    float3 axis = _Family < .5 ? float3(1,0,0)
                                : _Family < 1.5 ? float3(0,1,0) : float3(0,0,1);
                    float3 sourceLight;
                    float veil;
                    float3 emission = HistoryBeam(relativeEye, ray, centre, _SliceHalf, axis, 100000.0, exhibit, sourceLight, veil);
                    float sourcePeak = max(sourceLight.r,max(sourceLight.g,sourceLight.b));
                    float3 reflection = sourceLight / (.22 + sourcePeak);
                    darkStructure += relief*.29*reflection + emission;
                }

                float d=distance(i.p,_WorldSpaceCameraPos.xyz);
                float air=BeamTransmission(d);
                return half4(lerp(float3(.0008,.0014,.0020),darkStructure,air),opacity);
            }
            ENDHLSL
        }
    }
}
