using Unity.Mathematics;

namespace PlaneCrash
{
    /// <summary>
    /// The de Havilland Comet 1, the first jet airliner: four small turbojets buried in the wing roots.
    /// Every number here is also in build_comet.py; "d" is metres aft of the nose and Unity z = 13.5 - d.
    /// </summary>
    public partial class Airframe
    {
        const float CometNose = 13.5f;

        static float CometLeading(float x) => Lerp(x, new[] { 0f, 1.56f, 6.5f, 17.5f }, new[] { 9.4f, 10f, 11.9f, 17f });
        static float CometTrailing(float x) => Lerp(x, new[] { 1.56f, 6.5f, 17.5f }, new[] { 18.2f, 18.3f, 19.3f });
        static float CometHeight(float x) => 2.15f + (x - 1.56f) * .07f;

        static JetSpec CometSpec()
        {
            var s = new JetSpec
            {
                noseZ = CometNose,
                d = new[] { 0f, .15f, .4f, .8f, 1.3f, 2f, 2.8f, 3.8f, 5f, 6f, 17f, 19.5f, 22f, 24.5f, 26.5f, 28.4f },
                top = new[] { 2.8f, 3.17f, 3.48f, 3.82f, 4.12f, 4.4f, 4.58f, 4.68f, 4.7f, 4.7f, 4.7f, 4.68f, 4.58f, 4.4f, 4.15f, 3.85f },
                belly = new[] { 2.8f, 2.45f, 2.2f, 1.98f, 1.82f, 1.69f, 1.6f, 1.56f, 1.55f, 1.55f, 1.55f, 1.68f, 2.08f, 2.65f, 3.15f, 3.6f },
                half = new[] { 0f, .38f, .65f, .93f, 1.15f, 1.34f, 1.47f, 1.54f, 1.56f, 1.56f, 1.56f, 1.48f, 1.22f, .84f, .48f, .1f },
                wide = new[] { 2.8f, 2.8f, 2.82f, 2.86f, 2.92f, 2.99f, 3.05f, 3.1f, 3.12f, 3.12f, 3.12f, 3.16f, 3.3f, 3.5f, 3.65f, 3.73f },
                split = 6f,
                fairing = new float4(8.5f, 11f, 17.5f, 20f),
                fairShape = new float3(1.75f, 2.1f, .66f),
                sections = new[] { 4.5f, 9f, 13.5f, 18f, 22f },
                fuselageMass = 15000f, fuselageDrag = 2.1f, noseTipY = 2.8f, tailTipY = 3.73f,

                wingX = new[] { 1.55f, 2.6f, 3.95f, 5.2f, 6.5f, 8f, 9.5f, 11f, 12.5f, 14.2f, 15.8f, 17.3f },
                leading = CometLeading,
                trailing = CometTrailing,
                height = CometHeight,
                thickness = x => Lerp(x, new[] { 1.56f, 4.5f, 8f, 17.5f }, new[] { .145f, .135f, .11f, .095f }),
                wingMass = 8500f, incidence = .048f, aileronGain = .055f, flapGain = .34f,
                aileronIn = new float2(10.4f, 13.5f), aileronOut = new float2(13.6f, 16.8f),
                flaps = new[] { new float2(4.7f, 10.3f) },
                spoilers = new[] { new float2(5f, 9.8f) },
                boxX = 5.5f, middleCut = 5, outerCut = 8,

                stabX = new[] { .9f, 2.1f, 3.4f, 4.7f, 5.9f, 7.1f },
                stabLeading = x => 22.6f + (x - .5f) * .55f,
                stabTrailing = x => 26f + (x - .5f) * .2f,
                stabHeight = x => 3.55f + (x - .5f) * .1f,
                stabMass = 30f, stabIncidence = -.1f, elevatorGain = -.44f,
                finY = new[] { 4.9f, 5.7f, 6.5f, 7.3f, 8f, 8.7f },
                finLeading = y => 21.3f + (y - 4.7f) * .75f,
                finTrailing = y => 27.2f + (y - 4.7f) * .1f,
                finMass = 45f, rudderGain = -.28f,

                // inboard pair first (left, right), then outboard: the order Airframe.EngineOf reads names in
                engines = new[]
                {
                    CometEngine("left inner engine", Part.EngineL, -2.6f, new int2(0, 2)),
                    CometEngine("right inner engine", Part.EngineR, 2.6f, new int2(0, 2)),
                    CometEngine("left outer engine", Part.EngineL2, -3.95f, new int2(1, 3)),
                    CometEngine("right outer engine", Part.EngineR2, 3.95f, new int2(1, 3))
                },

                cuts = new[] { 8.9f, 5.9f, 2.9f, -5.5f, -9f },
                cutLimits = new[] { 16f, 17f, 10f, 9f, 14f },     // a thin-skinned pioneer: it breaks sooner
                centreSplit = -.5f, finRoot = -10f
            };

            var rings = new float[25];
            rings[0] = .5f;
            rings[1] = 1.3f;
            rings[2] = 2.35f;
            for (int i = 0; i < 19; i++) rings[3 + i] = 3.45f + i * 1.15f;
            rings[22] = 25.5f;
            rings[23] = 26.8f;
            rings[24] = 28f;
            s.ringAt = rings;
            return s;
        }

