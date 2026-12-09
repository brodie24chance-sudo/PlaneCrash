using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Unity.Mathematics;
using UnityEngine;

namespace PlaneCrash
{
    public class ModelPart
    {
        public string name;
        public int material;
        public List<Vector3> pos = new List<Vector3>();
        public List<Vector3> normal = new List<Vector3>();
        public List<Vector2> uv = new List<Vector2>();
        public List<int> tris = new List<int>();

        public int Vertex(float3 p, float3 n)
        {
            pos.Add(p);
            normal.Add(n);
            uv.Add(Vector2.zero);
            return pos.Count - 1;
        }

        public void Quad(float3 a, float3 b, float3 c, float3 d)
        {
            float3 n = math.normalizesafe(math.cross(b - a, c - a), new float3(0, 1, 0));
            int i = Vertex(a, n), j = Vertex(b, n), k = Vertex(c, n), l = Vertex(d, n);
            tris.Add(i); tris.Add(j); tris.Add(k);
            tris.Add(i); tris.Add(k); tris.Add(l);
        }

        public void Box(float3 centre, float3 size)
        {
            float3 h = size * 0.5f;
            float3 P(int x, int y, int z) => centre + new float3(x * h.x, y * h.y, z * h.z);
            Quad(P(-1, 1, -1), P(-1, 1, 1), P(1, 1, 1), P(1, 1, -1));
            Quad(P(-1, -1, -1), P(1, -1, -1), P(1, -1, 1), P(-1, -1, 1));
            Quad(P(1, -1, -1), P(1, 1, -1), P(1, 1, 1), P(1, -1, 1));
            Quad(P(-1, -1, -1), P(-1, -1, 1), P(-1, 1, 1), P(-1, 1, -1));
            Quad(P(-1, -1, 1), P(1, -1, 1), P(1, 1, 1), P(-1, 1, 1));
            Quad(P(-1, -1, -1), P(-1, 1, -1), P(1, 1, -1), P(1, -1, -1));
        }
    }

    public class ModelMaterial
    {
        public string name, texture;
        public Color colour;
        public float roughness, metallic, emission;
    }

    /// <summary>One way something moves: turn about a hinge and slide, both by the same amount.</summary>
    [Serializable]
    public class MotionSlot
    {
        public string channel;                 // which control drives it
        public float[] hinge, axis, slide;     // model space
        public float angle, drive;             // degrees at full travel; which way the control runs it
        public float[] checkRest, checkPosed;  // three points before and after full travel, as drawn in Blender
    }

    [Serializable]
    public class PlaneMotion
    {
        public MotionSlot[] slots;
        public string[] parts;
        public int[] partSlots;
    }

    /// <summary>
    /// A plane's mesh exported from Blender. The airliner gets its cabin built here, to see when it splits
    /// open; the DC-10 comes with its own, and with a list of how its parts move.
    /// </summary>
    public class PlaneModel
    {
        public readonly List<ModelMaterial> materials = new List<ModelMaterial>();
        public readonly List<ModelPart> parts = new List<ModelPart>();
        public PlaneMotion motion;

        public static PlaneModel Load(string name = "airliner")
        {
            var asset = Resources.Load<TextAsset>("Plane/" + name);
            if (asset == null) throw new FileNotFoundException("Resources/Plane/" + name + ".bytes is missing; run the export script in Blender");
            var model = new PlaneModel();
            using (var r = new BinaryReader(new MemoryStream(asset.bytes)))
            {
                if (new string(r.ReadChars(4)) != "PLN1") throw new InvalidDataException("not a PLN1 file");
                string Text() => Encoding.UTF8.GetString(r.ReadBytes(r.ReadInt32()));
                Vector3 V3() => new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());

                int count = r.ReadInt32();
                for (int i = 0; i < count; i++)
                {
                    var m = new ModelMaterial { name = Text() };
                    m.colour = new Color(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                    m.roughness = r.ReadSingle();
                    m.metallic = r.ReadSingle();
                    m.emission = r.ReadSingle();
                    m.texture = Text();
                    model.materials.Add(m);
                }
                count = r.ReadInt32();
                for (int i = 0; i < count; i++)
                {
                    var part = new ModelPart { name = Text(), material = r.ReadInt32() };
                    int verts = r.ReadInt32();
                    for (int v = 0; v < verts; v++) part.pos.Add(V3());
                    for (int v = 0; v < verts; v++) part.normal.Add(V3());
                    for (int v = 0; v < verts; v++) part.uv.Add(new Vector2(r.ReadSingle(), r.ReadSingle()));
                    int tris = r.ReadInt32() * 3;
                    for (int t = 0; t < tris; t++) part.tris.Add(r.ReadInt32());
                    model.parts.Add(part);
                }
            }
            var motion = Resources.Load<TextAsset>("Plane/" + name + "_motion");
            if (motion != null) model.motion = JsonUtility.FromJson<PlaneMotion>(motion.text);
            if (name == "airliner") model.Interior();
            return model;
        }

