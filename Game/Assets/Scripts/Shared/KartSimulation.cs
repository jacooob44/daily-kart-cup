using System;

namespace DailyKartCup.Kart
{
    /// <summary>
    /// What the player is pressing during one physics step.
    /// </summary>
    public struct KartInputFrame
    {
        /// <summary>-1 = full brake / reverse, 0 = nothing, 1 = full throttle.</summary>
        public float Throttle;

        /// <summary>-1 = full left, 1 = full right.</summary>
        public float Steer;
    }

    /// <summary>
    /// The kart's movement state, measured relative to the kart itself
    /// (forward / sideways), plus its heading.
    /// </summary>
    public struct KartMotion
    {
        /// <summary>Heading in degrees around the up axis (Unity's Y rotation).</summary>
        public float Yaw;

        /// <summary>Speed along the kart's nose, in m/s. Negative = reversing.</summary>
        public float ForwardSpeed;

        /// <summary>Sideways slide speed, in m/s. Positive = sliding to the right.</summary>
        public float LateralSpeed;

        /// <summary>Current turning speed, in degrees per second.</summary>
        public float YawRate;

        /// <summary>
        /// Where the steering wheel actually is, -1..1. A keyboard key is either on or off,
        /// so the wheel follows it over a fraction of a second instead of snapping to full lock.
        /// </summary>
        public float Steer;

        /// <summary>True while you ask for more turn than the tyres can give (the kart runs wide).</summary>
        public bool AtGripLimit;
    }

    /// <summary>
    /// Every number that decides how the kart feels. Public fields so Unity
    /// shows them in the Inspector and you can tune them while the game runs.
    /// Each "kart of the day" is simply a different KartTuning.
    /// </summary>
    [Serializable]
    public sealed class KartTuning
    {
        // Speed
        public float MaxSpeed = 30f;          // m/s (about 108 km/h)
        public float MaxReverseSpeed = 6f;    // m/s
        public float Acceleration = 16f;      // m/s gained per second from a standstill...
        public float TopEndAcceleration = 0.2f; // ...fading to this share of it near top speed
        public float BrakeDeceleration = 22f; // m/s lost per second when braking in a straight line
        public float CoastDeceleration = 5f;  // m/s lost per second with no throttle (engine braking)

        // Steering: the nose always answers quickly, whatever the speed.
        public float TurnSpeed = 140f;        // degrees per second at full lock, at low speed
        public float HighSpeedTurn = 0.5f;    // share of TurnSpeed left at top speed (1 = no reduction)
        public float FullSteerSpeed = 6f;     // below this speed, steering is reduced
        public float SteerResponse = 1000f;   // how fast turning ramps up/down (deg/s per s)
        public float SteerRate = 7f;          // how fast the wheel turns towards the key (full lock in 1/7 s)
        public float SteerReturnRate = 10f;   // how fast it centres again when you let go

        // Tyres: where the kart actually goes.
        /// <summary>
        /// Most sideways acceleration (m/s²) the tyres can give. Corner faster than
        /// √(CornerGrip × radius) and the car can't turn tightly enough: it stays planted
        /// and pointed where it goes, but runs wide (understeer). That is the skill:
        /// arrive at the right speed.
        /// </summary>
        public float CornerGrip = 18f;
        public float Grip = 60f;              // how quickly a small slide is caught (per second)
        /// <summary>Speed (m/s per second) scrubbed off while asking for more turn than the tyres have.</summary>
        public float UndersteerScrub = 12f;
        public float CornerSpeedKeep = 0.4f;  // share of speed kept per second when fully sideways (1 = no loss)
        /// <summary>
        /// Share of cornering grip left while braking hard. Tyres can either brake or turn,
        /// not both at full strength (the "friction circle"): brake in a straight line.
        /// </summary>
        public float BrakingCornerGrip = 0.6f;
    }

