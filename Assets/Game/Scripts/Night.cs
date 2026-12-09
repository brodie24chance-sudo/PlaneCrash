using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace PlaneCrash
{
    /// <summary>The airfield's lights, and the aircraft's own landing light, which come on as it gets dark.</summary>
    public class Night : IDisposable
    {
        readonly Mesh lamps;
        readonly Material material;
        readonly Light landing;

        public Night()
        {
            var pos = new List<Vector3>();
            var corner = new List<Vector2>();
            var colour = new List<Color>();
            var index = new List<int>();
            Vector2[] c = { new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1) };
            void Lamp(float x, float z, Color color, float size = 1f)
            {
                float y = GroundField.BaseHeight(x, z) + 0.35f;
                int o = pos.Count;
                for (int k = 0; k < 4; k++) { pos.Add(new Vector3(x, y, z)); corner.Add(c[k]); colour.Add(new Color(color.r, color.g, color.b, size)); }
                index.AddRange(new[] { o, o + 2, o + 1, o, o + 3, o + 2 });
            }
            Color white = new Color(1f, 0.92f, 0.78f), red = new Color(1f, 0.12f, 0.08f), green = new Color(0.1f, 1f, 0.25f), blue = new Color(0.12f, 0.3f, 1f), amber = new Color(1f, 0.6f, 0.15f);

            for (float z = -1500f; z <= 1500f; z += 30f)
            {
                Lamp(-23f, z, white, 1.2f);
                Lamp(23f, z, white, 1.2f);
            }
            for (float z = -1380f; z <= 1380f; z += 15f) Lamp(0f, z, white, 0.8f);
            for (float x = -22f; x <= 22f; x += 4f) { Lamp(x, -1506f, green, 1.1f); Lamp(x, 1506f, red, 1.1f); }
            for (float z = -2100f; z < -1510f; z += 30f) Lamp(0f, z, white, 1.3f);                 // the approach
            for (float z = -2100f; z < -1510f; z += 150f) for (float x = -14f; x <= 14f; x += 4f) if (x != 0f) Lamp(x, z, white, 1.0f);
            for (int k = 0; k < 4; k++) Lamp(-32f - k * 3f, -1100f, k < 2 ? red : white, 1.4f);     // glide slope lamps
            for (float z = -11f; z <= 11f; z += 8f) Lamp(34f, z, blue);                           // taxiway
            for (float x = 24f; x <= 56f; x += 8f) { Lamp(x, 11f, blue); Lamp(x, -11f, blue); }
            for (float z = -380f; z <= 380f; z += 40f) { Lamp(55f, z, blue); Lamp(150f, z, blue); }
            for (float z = -360f; z <= 360f; z += 80f) for (float x = 70f; x <= 140f; x += 35f) Lamp(x, z, amber, 1.6f);      // apron floods

            lamps = new Mesh { indexFormat = IndexFormat.UInt32 };
            lamps.SetVertices(pos);
            lamps.SetUVs(1, corner);
            lamps.SetColors(colour);
            lamps.SetTriangles(index, 0);
            lamps.bounds = new Bounds(Vector3.zero, Vector3.one * 100000f);
            material = new Material(Shader.Find("PlaneCrash/Lamps"));

            landing = new GameObject("Landing light").AddComponent<Light>();
            landing.type = LightType.Spot;
            landing.range = 700f;
            landing.spotAngle = 38f;
            landing.innerSpotAngle = 12f;
            landing.intensity = 0f;
            landing.color = new Color(1f, 0.95f, 0.85f);
            landing.shadows = LightShadows.None;
        }

        public void Update(Aircraft aircraft, float night)
        {
            material.SetFloat("_Glow", Mathf.Clamp01(night * 1.2f));
            Graphics.DrawMesh(lamps, Matrix4x4.identity, material, Atmosphere.HiddenFromReflections, null, 0, null, false, false);
            bool on = night > 0.25f;
            landing.intensity = on ? 60f * night : 0f;
            landing.enabled = on;
            if (!on) return;
            Vector3 f = (Vector3)aircraft.forward;
            landing.transform.position = (Vector3)aircraft.centre + f * 8f + (Vector3)aircraft.up * -0.5f;
            landing.transform.rotation = Quaternion.LookRotation((f + Vector3.down * 0.12f).normalized);
        }

        public void Dispose()
        {
            if (landing != null) UnityEngine.Object.Destroy(landing.gameObject);
            UnityEngine.Object.Destroy(lamps);
            UnityEngine.Object.Destroy(material);
        }
    }
}
