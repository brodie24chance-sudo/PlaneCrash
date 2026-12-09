// A spinning rotor as the eye sees it: see-through, its colour and strength carried in the vertices.
Shader "PlaneCrash/Blur"
{
    Properties
    {
        _Fade ("Fade", Range(0,1)) = 1
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent+10" }

        Pass
        {
            Name "ForwardUnlit"
            Tags { "LightMode" = "UniversalForward" }
            Cull Off
            ZWrite Off
            Blend SrcAlpha OneMinusSrcAlpha

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float _Fade;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float4 color : COLOR; };
            struct Varyings { float4 positionCS : SV_POSITION; float4 color : TEXCOORD0; float fog : TEXCOORD1; float3 normalWS : TEXCOORD2; float3 positionWS : TEXCOORD3; };

            Varyings vert(Attributes v)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.color = v.color;
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.positionWS = TransformObjectToWorld(v.positionOS.xyz);
                o.fog = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                // seen edge-on the eye looks through more of the sweep, so it reads darker, not thinner
                float facing = abs(dot(normalize(i.normalWS), normalize(GetWorldSpaceViewDir(i.positionWS))));
                float depth = clamp(0.45 / max(facing, 0.01), 1.0, 2.4);
                return half4(MixFog(i.color.rgb, i.fog), saturate(i.color.a * depth) * _Fade);
            }
            ENDHLSL
        }
    }
}