    /// <summary>
    /// The kart's driving rules as pure math. No Unity code in here on purpose:
    ///  - it is easy to read and unit test on its own,
    ///  - the same file is shared with the ASP.NET Core server.
    /// Given the same inputs and the same dt, Step always returns the same result.
    ///
    /// Like an open-wheel racing car (not a drift game), the car is planted:
    ///  1. Steering turns the nose quickly, but never faster than the tyres can follow
    ///     (CornerGrip / speed). Ask for more and the car understeers: it runs wide on a
    ///     bigger arc and scrubs a little speed. It never slides sideways.
    ///  2. The tyres keep the car's movement lined up with its nose.
    /// So steering is precise; carrying the right speed into the corner is the skill.
    /// </summary>
    public static class KartSimulation
    {
        public static KartMotion Step(KartMotion m, KartInputFrame input, KartTuning t, float dt)
        {
            float throttle = Clamp(input.Throttle, -1f, 1f);
            float steer = Clamp(input.Steer, -1f, 1f);

            bool braking = (throttle < -0.01f && m.ForwardSpeed > 0.1f) ||
                           (throttle > 0.01f && m.ForwardSpeed < -0.1f);

            m = UpdateSpeed(m, throttle, braking, t, dt);
            m = UpdateWheel(m, steer, t, dt);
            float brake = braking ? Math.Abs(throttle) : 0f;
            m = UpdateSteering(m, brake, t, dt);
            m = ApplyGrip(m, brake, t, dt);
            return m;
        }

        static KartMotion UpdateSpeed(KartMotion m, float throttle, bool braking, KartTuning t, float dt)
        {
            // Where does the player want the speed to go?
            float target = throttle >= 0f ? throttle * t.MaxSpeed : throttle * t.MaxReverseSpeed;

            // Total speed, including any sideways slide, so sliding can't push you past top speed.
            float totalSpeed = (float)Math.Sqrt(m.ForwardSpeed * m.ForwardSpeed + m.LateralSpeed * m.LateralSpeed);

            if (braking)
            {
                m.ForwardSpeed = MoveTowards(m.ForwardSpeed, target, t.BrakeDeceleration * Math.Abs(throttle) * dt);
            }
            else if (throttle > 0.01f && totalSpeed < target)
            {
                // Accelerate, but never past the target. Like a real engine, the kart pulls
                // hard from low speed and only creeps up to top speed. That is why a slow
                // corner exit costs you all the way down the next straight.
                m.ForwardSpeed += Math.Min(AccelerationAt(totalSpeed, t) * throttle * dt, target - totalSpeed);
            }
            else if (throttle < -0.01f)
            {
                // Reversing.
                m.ForwardSpeed = MoveTowards(m.ForwardSpeed, target, t.Acceleration * dt);
            }
            else if (totalSpeed > target)
            {
                // No throttle, or going faster than allowed: slow down.
                m.ForwardSpeed = MoveTowards(m.ForwardSpeed, Math.Max(target, 0f), t.CoastDeceleration * dt);
            }
            return m;
        }

        /// <summary>Acceleration (m/s²) at full throttle at this speed.</summary>
        public static float AccelerationAt(float speed, KartTuning t)
        {
            float ratio = Clamp(speed / t.MaxSpeed, 0f, 1f);
            return t.Acceleration * Math.Max(t.TopEndAcceleration, 1f - ratio * ratio);
        }

        /// <summary>The steering wheel follows the key smoothly; a gamepad stick is followed just as fast.</summary>
        static KartMotion UpdateWheel(KartMotion m, float steer, KartTuning t, float dt)
        {
            bool centring = Math.Abs(steer) < Math.Abs(m.Steer) || steer * m.Steer < 0f;
            float rate = centring ? t.SteerReturnRate : t.SteerRate;
            m.Steer = MoveTowards(m.Steer, steer, rate * dt);
            return m;
        }

        /// <summary>How fast the nose can turn (degrees per second) at full lock at this speed.</summary>
        public static float TurnRateAt(float speed, KartTuning t)
        {
            float lowSpeed = Clamp(speed / t.FullSteerSpeed, 0f, 1f);
            float ratio = Clamp(speed / t.MaxSpeed, 0f, 1f);
            return t.TurnSpeed * lowSpeed * Lerp(1f, t.HighSpeedTurn, ratio);
        }

        /// <summary>Cornering grip (m/s²) left while braking this hard (0..1): the friction circle.</summary>
        static float LateralGrip(float brake, KartTuning t) => t.CornerGrip * Lerp(1f, t.BrakingCornerGrip, brake);