        /// <summary>A de Havilland Ghost, lying inside the wing root between the intake and the jet pipe.</summary>
        static JetEngine CometEngine(string name, Part group, float x, int2 stations)
        {
            float span = math.abs(x), lead = CometNose - CometLeading(span), trail = CometNose - CometTrailing(span);
            float y = CometHeight(span);
            return new JetEngine
            {
                name = name, group = group, stations = stations, buried = true,
                hubs = new[] { new float3(x, y, lead - .5f), new float3(x, y, math.lerp(lead, trail, .5f)), new float3(x, y, trail + .35f) },
                radii = new[] { .45f, .45f, .34f },
                ringMass = 28f, hubMass = 140f, limit = 11f
            };
        }

        void BuildComet()
        {
            title = "COMET";
            model = "comet";
            around = 12;
            totalMass = 42000f;
            maxThrust = 20500f;           // with idle, the 22 kN of a Ghost 50
            idleThrust = 1700f;
            conventional = true;
            buriedEngines = true;
            attitudeSpan = 6f;
            centreHeight = 3.1f;
            legFrom = 0.15f;
            legTo = 0.85f;
            cockpitForward = 13.9f;
            cockpitUp = 0.7f;
            cockpitMin = 11f;
            chaseDistance = 52f;
            barrelHull = 1.65f;
            engineHull = 0.55f;
            engineHullLength = 6f;
            flipScale = 0.6f;
            engineNames = new[] { "ENG 2", "ENG 3", "ENG 1", "ENG 4" };
            engineTitles = new[] { "No. 2 engine (left inner)", "No. 3 engine (right inner)", "No. 1 engine (left outer)", "No. 4 engine (right outer)" };
            gaugeOrder = new[] { 2, 0, 1, 3 };
            iasScale = 0.95f;
            flapNames = new[] { "UP", "15", "40", "60" };
            flapRate = 0.12f;
            spoolRate = 0.45f;
            lapseFloor = 0.882f;          // a turbojet holds its push as it speeds up
            lapseRise = 0.068f;
            reverseThrust = 0f;           // it had no reversers
            stallAt = 0.21f;              // the sharp nose of the wing lets go early...
            intakeLimit = 0.14f;          // ...and held nose-high on the runway the intakes choke (Rome, 1952)
            startThrottle = 0.62f;
            flowIdle = 0.25f;
            flowRange = 1.5f;
            balanceArm = 14f;
            stiffness = 2f;
            wheelMass = 380f;

            JetSpec s = CometSpec();
            BuildJet(s);
            CometGear();
            FinishJet(s);
        }

        void CometGear()
        {
            // nose: twin wheels, folds back
            float nose = CometNose - 3.6f;
            Leg("Gear_Nose", new[] { new float3(-.26f, .42f, nose), new float3(.26f, .42f, nose) }, .42f,
                new float3(0, 1.95f, nose), new float3(1, 0, 0), math.radians(96f),
                new[]
                {
                    new float3(-1f, 2f, nose + 1.2f), new float3(1f, 2f, nose + 1.2f), new float3(-1f, 2f, nose - 1.2f),
                    new float3(1f, 2f, nose - 1.2f), new float3(0, 1.6f, nose), new float3(-1.4f, 3.4f, nose), new float3(1.4f, 3.4f, nose)
                },
                new float3(0, .15f, 0));
            // mains: one big wheel each side (two nodes at the ends of its axle), folding outwards into the wing
            float main = CometNose - 15.2f;
            for (int i = 0; i < 2; i++)
            {
                float side = i == 0 ? -1f : 1f, x = side * 4.6f;
                Leg(i == 0 ? "Gear_Main_L" : "Gear_Main_R",
                    new[] { new float3(x - .2f, .68f, main), new float3(x + .2f, .68f, main) }, .68f,
                    new float3(x, 2.2f, main), new float3(0, 0, 1), side * math.radians(92f),
                    new[]
                    {
                        new float3(side * 3.9f, 2.1f, main + 2f), new float3(side * 3.9f, 2.1f, main - 2f), new float3(side * 6.5f, 2.3f, main + 1.8f),
                        new float3(side * 6.5f, 2.3f, main - 1.6f), new float3(side * 2.6f, 2f, main + 1f), new float3(side * 2.6f, 2f, main - 1f),
                        new float3(side * 5.2f, 3f, main), new float3(side * 3.9f, 2.8f, main)
                    },
                    new float3(0, .31f, 0));
            }
        }
    }
}
