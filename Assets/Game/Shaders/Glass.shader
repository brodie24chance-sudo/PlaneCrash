// Helicopter glazing: tinted and mirror-like from outside, all but invisible from the seat behind it.
// Takes the same vertex colours as the paintwork: bent glass crazes white, fire leaves it black.
Shader "PlaneCrash/Glass"
{
    Properties
    {
        _BaseColor ("Tint", Color) = (0.05,0.09,0.11,1)
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent" }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Cull Off
            ZWrite Off
            Blend One OneMinusSrcAlpha

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseColor;
                float4 _BackColor;
                float _Metallic;
                float _Smoothness;
                float _Emission;
                float _Panels;
                float _SeeLess;
            CBUFFER_END
            float _SeeInside;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float3 rest : TEXCOORD1;
                float4 color : COLOR;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float4 hurt : TEXCOORD2;
                float fog : TEXCOORD3;
                float3 rest : TEXCOORD4;
            };

            Varyings vert(Attributes v)
            {
                Varyings o;
                VertexPositionInputs p = GetVertexPositionInputs(v.positionOS.xyz);
                o.positionCS = p.positionCS;
                o.positionWS = p.positionWS;
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.hurt = v.color;
                o.fog = ComputeFogFactor(p.positionCS.z);
                o.rest = v.rest;
                return o;
            }

            float Hash(float3 p)
            {
                p = frac(p * 0.3183099 + 0.1);
                p *= 17.0;
                return frac(p.x * p.y * p.z * (p.x + p.y + p.z));
            }

            half4 frag(Varyings i, FRONT_FACE_TYPE face : FRONT_FACE_SEMANTIC) : SV_Target
            {
                bool front = IS_FRONT_VFACE(face, true, false);
                float3 view = GetWorldSpaceNormalizeViewDir(i.positionWS);
                float3 n = normalize(i.normalWS);
                if (dot(n, view) < 0) n = -n;

                Light sun = GetMainLight(TransformWorldToShadowCoord(i.positionWS));
                float edge = pow(1.0 - saturate(dot(n, view)), 5.0);
                float3 mirror = GlossyEnvironmentReflection(reflect(-view, n), 0.04, 1.0);
                float3 glint = sun.color * sun.shadowAttenuation * pow(saturate(dot(n, normalize(view + sun.direction))), 600.0) * 3.0;

                float alpha = front ? lerp(0.34, 0.9, edge) : 0.06;
                float3 colour = _BaseColor.rgb * (0.35 + 0.65 * sun.shadowAttenuation) * alpha;
                if (front) colour += mirror * (0.07 + 0.8 * edge) + glint;

                // crazed where bent, blacked where burnt
                float damage = saturate(i.hurt.x);
                if (damage > 0.04)
                {
                    float3 cell = i.rest * 9.0;
                    float3 id = floor(cell);
                    float near = 8.0, next = 8.0;
                    for (int x = -1; x <= 1; x++)
                        for (int y = -1; y <= 1; y++)
                            for (int z = -1; z <= 1; z++)
                            {
                                float3 c = id + float3(x, y, z);
                                float d = length(c + float3(Hash(c), Hash(c + 7.1), Hash(c + 13.7)) - cell);
                                if (d < near) { next = near; near = d; }
                                else if (d < next) next = d;
                            }
                    float crack = (1.0 - smoothstep(0.0, 0.09, next - near)) * saturate(damage * 3.0);
                    float frost = crack * 0.8 + smoothstep(0.3, 0.9, damage) * 0.45;
                    colour = lerp(colour, float3(0.62, 0.68, 0.70) * (0.3 + 0.7 * sun.shadowAttenuation), saturate(frost));
                    alpha = lerp(alpha, 1.0, saturate(frost));
                }
                float burnt = saturate(max(i.hurt.y * 1.6, i.hurt.w * 0.9));
                colour = lerp(colour, float3(0.015, 0.012, 0.01), burnt);
                alpha = lerp(alpha, 1.0, burnt);

                colour = MixFog(colour, i.fog);
                return half4(colour, alpha);
            }
            ENDHLSL
        }
    }
}
