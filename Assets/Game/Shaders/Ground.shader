// The landscape: grass, rock and snow from vertex colour; patchwork farmland, lanes and forest floor
// laid out by world position; tiling close-up detail; the runway; and scorch left by fire.
// UV: x = how wooded, y = how much it is farmed.
Shader "PlaneCrash/Ground"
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
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            #include "GrassTint.hlsl"

            TEXTURE2D(_GroundDetail); SAMPLER(sampler_GroundDetail);
            TEXTURE2D(_RunwayScars); SAMPLER(sampler_RunwayScars);     // r scraped, g cracked
            float4 _ScorchSpots[48];      // x, z, radius, when
            float _ScorchCount;
            float _Wet, _SnowCover;

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float4 color : COLOR; float2 uv : TEXCOORD0; };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float4 color : TEXCOORD2;
                float3 fogLand : TEXCOORD3;
            };

            Varyings vert(Attributes v)
            {
                Varyings o;
                VertexPositionInputs p = GetVertexPositionInputs(v.positionOS.xyz);
                o.positionCS = p.positionCS;
                o.positionWS = p.positionWS;
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.color = v.color;
                o.fogLand = float3(ComputeFogFactor(p.positionCS.z), v.uv);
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

            // broken pieces: x is how far from the gap between two of them, y a number for this one
            float2 Pieces(float2 x)
            {
                float2 i = floor(x), f = frac(x);
                float first = 8.0, second = 8.0, id = 0.0;
                for (int a = -1; a <= 1; a++)
                    for (int b = -1; b <= 1; b++)
                    {
                        float2 g = float2(a, b);
                        float d = length(g + float2(Hash(i + g), Hash(i + g + 19.3)) - f);
                        if (d < first) { second = first; first = d; id = Hash(i + g + 7.7); }
                        else if (d < second) second = d;
                    }
                return float2(second - first, id);
            }

            // 1 inside the band, antialiased over one pixel
            float Band(float x, float lo, float hi, float w)
            {
                return smoothstep(lo - w, lo + w, x) * (1.0 - smoothstep(hi - w, hi + w, x));
            }

            float4 Detail(float2 uv, float2 dx, float2 dy) { return SAMPLE_TEXTURE2D_GRAD(_GroundDetail, sampler_GroundDetail, uv, dx, dy); }

            half4 frag(Varyings i) : SV_Target
            {
                float2 p = i.positionWS.xz;
                float2 dx = ddx(p), dy = ddy(p);
                float pixel = max(length(fwidth(p)), 0.001);
                float3 albedo = SRGBToLinear(i.color.rgb);
                float churned = i.color.a;
                float wood = i.fogLand.y, farmed = i.fogLand.z;
                float smooth = 0.04;

                // close detail at two scales, the second turned so the repeat does not show
                float4 near = Detail(p / 7.0, dx / 7.0, dy / 7.0);
                float2 turned = float2(p.x * 0.8 - p.y * 0.6, p.x * 0.6 + p.y * 0.8);
                float2 tdx = float2(dx.x * 0.8 - dx.y * 0.6, dx.x * 0.6 + dx.y * 0.8), tdy = float2(dy.x * 0.8 - dy.y * 0.6, dy.x * 0.6 + dy.y * 0.8);
                float4 mid = Detail(turned / 53.0, tdx / 53.0, tdy / 53.0);
                float broad = Noise(p * 0.0071) * 0.65 + Noise(p * 0.019) * 0.35;

                // ---- farmland
                if (farmed > 0.01)
                {
                    float2 q = float2(p.x * 0.956 - p.y * 0.292, p.x * 0.292 + p.y * 0.956);
                    float row = floor(q.y / 190.0);
                    float along = q.x + Hash(float2(row, 3.7)) * 260.0;
                    float2 cell = float2(floor(along / 260.0), row);
                    float2 inside = float2(frac(along / 260.0) * 260.0, frac(q.y / 190.0) * 190.0);
                    float edge = min(min(inside.x, 260.0 - inside.x), min(inside.y, 190.0 - inside.y));
                    float kind = Hash(cell + 17.0);

                    float3 crop = kind < 0.22 ? float3(0.34, 0.43, 0.14)          // pasture
                                : kind < 0.42 ? float3(0.62, 0.52, 0.28)          // wheat
                                : kind < 0.50 ? float3(0.66, 0.60, 0.22)          // rape
                                : kind < 0.66 ? float3(0.40, 0.28, 0.18)          // ploughed
                                : kind < 0.82 ? float3(0.20, 0.33, 0.12)          // dark crop
                                : float3(0.50, 0.50, 0.24);                       // stubble
                    crop = SRGBToLinear(crop * (0.88 + 0.24 * Hash(cell + 5.0)));
                    float stripe = Hash(cell + 9.0) < 0.5 ? q.x : q.y;
                    float furrow = sin(stripe * 1.35) * saturate(1.0 - pixel * 0.7) * 0.16 + sin(stripe * 0.21) * saturate(1.0 - pixel * 0.09) * 0.06;
                    crop *= 1.0 + furrow + (mid.a - 0.5) * 0.25;
                    albedo = lerp(albedo, crop, farmed);

                    float soften = min(pixel, 6.0);
                    float hedge = 1.0 - smoothstep(3.2 - soften * 0.5, 3.2 + soften, edge);
                    albedo = lerp(albedo, float3(0.022, 0.048, 0.013) * (0.6 + Noise(p * 0.45)), hedge * farmed * saturate(6.0 / pixel));
                    // lanes along some of the field rows
                    float lane = Hash(float2(round(q.y / 190.0), 11.0)) < 0.28 ? Band(abs(q.y - round(q.y / 190.0) * 190.0), -1.0, 3.2, soften) : 0.0;
                    albedo = lerp(albedo, float3(0.16, 0.14, 0.11), lane * farmed);
                }

                // ---- forest: the floor close by, a canopy texture from far off
                if (wood > 0.01)
                {
                    float clump = Noise(p / 6.5) * 0.62 + Noise(p / 17.0) * 0.38;
                    float3 canopy = lerp(float3(0.008, 0.022, 0.008), float3(0.052, 0.098, 0.030), smoothstep(0.28, 0.74, clump));
                    canopy = lerp(float3(0.025, 0.050, 0.016), canopy, saturate(7.0 / pixel));
                    albedo = lerp(albedo, canopy, wood);
                }

                // ---- close-up grain: blades on green ground, stones on bare ground
                float green = saturate((albedo.g - albedo.r) * 14.0);
                float grain = lerp((near.g - 0.5) * 1.15, (near.r - 0.5) * 1.35, green * (1.0 - churned));
                grain = lerp(grain, (near.g - 0.5) * 1.8, churned);
                float closeness = saturate(1.25 - pixel * 1.1);
                albedo *= 1.0 + grain * closeness + (mid.a - 0.5) * 0.42 + (mid.g - 0.5) * 0.18 * saturate(1.0 - pixel * 0.15) + (broad - 0.5) * 0.34;
                albedo = max(albedo, 0.002);

                // ---- grassland is never one green: dry and thick patches, and earth showing through
                float lawn = green * (1.0 - churned) * (1.0 - wood) * (1.0 - farmed * 0.75);
                if (lawn > 0.01)
                {
                    albedo = lerp(albedo, GrassTint(albedo, p, saturate(1.25 - pixel * 0.9)), lawn);
                    float worn = GNoise(p / 3.7 + 71.0) * 0.6 + GNoise(p * 1.9) * 0.4;
                    float earth = smoothstep(0.74, 0.86, worn) * lawn * saturate(1.4 - pixel * 0.9);
                    albedo = lerp(albedo, float3(0.095, 0.068, 0.040) * (0.7 + near.g * 0.6), earth * 0.75);
                }

                float ax = abs(p.x), az = abs(p.y);
                float3 tipped = 0;      // broken slabs lie at all angles

                // ---- torn soil: clods and stones tumbled over each other, wet and dry, torn turf among them
                if (churned > 0.02 && !(ax < 31.0 && az < 1530.0))
                {
                    float2 warp = float2(Noise(p * 2.1), Noise(p * 2.1 + 13.1)) - 0.5;
                    // the edge breaks up into spatter rather than fading out
                    float torn = saturate((churned * 2.6 - Noise(p * 1.7 + 3.3) * 0.75 - Noise(p * 6.3) * 0.45) * 2.5);
                    float wet = smoothstep(0.38, 0.66, Noise(p * 0.55 + 21.0) * 0.65 + Noise(p * 2.4) * 0.35);
                    float3 earth = lerp(float3(0.125, 0.082, 0.045), float3(0.028, 0.018, 0.011), wet);
                    albedo = lerp(albedo, earth * (0.7 + near.g * 0.6), torn * 0.9);

                    float fine = saturate(1.5 - pixel * 1.6);
                    float2 clod = Pieces(p * 1.7 + warp * 0.9);
                    float2 crumb = Pieces(p * 5.5 + warp);
                    float crevice = 1.0 - smoothstep(0.0, 0.22, clod.x);
                    float3 lumped = albedo * (0.68 + 0.75 * clod.y) * (0.55 + 0.9 * crumb.y);
                    lumped *= 1.0 - 0.45 * crevice;
                    float stone = step(0.94, crumb.y) * smoothstep(0.05, 0.2, crumb.x);
                    lumped = lerp(lumped, float3(0.13, 0.11, 0.085) * (0.6 + near.g), stone);
                    float turf = step(0.86, frac(clod.y * 13.7)) * smoothstep(0.55, 0.75, Noise(p * 7.0));
                    lumped = lerp(lumped, float3(0.045, 0.075, 0.018), turf);
                    albedo = lerp(albedo, lumped, torn * fine);
                    tipped = float3(clod.y - 0.5, 0, frac(clod.y * 7.31) - 0.5) * torn * fine * 1.3 * (1.0 - crevice);
                }
                if (ax < 31.0 && az < 1530.0)
                {
                    float w = min(pixel, 2.0);
                    float tint = (near.b - 0.5) * closeness + (mid.b - 0.5) * 0.5;
                    float3 shoulder = float3(0.10, 0.095, 0.085) * (1.0 + tint);
                    float3 tarmac = float3(0.040, 0.042, 0.047) * (1.0 + tint * 1.1 + (broad - 0.5) * 0.4);
                    // rubber left behind in the touchdown zones
                    float rubber = Band(az, 800.0, 1350.0, 60.0) * Band(ax, 2.0, 9.0, 3.0) * (0.4 + 0.6 * Noise(float2(p.x * 2.2, p.y * 0.06)));
                    tarmac *= 1.0 - rubber * 0.6;
                    // joints between the slabs
                    tarmac *= 1.0 - 0.28 * saturate(1.0 - pixel * 3.0) * max(Band(abs(frac(p.y / 7.5) - 0.5), 0.494, 1.0, 0.002), Band(abs(frac(p.x / 6.0) - 0.5), 0.492, 1.0, 0.003));

                    float paint = 0;
                    paint = max(paint, Band(ax, -1.0, 0.45, w) * step(frac(p.y / 50.0), 0.6) * step(az, 1340.0));   // centre line
                    paint = max(paint, Band(ax, 21.2, 22.2, w));                                                     // edges
                    paint = max(paint, Band(az, 1430.0, 1475.0, w) * step(frac(p.x / 3.6 + 0.25), 0.5) * Band(ax, 1.5, 19.0, w)); // threshold bars
                    paint = max(paint, Band(az, 1120.0, 1170.0, w) * Band(ax, 6.0, 12.0, w));                        // aiming point
                    paint = max(paint, Band(az, 1260.0, 1285.0, w) * Band(ax, 6.0, 12.0, w) * step(frac(p.x / 2.2), 0.65));
                    float worn = 0.72 + 0.28 * saturate(near.b * 1.8);
                    tarmac = lerp(tarmac, float3(0.56, 0.57, 0.55), paint * worn);

                    // what has been done to it: pale scrapes drawn out along the way things slid, and cracks
                    float2 scarAt = float2((p.x + 31.0) / 62.0, (p.y + 1530.0) / 3060.0);
                    float4 scar = SAMPLE_TEXTURE2D_GRAD(_RunwayScars, sampler_RunwayScars, scarAt, dx / float2(62.0, 3060.0), dy / float2(62.0, 3060.0));
                    float streak = Noise(float2(p.x * 11.0, p.y * 0.9));
                    float scraped = saturate(scar.r * 1.5) * saturate(0.25 + streak * 1.2);
                    tarmac = lerp(tarmac, streak > 0.5 ? float3(0.23, 0.22, 0.20) : float3(0.012, 0.012, 0.013), scraped * 0.85);
                    float on = Band(ax, -1.0, 24.0, w) * Band(az, -1.0, 1500.0, w);
                    float cracked = saturate((scar.g * 1.8 - Noise(p * 6.0) * 0.7) * 1.4);
                    float broken_ = 0;
                    float3 rubble = 0;
                    if (churned > 0.004 || scar.g > 0.02)
                    {
                        float2 warp = float2(Noise(p * 1.6), Noise(p * 1.6 + 13.1)) - 0.5;
                        float2 slab = Pieces(p * 1.05 + warp * 0.8);
                        float2 grit = Pieces(p * 3.1 + warp);
                        float fine = saturate(1.4 - pixel * 2.5);
                        float hurt = saturate(churned * 2.3 + (Noise(p * 0.8) - 0.5) * 0.9 * step(0.004, churned));

                        // crazed like crocodile skin round where it was struck
                        float web = (1.0 - smoothstep(0.012, 0.055 + pixel, grit.x)) * saturate((scar.g * 2.0 + hurt * 1.5) * (0.4 + Noise(p * 0.7)) - 0.35) * fine;
                        cracked = max(cracked, web);

                        // holed: slabs split apart, the stone base showing where they have gone altogether
                        broken_ = smoothstep(0.12, 0.4, hurt);
                        float gap = (1.0 - smoothstep(0.02 + hurt * 0.09, 0.07 + hurt * 0.2 + pixel, slab.x)) * fine;
                        float3 lump = float3(0.036, 0.038, 0.043) * (0.6 + slab.y * 0.9) * (0.75 + near.g * 0.5);
                        float3 gravel = lerp(float3(0.050, 0.040, 0.028), float3(0.17, 0.15, 0.12), grit.y * grit.y) * (0.7 + near.g * 0.6);
                        gravel *= 1.0 - 0.6 * (1.0 - smoothstep(0.0, 0.18, grit.x)) * fine;
                        float bare = smoothstep(0.55, 0.72, (hurt - 0.55) * 1.1 + (slab.y - 0.2) * 0.8);
                        rubble = lerp(lerp(lump, float3(0.006, 0.006, 0.006), gap), gravel, bare);
                        rubble = lerp(rubble, albedo, saturate((churned - 0.65) * 2.2));
                        tipped = float3(slab.y - 0.5, 0, frac(slab.y * 7.31) - 0.5) * broken_ * (1.0 - bare) * 1.1 * on * fine;
                    }
                    tarmac = lerp(tarmac, float3(0.003, 0.003, 0.003), cracked);

                    float3 paved = lerp(shoulder, tarmac, on);
                    albedo = lerp(paved, rubble, broken_ * on) * on + lerp(shoulder, albedo, churned) * (1.0 - on);
                    smooth = 0.22 * on * (1.0 - broken_) * (1.0 - cracked);
                }
                // the apron and taxiways beside the runway
                float apron = max(Band(p.x, 55.0, 150.0, min(pixel, 3.0)) * Band(p.y, -380.0, 380.0, min(pixel, 3.0)),
                                  Band(p.x, 22.0, 56.0, min(pixel, 3.0)) * max(Band(abs(p.y), 330.0, 352.0, min(pixel, 3.0)), Band(p.y, -11.0, 11.0, min(pixel, 3.0))));
                if (apron > 0.001)
                {
                    float3 concrete = float3(0.19, 0.185, 0.17) * (1.0 + (near.b - 0.5) * closeness * 0.8 + (mid.a - 0.5) * 0.4);
                    concrete *= 1.0 - 0.3 * saturate(1.0 - pixel * 2.0) * max(Band(abs(frac(p.x / 9.0) - 0.5), 0.493, 1.0, 0.003), Band(abs(frac(p.y / 9.0) - 0.5), 0.493, 1.0, 0.003));
                    float guide = Band(abs(p.x - 100.0), -1.0, 0.25, min(pixel, 1.0)) * step(abs(p.y), 340.0);
                    concrete = lerp(concrete, float3(0.55, 0.42, 0.03), guide);
                    albedo = lerp(albedo, concrete, apron * (1.0 - churned));
                    smooth = lerp(smooth, 0.12, apron);
                }

                // ---- burnt patches, still glowing here and there at first
                float3 glow = 0;
                for (int k = 0; k < (int)_ScorchCount; k++)
                {
                    float4 s = _ScorchSpots[k];
                    float d = length(p - s.xy) / s.z;
                    if (d > 1.5) continue;
                    float ragged = Noise(p * 0.42 + k * 7.0) * 0.6 + Noise(p * 1.7) * 0.4;
                    float burn = saturate((1.05 - d - (ragged - 0.45) * 1.1) * 2.0);
                    albedo = lerp(albedo, float3(0.010, 0.008, 0.007) * (0.6 + near.g), burn * 0.94);
                    smooth = lerp(smooth, 0.08, burn);
                    float heat = saturate(1.0 - (_Time.y - s.w) / 40.0);
                    float ember = smoothstep(0.80, 0.93, Noise(p * 2.7 + k)) * smoothstep(0.4, 0.8, Noise(p * 0.8 + _Time.y * 0.6));
                    glow += float3(2.6, 0.55, 0.05) * ember * burn * heat;
                }

                // rain darkens and glosses the ground, snow lies on whatever faces up
                float3 up = normalize(i.normalWS);
                float snowAmt = _SnowCover * (ax < 31.0 && az < 1530.0 ? 0.45 : 1.0) * smoothstep(0.5, 0.85, up.y) * (1.0 - churned * 0.85) * saturate(1.5 - Noise(p * 0.3) * 0.5);
                float wetAmt = _Wet * (1.0 - snowAmt);
                albedo *= 1.0 - wetAmt * 0.38;
                smooth = lerp(smooth, max(smooth, ax < 31.0 && az < 1530.0 ? 0.78 : 0.32), wetAmt);
                albedo = lerp(albedo, float3(0.62, 0.66, 0.72) * (0.9 + near.g * 0.2), snowAmt * 0.92);
                smooth = lerp(smooth, 0.25, snowAmt);

                float3 n = normalize(i.normalWS);
                float bump = saturate(1.0 - pixel * 1.2) * (0.5 + churned * 1.3);
                if (bump > 0.01)
                {
                    float2 step_ = float2(1.5 / 1024.0, 0);
                    float4 right = Detail(p / 7.0 + step_.xy, dx / 7.0, dy / 7.0), ahead = Detail(p / 7.0 + step_.yx, dx / 7.0, dy / 7.0);
                    float2 slope = lerp(float2(right.g, ahead.g) - near.g, float2(right.r, ahead.r) - near.r, green * (1.0 - churned));
                    n = normalize(n - float3(slope.x, 0, slope.y) * bump * 1.6);
                }
                n = normalize(n + float3(Noise(p * 0.31 + 7.1) - 0.5, 0, Noise(p * 0.31 + 31.9) - 0.5) * (0.1 + churned * 0.7) * saturate(1.0 - pixel * 0.4));

                n = normalize(n + tipped);

                InputData input = (InputData)0;
                input.positionWS = i.positionWS;
                input.positionCS = i.positionCS;
                input.normalWS = n;
                input.viewDirectionWS = GetWorldSpaceNormalizeViewDir(i.positionWS);
                input.shadowCoord = TransformWorldToShadowCoord(i.positionWS);
                input.fogCoord = i.fogLand.x;
                input.bakedGI = SampleSH(n);
                input.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(i.positionCS);
                input.shadowMask = half4(1, 1, 1, 1);

                SurfaceData surface = (SurfaceData)0;
                surface.albedo = albedo;
                surface.smoothness = smooth;
                surface.emission = glow;
                surface.occlusion = 1;
                surface.alpha = 1;

                half4 colour = UniversalFragmentPBR(input, surface);
                colour.rgb = MixFog(colour.rgb, i.fogLand.x);
                return colour;
            }
            ENDHLSL
        }

        UsePass "PlaneCrash/Skin/SHADOWCASTER"
        UsePass "PlaneCrash/Skin/DEPTHONLY"
        UsePass "PlaneCrash/Skin/DEPTHNORMALS"
    }
}