        ModelPart Part(string name, Color colour, float roughness, float metallic)
        {
            materials.Add(new ModelMaterial { name = name, texture = "", colour = colour, roughness = roughness, metallic = metallic });
            var part = new ModelPart { name = name, material = materials.Count - 1 };
            parts.Add(part);
            return part;
        }

        /// <summary>A point on the inside of the cabin wall, scaled in from the skin.</summary>
        static float3 Inside(float z, float angle, float scale)
        {
            float4 p = Airframe.Profile(z);
            float3 s = Airframe.Skin(z, angle);
            var middle = new float3(0, p.w, z);
            return middle + (s - middle) * scale;
        }

        void Interior()
        {
            var frames = Part("Interior_Frames", new Color(0.55f, 0.58f, 0.30f), 0.6f, 0.3f);
            var stringers = Part("Interior_Stringers", new Color(0.62f, 0.60f, 0.34f), 0.6f, 0.3f);
            var lining = Part("Interior_Insulation", new Color(0.82f, 0.66f, 0.30f), 0.95f, 0f);
            var floor = Part("Interior_Floor", new Color(0.20f, 0.21f, 0.24f), 0.8f, 0.1f);
            var seats = Part("Interior_Seats", new Color(0.11f, 0.17f, 0.36f), 0.85f, 0f);

            const int segments = 24;
            for (float z = 15.9f; z > -12.5f; z -= 0.8f)
                for (int k = 0; k < segments; k++)
                {
                    float a = 2 * math.PI * k / segments, b = 2 * math.PI * (k + 1) / segments;
                    frames.Quad(Inside(z, a, 0.965f), Inside(z, b, 0.965f), Inside(z, b, 0.90f), Inside(z, a, 0.90f));
                }

            for (int k = 0; k < 16; k++)
            {
                float a = 2 * math.PI * (k + 0.5f) / 16;
                for (float z = 16.2f; z > -13.5f; z -= 0.6f)
                    stringers.Quad(Inside(z, a, 0.955f), Inside(z - 0.6f, a, 0.955f), Inside(z - 0.6f, a + 0.03f, 0.955f), Inside(z, a + 0.03f, 0.955f));
            }

            // patches of insulation blanket between some of the frames
            var random = new Unity.Mathematics.Random(1234);
            for (float z = 12.7f; z > -10.5f; z -= 0.8f)
                for (int k = 0; k < segments; k++)
                {
                    if (random.NextFloat() < 0.45f) continue;
                    float a = 2 * math.PI * k / segments, b = 2 * math.PI * (k + 1) / segments;
                    lining.Quad(Inside(z, a, 0.94f), Inside(z, b, 0.94f), Inside(z - 0.8f, b, 0.94f), Inside(z - 0.8f, a, 0.94f));
                }

            const float height = 3.3f;
            float HalfWidth(float z)
            {
                float4 p = Airframe.Profile(z);
                float s = math.clamp((p.w - height) / math.max(p.w - p.y, 0.1f), 0f, 1f);
                return p.z * math.sqrt(1f - s * s) * 0.9f;
            }
            for (float z = 13.8f; z > -11f; z -= 0.5f)
            {
                float w0 = HalfWidth(z), w1 = HalfWidth(z - 0.5f);
                for (int i = 0; i < 6; i++)
                {
                    float a = -1f + i / 3f, b = -1f + (i + 1) / 3f;
                    floor.Quad(new float3(a * w0, height, z), new float3(b * w0, height, z), new float3(b * w1, height, z - 0.5f), new float3(a * w1, height, z - 0.5f));
                }
            }

            for (float z = 11.6f; z > -9.4f; z -= 0.86f)
                foreach (float x in new[] { -1.38f, -0.92f, -0.46f, 0.46f, 0.92f, 1.38f })
                {
                    seats.Box(new float3(x, 3.72f, z), new float3(0.4f, 0.12f, 0.44f));
                    seats.Box(new float3(x, 4.1f, z - 0.25f), new float3(0.4f, 0.72f, 0.1f));
                    floor.Box(new float3(x, 3.49f, z), new float3(0.3f, 0.36f, 0.06f));
                }

            var deck = Part("Interior_Seats_Crew", new Color(0.11f, 0.17f, 0.36f), 0.85f, 0f);
            foreach (float x in new[] { -0.45f, 0.45f })
            {
                deck.Box(new float3(x, 3.72f, 14.4f), new float3(0.4f, 0.12f, 0.44f));
                deck.Box(new float3(x, 4.1f, 14.15f), new float3(0.4f, 0.72f, 0.1f));
                floor.Box(new float3(x, 3.49f, 14.4f), new float3(0.3f, 0.36f, 0.06f));
            }
        }
    }
}
