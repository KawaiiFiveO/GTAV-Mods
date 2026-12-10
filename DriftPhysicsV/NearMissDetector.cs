using System;
using System.Collections.Generic;
using GTA;
using GTA.Math;
using GTA.Native;

namespace DriftPhysics
{
    /// <summary>One pass of an NPC car within NearMissGap of the player's car.</summary>
    struct NearMissPass
    {
        public float Gap, RelativeSpeed;
        public bool Touched, NearMiss;
        /// <summary>Side of the player's car that the other was on when closest: -1 left, 1 right.</summary>
        public int Side;
    }

    /// <summary>
    /// Near misses with traffic, which recharge nitro and burst the drift smoke: an NPC-driven car passes within
    /// NearMissGap m at NearMissSpeed m/s or more, with no contact. For the land vehicle the player drives.
    /// </summary>
    sealed class NearMissDetector
    {
        const float Range = 15f, Exit = 1f;
        /// <summary>Most space between the cars' heights, meters, for roads above and below to not count.</summary>
        const float MaxHeightGap = 0.5f;
        const int ScanMs = 100;

        // NearMissGap and NearMissSpeed in [Nitro].
        float gapLimit = 1f, speedLimit = 10f;

        readonly Dictionary<int, PassState> passes = new Dictionary<int, PassState>();
        Vehicle[] nearby = Array.Empty<Vehicle>();
        int nextScan;

        /// <summary>Passes that ended as near misses this frame.</summary>
        public int Count { get; private set; }
        /// <summary>Last pass that was a near miss.</summary>
        public NearMissPass LastNearMiss { get; private set; }
        /// <summary>Last pass of an NPC car, for the Full overlay.</summary>
        public NearMissPass LastPass { get; private set; }
        public bool HasLastPass { get; private set; }

        sealed class PassState
        {
            public bool Active;
            public NearMissPass Pass;
        }

        public void Load(IniFile ini)
        {
            gapLimit = ini.GetValue("Nitro", "NearMissGap", 1f);
            speedLimit = ini.GetValue("Nitro", "NearMissSpeed", 10f);
        }

        /// <summary>Call every frame; needed is false when nothing uses the result.</summary>
        public void Update(bool needed)
        {
            Ped player = Game.Player.Character;
            Vehicle v = player.CurrentVehicle;
            if (!needed || v == null || !v.Exists() || v.Driver != player || !Nitro.IsLand(v) || !player.IsSittingInVehicle(v))
            {
                passes.Clear();
                Count = 0;
                return;
            }
            Count = Scan(v);
        }

        /// <summary>Tracks NPC cars passing the player's car; returns how many passes ended as near misses this frame.</summary>
        int Scan(Vehicle player)
        {
            if (Game.GameTime >= nextScan)
            {
                nextScan = Game.GameTime + ScanMs;
                nearby = World.GetNearbyVehicles(player.Position, Range, Array.Empty<Model>());
                // Passes of cars no longer in range end.
                var inRange = new HashSet<int>();
                foreach (Vehicle other in nearby)
                {
                    if (other != null)
                    {
                        inRange.Add(other.Handle);
                    }
                }
                var gone = new List<int>();
                foreach (var pair in passes)
                {
                    if (!inRange.Contains(pair.Key))
                    {
                        gone.Add(pair.Key);
                    }
                }
                int ended = 0;
                foreach (int handle in gone)
                {
                    ended += EndPass(passes[handle]);
                    passes.Remove(handle);
                }
                if (ended > 0)
                {
                    return ended + Track(player);
                }
            }
            return Track(player);
        }

        int Track(Vehicle player)
        {
            int count = 0;
            player.Model.GetDimensions(out Vector3 pMin, out Vector3 pMax);
            Vector3 pVelocity = player.Velocity;
            foreach (Vehicle other in nearby)
            {
                if (other == null || !other.Exists() || other == player)
                {
                    continue;
                }
                Ped driver = other.Driver;
                if (driver == null || !driver.Exists() || driver.IsPlayer)
                {
                    continue;
                }
                if (!passes.TryGetValue(other.Handle, out PassState pass))
                {
                    pass = new PassState();
                    passes[other.Handle] = pass;
                }
                float gap = IsLevel(player, pMin, pMax, other) ? Gap(player, pMin, pMax, other) : float.MaxValue;
                if (!pass.Active)
                {
                    if (gap < gapLimit)
                    {
                        pass.Active = true;
                        pass.Pass = new NearMissPass { Gap = gap };
                    }
                    else
                    {
                        continue;
                    }
                }
                Vector3 rel = other.Velocity - pVelocity;
                NearMissPass p = pass.Pass;
                if (p.Side == 0 || gap < p.Gap)
                {
                    p.Side = player.GetPositionOffset(other.Position).X < 0f ? -1 : 1;
                }
                p.Gap = Math.Min(p.Gap, gap);
                p.RelativeSpeed = Math.Max(p.RelativeSpeed, new Vector2(rel.X, rel.Y).Length());
                p.Touched |= Function.Call<bool>(Hash.IS_ENTITY_TOUCHING_ENTITY, player, other);
                pass.Pass = p;
                if (gap > gapLimit + Exit)
                {
                    count += EndPass(pass);
                }
            }
            return count;
        }

