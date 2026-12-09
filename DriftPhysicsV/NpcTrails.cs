using System;
using System.Collections.Generic;
using GTA;
using GTA.Math;
using GTA.Native;

namespace DriftPhysics
{
    /// <summary>
    /// Light trails on other cars near the camera, with the player's trail settings: their own brightness, and by default one
    /// copy of each trail, not brighter by day. Replay cars have their own.
    /// </summary>
    sealed class NpcTrails
    {
        /// <summary>Time between searches for the nearest cars, ms.</summary>
        const int ScanMs = 500;

        sealed class Car
        {
            public Vehicle Vehicle;
            public readonly VehicleState State = new VehicleState();
            public readonly LightTrails Trails = new LightTrails { Name = "npc" };
        }

        readonly Dictionary<int, Car> cars = new Dictionary<int, Car>();
        readonly List<int> gone = new List<int>();
        int nextScan;

        public bool Enabled;
        float brightness = 1f, range = 100f;
        bool daylightBoost;
        int maxCars = 8;

        public void Load(IniFile ini)
        {
            Enabled = ini.GetValue("LightTrails", "OtherCars", false);
            brightness = Math.Max(0.1f, Math.Min(2f, ini.GetValue("LightTrails", "OtherCarsBrightness", 1f)));
            daylightBoost = ini.GetValue("LightTrails", "OtherCarsDaylight", false);
            maxCars = Math.Max(1, Math.Min(20, ini.GetValue("LightTrails", "OtherCarsCount", 8)));
            range = Math.Max(10f, Math.Min(300f, ini.GetValue("LightTrails", "OtherCarsRange", 100f)));
        }

        /// <summary>Call every frame, with the player's trails, whose settings these follow, and the cars that have their own.</summary>
        public void Update(LightTrails player, bool show, ICollection<int> exclude, float dt)
        {
            if (!Enabled || !show)
            {
                Stop();
                return;
            }
            if (Game.GameTime >= nextScan)
            {
                nextScan = Game.GameTime + ScanMs;
                Scan(exclude);
            }
            float daylight = DriftFx.Daylight();
            foreach (KeyValuePair<int, Car> pair in cars)
            {
                Car c = pair.Value;
                bool has = Measure(c, exclude);
                c.Trails.Follow(player, false);
                c.Trails.Brightness = brightness;
                c.Trails.DaylightBoost = daylightBoost;
                c.Trails.Update(c.State, has, daylight, dt);
                if (!has)
                {
                    gone.Add(pair.Key);
                }
            }
            foreach (int handle in gone)
            {
                cars.Remove(handle);
            }
            gone.Clear();
        }

        /// <summary>Keeps the nearest cars, and stops the trails of the rest.</summary>
        void Scan(ICollection<int> exclude)
        {
            Vector3 camera = Function.Call<Vector3>(Hash.GET_FINAL_RENDERED_CAM_COORD);
            Vehicle[] nearby = World.GetNearbyVehicles(camera, range);
            var found = new List<Vehicle>(nearby.Length);
            foreach (Vehicle v in nearby)
            {
                if (v != null && v.Exists() && v.Model.IsCar && !exclude.Contains(v.Handle))
                {
                    found.Add(v);
                }
            }
            found.Sort((a, b) => a.Position.DistanceToSquared(camera).CompareTo(b.Position.DistanceToSquared(camera)));
            var keep = new HashSet<int>();
            for (int i = 0; i < found.Count && keep.Count < maxCars; i++)
            {
                keep.Add(found[i].Handle);
                if (!cars.ContainsKey(found[i].Handle))
                {
                    cars[found[i].Handle] = new Car { Vehicle = found[i] };
                }
            }
            foreach (KeyValuePair<int, Car> pair in cars)
            {
                if (!keep.Contains(pair.Key))
                {
                    pair.Value.Trails.Stop();
                    gone.Add(pair.Key);
                }
            }
            foreach (int handle in gone)
            {
                cars.Remove(handle);
            }
            gone.Clear();
        }

        /// <summary>What the trails need of a car: its motion, and the brake its driver applies. The game has no reading of the handbrake.</summary>
        static bool Measure(Car c, ICollection<int> exclude)
        {
            Vehicle v = c.Vehicle;
            VehicleState s = c.State;
            if (v == null || !v.Exists() || exclude.Contains(v.Handle))
            {
                s.Vehicle = v;
                return false;
            }
            s.Vehicle = v;
            s.LocalVelocity = Function.Call<Vector3>(Hash.GET_ENTITY_SPEED_VECTOR, v, true);
            s.Speed = s.LocalVelocity.Length();
            s.Gear = v.CurrentGear;
            s.BrakeInput = v.BrakePower;
            s.HandbrakeInput = false;
            s.InAir = v.IsInAir;
            return true;
        }

        public void Stop()
        {
            foreach (Car c in cars.Values)
            {
                c.Trails.Stop();
            }
            cars.Clear();
        }
    }
}
