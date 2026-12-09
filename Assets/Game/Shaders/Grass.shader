// Tufts of grass standing on the ground near the camera. Each blade is one triangle.
// Vertex colour: the ground colour under it, and in alpha how far up the blade. UV: its own shade, its height.
Shader "PlaneCrash/Grass"
{
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry+1" }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Cull Off

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "GrassTint.hlsl"
            #include "GrassCommon.hlsl"

            TEXTURE2D(_GroundDetail); SAMPLER(sampler_GroundDetail);
            float4 _FirePos[8];     // position, reach
            float4 _FireColor[8];
            float _SnowCover, _Wet;
            float _FireCount;

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float4 color : TEXCOORD2;
                float2 shadeFog : TEXCOORD3;
            };

            Varyings vert(BladeIn v)
            {
                Varyings o;
                o.positionWS = Stand(v);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.normalWS = v.normalOS;
                o.color = v.color;
                o.shadeFog = float2(v.uv.x, ComputeFogFactor(o.positionCS.z));
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float2 p = i.positionWS.xz;
                float2 turned = float2(p.x * 0.8 - p.y * 0.6, p.x * 0.6 + p.y * 0.8);
                float4 mid = SAMPLE_TEXTURE2D(_GroundDetail, sampler_GroundDetail, turned / 53.0);
                float broad = GNoise(p * 0.0071) * 0.65 + GNoise(p * 0.019) * 0.35;

                float up = i.color.a;
                float3 albedo = SRGBToLinear(i.color.rgb) * (1.0 + (mid.a - 0.5) * 0.42 + (broad - 0.5) * 0.34);
                albedo = GrassTint(max(albedo, 0.002), p, 1.0);
                // dark down among the stems, pale at the tips
                albedo *= lerp(0.62, 1.42, up) * (0.82 + i.shadeFog.x * 0.36);
                albedo = lerp(albedo * (1.0 - _Wet * 0.3), float3(0.5, 0.53, 0.58), _SnowCover * 0.85);

                float3 n = normalize(i.normalWS);
                Light sun = GetMainLight(TransformWorldToShadowCoord(i.positionWS));
                float3 view = GetWorldSpaceNormalizeViewDir(i.positionWS);
                float3 light = SampleSH(n) + sun.color * saturate(dot(n, sun.direction)) * sun.shadowAttenuation;
                light += sun.color * pow(saturate(dot(-view, sun.direction)), 4.0) * up * 0.55 * sun.shadowAttenuation;
                for (int k = 0; k < (int)_FireCount; k++)
                {
                    float3 to = _FirePos[k].xyz - i.positionWS;
                    float fall = saturate(1.0 - length(to) / _FirePos[k].w);
                    light += _FireColor[k].rgb * fall * fall;
                }
                return half4(MixFog(albedo * light, i.shadeFog.y), 1);
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            Cull Off
            ZWrite On
            ColorMask R

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "GrassCommon.hlsl"
            float4 vert(BladeIn v) : SV_POSITION { return TransformWorldToHClip(Stand(v)); }
            half frag(float4 positionCS : SV_POSITION) : SV_Target { return positionCS.z; }
            ENDHLSL
        }
    }
}
