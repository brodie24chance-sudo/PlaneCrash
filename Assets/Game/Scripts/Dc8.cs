using Unity.Mathematics;

namespace PlaneCrash
{
    /// <summary>
    /// The DC-8-72, NASA's flying laboratory: a long thin tube on four big fans. Every number here is also
    /// in build_dc8.py; "d" is metres aft of the nose and Unity z = 22.5 - d.
    /// </summary>
    public partial class Airframe
    {
        const float Dc8Nose = 22.5f;

        static JetSpec Dc8Spec()
        {
            var s = new JetSpec
            {
                noseZ = Dc8Nose,
                d = new[] { 0f, .2f, .5f, 1f, 1.6f, 2.3f, 3f, 4f, 5f, 6.5f, 8f, 32f, 35f, 38f, 41f, 43.5f, 45.5f, 47f },
                top = new[] { 3.75f, 4.15f, 4.42f, 4.75f, 5.15f, 5.55f, 5.82f, 6f, 6.08f, 6.14f, 6.15f, 6.15f, 6.14f, 6.1f, 6f, 5.85f, 5.65f, 5.35f },
                belly = new[] { 3.75f, 3.4f, 3.15f, 2.9f, 2.68f, 2.5f, 2.36f, 2.22f, 2.14f, 2.07f, 2.05f, 2.05f, 2.2f, 2.65f, 3.35f, 4f, 4.55f, 5.1f },
                half = new[] { 0f, .34f, .6f, .9f, 1.17f, 1.39f, 1.55f, 1.7f, 1.79f, 1.85f, 1.87f, 1.87f, 1.82f, 1.62f, 1.25f, .85f, .48f, .12f },
                wide = new[] { 3.75f, 3.75f, 3.78f, 3.82f, 3.88f, 3.95f, 4.02f, 4.08f, 4.12f, 4.15f, 4.15f, 4.15f, 4.2f, 4.35f, 4.6f, 4.85f, 5.05f, 5.22f },
                split = 8f,
                fairing = new float4(13.5f, 17.5f, 25.5f, 30f),
                fairShape = new float3(2.15f, 2.75f, .95f),
                sections = new[] { 7f, 14f, 21f, 28f, 36f },
                fuselageMass = 38000f, fuselageDrag = 3.6f, noseTipY = 3.75f, tailTipY = 5.22f,

                wingX = new[] { 1.8f, 3.3f, 4.9f, 6.4f, 7.9f, 9.4f, 11f, 12.5f, 13.9f, 15.8f, 17.6f, 19.4f, 21f, 22.5f },
                leading = x => Lerp(x, new[] { 0f, 1.87f, 22.6f }, new[] { 13.9f, 15.2f, 28.9f }),
                trailing = x => Lerp(x, new[] { 1.87f, 8f, 22.6f }, new[] { 24.6f, 25.6f, 31.5f }),
                height = x => 2.75f + (x - 1.87f) * .11f,
                thickness = x => Lerp(x, new[] { 1.87f, 8f, 22.6f }, new[] { .12f, .105f, .095f }),
                wingMass = 17000f, incidence = .048f, aileronGain = .075f, flapGain = .34f,
                aileronIn = new float2(7.3f, 9.4f), aileronOut = new float2(15.2f, 21f),
                flaps = new[] { new float2(2.1f, 7.2f), new float2(9.5f, 15f) },
                spoilers = new[] { new float2(2.4f, 6.9f), new float2(10f, 14.8f) },
                boxX = 6f, middleCut = 5, outerCut = 10,

                stabX = new[] { 1.1f, 2.4f, 3.8f, 5.2f, 6.3f, 7.2f },
                stabLeading = x => 40.2f + (x - .8f) * .83f,
                stabTrailing = x => 45f + (x - .8f) * .45f,
                stabHeight = x => 4.95f + (x - .8f) * .17f,
                stabMass = 55f, stabIncidence = -.1f, elevatorGain = -.3f,
                finY = new[] { 6.5f, 7.8f, 9.1f, 10.4f, 11.7f, 12.9f },
                finLeading = y => 36.8f + (y - 6f),
                finTrailing = y => 44.6f + (y - 6f) * .324f,
                finMass = 90f, rudderGain = -.28f,

                // inboard pair first (left, right), then outboard: the order Airframe.EngineOf reads names in
                engines = new[]
                {
                    Dc8Engine("left inner engine", Part.EngineL, -7.9f, 1.65f, 15.9f, new int2(3, 5)),
                    Dc8Engine("right inner engine", Part.EngineR, 7.9f, 1.65f, 15.9f, new int2(3, 5)),
                    Dc8Engine("left outer engine", Part.EngineL2, -13.9f, 2.3f, 19.9f, new int2(7, 9)),
                    Dc8Engine("right outer engine", Part.EngineR2, 13.9f, 2.3f, 19.9f, new int2(7, 9))
                },

                cuts = new[] { 15.5f, 10f, 5f, -7f, -13f },
                cutLimits = new[] { 24f, 26f, 15f, 12f, 22f },
                centreSplit = 1f, finRoot = -18f
            };

            var rings = new float[31];
            rings[0] = .8f;
            rings[1] = 1.9f;
            rings[2] = 3.2f;
            for (int i = 0; i < 25; i++) rings[3 + i] = 4.6f + i * 1.5f;
            rings[28] = 42.4f;
            rings[29] = 44.4f;
            rings[30] = 46.4f;
            s.ringAt = rings;
            return s;
        }

