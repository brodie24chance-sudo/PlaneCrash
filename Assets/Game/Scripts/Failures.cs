using System;
using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;

namespace PlaneCrash
{
    public enum PartKind { None, Engine, Wing, Fuselage, Tailplane, Fin, Aileron, Elevator, Rudder, Flap, Slat, Spoiler, Gear }

    /// <summary>
    /// The pieces of an aircraft that can be pointed at and broken. A piece is one number: its kind,
    /// the side it is on and which one of that kind it is.
    /// </summary>
    public static class Parts
    {
        public static int Key(PartKind kind, int side, int index) => (int)kind * 100 + (side + 1) * 10 + index;
        public static PartKind KindOf(int key) => key < 0 ? PartKind.None : (PartKind)(key / 100);
        public static int SideOf(int key) => key / 10 % 10 - 1;
        public static int IndexOf(int key) => key % 10;

        static bool Has(string name, string side) => name.EndsWith("_" + side) || name.Contains("_" + side + "_");

        /// <summary>
        /// Which piece a bit of the model belongs to; -1 for the insides. Wings are cut where the
        /// airframe is built to break, given as distances from the centre line.
        /// </summary>
        public static int Of(string name, Part node, float restX, float2 wingBreaks)
        {
            if (name.StartsWith("Interior")) return -1;
            int side = Has(name, "L") ? -1 : Has(name, "R") ? 1 : 0;
            if (name.StartsWith("Mast")) return Key(PartKind.Engine, 0, 0);
            if (name.StartsWith("Engine") || name.StartsWith("Pylon"))
                return Key(PartKind.Engine, 0, Airframe.EngineOf(name));
            if (name.StartsWith("Gear"))
            {
                int leg = name.Contains("Nose") ? 0 : name.Contains("Center") ? 3 : side < 0 ? 1 : 2;
                return Key(PartKind.Gear, 0, leg);
            }
            if (name.StartsWith("Slat")) return Key(PartKind.Slat, side, 0);
            if (name.StartsWith("Flap")) return Key(PartKind.Flap, side, 0);
            if (name.StartsWith("Aileron")) return Key(PartKind.Aileron, side, name.Contains("Outer") ? 1 : 0);
            if (name.StartsWith("Spoiler")) return Key(PartKind.Spoiler, side, 0);
            if (name.StartsWith("Elevator")) return Key(PartKind.Elevator, side, 0);
            if (name.StartsWith("Rudder")) return Key(PartKind.Rudder, 0, 0);
            if (name.StartsWith("Stabilizer")) return Key(PartKind.Tailplane, side, 0);
            if (name.StartsWith("Fin")) return Key(PartKind.Fin, 0, 0);
            if (name.StartsWith("Wing") || name.StartsWith("Nav"))
            {
                float out_ = math.abs(restX);
                return Key(PartKind.Wing, side, out_ < wingBreaks.x ? 0 : out_ < wingBreaks.y ? 1 : 2);
            }
            return Key(PartKind.Fuselage, 0, math.min((int)node, (int)Part.Tail));
        }

        /// <summary>How far out the wing's middle and outer breaks are.</summary>
        public static float2 WingBreaks(Airframe frame)
        {
            float2 found = new float2(9f, 16f);
            foreach (Joint joint in frame.joints)
            {
                int which = joint.name == "left wing middle" ? 0 : joint.name == "left wing outer" ? 1 : -1;
                if (which < 0 || joint.beams.Count == 0) continue;
                float sum = 0f;
                foreach (int b in joint.beams) sum += math.abs(frame.pos[frame.beams[b].a].x) + math.abs(frame.pos[frame.beams[b].b].x);
                found[which] = sum / (joint.beams.Count * 2);
            }
            return found;
        }

        public static string Title(int key, Airframe frame)
        {
            int side = SideOf(key), index = IndexOf(key);
            string hand = side < 0 ? "Left " : side > 0 ? "Right " : "";
            switch (KindOf(key))
            {
                case PartKind.Engine: return index < frame.engineTitles.Length ? frame.engineTitles[index] : "Engine";
                case PartKind.Wing: return hand + "wing, " + (index == 0 ? "inner" : index == 1 ? "middle" : "outer") + " part";
                case PartKind.Fuselage:
                    if (frame.helicopter) return new[] { "Nose", "Cockpit", "Cabin", "Rear cabin", "Engine deck", "Tail boom" }[index];
                    return new[] { "Nose and cockpit", "Front cabin", "Forward-middle cabin", "Rear-middle cabin", "Rear cabin", "Tail section" }[index];
                case PartKind.Tailplane: return hand + "tailplane";
                case PartKind.Fin: return "Tail fin";
                case PartKind.Aileron: return hand + (frame.twoAilerons ? (index == 1 ? "outer aileron" : "inner aileron") : "aileron");
                case PartKind.Elevator: return hand + "elevator";
                case PartKind.Rudder: return "Rudder";
                case PartKind.Flap: return hand + "flaps";
                case PartKind.Slat: return hand + "slats";
                case PartKind.Spoiler: return hand + "spoilers";
                case PartKind.Gear: return index == 0 ? "Nose gear" : index == 1 ? "Left main gear" : index == 2 ? "Right main gear" : "Centre gear";
                default: return "";
            }
        }
    }

