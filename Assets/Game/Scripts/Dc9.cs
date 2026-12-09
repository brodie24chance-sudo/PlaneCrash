using Unity.Mathematics;

namespace PlaneCrash
{
    /// <summary>
    /// The short DC-9-10: two JT8Ds on the rear fuselage and the tailplane on top of the fin. Every number
    /// here is also in build_dc9.py; "d" is metres aft of the nose and Unity z = 15 - d.
    /// </summary>
    public partial class Airframe
    {
        const float Dc9Nose = 15f;

        static JetSpec Dc9Spec()
        {
            var s = new JetSpec
            {
                noseZ = Dc9Nose,
                d = new[] { 0f, .2f, .5f, 1f, 1.6f, 2.3f, 3f, 4f, 5f, 6.5f, 20f, 22f, 24f, 26f, 28f, 29.3f },
                top = new[] { 2.85f, 3.22f, 3.48f, 3.8f, 4.2f, 4.54f, 4.7f, 4.8f, 4.84f, 4.85f, 4.85f, 4.85f, 4.8f, 4.65f, 4.35f, 4.05f },
                belly = new[] { 2.85f, 2.5f, 2.27f, 2.02f, 1.78f, 1.57f, 1.43f, 1.31f, 1.27f, 1.25f, 1.25f, 1.42f, 1.88f, 2.52f, 3.2f, 3.7f },
                half = new[] { 0f, .34f, .58f, .86f, 1.12f, 1.35f, 1.5f, 1.62f, 1.66f, 1.67f, 1.67f, 1.6f, 1.4f, 1.05f, .56f, .14f },
                wide = new[] { 2.85f, 2.85f, 2.87f, 2.9f, 2.93f, 2.96f, 3f, 3.03f, 3.04f, 3.05f, 3.05f, 3.1f, 3.25f, 3.5f, 3.75f, 3.9f },
                split = 6.5f,
                fairing = new float4(9.6f, 11.8f, 16.6f, 19f),
                fairShape = new float3(1.74f, 1.9f, .78f),
                sections = new[] { 5f, 9.2f, 13.4f, 17.6f, 21.8f },
                fuselageMass = 16000f, fuselageDrag = 2.4f, noseTipY = 2.85f, tailTipY = 3.9f,

                wingX = new[] { 1.7f, 2.9f, 4.1f, 5.4f, 6.8f, 8.2f, 9.6f, 11f, 12.3f, 13.4f },
                leading = x => Lerp(x, new[] { 0f, 1.67f, 13.6f }, new[] { 10.7f, 11.6f, 17.9f }),
                trailing = x => Lerp(x, new[] { 1.67f, 4.6f, 13.6f }, new[] { 16.7f, 16.85f, 19.15f }),
                height = x => 1.9f + (x - 1.67f) * .05f,
                thickness = x => Lerp(x, new[] { 1.67f, 4.6f, 13.6f }, new[] { .12f, .108f, .095f }),
                wingMass = 4600f, incidence = .05f, aileronGain = .09f, flapGain = .34f,
                aileronIn = float2.zero, aileronOut = new float2(9.4f, 13f),
                flaps = new[] { new float2(1.85f, 4.6f), new float2(4.7f, 9.2f) },
                spoilers = new[] { new float2(2.1f, 4.4f), new float2(5f, 8.9f) },
                boxX = 4.5f, middleCut = 4, outerCut = 7,

                tee = true,
                stabX = new[] { .35f, 1.4f, 2.6f, 3.8f, 4.8f, 5.55f },
                stabLeading = x => 27.5f + x * .55f,
                stabTrailing = x => 30.45f + x * .24f,
                stabHeight = x => 8.11f - x * .006f,
                stabMass = 18f, stabIncidence = -.1f, elevatorGain = -.34f,
                finY = new[] { 5f, 5.65f, 6.3f, 6.95f, 7.55f, 8.05f },
                finLeading = y => 23f + (y - 4.5f) * .95f,
                finTrailing = y => 28.4f + (y - 4.5f) * .5f,
                finMass = 32f, rudderGain = -.28f,

                engines = new[]
                {
                    Dc9Engine("left engine", Part.EngineL, -2.72f),
                    Dc9Engine("right engine", Part.EngineR, 2.72f)
                },

                // only one break fits behind the wing: aft of it come the engine stubs and the foot of the fin
                cuts = new[] { 10f, 7f, 4.5f, -4.4f },
                cutLimits = new[] { 18f, 19f, 11f, 10f },
                softTail = true,
                centreSplit = 1f, finRoot = -11f
            };

            var rings = new float[23];
            rings[0] = .8f;
            rings[1] = 1.9f;
            rings[2] = 3f;
            for (int i = 0; i < 18; i++) rings[3 + i] = 4.2f + i * 1.25f;
            rings[21] = 27f;
            rings[22] = 28.5f;
            s.ringAt = rings;
            return s;
        }

