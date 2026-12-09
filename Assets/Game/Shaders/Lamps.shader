// Glowing lamps drawn as small camera-facing flares that grow a little with distance, so they stay visible from the air.
Shader "PlaneCrash/Lamps"
{
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent+5" "RenderPipeline" = "UniversalPipeline" }
        Blend One One
        ZWrite Off
        Cull Off
        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            float _Glow;           // 0 by day, 1 in the dark
            struct Attributes { float4 pos : POSITION; float4 color : COLOR; float2 corner : TEXCOORD1; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 corner : TEXCOORD0; float3 color : TEXCOORD1; };

            Varyings vert(Attributes v)
            {
                float3 cam = _WorldSpaceCameraPos;
                float d = distance(v.pos.xyz, cam);
                float size = max(0.10, d * 0.0016) * v.color.a;
                float3 right = UNITY_MATRIX_V[0].xyz, up = UNITY_MATRIX_V[1].xyz;
                float3 p = v.pos.xyz + (right * (v.corner.x - 0.5) + up * (v.corner.y - 0.5)) * 2.0 * size;
                Varyings o;
                o.positionCS = TransformWorldToHClip(p);
                o.corner = v.corner;
                float far = 1.0 - smoothstep(1800.0, 4500.0, d);
                o.color = v.color.rgb * (0.04 + _Glow * 1.6) * far;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float r = length(i.corner - 0.5) * 2.0;
                float a = pow(saturate(1.0 - r), 2.2);
                return half4(i.color * a, 1);
            }
            ENDHLSL
        }
    }
}
