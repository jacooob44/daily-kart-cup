using System;
using DailyKartCup.Kart;
using Xunit;

namespace DailyKartCup.Tests
{
    public class KartSimulationTests
    {
        const float Dt = 1f / 60f;
        readonly KartTuning tuning = new KartTuning();

        KartMotion Run(KartMotion start, KartInputFrame input, float seconds)
        {
            var m = start;
            int steps = (int)Math.Round(seconds / Dt);
            for (int i = 0; i < steps; i++) m = KartSimulation.Step(m, input, tuning, Dt);
            return m;
        }

        static float TotalSpeed(KartMotion m) =>
            (float)Math.Sqrt(m.ForwardSpeed * m.ForwardSpeed + m.LateralSpeed * m.LateralSpeed);

        KartMotion AtTopSpeed() => Run(default, new KartInputFrame { Throttle = 1 }, 5f);

        [Fact]
        public void FullThrottle_ReachesButNeverExceedsTopSpeed()
        {
            var m = AtTopSpeed();
            Assert.Equal(tuning.MaxSpeed, m.ForwardSpeed, 2);
        }

        [Fact]
        public void SteeringRight_IncreasesYaw()
        {
            var m = Run(AtTopSpeed(), new KartInputFrame { Throttle = 1, Steer = 1 }, 0.5f);
            Assert.True(m.Yaw > 0f && m.Yaw < 180f, $"yaw was {m.Yaw}");
        }

        [Fact]
        public void StandingStill_CannotTurn()
        {
            var m = Run(default, new KartInputFrame { Steer = 1 }, 1f);
            Assert.Equal(0f, m.Yaw, 3);
        }

        [Fact]
        public void NormalCornering_KeepsSpeedAndBarelySlides()
        {
            var m = Run(AtTopSpeed(), new KartInputFrame { Throttle = 1, Steer = 1 }, 1f);
            Assert.True(TotalSpeed(m) > tuning.MaxSpeed * 0.95f, $"speed was {TotalSpeed(m)}");
            Assert.True(Math.Abs(m.LateralSpeed) < 2f, $"slide was {m.LateralSpeed}");
        }

        [Fact]
        public void Drift_SlidesWithoutExceedingTopSpeed()
        {
            var m = Run(AtTopSpeed(), new KartInputFrame { Throttle = 1, Steer = 1, Drift = true }, 1f);
            Assert.True(m.IsDrifting);
            Assert.True(Math.Abs(m.LateralSpeed) > 3f, "a drift should actually slide");
            Assert.True(TotalSpeed(m) <= tuning.MaxSpeed + 0.01f);
        }

        [Fact]
        public void ReleasingALongDrift_GivesABoost()
        {
            var m = Run(AtTopSpeed(), new KartInputFrame { Throttle = 1, Steer = 1, Drift = true }, tuning.DriftBoostTime + 0.1f);
            float before = m.ForwardSpeed;
            m = KartSimulation.Step(m, new KartInputFrame { Throttle = 1 }, tuning, Dt);
            Assert.False(m.IsDrifting);
            Assert.True(m.ForwardSpeed > before + tuning.DriftBoostSpeed * 0.9f);
        }

        [Fact]
        public void BrakingFromTopSpeed_EndsUpReversing()
        {
            var m = Run(AtTopSpeed(), new KartInputFrame { Throttle = -1 }, 3f);
            Assert.Equal(-tuning.MaxReverseSpeed, m.ForwardSpeed, 2);
        }

        [Fact]
        public void TightCorners_NeedBraking_ButWideOnesAreFlatOut()
        {
            // Grip limit: speed² / radius can't be more than CornerGrip.
            Assert.True(KartSimulation.MaxCornerSpeed(12f, tuning) < tuning.MaxSpeed * 0.6f);
            Assert.True(KartSimulation.MaxCornerSpeed(25f, tuning) < tuning.MaxSpeed * 0.8f);
            Assert.Equal(tuning.MaxSpeed, KartSimulation.MaxCornerSpeed(60f, tuning), 1);
            Assert.Equal(Math.Sqrt(tuning.CornerGrip * 20f), KartSimulation.MaxCornerSpeed(20f, tuning), 1);
        }