        /// <summary>A JT8D in its pod, x out from the centre line.</summary>
        static JetEngine Dc9Engine(string name, Part group, float x)
        {
            const float axis = 3.55f, inlet = 20.7f;
            return new JetEngine
            {
                name = name, group = group, aft = true,
                hubs = new[] { new float3(x, axis, Dc9Nose - inlet - .4f), new float3(x, axis, Dc9Nose - inlet - 2.4f), new float3(x, axis, Dc9Nose - inlet - 4.8f) },
                radii = new[] { .68f, .72f, .5f },
                ringMass = 36f, hubMass = 190f, limit = 8f
            };
        }

        void BuildDc9()
        {
            title = "DC-9";
            model = "dc9";
            around = 12;
            totalMass = 36000f;
            maxThrust = 58000f;           // with idle, the 62 kN of a JT8D
            idleThrust = 3800f;
            conventional = true;
            attitudeSpan = 7f;
            centreHeight = 3.05f;
            legFrom = 0.15f;
            legTo = 0.85f;
            cockpitForward = 15.4f;
            cockpitMin = 12.5f;
            chaseDistance = 52f;
            barrelHull = 1.75f;
            engineHull = .75f;
            engineHullLength = 5.5f;
            flipScale = 1f;
            engineNames = new[] { "ENG 1", "ENG 2" };
            engineTitles = new[] { "No. 1 engine (left)", "No. 2 engine (right)" };
            gaugeOrder = new[] { 0, 1 };
            iasScale = 0.95f;
            flapNames = new[] { "UP", "10", "25", "50" };
            flapRate = 0.12f;
            spoolRate = 0.6f;
            lapseFloor = 0.7f;
            lapseRise = 0.2f;
            startThrottle = 0.3f;
            takeoffTrim = 0.22f;          // a short tail arm on the ground: it needs the help to rotate
            flowIdle = 0.4f;
            flowRange = 3f;
            balanceArm = 15.5f;
            stiffness = 2f;
            wheelMass = 280f;

            JetSpec s = Dc9Spec();
            BuildJet(s);
            Dc9Gear();
            FinishJet(s);
        }

        void Dc9Gear()
        {
            // nose: twin wheels, folds forward
            float nose = Dc9Nose - 3.8f;
            Leg("Gear_Nose", new[] { new float3(-.23f, .38f, nose), new float3(.23f, .38f, nose) }, .38f,
                new float3(0, 1.8f, nose), new float3(1, 0, 0), -math.radians(100f),
                new[]
                {
                    new float3(-1f, 1.9f, nose + 1.3f), new float3(1f, 1.9f, nose + 1.3f), new float3(-1f, 1.9f, nose - 1.3f),
                    new float3(1f, 1.9f, nose - 1.3f), new float3(0, 1.4f, nose), new float3(-1.5f, 3.3f, nose), new float3(1.5f, 3.3f, nose)
                },
                new float3(0, .2f, 0));
            // mains: twin wheels, fold inboard into the belly
            float main = Dc9Nose - 15.8f;
            for (int i = 0; i < 2; i++)
            {
                float side = i == 0 ? -1f : 1f, x = side * 2.5f;
                Leg(i == 0 ? "Gear_Main_L" : "Gear_Main_R",
                    new[] { new float3(x - .3f, .52f, main), new float3(x + .3f, .52f, main) }, .52f,
                    new float3(x, 2.05f, main), new float3(0, 0, 1), -side * math.radians(88f),
                    new[]
                    {
                        new float3(side * 1.7f, 1.85f, main + 1.8f), new float3(side * 1.7f, 1.85f, main - .8f), new float3(side * 4.1f, 2f, main + 1.4f),
                        new float3(side * 4.1f, 2f, main - .6f), new float3(side * 1f, 1.4f, main + 1.2f), new float3(side * 1f, 1.4f, main - 1.2f),
                        new float3(side * 1.4f, 3.4f, main), new float3(side * 2.5f, 2.2f, main)
                    },
                    new float3(-side * .05f, -.13f, 0));
            }
        }
    }
}
