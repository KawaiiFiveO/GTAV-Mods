using GTA.Math;
using Xunit;

namespace DriftPhysics.Tests
{
    public class GlassMotionTests
    {
        const float Dt = 1f / 60f;
        static readonly Vector3 Forward = new Vector3(0f, 1f, 0f), Right = new Vector3(1f, 0f, 0f);

        [Fact]
        public void SpeedAlongAndAcrossTheCar()
        {
            var motion = new GlassMotion();
            motion.Update(new Vector3(5f, 20f, 0f), Forward, Right, Dt);
            Assert.Equal(72f, motion.Speed, 3);
            Assert.Equal(18f, motion.SideSpeed, 3);
        }

        [Fact]
        public void BrakingReadsNegativeAndSettlesOnTheCarsAcceleration()
        {
            var motion = new GlassMotion();
            float speed = 30f;
            // 1 g of braking for 2 s.
            for (float t = 0f; t < 2f; t += Dt)
            {
                motion.Update(new Vector3(0f, speed, 0f), Forward, Right, Dt);
                speed -= 9.81f * Dt;
            }
            Assert.Equal(-1f, motion.AccelForward, 2);
            Assert.Equal(0f, motion.AccelSide, 3);
        }

        [Fact]
        public void FirstFrameAndPausesReadNoAcceleration()
        {
            var motion = new GlassMotion();
            motion.Update(new Vector3(0f, 50f, 0f), Forward, Right, Dt);
            Assert.Equal(0f, motion.AccelForward);
            motion.Update(new Vector3(0f, 0f, 0f), Forward, Right, 0f);
            Assert.Equal(0f, motion.AccelForward);
        }
    }
}