        static KartMotion UpdateSteering(KartMotion m, float brake, KartTuning t, float dt)
        {
            float speed = Math.Abs(m.ForwardSpeed);
            // When reversing, steering flips, just like a real car.
            float direction = m.ForwardSpeed >= 0f ? 1f : -1f;
            float target = m.Steer * TurnRateAt(speed, t) * direction;

            // The tyres can only bend your path so much: turn rate (rad/s) = sideways grip / speed.
            // Asking for more just makes the front tyres scrub (understeer): you run wide.
            float gripLimit = speed > 0.5f ? LateralGrip(brake, t) / speed * (180f / (float)Math.PI) : float.MaxValue;
            m.AtGripLimit = Math.Abs(target) > gripLimit * 1.02f && speed > t.FullSteerSpeed;
            if (Math.Abs(target) > gripLimit)
            {
                float excess = (Math.Abs(target) - gripLimit) / Math.Abs(target);
                m.ForwardSpeed = MoveTowards(m.ForwardSpeed, 0f, t.UndersteerScrub * excess * dt);
                target = Math.Sign(target) * gripLimit;
            }
            m.YawRate = MoveTowards(m.YawRate, target, t.SteerResponse * dt);

            float deltaYaw = m.YawRate * dt;
            m.Yaw = (m.Yaw + deltaYaw) % 360f;

            // The kart turned, but its momentum didn't. Re-express the old velocity in the
            // kart's new forward/right directions. Any part that now points sideways is a
            // slide, which the tyres then try to catch (ApplyGrip).
            double radians = deltaYaw * Math.PI / 180.0;
            float cos = (float)Math.Cos(radians);
            float sin = (float)Math.Sin(radians);
            float forward = m.ForwardSpeed * cos + m.LateralSpeed * sin;
            float lateral = m.LateralSpeed * cos - m.ForwardSpeed * sin;
            m.ForwardSpeed = forward;
            m.LateralSpeed = lateral;
            return m;
        }

        /// <summary>
        /// Roughly the fastest speed (m/s) at which this kart can follow a corner of the
        /// given radius: the tyres must hold v²/r, and the nose must turn fast enough.
        /// Used to judge tracks and by the robot driver.
        /// </summary>
        public static float MaxCornerSpeed(float radius, KartTuning t)
        {
            float lo = 0f, hi = t.MaxSpeed;
            for (int i = 0; i < 30; i++)
            {
                float v = (lo + hi) * 0.5f;
                float turnRate = TurnRateAt(v, t) * (float)Math.PI / 180f;
                bool gripOk = v * v / radius <= t.CornerGrip;
                bool turnOk = turnRate > 1e-4f && v / turnRate <= radius;
                if (gripOk && turnOk) lo = v;
                else hi = v;
            }
            return lo;
        }

        static KartMotion ApplyGrip(KartMotion m, float brake, KartTuning t, float dt)
        {
            float speedBefore = (float)Math.Sqrt(m.ForwardSpeed * m.ForwardSpeed + m.LateralSpeed * m.LateralSpeed);

            // The tyres catch a small slide almost at once (exponential decay), but can never
            // push sideways harder than their grip. Braking hard leaves less grip for that.
            // (Steering never asks for more than this, so normally every slide is caught.)
            float grip = LateralGrip(brake, t);
            float wanted = Math.Abs(m.LateralSpeed) * (1f - (float)Math.Exp(-t.Grip * dt));
            float possible = grip * dt * 1.5f;
            float caught = Math.Min(wanted, possible);
            m.LateralSpeed -= Math.Sign(m.LateralSpeed) * caught;

            // The caught slide is turned back into forward speed (so cornering doesn't stop
            // you dead), but sliding costs speed: more the more sideways you are.
            float slideShare = speedBefore > 0.01f ? Math.Abs(m.LateralSpeed) / speedBefore : 0f;
            float lateralSq = m.LateralSpeed * m.LateralSpeed;
            float keptSpeed = speedBefore * (1f - (1f - t.CornerSpeedKeep) * slideShare * dt);
            float forwardSq = keptSpeed * keptSpeed - lateralSq;
            if (forwardSq > 0f && Math.Abs(m.ForwardSpeed) > 0.5f)
                m.ForwardSpeed = Math.Sign(m.ForwardSpeed) * (float)Math.Sqrt(forwardSq);

            return m;
        }

        // Small helpers so this file needs nothing from UnityEngine.
        static float Clamp(float v, float min, float max) => v < min ? min : (v > max ? max : v);
        static float Lerp(float a, float b, float t) => a + (b - a) * t;

        static float MoveTowards(float current, float target, float maxDelta)
        {
            if (Math.Abs(target - current) <= maxDelta) return target;
            return current + Math.Sign(target - current) * maxDelta;
        }
    }
}
