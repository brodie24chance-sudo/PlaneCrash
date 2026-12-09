// Smoke and dust lit by the sun and by nearby fires, billowing flames, and hot glows.
// Everything blends premultiplied, so one flame can both shine and blot out what is behind it.
Shader "PlaneCrash/Puff"
{
    Properties
    {
        _Atlas ("Puffs", 2D) = "white" {}
        _Mode ("0 smoke, 1 flame, 2 glow", Float) = 0
        _Glow ("Brightness", Float) = 1
        _Softness ("Soft against surfaces (m)", Float) = 2
        _Aging ("Greying with age", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }
        Pass
        {
            Blend One OneMinusSrcAlpha
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            TEXTURE2D(_Atlas); SAMPLER(sampler_Atlas);
            CBUFFER_START(UnityPerMaterial)
                float _Mode, _Glow, _Softness, _Aging;
            CBUFFER_END
            float4 _FirePos[8];     // position, reach
            float4 _FireColor[8];
            float _FireCount;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normal : NORMAL;
                float4 color : COLOR;
                float4 uv : TEXCOORD0;      // uv, age 0..1, random
                float4 tangent : TANGENT;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float4 color : COLOR;
                float4 uv : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                float3 normalWS : TEXCOORD2;
                float4 tangentWS : TEXCOORD3;
                float2 depthFog : TEXCOORD4;
            };

            Varyings vert(Attributes v)
            {
                Varyings o;
                o.positionWS = TransformObjectToWorld(v.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.color = v.color;
                o.uv = v.uv;
                o.normalWS = TransformObjectToWorldNormal(v.normal);
                o.tangentWS = float4(TransformObjectToWorldDir(v.tangent.xyz), v.tangent.w);
                o.depthFog = float2(-TransformWorldToView(o.positionWS).z, ComputeFogFactor(o.positionCS.z));
                return o;
            }

            float4 Puff(float pick, float2 uv)
            {
                float k = floor(frac(pick) * 16.0);
                float2 cell = float2(fmod(k, 4.0), floor(k / 4.0));
                return SAMPLE_TEXTURE2D(_Atlas, sampler_Atlas, (cell + saturate(uv)) * 0.25);
            }

            // soot, dull red, orange, then yellow-white at the heart
            float3 Heat(float t)
            {
                float3 c = lerp(float3(0.015, 0.004, 0.0), float3(0.50, 0.035, 0.003), saturate(t / 0.30));
                c = lerp(c, float3(2.4, 0.46, 0.025), saturate((t - 0.30) / 0.30));
                return lerp(c, float3(6.0, 2.7, 0.55), saturate((t - 0.62) / 0.38));
            }

            half4 frag(Varyings i) : SV_Target
            {
                float scene = LinearEyeDepth(SampleSceneDepth(i.positionCS.xy / _ScaledScreenParams.xy), _ZBufferParams);
                float soft = saturate((scene - i.depthFog.x) / max(_Softness, 0.01)) * saturate((i.depthFog.x - 1.0) / 6.0);
                if (soft <= 0.0) discard;

                float2 uv = i.uv.xy;
                float age = i.uv.z, pick = i.uv.w;

                if (_Mode > 1.5)
                {
                    float g = saturate(1.0 - length(uv * 2.0 - 1.0));
                    float3 hot = i.color.rgb * _Glow * (g * g * 0.5 + pow(g, 7.0) * 2.0) * i.color.a;
                    return half4(hot * soft * ComputeFogIntensity(i.depthFog.y), 0);
                }

                // a second puff sliding across the first keeps them churning and bends its outline
                float4 churn = Puff(pick * 7.31 + 0.37, uv * 0.78 + 0.11 + float2(frac(pick * 3.1) - 0.5, -0.5) * age * 0.22);
                float4 s = Puff(pick, uv + (churn.bg - 0.5) * (_Mode > 0.5 ? 0.17 : 0.07));

                if (_Mode > 0.5)
                {
                    float density = s.a * (0.42 + churn.b * 1.15);
                    float d = saturate((density - age * age * 0.92) * 2.3);
                    float heat = saturate(d * (1.08 - age * 1.05) + (churn.b - 0.5) * 0.95 * d + (s.b - 0.5) * 0.35);
                    float cover = d * lerp(0.30, 0.92, saturate(age * 1.5)) * i.color.a;
                    float3 shine = Heat(heat) * i.color.rgb * _Glow * d * i.color.a;
                    return half4((shine * ComputeFogIntensity(i.depthFog.y) + float3(0.012, 0.010, 0.009) * cover) * soft, cover * soft);
                }

                float alpha = saturate((s.a - age * 0.14 * (1.0 - churn.b)) * 1.5) * i.color.a * soft;
                if (alpha < 0.002) discard;

                float2 slope = s.rg * 2.0 - 1.0;
                float3 local = float3(slope, sqrt(saturate(1.0 - dot(slope, slope))));
                float3 N = normalize(i.normalWS);
                float3 T = normalize(i.tangentWS.xyz);
                float3 B = cross(N, T) * i.tangentWS.w;
                float3 n = normalize(T * local.x + B * local.y + N * local.z);

                Light sun = GetMainLight();
                float3 view = normalize(_WorldSpaceCameraPos - i.positionWS);
                float wrap = saturate((dot(n, sun.direction) + 0.45) / 1.45);
                float3 light = SampleSH(n) * 0.85 + sun.color * wrap * 0.52;
                light += sun.color * pow(saturate(dot(-view, sun.direction)), 8.0) * (1.0 - s.a * 0.75) * 0.7;
                for (int k = 0; k < (int)_FireCount; k++)
                {
                    float3 to = _FirePos[k].xyz - i.positionWS;
                    float far = length(to);
                    float fall = saturate(1.0 - far / _FirePos[k].w);
                    light += _FireColor[k].rgb * fall * fall * saturate(dot(n, to / max(far, 0.1)) * 0.5 + 0.65);
                }
                float3 albedo = i.color.rgb + (churn.b * 0.8 + 0.4) * age * _Aging;
                float3 colour = albedo * light * (0.66 + s.b * 0.66) * _Glow;
                colour = MixFog(colour, i.depthFog.y);
                return half4(colour * alpha, alpha);
            }
            ENDHLSL
        }
    }
}
