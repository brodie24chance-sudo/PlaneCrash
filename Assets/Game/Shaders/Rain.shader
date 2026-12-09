// Rain streaks and snowflakes: quads scattered through a box that wraps round the camera, all animated here.
Shader "PlaneCrash/Rain"
{
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent+10" "RenderPipeline" = "UniversalPipeline" }
        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off
        Cull Off
        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            float3 _Box;          // size of the wrapped box
            float4 _Fall;         // x speed, y streak length, z width, w sway
            float4 _Wind;         // x, z drift
            float4 _Tint;         // rgb light, a strength
            float _Round;         // 1 for flakes

            struct Attributes { float4 pos : POSITION; float2 corner : TEXCOORD1; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 corner : TEXCOORD0; float fade : TEXCOORD1; };

            Varyings vert(Attributes v)
            {
                float3 cam = _WorldSpaceCameraPos;
                float3 b = v.pos.xyz;
                float3 drift = float3(_Wind.x, -_Fall.x, _Wind.y) * _Time.y;
                float3 p = b * _Box + drift;
                p = cam + (frac((p - cam) / _Box + 0.5) - 0.5) * _Box;
                p.x += sin(_Time.y * 1.3 + b.y * 40.0) * _Fall.w;
                float3 view = normalize(p - cam);
                float3 axis = _Round > 0.5 ? float3(0, 1, 0) : normalize(float3(-_Wind.x, _Fall.x, -_Wind.y));
                float3 side = normalize(cross(view, axis));
                float3 pos = p + side * (v.corner.x - 0.5) * _Fall.z + axis * v.corner.y * _Fall.y;
                Varyings o;
                o.positionCS = TransformWorldToHClip(pos);
                o.corner = v.corner;
                float d = distance(p, cam);
                o.fade = smoothstep(1.2, 5.0, d) * (1.0 - smoothstep(_Box.x * 0.35, _Box.x * 0.5, d));
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float a = _Round > 0.5 ? saturate(1.0 - length(i.corner - 0.5) * 2.0) : (1.0 - abs(i.corner.x - 0.5) * 2.0) * (1.0 - i.corner.y * 0.7);
                return half4(_Tint.rgb, a * _Tint.a * i.fade);
            }
            ENDHLSL
        }
    }
}