    /// <summary>One thing that can be made to go wrong.</summary>
    public struct Failure
    {
        public string label;
        public Action apply;
    }

    /// <summary>What the failures menu offers for each piece, and what pressing it does.</summary>
    public static class FailureList
    {
        public static List<Failure> For(int key, float3 rest, Aircraft aircraft, PlaneView view, Effects effects)
        {
            var list = new List<Failure>();
            var frame = aircraft.frame;
            int side = Parts.SideOf(key), index = Parts.IndexOf(key);
            string hand = side < 0 ? "left" : "right";

            void Add(string label, Action apply) => list.Add(new Failure { label = label, apply = apply });
            void Break(string label, string joint)
            {
                foreach (Joint j in frame.joints)
                    if (j.name == joint && !j.torn) { Joint found = j; Add(label, () => found.torn = true); }
            }

            if (frame.helicopter)
            {
                var kind = Parts.KindOf(key);
                if (kind == PartKind.Engine || kind == PartKind.Fuselage)
                {
                    if (aircraft.bladesLeft > 0) Add("Break a rotor blade", () => aircraft.LoseBlade());
                    Break("Tear off the rotor mast", "mast");
                }
                if (kind == PartKind.Fin || kind == PartKind.Fuselage)
                {
                    if (!aircraft.tailRotorLost) Add("Lose the tail rotor", () => aircraft.LoseTailRotor());
                    Break("Snap the tail boom", "boom");
                }
            }

            switch (Parts.KindOf(key))
            {
                case PartKind.Engine:
                {
                    if (index >= aircraft.engineRunning.Length || aircraft.EngineGone(index)) break;
                    EngineSpec spec = frame.engines[index];
                    if (!frame.helicopter && !aircraft.FanGone(index))
                    {
                        Add("Throw a blade", () => aircraft.ThrowBlade(index));
                        Add("Burst the disc", () => aircraft.ThrowBlade(index, true));
                    }
                    if (aircraft.engineRunning[index])
                    {
                        Add("Surge it", () => aircraft.Surge(index));
                        Add("Flame out", () => aircraft.Flameout(index));
                    }
                    if (!aircraft.EngineBurning(index))
                        Add("Set it on fire", () =>
                        {
                            effects.SetAlight(spec.back, 1.3f);
                            effects.SetAlight(spec.start + spec.count / 2, 1f);
                            aircraft.BurnEngine(index, UnityEngine.Random.Range(9f, 16f));
                        });
                    if (!frame.helicopter && !aircraft.InletGone(index)) Add("Tear off inlet", () => aircraft.TearInlet(index));
                    Add("Rip it off", () => aircraft.TearEngine(index));
                    break;
                }
                case PartKind.Wing:
                {
                    Part wing = side < 0 ? Part.WingL : Part.WingR;
                    int node = Nearest(frame, rest, wing);
                    int under = Nearest(frame, rest - new float3(0, 3f, 0), wing);
                    Break("Break it off here", hand + " wing " + (index == 0 ? "root" : index == 1 ? "middle" : "outer"));
                    Add("Spill fuel", () => effects.SpillFuel(under));
                    Add("Set it on fire", () => effects.SetAlight(node, 1.4f));
                    break;
                }
                case PartKind.Fuselage:
                {
                    int node = Nearest(frame, rest, Part.Nose, Part.Tail);
                    Joint closest = null;
                    float gap = float.MaxValue;
                    foreach (Joint j in frame.joints)
                    {
                        if (j.torn || !j.name.StartsWith("fuselage ")) continue;
                        float z = float.Parse(j.name.Substring(9), System.Globalization.CultureInfo.InvariantCulture);
                        if (math.abs(z - rest.z) < gap) { gap = math.abs(z - rest.z); closest = j; }
                    }
                    if (closest != null) { Joint found = closest; Add("Break apart here", () => found.torn = true); }
                    Add("Blow a hole", () => effects.Hole((float3)aircraft.pos[node], aircraft.vel[node]));
                    Add("Set it on fire", () => effects.SetAlight(node, 1.3f));
                    break;
                }
                case PartKind.Tailplane:
                    Break("Break it off", hand + " tailplane");
                    break;
                case PartKind.Fin:
                    Break("Break it off", "fin");
                    break;
                case PartKind.Aileron:
                case PartKind.Elevator:
                case PartKind.Rudder:
                case PartKind.Flap:
                case PartKind.Slat:
                case PartKind.Spoiler:
                {
                    if (aircraft.SurfaceGone(key)) break;
                    if (!aircraft.SurfaceJammed(key))
                        Add("Jam it where it is", () => { aircraft.JamSurface(key); view.Hold(key); });
                    Add("Tear it off", () => { aircraft.LoseSurface(key); view.Shed(key); });
                    break;
                }
                case PartKind.Gear:
                {
                    if (index >= frame.gear.Count || !aircraft.legAttached[index]) break;
                    Break("Collapse it", frame.gear[index].name);
                    if (!aircraft.GearJammed(index)) Add("Jam it where it is", () => aircraft.JamGear(index));
                    break;
                }
            }
            return list;
        }

