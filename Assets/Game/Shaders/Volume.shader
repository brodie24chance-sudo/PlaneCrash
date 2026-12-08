// Ray-marched standing fire, streaming fire and fireballs inside a stretched ball. The march stops at whatever
// solid thing is behind, leaves the airframe's rough shape empty, and burns thickest just off the skin,
// so flame wraps round the wreck instead of slicing through it.
Shader "PlaneCrash/Volume"
{
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent+1" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }
        Pass
        {
            Blend One OneMinusSrcAlpha
            ZWrite Off
            ZTest Always
            Cull Front

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            TEXTURE3D(_Noise3D); SAMPLER(sampler_Noise3D);

            // x: kind (0 fire, 1 fireball, 2 stream), y: strength or age, z: seed, w: how many capsules
            float4 _Shape;
            float _Clock;
            float4 _CapA[8];     // xyz, radius
            float4 _CapB[8];

            struct Varyings { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; };

            Varyings vert(float4 positionOS : POSITION)
            {
                Varyings o;
                o.positionWS = TransformObjectToWorld(positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                return o;
            }

            float3 Heat(float t)
            {
                float3 c = lerp(float3(0.0, 0.0, 0.0), float3(0.75, 0.05, 0.003), saturate(t / 0.32));
                c = lerp(c, float3(3.4, 0.72, 0.03), saturate((t - 0.32) / 0.30));
                return lerp(c, float3(8.0, 4.0, 1.0), saturate((t - 0.64) / 0.36));
            }

            float Noise(float3 p, float lod) { return SAMPLE_TEXTURE3D_LOD(_Noise3D, sampler_Noise3D, p, lod).r; }

            half4 frag(Varyings i) : SV_Target
            {
                float3 camera = _WorldSpaceCameraPos;
                float3 dir = normalize(i.positionWS - camera);
                float3 ro = TransformWorldToObject(camera);
                float3 rd = mul((float3x3)GetWorldToObjectMatrix(), dir);

                float a = dot(rd, rd), b = dot(ro, rd), c = dot(ro, ro) - 0.25;
                float h = b * b - a * c;
                if (h <= 0.0) discard;
                h = sqrt(h);
                float t0 = max((-b - h) / a, 0.0), t1 = (-b + h) / a;

                float eye = LinearEyeDepth(SampleSceneDepth(i.positionCS.xy / _ScaledScreenParams.xy), _ZBufferParams);
                t1 = min(t1, eye / max(dot(dir, -UNITY_MATRIX_V[2].xyz), 0.05));
                if (t1 <= t0) discard;

                float kind = _Shape.x, age = _Shape.y, seed = _Shape.z;
                int capsules = (int)_Shape.w;
                float3 centre = TransformObjectToWorld(float3(0, 0, 0));
                float radius = length(mul((float3x3)GetObjectToWorldMatrix(), float3(0.5, 0, 0)));
                float tail = length(mul((float3x3)GetObjectToWorldMatrix(), float3(0, 0, 0.5)));

                const int Steps = 34;
                float ds = (t1 - t0) / Steps;
                float jitter = frac(52.9829189 * frac(dot(i.positionCS.xy + frac(_Time.y * 7.0) * 61.0, float2(0.06711056, 0.00583715))));
                float t = t0 + ds * jitter;

                Light sun = GetMainLight();
                float3 ambient = SampleSH(float3(0, 1, 0));
                float freq = 0.30 / max(radius, 1.0) + 0.035;
                float3 squash = kind < 0.5 ? float3(1.0, 0.55, 1.0) : float3(1.0, 1.0, 1.0);
                float3 scroll = kind < 0.5 ? float3(0.05, -_Clock * 0.55, 0.03) : float3(0.0, -_Clock * 0.08 - age * 0.22, 0.0);

                // blur the noise to suit the stride, or big fireballs turn to grain
                float lod = max(log2(max(ds * freq * 64.0, 1.0)) - 0.4, 0.0);

                float3 colour = 0;
                float through = 1.0;
                for (int s = 0; s < Steps; s++, t += ds)
                {
                    float3 p = camera + dir * t;
                    float3 q = (ro + rd * t) * 2.0;
                    float r = length(q);
                    if (r >= 1.0) continue;

                    float3 local = (p - centre) * squash * freq + seed;
                    float3 drift = scroll;
                    if (kind > 1.5)
                    {
                        // noise laid out along the flame itself and rushing down it toward the tail
                        local = float3(q.x * radius, q.y * radius, q.z * tail * 0.45) * (freq * 1.15) + seed;
                        drift = float3(0.0, 0.0, -_Clock * 2.6);
                    }
                    float big = Noise(local + drift, lod);
                    float fine = Noise(local * 2.3 + drift * 1.6 + (big - 0.5) * float3(0.7, 0.4, -0.6), lod + 0.8);
                    float n = big * 0.6 + fine * 0.4;

                    // how close to the airframe, and nothing at all inside it
                    float skin = 100.0;
                    for (int k = 0; k < capsules; k++)
                    {
                        float3 along = _CapB[k].xyz - _CapA[k].xyz;
                        float3 off = p - _CapA[k].xyz;
                        float u = saturate(dot(off, along) / max(dot(along, along), 1e-4));
                        skin = min(skin, length(off - along * u) - _CapA[k].w);
                    }
                    if (skin < -0.15) continue;
                    float cling = saturate(1.0 - skin / 1.4);

                    float density, temperature = 0;
                    float3 soot;
                    float thick, burn = 0;
                    if (kind < 0.5)
                    {
                        // fire: ragged tongues narrowing upward, sooty where it has cooled
                        float taper = 1.0 + saturate(q.y + 0.2) * 1.1;
                        float edge = 1.0 - length(float3(q.x * taper, q.y, q.z * taper));
                        density = saturate(edge * 1.3 + (n - 0.5) * 4.6 - 0.1 + cling * 0.35) * smoothstep(-0.1, 0.4, edge);
                        temperature = saturate(0.30 + edge * 0.70 - saturate(q.y) * 0.45 + (fine - 0.5) * 1.8 + (big - 0.5) * 1.2 + cling * 0.12) * age;
                        soot = float3(0.012, 0.010, 0.009);
                        thick = density * lerp(9.0, 4.5, temperature) * age;
                        burn = density * 2.6 * age;
                    }
                    else if (kind < 1.5)
                    {
                        // fireball: white hot, breaking up into rolls of fire and then black smoke
                        // bulges and hollows, so it is never a neat ball
                        float lump = Noise(local * 0.45 + 0.31 + drift * 0.5, lod);
                        float edge = 1.0 - r * (1.0 + (lump - 0.42) * 1.5);
                        density = saturate(edge * 2.6 + (n - 0.52) * (4.0 + age * 2.0)) * smoothstep(0.0, 0.28, 1.0 - r) * (1.0 - smoothstep(0.72, 1.0, age));
                        temperature = saturate(1.02 - age * 1.35 + (fine - 0.5) * 1.4 + (big - 0.5) * 1.9 + (lump - 0.5) * 0.8 - r * 0.3);
                        soot = (0.04 + 0.06 * saturate(q.y)) * (ambient * 0.6 + sun.color * 0.4);
                        thick = density * lerp(13.0, 9.0, temperature);
                        burn = density * 2.2;
                    }
                    else
                    {
                        // streaming off a moving piece: hot at the front, whipping and breaking up behind
                        float u = q.z * 0.5 + 0.5;
                        float width = smoothstep(0.0, 0.16, u) * (1.0 - u * 0.68) + 0.001;
                        float rho = length(q.xy + (float2(big, fine) - 0.5) * u * 0.8) / width;
                        density = saturate((1.0 - rho) * 1.1 + (n - 0.5) * (2.8 + u * 5.0)) * saturate(1.5 - rho) * (1.0 - smoothstep(0.6, 1.0, u));
                        temperature = saturate(1.08 - u * 1.2 - rho * 0.2 + (fine - 0.5) * 1.7 + (big - 0.5) * 1.2) * age;
                        soot = float3(0.012, 0.010, 0.009);
                        thick = density * lerp(6.0, 3.2, temperature) * age;
                        burn = density * 2.5 * age;
                    }
                    if (density <= 0.003) continue;

                    float cover = 1.0 - exp(-thick * ds / radius);
                    colour += through * soot * cover;
                    if (temperature > 0.0) colour += through * Heat(temperature) * (burn * ds / radius);
                    through *= 1.0 - cover;
                    if (through < 0.03) break;
                }

                float alpha = 1.0 - through;
                float fog = ComputeFogIntensity(ComputeFogFactor(TransformWorldToHClip(centre).z));
                colour = colour * fog + unity_FogColor.rgb * (1.0 - fog) * alpha;
                return half4(colour, alpha);
            }
            ENDHLSL
        }
    }
}
