// Car's motion for the drops on the dash cam's glass, without game calls. Plan: references/dashcam-realism-plan.md.

using System;
using GTA.Math;

namespace DriftPhysics
{
    /// <summary>
    /// Speed along and across the car, km/h, and acceleration along and across it, g, smoothed: for DashCam.fx's drops,
    /// which airflow pushes up the glass and inertia pushes against the acceleration.
    /// </summary>
    sealed class GlassMotion
    {
        const float G = 9.81f, KmhPerMs = 3.6f;
        /// <summary>Rate the acceleration follows the car's, 1/s.</summary>
        const float Smoothing = 5f;

        Vector3 lastVelocity;
        bool started;

        public float Speed { get; private set; }
        public float SideSpeed { get; private set; }
        public float AccelForward { get; private set; }
        public float AccelSide { get; private set; }

        public void Reset()
        {
            started = false;
            AccelForward = AccelSide = 0f;
        }

        /// <summary>Call each frame with the car's velocity, m/s, its forward and right directions, and the frame's game time, s.</summary>
        public void Update(Vector3 velocity, Vector3 forward, Vector3 right, float dt)
        {
            Speed = Vector3.Dot(velocity, forward) * KmhPerMs;
            SideSpeed = Vector3.Dot(velocity, right) * KmhPerMs;
            if (!started || dt <= 0f)
            {
                started = started || dt > 0f;
                lastVelocity = velocity;
                return;
            }
            Vector3 accel = (velocity - lastVelocity) / dt;
            lastVelocity = velocity;
            float k = 1f - (float)Math.Exp(-Smoothing * dt);
            AccelForward += (Vector3.Dot(accel, forward) / G - AccelForward) * k;
            AccelSide += (Vector3.Dot(accel, right) / G - AccelSide) * k;
        }
    }
}
