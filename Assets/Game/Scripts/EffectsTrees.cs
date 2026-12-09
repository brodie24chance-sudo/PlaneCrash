using Unity.Mathematics;
using UnityEngine;
using Random = UnityEngine.Random;

namespace PlaneCrash
{
    /// <summary>Wood and green flying where the aircraft goes through trees.</summary>
    public partial class Effects
    {
        int treeSides;          // one bit per wing already opened by a tree

        void Trees()
        {
            foreach (Aircraft.TreeHit hit in aircraft.treeHits)
            {
                Vector3 at = hit.at, v = hit.velocity;
                if (hit.node < 0 && !hit.felled)
                {
                    for (int i = 0; i < 4; i++)
                        shrapnel.Add(at + Random.insideUnitSphere, v * Random.Range(0.1f, 0.5f) + Random.insideUnitSphere * 6f, Random.Range(0.2f, 0.55f), Shrapnel.Kind.Leaf);
                    continue;
                }

                float hard = Mathf.Clamp01(hit.speed / 60f);
                if (hit.felled)
                {
                    booms.Add(new Boom { at = at, size = 0.05f + hard * 0.08f, sound = "" });     // the tree makes its own noise
                    jolt = Mathf.Max(jolt, 8f + hard * 30f);
                    for (int i = 0; i < 16; i++)
                        shrapnel.Add(at + Random.insideUnitSphere * 0.5f, v * Random.Range(0.1f, 0.6f) + Random.insideUnitSphere * 9f + Vector3.up * 4f,
                            Random.Range(0.12f, 0.45f) * hit.size, Shrapnel.Kind.Wood);
                    Vector3 crown = new Vector3(at.x, at.y + 3f * hit.size, at.z);
                    for (int i = 0; i < 40; i++)
                        shrapnel.Add(crown + Random.insideUnitSphere * 2f * hit.size, v * Random.Range(0.1f, 0.5f) + Random.insideUnitSphere * 7f + Vector3.up * 3f,
                            Random.Range(0.25f, 0.7f), Shrapnel.Kind.Leaf);
                    for (int i = 0; i < 6; i++)
                        Emit(dust, at + Random.insideUnitSphere, v * 0.2f + Random.insideUnitSphere * 4f, Random.Range(2f, 4.5f), Random.Range(0.8f, 2f), Soil(0.4f));
                }
                else if (hit.speed > 8f)
                    for (int i = 0; i < 5; i++)
                        shrapnel.Add(at, v * Random.Range(0.1f, 0.4f) + Random.insideUnitSphere * 6f, Random.Range(0.1f, 0.3f), Shrapnel.Kind.Wood);

                if (hit.node < 0 || hit.speed < 25f) continue;
                for (int i = 0; i < 10; i++)
                    shrapnel.Add(at, v * Random.Range(0.4f, 0.9f) + Random.insideUnitSphere * 8f, Random.Range(0.12f, 0.45f), Scrap());

                // a trunk through a wing opens its tank
                Part part = aircraft.frame.part[hit.node];
                if (part != Part.WingL && part != Part.WingR) continue;
                int side = part == Part.WingL ? 1 : 2;
                if ((treeSides & side) != 0) continue;
                treeSides |= side;
                int low = Underside(hit.node, p => p == part, 3f);
                SpillFuel(low);
                if (hit.speed > 45f && Random.value < 0.45f) Ignite(low, At(low), 1.4f, Random.Range(25f, 45f), false, 0.5f);
            }
        }
    }
}
