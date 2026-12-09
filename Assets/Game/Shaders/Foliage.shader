// Trees, drawn instanced. Vertex colour is bark or leaf colour already shaded for depth in the crown;
// alpha is 1 on leaves. Every tree takes its own shade from where it stands.
Shader "PlaneCrash/Foliage"
{
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Cull Off

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "GrassTint.hlsl"
            #include "FoliageCommon.hlsl"

            float4 _FirePos[8];     // position, reach
            float4 _FireColor[8];
            float _FireCount;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float4 color : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float4 color : TEXCOORD2;
                float2 ownFog : TEXCOORD3;
                float3 local : TEXCOORD4;
            };

            Varyings vert(Attributes v)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(v);
                o.positionWS = TransformObjectToWorld(v.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.color = v.color;
                float3 root = TransformObjectToWorld(float3(0, 0, 0));
                o.ownFog = float2(GHash(floor(root.xz * 3.0)), ComputeFogFactor(o.positionCS.z));
                o.local = v.positionOS.xyz;
                return o;
            }

            float _SnowCover;

            half4 frag(Varyings i) : SV_Target
            {
                float leaf = i.color.a;
                RaggedClip(i.local, i.positionWS, i.normalWS, leaf);
                float3 albedo = SRGBToLinear(i.color.rgb);
                float own = i.ownFog.x;
                // some trees are yellower, some darker
                float3 shade = lerp(float3(0.76, 0.86, 0.86), float3(1.28, 1.10, 0.76), own * own);
                albedo *= lerp(float3(1, 1, 1), shade, leaf);

                // clusters of leaves, fading out before they would shimmer
                float3 p = i.local * 3.2 + own * 17.0;
                float pixel = length(fwidth(i.positionWS));
                float speckle = GNoise(p.xz + p.y * 1.7) * 0.6 + GNoise(p.xy * 2.3 - p.z) * 0.4;
                albedo *= 1.0 + (speckle - 0.5) * lerp(0.5, 1.5, leaf) * saturate(1.3 - pixel * 2.5);
                albedo = lerp(albedo, float3(0.45, 0.48, 0.52), _SnowCover * 0.4 * leaf);

                float3 n = normalize(i.normalWS);
                Light sun = GetMainLight(TransformWorldToShadowCoord(i.positionWS));
                float3 view = GetWorldSpaceNormalizeViewDir(i.positionWS);
                float wrap = saturate((dot(n, sun.direction) + 0.35) / 1.35);
                float3 light = SampleSH(n) + sun.color * wrap * lerp(0.45, 1.0, sun.shadowAttenuation);
                light += sun.color * pow(saturate(dot(-view, sun.direction)), 5.0) * leaf * 0.6 * sun.shadowAttenuation;
                for (int k = 0; k < (int)_FireCount; k++)
                {
                    float3 to = _FirePos[k].xyz - i.positionWS;
                    float fall = saturate(1.0 - length(to) / _FirePos[k].w);
                    light += _FireColor[k].rgb * fall * fall;
                }
                return half4(MixFog(albedo * light, i.ownFog.y), 1);
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            Cull Off
            ZWrite On
            ColorMask 0

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            float3 _LightDirection;
            float3 _LightPosition;

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; UNITY_VERTEX_INPUT_INSTANCE_ID };

            float4 vert(Attributes v) : SV_POSITION
            {
                UNITY_SETUP_INSTANCE_ID(v);
                float3 positionWS = TransformObjectToWorld(v.positionOS.xyz);
                float3 normalWS = TransformObjectToWorldNormal(v.normalOS);
                #if _CASTING_PUNCTUAL_LIGHT_SHADOW
                float3 direction = normalize(_LightPosition - positionWS);
                #else
                float3 direction = _LightDirection;
                #endif
                float4 positionCS = TransformWorldToHClip(ApplyShadowBias(positionWS, normalWS, direction));
                return ApplyShadowClamping(positionCS);
            }

            half4 frag() : SV_Target { return 0; }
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
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "GrassTint.hlsl"
            #include "FoliageCommon.hlsl"
            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float4 color : COLOR; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; float3 normalWS : TEXCOORD1; float4 local : TEXCOORD2; };
            Varyings vert(Attributes v)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(v);
                o.positionWS = TransformObjectToWorld(v.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.local = float4(v.positionOS.xyz, v.color.a);
                return o;
            }
            half frag(Varyings i) : SV_Target
            {
                RaggedClip(i.local.xyz, i.positionWS, i.normalWS, i.local.w);
                return i.positionCS.z;
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }
            Cull Off
            ZWrite On

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "GrassTint.hlsl"
            #include "FoliageCommon.hlsl"
            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float4 color : COLOR; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; float3 normalWS : TEXCOORD1; float4 local : TEXCOORD2; };
            Varyings vert(Attributes v)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(v);
                o.positionWS = TransformObjectToWorld(v.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.local = float4(v.positionOS.xyz, v.color.a);
                return o;
            }
            half4 frag(Varyings i) : SV_Target
            {
                RaggedClip(i.local.xyz, i.positionWS, i.normalWS, i.local.w);
                return half4(normalize(i.normalWS), 0);
            }
            ENDHLSL
        }
    }
}
