using System.IO;
using Unity.Mathematics;
using UnityEngine;

namespace PlaneCrash.EditorTools
{
    /// <summary>Flies a scripted crash and renders it to PNG files, to check the visuals without pressing Play.</summary>
    public static class ViewChecks
    {
        public static string Crash(string folder, float pitch, float speed, float seconds, float3 eye)
        {
            var ground = GroundField.Create();
            var at = new float3(900, GroundField.BaseHeight(900, 0) + 18f - math.min(pitch, 0) * 1.2f, 0);
            var a = new Aircraft(ground, at, speed, pitch);
            for (int i = 0; i < a.vel.Length; i++) a.vel[i] = a.forward * speed;
            a.throttle = 0.2f;
            var view = new PlaneView(a);
            var camera = new GameObject("check camera").AddComponent<Camera>();
            camera.fieldOfView = 45;
            camera.farClipPlane = 4000;
            var target = new RenderTexture(1280, 720, 24);
            camera.targetTexture = target;
            var image = new Texture2D(1280, 720, TextureFormat.RGB24, false);

            const float dt = 1f / 60f;
            int frames = (int)(seconds / dt), shot = 0;
            for (int f = 1; f <= frames; f++)
            {
                a.Step(dt, new PilotInput());
                view.Update(dt);
                if (f == frames / 3 || f == frames * 2 / 3 || f == frames)
                {
                    Vector3 c = a.centre;
                    camera.transform.position = c + (Vector3)eye;
                    camera.transform.LookAt(c);
                    camera.Render();
                    RenderTexture.active = target;
                    image.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0);
                    image.Apply();
                    File.WriteAllBytes(Path.Combine(folder, "view_" + shot++ + ".png"), image.EncodeToPNG());
                    RenderTexture.active = null;
                }
            }
            string result = $"broken={a.brokenCount}";
            camera.targetTexture = null;
            Object.DestroyImmediate(camera.gameObject);
            Object.DestroyImmediate(target);
            Object.DestroyImmediate(image);
            Object.DestroyImmediate(view.root);
            view.DisposeData();
            a.Dispose();
            ground.Dispose();
            return result;
        }
    }
}