        /// <summary>A CFM56 in its pod: x out from the centre line, y the axis height, inlet d metres aft of the nose.</summary>
        static JetEngine Dc8Engine(string name, Part group, float x, float y, float inlet, int2 stations) => new JetEngine
        {
            name = name, group = group, stations = stations,
            hubs = new[] { new float3(x, y, Dc8Nose - inlet - .5f), new float3(x, y, Dc8Nose - inlet - 2.3f), new float3(x, y, Dc8Nose - inlet - 4.3f) },
            radii = new[] { 1f, 1.05f, .65f },
            ringMass = 120f, hubMass = 280f, limit = 7f
        };

        void BuildDc8()
        {
            title = "DC-8";
            model = "dc8";
            around = 12;
            totalMass = 115000f;
            maxThrust = 93000f;           // with idle, the 98 kN of a CFM56-2
            idleThrust = 5000f;
            conventional = true;
            attitudeSpan = 10f;
            centreHeight = 4.1f;
            legFrom = 0.15f;
            legTo = 0.85f;
            cockpitForward = 22.9f;
            cockpitMin = 19.5f;
            chaseDistance = 74f;
            barrelHull = 1.95f;
            engineHull = 1.2f;
            engineHullLength = 5.5f;
            flipScale = 1f;
            engineNames = new[] { "ENG 2", "ENG 3", "ENG 1", "ENG 4" };
            engineTitles = new[] { "No. 2 engine (left inner)", "No. 3 engine (right inner)", "No. 1 engine (left outer)", "No. 4 engine (right outer)" };
            gaugeOrder = new[] { 2, 0, 1, 3 };
            twoAilerons = true;
            iasScale = 0.95f;
            flapNames = new[] { "UP", "12", "25", "50" };
            flapRate = 0.1f;
            spoolRate = 0.55f;
            lapseFloor = 0.568f;
            lapseRise = 0.25f;
            startThrottle = 0.25f;
            flowIdle = 0.4f;
            flowRange = 3.4f;
            balanceArm = 23f;
            stiffness = 2.4f;
            wheelMass = 520f;

            JetSpec s = Dc8Spec();
            BuildJet(s);
            Dc8Gear();
            FinishJet(s);
        }

        void Dc8Gear()
        {
            // nose: twin wheels, folds forward
            float nose = Dc8Nose - 6f;
            Leg("Gear_Nose", new[] { new float3(-.3f, .45f, nose), new float3(.3f, .45f, nose) }, .45f,
                new float3(0, 2.45f, nose), new float3(1, 0, 0), -math.radians(101f),
                new[]
                {
                    new float3(-1.2f, 2.5f, nose + 1.5f), new float3(1.2f, 2.5f, nose + 1.5f), new float3(-1.2f, 2.5f, nose - 1.5f),
                    new float3(1.2f, 2.5f, nose - 1.5f), new float3(0, 2.1f, nose), new float3(-1.6f, 4.2f, nose), new float3(1.6f, 4.2f, nose)
                },
                new float3(0, .2f, 0));
            // mains: four wheels on a bogie, fold inboard
            float main = Dc8Nose - 23.5f;
            for (int i = 0; i < 2; i++)
            {
                float side = i == 0 ? -1f : 1f, x = side * 3.18f;
                Leg(i == 0 ? "Gear_Main_L" : "Gear_Main_R",
                    new[] { new float3(x - .4f, .56f, main + .72f), new float3(x + .4f, .56f, main + .72f), new float3(x - .4f, .56f, main - .72f), new float3(x + .4f, .56f, main - .72f) }, .56f,
                    new float3(x, 2.65f, main), new float3(0, 0, 1), -side * math.radians(94f),
                    new[]
                    {
                        new float3(side * 2.2f, 2.5f, main + 2.4f), new float3(side * 2.2f, 2.5f, main - 2f), new float3(side * 4.9f, 2.8f, main + 2f),
                        new float3(side * 4.9f, 2.9f, main - 1.6f), new float3(side * 1.4f, 2.1f, main + 1.4f), new float3(side * 1.4f, 2.1f, main - 1.6f),
                        new float3(side * 1.8f, 4.3f, main), new float3(side * 3.3f, 3.3f, main)
                    },
                    new float3(-side * .1f, .25f, 0));
            }
        }
    }
}
