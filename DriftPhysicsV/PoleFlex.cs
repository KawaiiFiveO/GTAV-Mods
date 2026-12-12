// Pole cam's flex, without game calls. Plan: references/dashcam-realism-plan.md.

using System;
using GTA.Math;

namespace DriftPhysics
{
    /// <summary>
    /// Tip of a pole fixed to the car, as a mass on a spring up and down and side to side, driven by the car's acceleration
    /// at the tip and by the body's motion on a rough road, from Road; gravity's static sag is left out. The tip's slope
    /// turns the camera.
    /// </summary>
    sealed class PoleFlex
    {
        /// <summary>Longest integration step, s.</summary>
        const float SubStep = 1f / 480f;
        /// <summary>Rate of the low-pass on the body's angular acceleration, 1/s.</summary>
        const float AlphaFilter = 75f;
        /// <summary>A frame's turn or speed change above these is a cut or teleport, and starts the pole over: rad/s, m/s².</summary>
        const float MaxSpin = 20f, MaxAccel = 300f;
        /// <summary>Largest load on the tip, m/s², and largest bend, m.</summary>
        const float MaxLoad = 50f, MaxBend = 0.3f;
        /// <summary>Slope at the tip of a pole bent by a load at its end, for each m of bend over its length.</summary>
        const float SlopePerBend = 1.5f;

        /// <summary>Natural frequency, Hz, and damping ratio; up and down, then side to side. From a real pole cam's video.</summary>
        public float[] Frequency = { 4.25f, 4.25f }, Damping = { 0.08f, 0.08f };
        /// <summary>Scale on the load that bends the pole, and on the road's share of it.</summary>
        public float Scale = 1f, RoadScale = 0.7f;
        public readonly RoadModel Road;

        bool started;
        Rot3 lastBody;
        Vector3 lastVelocity, lastSpin, alpha, lastRoadTip, roadTipRate;
        /// <summary>Tip's bend, m, and its rate, m/s.</summary>
        float up, upRate, side, sideRate;

        public PoleFlex(Random random = null)
        {
            Road = new RoadModel(random);
        }

        /// <summary>Next step starts the pole at rest, on a new stretch of road.</summary>
        public void Restart()
        {
            started = false;
            up = upRate = side = sideRate = 0f;
            Road.Restart();
        }

        /// <summary>Tip's bend, m, in the car's frame: X right, Z up.</summary>
        public Vector3 Bend => new Vector3(side, 0f, up);

        /// <summary>For the camera trace: last step's load on the tip, m/s², X right and Z up, and whether it or the bend hit its limit.</summary>
        public Vector3 Load { get; private set; }
        public bool LoadLimited { get; private set; }
        public bool BendLimited { get; private set; }

        /// <summary>Moves the pole on by dt; tip is its place in the car's frame from the car's origin, m.</summary>
        public void Step(CarPose car, Rot3 body, Vector3 tip, float dt)
        {
            if (dt <= 0f)
            {
                return;
            }
            if (car.Wheelbase > 0f)
            {
                Road.Wheelbase = car.Wheelbase;
                Road.TrackWidth = car.TrackWidth;
            }
            Road.Step(car.Velocity.Length(), car.Rough, car.Contact, dt);
            Vector3 roadTip = RoadTip(tip);
            Vector3 spin = started ? (lastBody.Transposed() * body).Spin() / dt : Vector3.Zero;
            Vector3 accel = started ? (car.Velocity - lastVelocity) / dt : Vector3.Zero;
            lastBody = body;
            lastVelocity = car.Velocity;
            if (!started || spin.Length() > MaxSpin || accel.Length() > MaxAccel)
            {
                Restart();
                started = true;
                alpha = Vector3.Zero;
                lastSpin = spin.Length() > MaxSpin ? Vector3.Zero : spin;
                lastRoadTip = RoadTip(tip);
                roadTipRate = Vector3.Zero;
                return;
            }
            Vector3 roadRate = (roadTip - lastRoadTip) / dt;
            Vector3 roadAccel = (roadRate - roadTipRate) / dt;
            lastRoadTip = roadTip;
            roadTipRate = roadRate;
            alpha += ((spin - lastSpin) / dt - alpha) * (1f - (float)Math.Exp(-AlphaFilter * dt));
            lastSpin = spin;

            Vector3 load = body.TransposedTimes(accel) + Vector3.Cross(alpha, tip) + roadAccel * RoadScale;
            float loadUp = CarShots.Clamp(load.Z, -MaxLoad, MaxLoad) * Scale, loadSide = CarShots.Clamp(load.X, -MaxLoad, MaxLoad) * Scale;
            Load = load;
            LoadLimited = Math.Abs(load.Z) > MaxLoad || Math.Abs(load.X) > MaxLoad;
            float wu = 2f * (float)Math.PI * Frequency[0], ws = 2f * (float)Math.PI * Frequency[1];
            int steps = Math.Max(1, (int)Math.Ceiling(dt / SubStep));
            float h = dt / steps;
            for (int i = 0; i < steps; i++)
            {
                upRate += (-loadUp - wu * wu * up - 2f * Damping[0] * wu * upRate) * h;
                up += upRate * h;
                sideRate += (-loadSide - ws * ws * side - 2f * Damping[1] * ws * sideRate) * h;
                side += sideRate * h;
            }
            BendLimited = Math.Abs(up) > MaxBend || Math.Abs(side) > MaxBend;
            up = CarShots.Clamp(up, -MaxBend, MaxBend);
            side = CarShots.Clamp(side, -MaxBend, MaxBend);
        }

        /// <summary>Tip's move from the body's motion on the road, m, in the car's frame, as if the pole were rigid.</summary>
        Vector3 RoadTip(Vector3 tip)
        {
            const float deg = (float)(180.0 / Math.PI);
            Rot3 road = Rot3.FromEuler(Road.Yaw * deg, Road.Pitch * deg, Road.Roll * deg);
            return road.Times(tip) - tip + new Vector3(0f, 0f, Road.Rise);
        }

        /// <summary>
        /// Camera's turn from the tip's slope, deg, on a pole of length m pointing back from the car: heading, positive left,
        /// and pitch, positive up.
        /// </summary>
        public void Slope(float length, out float heading, out float pitch)
        {
            length = Math.Max(0.5f, length);
            heading = (float)(Math.Atan(SlopePerBend * side / length) * 180.0 / Math.PI);
            pitch = (float)(Math.Atan(-SlopePerBend * up / length) * 180.0 / Math.PI);
        }
    }
}
