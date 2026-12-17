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
            // Steering within what the tyres can give (no understeer).
            var m = Run(AtTopSpeed(), new KartInputFrame { Throttle = 1, Steer = 0.15f }, 1f);
            Assert.False(m.AtGripLimit);
            Assert.True(TotalSpeed(m) > tuning.MaxSpeed * 0.95f, $"speed was {TotalSpeed(m)}");
            Assert.True(Math.Abs(m.LateralSpeed) < 2f, $"slide was {m.LateralSpeed}");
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
            Assert.True(KartSimulation.MaxCornerSpeed(25f, tuning) < tuning.MaxSpeed * 0.9f);
            Assert.Equal(tuning.MaxSpeed, KartSimulation.MaxCornerSpeed(80f, tuning), 1);
            Assert.Equal(Math.Sqrt(tuning.CornerGrip * 20f), KartSimulation.MaxCornerSpeed(20f, tuning), 1);
        }

        [Fact]
        public void KeyboardSteering_RampsUpInsteadOfSnapping()
        {
            // One step of a full key press only turns the wheel a little.
            var m = KartSimulation.Step(AtTopSpeed(), new KartInputFrame { Throttle = 1, Steer = 1 }, tuning, Dt);
            Assert.InRange(m.Steer, 0.01f, 0.2f);
            // ...and a moment later it is at full lock.
            m = Run(m, new KartInputFrame { Throttle = 1, Steer = 1 }, 0.3f);
            Assert.Equal(1f, m.Steer, 3);
        }

        [Fact]
        public void TheNose_TurnsQuicklyAtCornerSpeed()
        {
            // Sharp steering: at a typical corner speed the car swings its nose round briskly.
            var start = new KartMotion { ForwardSpeed = 15f };
            var m = Run(start, new KartInputFrame { Throttle = 0, Steer = 1 }, 0.5f);
            Assert.True(m.Yaw - start.Yaw > 25f, $"only turned {m.Yaw - start.Yaw} degrees");
        }

        [Fact]
        public void TooMuchSteeringAtSpeed_RunsWideWithoutSliding()
        {
            // Full lock at top speed asks more of the tyres than they can give: the car understeers.
            // It stays planted (no sideways slide, no drifting) but scrubs speed.
            var full = Run(AtTopSpeed(), new KartInputFrame { Throttle = 1, Steer = 1 }, 1f);
            var gentle = Run(AtTopSpeed(), new KartInputFrame { Throttle = 1, Steer = 0.15f }, 1f);
            Assert.True(full.AtGripLimit);
            Assert.True(Math.Abs(full.LateralSpeed) < 0.5f, $"slide {full.LateralSpeed}");
            Assert.True(TotalSpeed(full) < TotalSpeed(gentle) - 1f, $"full {TotalSpeed(full)}, gentle {TotalSpeed(gentle)}");
        }

        [Fact]
        public void BrakingWhileTurning_TurnsLessThanTurningAlone()
        {
            // The friction circle: tyres can brake or turn, not both at full strength.
            var start = AtTopSpeed();
            var coasting = Run(start, new KartInputFrame { Throttle = 0, Steer = 1f }, 0.3f);
            var braking = Run(start, new KartInputFrame { Throttle = -1, Steer = 1f }, 0.3f);
            Assert.True(braking.Yaw - start.Yaw < coasting.Yaw - start.Yaw,
                $"braking turned {braking.Yaw - start.Yaw}, coasting turned {coasting.Yaw - start.Yaw}");
        }

        [Fact]
        public void TheCar_NeverDrifts()
        {
            // Whatever you do with the wheel, the car points where it goes.
            var m = AtTopSpeed();
            float worst = 0f;
            for (int i = 0; i < 600; i++)
            {
                float steer = (i / 40) % 2 == 0 ? 1f : -1f;
                m = KartSimulation.Step(m, new KartInputFrame { Throttle = i % 90 < 30 ? -1 : 1, Steer = steer }, tuning, Dt);
                worst = Math.Max(worst, Math.Abs(m.LateralSpeed));
            }
            Assert.True(worst < 0.6f, $"slid sideways at {worst} m/s");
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
            var input = new KartInputFrame { Throttle = 1, Steer = 0.4f };
            var a = Run(default, input, 10f);
            var b = Run(default, input, 10f);
            Assert.Equal(a, b);
        }
    }
}