        static int Nearest(Airframe frame, float3 rest, Part only) => Nearest(frame, rest, only, only);

        static int Nearest(Airframe frame, float3 rest, Part from, Part to)
        {
            int best = 0;
            float closest = float.MaxValue;
            for (int i = 0; i < frame.pos.Count; i++)
            {
                if (frame.part[i] < from || frame.part[i] > to) continue;
                float d = math.distancesq(frame.pos[i], rest);
                if (d < closest) { closest = d; best = i; }
            }
            return best;
        }
    }

    public partial class Aircraft
    {
        float[] legHeld;                      // where a jammed gear leg is stuck; below 0 it follows the lever
        float[] engineDoom;                   // seconds before a burning engine quits
        float4 slatStuck = -1f;               // where a jammed slat section is; below 0 it moves normally
        float frozenAileron = 0.05f;
        readonly HashSet<int> jammed = new HashSet<int>(), gone = new HashSet<int>();

        public bool SurfaceJammed(int key) => jammed.Contains(key);
        public bool SurfaceGone(int key) => gone.Contains(key);

        public void Flameout(int e) => engineRunning[e] = false;

        public bool EngineBurning(int e) => engineDoom != null && engineDoom[e] != 0f;

        public void BurnEngine(int e, float seconds)
        {
            if (engineDoom == null) engineDoom = new float[engineRunning.Length];
            engineDoom[e] = seconds;
        }

        void Smoulder(float dt)
        {
            if (engineDoom == null) return;
            for (int e = 0; e < engineDoom.Length; e++)
            {
                if (engineDoom[e] <= 0f) continue;
                engineDoom[e] -= dt;
                if (engineDoom[e] > 0f) continue;
                engineDoom[e] = -1f;          // burnt out: stays marked as having burnt
                if (engineRunning[e] && altitude > 15f && chance.NextFloat() < 0.3f) ThrowBlade(e);   // some go with a bang
                engineRunning[e] = false;
            }
        }

        /// <summary>Every control surface freezes where it is.</summary>
        public void LoseHydraulics()
        {
            if (hydraulicsLost) return;
            hydraulicsLost = true;
            frozenAileron = controls.aileron;
        }

        public float LegPosition(int leg) => legHeld != null && legHeld[leg] >= 0f ? legHeld[leg] : gearUp;

        public bool GearJammed(int leg) => legHeld != null && legHeld[leg] >= 0f;

        public void JamGear(int leg)
        {
            if (legHeld == null)
            {
                legHeld = new float[frame.gear.Count];
                for (int l = 0; l < legHeld.Length; l++) legHeld[l] = -1f;
            }
            legHeld[leg] = gearUp;
        }

        public void JamSurface(int key)
        {
            if (!jammed.Add(key)) return;
            Surface(key, false);
        }

        public void LoseSurface(int key)
        {
            if (!gone.Add(key)) return;
            Surface(key, true);
        }

        /// <summary>Takes a control surface out of the aircraft's hands, either stuck or missing altogether.</summary>
        void Surface(int key, bool torn)
        {
            PartKind kind = Parts.KindOf(key);
            int side = Parts.SideOf(key), index = Parts.IndexOf(key);
            if (kind == PartKind.Slat)
            {
                int first = side < 0 ? 0 : 2;
                for (int i = first; i < first + 2; i++)
                {
                    slatStuck[i] = torn ? 0f : slatOut[i];
                    if (torn) slatOut[i] = 0f;
                }
                return;
            }
            for (int k = 0; k < panels.Length; k++)
            {
                Panel p = panels[k];
                if (kind != PartKind.Rudder && (frame.pos[p.n.x].x < 0f ? -1 : 1) != side) continue;
                switch (kind)
                {
                    case PartKind.Aileron:
                        if (p.gain.x == 0f || (frame.twoAilerons && (p.locked > 0f) != (index == 1))) continue;
                        if (!torn) p.incidence += controls.aileron * p.gain.x * (p.locked > 0f ? controls.outerAileron : 1f);
                        p.gain.x = 0f;
                        break;
                    case PartKind.Elevator:
                        if (p.gain.y == 0f) continue;
                        if (!torn) p.incidence += controls.elevator * p.gain.y;
                        p.gain.y = 0f;
                        break;
                    case PartKind.Rudder:
                        if (p.gain.z == 0f) continue;
                        if (!torn) p.incidence += controls.rudder * p.gain.z;
                        p.gain.z = 0f;
                        break;
                    case PartKind.Flap:
                        if (p.gain.w == 0f) continue;
                        if (torn) p.gain.w = 0f;
                        else p.flapJam = flaps + 1f;
                        break;
                    case PartKind.Spoiler:
                        if (p.spoil == 0f) continue;
                        if (torn) p.spoil = 0f;
                        else p.spoilJam = spoilers + 1f;
                        break;
                    default:
                        continue;
                }
                panels[k] = p;
            }
        }
    }
}
