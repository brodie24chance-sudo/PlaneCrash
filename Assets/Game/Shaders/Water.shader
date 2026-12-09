// Lakes and sea: depth-tinted, rippled, reflecting the sky, foaming where it meets the shore.
// UV x is how far each point is under the surface (negative on dry land).
Shader "PlaneCrash/Water"
{
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent-20" "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            float _Cover, _Storm, _Night, _Wet;

            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; float depth : TEXCOORD1; float fog : TEXCOORD2; };

            Varyings vert(Attributes v)
            {
                Varyings o;
                VertexPositionInputs p = GetVertexPositionInputs(v.positionOS.xyz);
                o.positionCS = p.positionCS;
                o.positionWS = p.positionWS;
                o.depth = v.uv.x;
                o.fog = ComputeFogFactor(p.positionCS.z);
                return o;
            }

            float Hash(float2 p)
            {
                float3 q = frac(float3(p.xyx) * 0.1031);
                q += dot(q, q.yzx + 33.33);
                return frac((q.x + q.y) * q.z);
            }

            float Noise(float2 x)
            {
                float2 i = floor(x), f = frac(x);
                f = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(Hash(i), Hash(i + float2(1, 0)), f.x), lerp(Hash(i + float2(0, 1)), Hash(i + float2(1, 1)), f.x), f.y);
            }

            float Swell(float2 q)
            {
                float t = _Time.y;
                return Noise(q * 0.045 + float2(t * 0.35, t * 0.21)) * 1.2 + Noise(q * 0.13 + float2(-t * 0.6, t * 0.4)) * 0.6
                     + Noise(q * 0.41 + float2(t * 0.9, -t * 0.7)) * 0.3 + Noise(q * 1.3 + float2(t * 1.4, t * 1.1)) * 0.12;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float2 p = i.positionWS.xz;
                float3 toEye = _WorldSpaceCameraPos - i.positionWS;
                float dist = length(toEye);
                float calm = lerp(1.0, 2.6, _Storm) * (1.0 + _Cover * 0.4);
                float k = calm * lerp(0.9, 0.12, saturate(dist / 900.0)) * 0.55;
                float e = 0.5;
                float h0 = Swell(p), hx = Swell(p + float2(e, 0)), hz = Swell(p + float2(0, e));
                float3 n = normalize(float3(-(hx - h0) * k / e, 1.0, -(hz - h0) * k / e));

                float depth = i.depth;
                float3 shallow = float3(0.045, 0.19, 0.18), deep = float3(0.006, 0.030, 0.055);
                shallow = lerp(shallow, float3(0.08, 0.16, 0.13), _Cover * 0.4);
                float3 body = lerp(shallow, deep, saturate(depth / 9.0));
                body *= 1.0 - _Cover * 0.2;

                float lap = Noise(p * 0.9 + _Time.y * 0.7);
                float foamShore = 1.0 - smoothstep(0.0, 1.1 + lap * 0.7, depth);
                foamShore *= 0.55 + 0.45 * sin(depth * 6.0 - _Time.y * 1.6 + lap * 5.0);
                float chop = smoothstep(0.70, 0.92, Swell(p * 1.7) * 0.55) * _Storm;
                float foam = saturate(foamShore * 0.9 + chop * 0.6) * step(0.0, depth);

                InputData input = (InputData)0;
                input.positionWS = i.positionWS;
                input.positionCS = i.positionCS;
                input.normalWS = n;
                input.viewDirectionWS = toEye / max(dist, 0.001);
                input.shadowCoord = TransformWorldToShadowCoord(i.positionWS);
                input.fogCoord = i.fog;
                input.bakedGI = SampleSH(n);
                input.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(i.positionCS);
                input.shadowMask = half4(1, 1, 1, 1);

                SurfaceData surface = (SurfaceData)0;
                surface.albedo = body;
                surface.smoothness = 0.93 - _Storm * 0.2;
                surface.specular = 0.04;
                surface.occlusion = 1;
                surface.alpha = 1;
                half4 colour = UniversalFragmentPBR(input, surface);

                // light from the sun and sky caught in the foam
                Light sun = GetMainLight(input.shadowCoord);
                float3 white = (sun.color * saturate(dot(n, sun.direction)) * sun.shadowAttenuation + SampleSH(n)) * 0.9;
                colour.rgb = lerp(colour.rgb, white, foam);

                float alpha = smoothstep(0.0, 0.35, depth) * lerp(0.62, 0.98, saturate(depth / 5.0));
                alpha = max(alpha, foam * 0.92 * step(0.0, depth));
                colour.rgb = MixFog(colour.rgb, i.fog);
                return half4(colour.rgb, alpha);
            }
            ENDHLSL
        }
    }
}