        /// <summary>The cars are at about the same height, and not on roads above each other.</summary>
        static bool IsLevel(Vehicle player, Vector3 pMin, Vector3 pMax, Vehicle other)
        {
            other.Model.GetDimensions(out Vector3 oMin, out Vector3 oMax);
            float heights = (pMax.Z - pMin.Z + oMax.Z - oMin.Z) / 2f;
            return Math.Abs(other.Position.Z - player.Position.Z) - heights < MaxHeightGap;
        }

        /// <summary>Ends an active pass; 1 when it was a near miss.</summary>
        int EndPass(PassState pass)
        {
            if (!pass.Active)
            {
                return 0;
            }
            pass.Active = false;
            NearMissPass p = pass.Pass;
            p.NearMiss = !p.Touched && p.RelativeSpeed >= speedLimit;
            if (p.NearMiss)
            {
                LastNearMiss = p;
            }
            LastPass = p;
            HasLastPass = true;
            return p.NearMiss ? 1 : 0;
        }

        /// <summary>
        /// Top-down distance between the two cars' bounding boxes, in the player car's frame; 0 when they overlap.
        /// </summary>
        static float Gap(Vehicle player, Vector3 pMin, Vector3 pMax, Vehicle other)
        {
            var a = new[]
            {
                new Vector2(pMin.X, pMin.Y), new Vector2(pMax.X, pMin.Y), new Vector2(pMax.X, pMax.Y), new Vector2(pMin.X, pMax.Y),
            };
            other.Model.GetDimensions(out Vector3 oMin, out Vector3 oMax);
            var b = new Vector2[4];
            Vector3[] corners =
            {
                new Vector3(oMin.X, oMin.Y, 0f), new Vector3(oMax.X, oMin.Y, 0f), new Vector3(oMax.X, oMax.Y, 0f), new Vector3(oMin.X, oMax.Y, 0f),
            };
            for (int i = 0; i < 4; i++)
            {
                Vector3 local = player.GetPositionOffset(other.GetOffsetPosition(corners[i]));
                b[i] = new Vector2(local.X, local.Y);
            }
            if (Overlap(a, b))
            {
                return 0f;
            }
            float best = float.MaxValue;
            for (int i = 0; i < 4; i++)
            {
                for (int j = 0; j < 4; j++)
                {
                    best = Math.Min(best, PointToSegment(a[i], b[j], b[(j + 1) % 4]));
                    best = Math.Min(best, PointToSegment(b[i], a[j], a[(j + 1) % 4]));
                }
            }
            return best;
        }

        /// <summary>Two convex quads overlap: no edge normal of either separates them.</summary>
        static bool Overlap(Vector2[] a, Vector2[] b)
        {
            return !Separates(a, a, b) && !Separates(b, a, b);
        }

        static bool Separates(Vector2[] edges, Vector2[] a, Vector2[] b)
        {
            for (int i = 0; i < 4; i++)
            {
                Vector2 e = edges[(i + 1) % 4] - edges[i];
                var n = new Vector2(-e.Y, e.X);
                Project(a, n, out float aMin, out float aMax);
                Project(b, n, out float bMin, out float bMax);
                if (aMax < bMin || bMax < aMin)
                {
                    return true;
                }
            }
            return false;
        }

        static void Project(Vector2[] quad, Vector2 axis, out float min, out float max)
        {
            min = float.MaxValue;
            max = float.MinValue;
            foreach (Vector2 p in quad)
            {
                float d = p.X * axis.X + p.Y * axis.Y;
                min = Math.Min(min, d);
                max = Math.Max(max, d);
            }
        }

        static float PointToSegment(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 ab = b - a;
            float lengthSquared = ab.X * ab.X + ab.Y * ab.Y;
            float t = lengthSquared > 0f ? Math.Max(0f, Math.Min(1f, ((p.X - a.X) * ab.X + (p.Y - a.Y) * ab.Y) / lengthSquared)) : 0f;
            return (p - (a + ab * t)).Length();
        }
    }
}