        [Fact]
        public void Drifting_TurnsFasterThanGrippingAtSpeed()
        {
            var grip = Run(AtTopSpeed(), new KartInputFrame { Throttle = 1, Steer = 1 }, 0.6f);
            var drift = Run(AtTopSpeed(), new KartInputFrame { Throttle = 1, Steer = 1, Drift = true }, 0.6f);
            Assert.True(drift.Yaw > grip.Yaw * 1.2f, $"drift yaw {drift.Yaw}, grip yaw {grip.Yaw}");
        }

        [Fact]
        public void Drifting_CostsSpeed_UntilTheBoost()
        {
            // The risk/reward of a drift: you turn tighter, but you scrub off speed while sliding.
            var grip = Run(AtTopSpeed(), new KartInputFrame { Throttle = 1, Steer = 1 }, 1f);
            var drift = Run(AtTopSpeed(), new KartInputFrame { Throttle = 1, Steer = 1, Drift = true }, 1f);
            Assert.True(TotalSpeed(drift) < TotalSpeed(grip) - 1.5f, $"drift {TotalSpeed(drift)}, grip {TotalSpeed(grip)}");
        }

        [Fact]
        public void ALongerDrift_GivesABiggerBoost()
        {
            float Boost(float seconds)
            {
                var m = Run(AtTopSpeed(), new KartInputFrame { Throttle = 1, Steer = 1, Drift = true }, seconds);
                float before = m.ForwardSpeed;
                m = KartSimulation.Step(m, new KartInputFrame { Throttle = 1 }, tuning, Dt);
                return m.ForwardSpeed - before;
            }
            Assert.True(Boost(tuning.DriftBoostTime * 0.5f) < 0.5f, "too short a drift earns nothing");
            float small = Boost(tuning.DriftBoostTime + 0.1f);
            float big = Boost(tuning.DriftSuperBoostTime + 0.1f);
            Assert.True(small > tuning.DriftBoostSpeed * 0.9f, $"small boost {small}");
            Assert.True(big > small + 1.5f, $"big boost {big}, small {small}");
        }

        [Fact]
        public void Boosts_NeverPushPastTheAbsoluteTopSpeed()
        {
            var m = AtTopSpeed();
            // Drift and release over and over: boosts must not stack up forever.
            for (int i = 0; i < 6; i++)
            {
                m = Run(m, new KartInputFrame { Throttle = 1, Steer = i % 2 == 0 ? 1 : -1, Drift = true }, tuning.DriftSuperBoostTime + 0.05f);
                m = KartSimulation.Step(m, new KartInputFrame { Throttle = 1 }, tuning, Dt);
                Assert.True(TotalSpeed(m) <= tuning.AbsoluteMaxSpeed + 0.01f, $"speed {TotalSpeed(m)}");
            }
        }

        [Fact]
        public void Acceleration_FadesNearTopSpeed()
        {
            // So a slow corner exit costs time all the way down the next straight.
            float TimeTo(float from, float to)
            {
                var m = new KartMotion { ForwardSpeed = from };
                int steps = 0;
                while (m.ForwardSpeed < to && steps < 6000)
                {
                    m = KartSimulation.Step(m, new KartInputFrame { Throttle = 1 }, tuning, Dt);
                    steps++;
                }
                return steps * Dt;
            }
            float half = tuning.MaxSpeed * 0.5f;
            float low = TimeTo(0f, half);
            float high = TimeTo(half, tuning.MaxSpeed * 0.95f);
            Assert.True(high > low * 1.5f, $"0-50%: {low} s, 50-95%: {high} s");
        }

        [Fact]
        public void SameInputs_GiveExactlyTheSameResult()
        {
            // This is what ghosts and server-side lap checks rely on.
            var input = new KartInputFrame { Throttle = 1, Steer = 0.4f, Drift = true };
            var a = Run(default, input, 10f);
            var b = Run(default, input, 10f);
            Assert.Equal(a, b);
        }
    }
}
