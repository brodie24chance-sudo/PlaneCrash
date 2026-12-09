// A late-afternoon sky: deep blue overhead, warm haze at the horizon, a blazing sun
// and two layers of drifting cloud lit from the sun's side.
Shader "PlaneCrash/Sky"
{
    SubShader
    {
        Tags { "Queue" = "Background" "RenderType" = "Background" "PreviewType" = "Skybox" "RenderPipeline" = "UniversalPipeline" }
        Cull Off
        ZWrite Off

        Pass
        {
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            float3 _SunDirection;
            float4 _ZenithColor, _HorizonColor, _SunColor;
            float3 _MoonDirection;
            float _Cover, _Storm, _Night, _Lightning;

            struct Varyings { float4 positionCS : SV_POSITION; float3 dir : TEXCOORD0; };

            Varyings vert(float4 positionOS : POSITION)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(positionOS.xyz);
                o.dir = positionOS.xyz;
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

            float Fbm(float2 p, int octaves)
            {
                float sum = 0, amp = 0.5;
                for (int i = 0; i < octaves; i++)
                {
                    sum += Noise(p) * amp;
                    p = float2(p.x * 1.62 - p.y * 1.21, p.x * 1.21 + p.y * 1.62) + 11.3;
                    amp *= 0.52;
                }
                return sum;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float3 d = normalize(i.dir);
                float up = d.y;
                float toSun = saturate(dot(d, _SunDirection));

                float3 sky = lerp(_HorizonColor.rgb, _ZenithColor.rgb, pow(saturate(up), 0.48));
                // the haze warms and brightens towards the sun
                float haze = pow(1.0 - saturate(abs(up)), 5.0);
                sky += _SunColor.rgb * (haze * pow(toSun, 3.0) * 0.55 + pow(toSun, 14.0) * 0.22);

                float cover = 0;
                if (up > 0.0)
                {
                    // heaped cloud
                    float2 uv = d.xz / (up + 0.11) * 1.35 + _Time.y * float2(0.006, 0.0025);
                    float body = Fbm(uv, 6);
                    cover = smoothstep(0.50 - _Cover * 0.34, 0.72 - _Cover * 0.20, body) * saturate(up * 9.0);
                    float towardsSun = Fbm(uv + normalize(_SunDirection.xz + 0.0001) * 0.17, 5);
                    float lit = saturate(0.55 + (body - towardsSun) * 3.2);
                    float3 cloud = lerp(_HorizonColor.rgb * 0.62 + float3(0.05, 0.06, 0.09), float3(1.05, 0.99, 0.94) + _SunColor.rgb * 0.2, lit);
                    cloud *= lerp(1.0, 0.05, _Night);
                    cloud += float3(0.5, 0.58, 0.8) * _Night * 0.05 * lit;
                    cloud = lerp(cloud, cloud * 0.30 + 0.02, _Storm);
                    cloud += _SunColor.rgb * pow(toSun, 9.0) * (1.0 - cover) * 2.2 * (1.0 - _Cover);       // silver linings
                    cloud += float3(0.8, 0.85, 1.0) * _Lightning * (0.4 + body);
                    // thin high streaks
                    float2 high = d.xz / (up + 0.2) * float2(0.8, 3.1) + 7.0;
                    float wisp = smoothstep(0.52, 0.85, Fbm(high, 5)) * saturate(up * 5.0) * 0.45 * (1.0 - _Cover);
                    sky = lerp(sky, lerp(float3(0.95, 0.95, 0.98), _HorizonColor.rgb * 1.2, _Night), wisp);
                    cloud = lerp(cloud, sky, saturate(1.0 - up * 5.0));                    // lost in the distance
                    sky = lerp(sky, cloud, cover);
                }
                else sky = lerp(_HorizonColor.rgb, _HorizonColor.rgb * 0.45, saturate(-up * 4.0));

                // stars and the moon, only where the clouds leave the sky open
                if (_Night > 0.01 && up > 0.0)
                {
                    float3 g = floor(d * 240.0);
                    float h = frac(sin(dot(g, float3(12.9898, 78.233, 37.719))) * 43758.5453);
                    float3 centre = (g + 0.5) / 240.0;
                    float near = 1.0 - smoothstep(0.0, 0.0034, length(d - normalize(centre)));
                    float twinkle = 0.7 + 0.3 * sin(_Time.y * (2.0 + h * 5.0) + h * 40.0);
                    sky += float3(0.85, 0.9, 1.0) * step(0.9965, h) * near * twinkle * 2.6 * _Night * saturate(up * 5.0) * (1.0 - cover);
                    float m = dot(d, _MoonDirection);
                    sky += float3(0.82, 0.88, 1.0) * (smoothstep(0.99965, 0.99985, m) * 5.0 + pow(saturate(m), 60.0) * 0.12) * _Night * (1.0 - cover * 0.9) * (1.0 - _Cover * 0.7);
                }
                sky += float3(0.8, 0.85, 1.0) * _Lightning * 0.25 * saturate(up + 0.3);
                float disc = smoothstep(0.99975, 0.99990, toSun) * 22.0 + pow(max(toSun, 0.0), 900.0) * 2.0;
                sky += _SunColor.rgb * disc * (1.0 - cover * 0.93) * (1.0 - _Cover) * step(0.0, up);
                return half4(sky, 1);
            }
            ENDHLSL
        }
    }
}
