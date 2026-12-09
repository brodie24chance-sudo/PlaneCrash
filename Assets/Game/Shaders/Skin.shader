// The aircraft's paintwork. Vertex colour red holds how badly that spot is bent, green how burnt it is,
// blue how much fire is on it and alpha how much earth has been thrown over it.
// UV1 is where the point sat on the undamaged aircraft, so seams, rivets and grime stay on the metal
// however it folds. Bent metal turns faceted and scraped; the back of a panel shows primer and framing.
Shader "PlaneCrash/Skin"
{
    Properties
    {
        _BaseColor ("Colour", Color) = (1,1,1,1)
        _BaseMap ("Paint", 2D) = "white" {}
        _MaskMap ("Metal (R) Rough (G)", 2D) = "black" {}
        _UseMask ("Use mask", Float) = 0
        _Metallic ("Metallic", Range(0,1)) = 0
        _Smoothness ("Smoothness", Range(0,1)) = 0.5
        _Emission ("Emission", Float) = 0
        _BackColor ("Back colour", Color) = (0.50,0.55,0.28,1)
        _Panels ("Seams: 0 none, 1 hull, 2 wing, 3 fin", Float) = 0
        _SeeLess ("Only half fades when seeing inside", Float) = 0
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        CBUFFER_START(UnityPerMaterial)
            float4 _BaseColor;
            float4 _BackColor;
            float _UseMask;
            float _Metallic;
            float _Smoothness;
            float _Emission;
            float _Panels;
            float _SeeLess;
        CBUFFER_END

        float _SeeInside;     // set for every material at once: leave out most pixels
        void LookThrough(float4 positionCS)
        {
            uint2 pixel = (uint2)positionCS.xy;
            uint left = _SeeLess > 0.5 ? (pixel.x & 1) ^ 1 : (pixel.x | pixel.y) & 1;
            if (_SeeInside > 0.5 && left != 0) discard;
        }
        ENDHLSL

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
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            TEXTURE2D(_MaskMap);
            float _EmberHeat;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
                float3 rest : TEXCOORD1;
                float4 color : COLOR;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float2 uv : TEXCOORD2;
                float4 hurt : TEXCOORD3;     // bent, burnt, on fire, muddy
                float fog : TEXCOORD4;
                float3 rest : TEXCOORD5;
            };

            Varyings vert(Attributes v)
            {
                Varyings o;
                VertexPositionInputs p = GetVertexPositionInputs(v.positionOS.xyz);
                o.positionCS = p.positionCS;
                o.positionWS = p.positionWS;
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.uv = v.uv;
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

            float Noise(float3 x)
            {
                float3 i = floor(x), f = frac(x);
                f = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(lerp(Hash(i), Hash(i + float3(1,0,0)), f.x), lerp(Hash(i + float3(0,1,0)), Hash(i + float3(1,1,0)), f.x), f.y),
                            lerp(lerp(Hash(i + float3(0,0,1)), Hash(i + float3(1,0,1)), f.x), lerp(Hash(i + float3(0,1,1)), Hash(i + float3(1,1,1)), f.x), f.y), f.z);
            }

            // distance to the nearest line of a family spaced 'spacing' apart
            float Off(float at, float spacing) { return abs(frac(at / spacing + 0.5) - 0.5) * spacing; }

            float Stroke(float distance, float width, float pixel)
            {
                return (1.0 - smoothstep(width - pixel * 0.5, width + pixel, distance)) * saturate(width * 2.5 / pixel);
            }

            float Dots(float along, float across, float pixel)
            {
                float d = length(float2(Off(along, 0.065), across - 0.034));
                return (1.0 - smoothstep(0.008 - pixel, 0.008 + pixel, d)) * saturate(0.016 / pixel - 0.3);
            }

            // the two directions the sheets are laid out in, in metres
            float2 Sheet(float3 r, out float2 spacing)
            {
                if (_Panels < 1.5)
                {
                    spacing = float2(1.62, 1.05);
                    return float2(r.z, atan2(r.x, r.y - 4.0) * 1.92);
                }
                if (_Panels < 2.5)
                {
                    spacing = float2(1.35, 0.78);
                    return float2(abs(r.x), r.z + abs(r.x) * 0.46);
                }
                spacing = float2(0.9, 1.1);
                return float2(r.y, r.z + r.y * 0.8);
            }

            half4 frag(Varyings i, FRONT_FACE_TYPE face : FRONT_FACE_SEMANTIC) : SV_Target
            {
                LookThrough(i.positionCS);
                bool front = IS_FRONT_VFACE(face, true, false);
                float3 viewDir = GetWorldSpaceNormalizeViewDir(i.positionWS);
                float3 n = normalize(i.normalWS);
                if (!front) n = -n;

                float damage = saturate(i.hurt.x);
                float burnt = saturate(i.hurt.y);
                float3 rest = i.rest;
                float pixel = max(length(fwidth(rest)), 0.0005);
                // flat facets where the metal has creased
                float3 facet = normalize(cross(ddy(i.positionWS), ddx(i.positionWS)));
                if (dot(facet, viewDir) < 0) facet = -facet;
                n = normalize(lerp(n, facet, saturate(damage * 1.15 - 0.12) * 0.82));

                float4 paint = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv) * _BaseColor;
                float metallic = _Metallic;
                float smooth = _Smoothness;
                if (_UseMask > 0.5)
                {
                    float2 mask = SAMPLE_TEXTURE2D(_MaskMap, sampler_BaseMap, i.uv).rg;
                    metallic = mask.r;
                    smooth = 1.0 - mask.g;
                }
                float3 albedo = paint.rgb;
                float3 emission = albedo * _Emission;

                float2 spacing = 1.0;
                float2 sheet = _Panels > 0.5 ? Sheet(rest, spacing) : 0;

                if (!front)
                {
                    albedo = _BackColor.rgb;
                    metallic = 0.15;
                    smooth = 0.3;
                    emission = 0;
                    if (_Panels > 0.5)
                    {
                        // frames and stringers showing on the inside of a torn panel
                        float rib = Stroke(Off(sheet.x, 0.52), 0.035, pixel);
                        float stringer = Stroke(Off(sheet.y, 0.21), 0.018, pixel);
                        albedo = lerp(albedo, albedo * 0.35, max(rib, stringer * 0.7));
                        albedo = lerp(albedo, float3(0.30, 0.31, 0.32), Dots(sheet.x, Off(sheet.y, 0.21), pixel));
                    }
                    albedo *= 0.75 + 0.5 * Noise(rest * 5.0);
                }
                else if (_Panels > 0.5)
                {
                    float2 id = floor(sheet / spacing);
                    float tone = Hash(float3(id, _Panels));
                    albedo *= 0.955 + 0.09 * tone;
                    smooth *= 0.9 + 0.2 * Hash(float3(id.yx, 3.0));

                    float2 off = float2(Off(sheet.x, spacing.x), Off(sheet.y, spacing.y));
                    float seam = max(Stroke(off.x, 0.007, pixel), Stroke(off.y, 0.006, pixel));
                    float rivet = max(Dots(sheet.y, off.x, pixel), Dots(sheet.x, off.y, pixel));
                    albedo *= 1.0 - seam * 0.55 - rivet * 0.28;
                    smooth *= 1.0 - seam * 0.6;

                    // service hatches here and there
                    float2 cell = floor(sheet / float2(2.3, 1.7));
                    if (Hash(float3(cell, 9.0)) > 0.86)
                    {
                        float2 q = abs(frac(sheet / float2(2.3, 1.7)) - 0.5) * float2(2.3, 1.7) - float2(0.22, 0.17);
                        albedo *= 1.0 - 0.45 * Stroke(abs(length(max(q, 0.0)) + min(max(q.x, q.y), 0.0) - 0.04), 0.007, pixel);
                    }

                    // grime drawn back by the airflow
                    float streak = Noise(rest * float3(5.0, 5.0, 0.45)) * 0.6 + Noise(rest * float3(14.0, 14.0, 1.1)) * 0.4;
                    float blotch = Noise(rest * 0.55 + 12.0);
                    albedo *= 1.0 - smoothstep(0.52, 0.85, streak) * (0.06 + 0.16 * blotch) - seam * 0.08;
                    if (_Panels > 1.5 && _Panels < 2.5)
                    {
                        // exhaust staining behind each engine
                        float behind = saturate((1.0 - abs(abs(rest.x) - 5.75) / 1.15)) * saturate((0.6 - rest.z) / 2.5);
                        albedo *= 1.0 - behind * (0.25 + 0.35 * streak);
                    }
                }

                if (damage > 0.02)
                {
                    float scrape = Noise(rest * 2.3) * 0.65 + Noise(rest * 9.0) * 0.35;
                    float bare = smoothstep(0.78 - damage * 0.28, 0.86 - damage * 0.2, scrape) * step(0.25, damage);
                    float scratch = smoothstep(0.7, 0.85, Noise(rest * float3(38.0, 38.0, 2.5))) * damage;
                    bare = max(bare, scratch);
                    albedo = lerp(albedo, float3(0.45, 0.46, 0.48), bare);
                    metallic = lerp(metallic, 0.85, bare);
                    // earth ground into whatever has been dragged through it
                    float mud = smoothstep(0.58 - damage * 0.2, 0.78, Noise(rest * 1.6 + 5.3) * 0.7 + Noise(rest * 13.0) * 0.3) * saturate(damage * 1.4 - 0.2);
                    albedo = lerp(albedo, float3(0.075, 0.047, 0.025), mud * 0.85);
                    metallic *= 1.0 - mud;
                    float soot = smoothstep(0.35, 0.75, Noise(rest * 0.9 + 31.7)) * damage;
                    albedo *= 1.0 - soot * 0.55;
                    smooth *= 1.0 - damage * 0.45;
                    emission *= 1.0 - damage;
                }

                // ploughed through a field: a brown film, clots caked on and streaks dragged back, with
                // the paint scored to bare metal where it has been ground along
                float dirty = saturate(i.hurt.w);
                if (dirty > 0.02)
                {
                    // drawn out fore and aft, as spray thrown back would be
                    float3 swept = rest * float3(1.0, 1.0, 0.38);
                    float splash = Noise(swept * 1.9 + 3.1) * 0.42 + Noise(swept * 6.0) * 0.36 + Noise(rest * 17.0) * 0.22;
                    float caked = smoothstep(0.73 - dirty * 0.38, 0.79 - dirty * 0.34, splash) * smoothstep(0.18, 0.6, dirty);
                    float dragged = Noise(rest * float3(7.0, 7.0, 0.3) + 41.0) * 0.7 + Noise(rest * float3(23.0, 23.0, 0.9)) * 0.3;
                    float streaks = smoothstep(0.66 - dirty * 0.2, 0.76 - dirty * 0.14, dragged) * dirty;
                    float film = saturate(dirty * 1.5) * (0.4 + 0.5 * Noise(rest * 0.8 + 9.0));
                    albedo = lerp(albedo, float3(0.15, 0.105, 0.062), film);
                    albedo = lerp(albedo, float3(0.070, 0.044, 0.022) * (0.55 + 0.9 * Noise(rest * 23.0)), max(caked, streaks * 0.85) * 0.94);
                    float scored = smoothstep(0.74, 0.84, Noise(rest * float3(31.0, 31.0, 1.4) + 5.0)) * smoothstep(0.55, 0.9, dirty) * (1.0 - caked);
                    albedo = lerp(albedo, float3(0.30, 0.31, 0.33), scored);
                    smooth *= 1.0 - max(film, caked) * 0.85;
                    metallic *= 1.0 - max(film * 0.7, caked);
                    emission *= 1.0 - dirty;
                }

                if (burnt > 0.01)
                {
                    float ragged = Noise(rest * 1.4 + 7.0) * 0.6 + Noise(rest * 6.0) * 0.4;
                    float charred = saturate((burnt * 1.5 - ragged * 0.9) * 2.4);
                    float scorched = saturate((burnt * 2.2 - ragged * 0.8) * 2.0);
                    albedo = lerp(albedo, albedo * float3(0.42, 0.26, 0.13), scorched);
                    float ash = smoothstep(0.6, 0.82, Noise(rest * 11.0));
                    albedo = lerp(albedo, lerp(float3(0.010, 0.009, 0.008), float3(0.11, 0.105, 0.10), ash), charred);
                    metallic *= 1.0 - charred;
                    smooth = lerp(smooth, 0.12, charred);
                    emission *= 1.0 - charred;
                    // a few embers still creeping through the worst of it
                    float ember = smoothstep(0.84, 0.95, Noise(rest * 9.0)) * smoothstep(0.55, 0.85, Noise(rest * 2.3 + float3(0, _Time.y * 0.9, 0)));
                    emission += float3(1.7, 0.36, 0.03) * ember * charred * saturate(burnt * 3.0 - 1.9) * _EmberHeat;
                }

                // fire clinging to the metal: tongues that rise and flicker over whatever is alight
                float alight = saturate(i.hurt.z);
                if (alight > 0.02)
                {
                    float3 flow = rest * float3(1.9, 1.3, 1.9) - float3(0, _Time.y * 3.4, _Time.y * 1.1);
                    float lick = Noise(flow) * 0.62 + Noise(flow * 2.7 + float3(0, -_Time.y * 2.0, 0)) * 0.38;
                    float tongue = saturate((lick - (0.72 - alight * 0.38)) * 4.5);
                    float3 heat = lerp(float3(0.9, 0.07, 0.004), float3(4.2, 1.15, 0.08), saturate(tongue * 1.6 - 0.2));
                    heat = lerp(heat, float3(6.0, 3.4, 0.9), saturate(tongue * 2.0 - 1.35));
                    emission += heat * tongue * saturate(alight * 2.2);
                    albedo *= 1.0 - saturate(alight * 1.5) * 0.55;
                }

                InputData input = (InputData)0;
                input.positionWS = i.positionWS;
                input.positionCS = i.positionCS;
                input.normalWS = n;
                input.viewDirectionWS = viewDir;
                input.shadowCoord = TransformWorldToShadowCoord(i.positionWS);
                input.fogCoord = i.fog;
                input.bakedGI = SampleSH(n);
                input.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(i.positionCS);
                input.shadowMask = half4(1, 1, 1, 1);

                SurfaceData surface = (SurfaceData)0;
                surface.albedo = albedo;
                surface.metallic = metallic;
                surface.smoothness = smooth;
                surface.emission = emission;
                surface.occlusion = 1;
                surface.alpha = 1;

                half4 colour = UniversalFragmentPBR(input, surface);
                colour.rgb = MixFog(colour.rgb, i.fog);
                return colour;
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
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            float3 _LightDirection;
            float3 _LightPosition;

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; };

            float4 vert(Attributes v) : SV_POSITION
            {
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
            float4 vert(float4 positionOS : POSITION) : SV_POSITION { return TransformObjectToHClip(positionOS.xyz); }
            half frag(float4 positionCS : SV_POSITION) : SV_Target { LookThrough(positionCS); return positionCS.z; }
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
            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 normalWS : TEXCOORD0; };
            Varyings vert(Attributes v)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                return o;
            }
            half4 frag(Varyings i) : SV_Target { LookThrough(i.positionCS); return half4(normalize(i.normalWS), 0); }
            ENDHLSL
        }
    }
}
