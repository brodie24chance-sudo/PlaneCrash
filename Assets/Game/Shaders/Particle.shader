// Round soft puffs for dust, smoke and fire, or hard flecks for debris. No textures needed.
Shader "PlaneCrash/Particle"
{
    Properties
    {
        _SrcBlend ("Source blend", Float) = 5
        _DstBlend ("Destination blend", Float) = 10
        _Soft ("Softness", Float) = 1
        _Lumps ("Lumpiness", Float) = 1
        _Glow ("Glow", Float) = 1
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent" "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            Blend [_SrcBlend] [_DstBlend]
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float _SrcBlend, _DstBlend, _Soft, _Lumps, _Glow;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float4 color : COLOR; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float4 color : COLOR; float2 uv : TEXCOORD0; float fog : TEXCOORD1; float3 world : TEXCOORD2; };

            Varyings vert(Attributes v)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.world = TransformObjectToWorld(v.positionOS.xyz);
                o.color = v.color;
                o.uv = v.uv * 2.0 - 1.0;
                o.fog = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            float Hash(float3 p)
            {
                p = frac(p * 0.3183099 + 0.1);
                p *= 17.0;
                return frac(p.x * p.y * p.z * (p.x + p.y + p.z));
            }

            float Noise(float3 x)
            {
                float3 i = floor(x), f = frac(x);
                f = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(lerp(Hash(i), Hash(i + float3(1,0,0)), f.x), lerp(Hash(i + float3(0,1,0)), Hash(i + float3(1,1,0)), f.x), f.y),
                            lerp(lerp(Hash(i + float3(0,0,1)), Hash(i + float3(1,0,1)), f.x), lerp(Hash(i + float3(0,1,1)), Hash(i + float3(1,1,1)), f.x), f.y), f.z);
            }

            half4 frag(Varyings i) : SV_Target
            {
                float r = length(i.uv);
                float4 c = i.color;
                if (_Soft > 0.5)
                {
                    float lumps = lerp(1.0, Noise(i.world * 0.9) * 1.6 + 0.2, _Lumps);
                    c.a *= saturate((1.0 - r) * 1.7) * saturate(lumps);
                    c.rgb *= lerp(1.0, 0.8 + Noise(i.world * 0.45 + 11.0) * 0.45, _Lumps);
                }
                else if (max(abs(i.uv.x), abs(i.uv.y) * 2.2) > 0.9) discard;
                // additive glows fade out in fog, everything else takes the fog colour
                if (_DstBlend < 5) c.rgb *= ComputeFogIntensity(i.fog);
                else c.rgb = MixFog(c.rgb, i.fog);
                c.rgb *= _Glow;
                return c;
            }
            ENDHLSL
        }
    }
}
