using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace PlaneCrash
{
    /// <summary>Draws the dummies: the segments modelled in Blender, laid along the ragdoll's joints.</summary>
    public class DummyView : System.IDisposable
    {
        enum Segment { Pelvis, Abdomen, Chest, Head, UpperArm, Forearm, Thigh, Shin, Foot, Count }

        readonly Mesh[] meshes = new Mesh[(int)Segment.Count];
        readonly Material[] materials;
        readonly List<Matrix4x4>[] placed = new List<Matrix4x4>[(int)Segment.Count];

        public DummyView()
        {
            var model = PlaneModel.Load("dummy");
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            materials = new Material[model.materials.Count];
            for (int m = 0; m < materials.Length; m++)
            {
                var source = model.materials[m];
                var material = new Material(shader) { name = source.name, enableInstancing = true };
                material.SetColor("_BaseColor", source.colour);
                material.SetFloat("_Smoothness", 1f - source.roughness);
                material.SetFloat("_Metallic", source.metallic);
                // a touch of their own light, so they still read yellow in the shade of the cabin
                material.EnableKeyword("_EMISSION");
                material.SetColor("_EmissionColor", source.colour.linear * 0.12f);
                materials[m] = material;
            }

            for (int s = 0; s < (int)Segment.Count; s++)
            {
                var pos = new List<Vector3>();
                var normal = new List<Vector3>();
                var subs = new List<int>[materials.Length];
                for (int m = 0; m < subs.Length; m++) subs[m] = new List<int>();
                foreach (var part in model.parts)
                {
                    if (!part.name.StartsWith("Dummy_" + (Segment)s + "_")) continue;
                    foreach (int t in part.tris) subs[part.material].Add(t + pos.Count);
                    pos.AddRange(part.pos);
                    normal.AddRange(part.normal);
                }
                var mesh = new Mesh { name = "Dummy_" + (Segment)s, subMeshCount = materials.Length };
                mesh.SetVertices(pos);
                mesh.SetNormals(normal);
                for (int m = 0; m < materials.Length; m++) mesh.SetTriangles(subs[m], m);
                mesh.RecalculateBounds();
                meshes[s] = mesh;
                placed[s] = new List<Matrix4x4>();
            }
        }

        static quaternion Facing(float3 up, float3 rightish)
        {
            up = math.normalizesafe(up, new float3(0, 1, 0));
            float3 right = math.normalizesafe(rightish - up * math.dot(rightish, up), math.normalizesafe(math.cross(up, new float3(0, 0, 1)), new float3(1, 0, 0)));
            return new quaternion(new float3x3(right, up, math.cross(right, up)));
        }

        void Put(Segment s, float3 at, quaternion turn) => placed[(int)s].Add(Matrix4x4.TRS(at, turn, Vector3.one));

        /// <param name="eye">The camera: a dummy whose head it is inside is left out, so the cockpit view stays clear.</param>
        public void Draw(Dummies dummies, Vector3 eye)
        {
            foreach (var list in placed) list.Clear();
            for (int k = 0; k < dummies.Count; k++)
            {
                int start = k * Body.Count;
                float3 P(int i) => (float3)dummies.pos[start + i];
                if (math.distance(P(Body.Head), (float3)eye) < 1.1f) continue;

                float3 hips = (P(Body.HipL) + P(Body.HipR)) * 0.5f;
                float3 across = P(Body.HipR) - P(Body.HipL);
                float3 chest = P(Body.ShoulderR) - P(Body.ShoulderL);
                quaternion pelvis = Facing(P(Body.Waist) - hips, across);
                quaternion trunk = Facing(P(Body.Neck) - P(Body.Waist), chest);
                Put(Segment.Pelvis, hips, pelvis);
                Put(Segment.Abdomen, hips, pelvis);
                Put(Segment.Chest, P(Body.Waist), trunk);
                Put(Segment.Head, P(Body.Neck), Facing(P(Body.Head) - P(Body.Neck), chest));
                float3 out_ = math.normalizesafe(chest) * 0.015f;
                for (int side = 0; side < 2; side++)
                {
                    int shoulder = side == 0 ? Body.ShoulderL : Body.ShoulderR, elbow = side == 0 ? Body.ElbowL : Body.ElbowR;
                    int hand = side == 0 ? Body.HandL : Body.HandR, hip = side == 0 ? Body.HipL : Body.HipR;
                    int knee = side == 0 ? Body.KneeL : Body.KneeR, ankle = side == 0 ? Body.AnkleL : Body.AnkleR;
                    float3 offset = side == 0 ? -out_ : out_;
                    Put(Segment.UpperArm, P(shoulder) + offset, Facing(P(shoulder) - P(elbow), chest));
                    Put(Segment.Forearm, P(elbow) + offset, Facing(P(elbow) - P(hand), chest));
                    Put(Segment.Thigh, P(hip), Facing(P(hip) - P(knee), across));
                    Put(Segment.Shin, P(knee), Facing(P(knee) - P(ankle), across));
                    Put(Segment.Foot, P(ankle), Facing(P(knee) - P(ankle), across));
                }
            }

            var everywhere = new Bounds(Vector3.zero, Vector3.one * 100000f);
            for (int s = 0; s < meshes.Length; s++)
            {
                if (placed[s].Count == 0) continue;
                for (int m = 0; m < materials.Length; m++)
                {
                    var rp = new RenderParams(materials[m])
                    {
                        worldBounds = everywhere, shadowCastingMode = ShadowCastingMode.On, receiveShadows = true,
                        layer = Atmosphere.HiddenFromReflections
                    };
                    Graphics.RenderMeshInstanced(rp, meshes[s], m, placed[s]);
                }
            }
        }

        public void Dispose()
        {
            foreach (var m in meshes) Object.Destroy(m);
            foreach (var m in materials) Object.Destroy(m);
        }
    }
}
