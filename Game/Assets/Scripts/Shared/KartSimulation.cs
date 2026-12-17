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

        /// <summary>True while the player asks for more turn than the tyres can give (they scrub).</summary>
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
        public float MaxSpeed = 32f;          // m/s (about 115 km/h)
        public float MaxReverseSpeed = 6f;    // m/s
        public float Acceleration = 16f;      // m/s gained per second from a standstill...
        public float TopEndAcceleration = 0.15f; // ...fading to this share of it near top speed
        public float BrakeDeceleration = 20f; // m/s lost per second when braking in a straight line
        public float CoastDeceleration = 5f;  // m/s lost per second with no throttle (engine braking)

        // Steering
        public float TurnSpeed = 135f;        // degrees per second at full lock, at low speed
        public float CornerGrip = 17f;        // most sideways acceleration (m/s²) the tyres can take: this decides how fast a corner can be taken
        public float FullSteerSpeed = 6f;     // below this speed, steering is reduced
        public float SteerResponse = 900f;    // how fast turning ramps up/down (deg/s per s)
        public float SteerRate = 6f;          // how fast the wheel turns towards the key (full lock in 1/6 s)
        public float SteerReturnRate = 9f;    // how fast it centres again when you let go

        // Tyres
        public float Grip = 40f;              // how quickly a sideways slide is caught (per second)
        public float CornerSpeedKeep = 0.6f;  // share of speed kept per second when fully sideways (1 = no loss)
        /// <summary>
        /// Share of cornering grip left while braking hard. Tyres can either brake or turn,
        /// not both at full strength (the "friction circle"). So brake in a straight line,
        /// then turn in, like in F1.
        /// </summary>
        public float BrakingCornerGrip = 0.55f;
        /// <summary>m/s² of speed scrubbed off when you steer harder than the tyres allow (understeer).</summary>
        public float UndersteerScrub = 10f;
    }

    /// <summary>
    /// The kart's driving rules as pure math. No Unity code in here on purpose:
    ///  - it is easy to read and unit test on its own,
    ///  - the same file is shared with the ASP.NET Core server.
    /// Given the same inputs and the same dt, Step always returns the same result.
    ///
    /// The model is grip racing, F1 style: no drifting, no boosts. Lap time comes from
    /// braking at the right point, turning in at the right speed and getting on the
    /// throttle early on the way out.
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
            m = UpdateSteering(m, braking ? Math.Abs(throttle) : 0f, t, dt);
            m = ApplyGrip(m, t, dt);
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

        static KartMotion UpdateSteering(KartMotion m, float brake, KartTuning t, float dt)
        {
            float speed = Math.Abs(m.ForwardSpeed);

            // What the player asks for, and what the tyres can give.
            float lowSpeed = Clamp(speed / t.FullSteerSpeed, 0f, 1f);
            float asked = m.Steer * t.TurnSpeed * lowSpeed;
            float grip = t.CornerGrip * Lerp(1f, t.BrakingCornerGrip, brake);
            float limit = TurnFactor(speed, grip, t) * t.TurnSpeed;
            float allowed = Clamp(asked, -limit, limit);

            // Asking for more than the tyres can give: the front washes wide and scrubs speed.
            float excess = Math.Abs(asked) > 1e-3f ? 1f - Math.Abs(allowed) / Math.Abs(asked) : 0f;
            m.AtGripLimit = excess > 0.15f && speed > t.FullSteerSpeed;
            if (m.AtGripLimit && m.ForwardSpeed > 0f)
                m.ForwardSpeed = Math.Max(0f, m.ForwardSpeed - t.UndersteerScrub * excess * dt);

            // When reversing, steering flips, just like a real car.
            float direction = m.ForwardSpeed >= 0f ? 1f : -1f;
            m.YawRate = MoveTowards(m.YawRate, allowed * direction, t.SteerResponse * dt);

            float deltaYaw = m.YawRate * dt;
            m.Yaw = (m.Yaw + deltaYaw) % 360f;

            // The kart turned, but its momentum didn't. Re-express the old velocity
            // in the kart's new forward/right directions. Any part that now points
            // sideways becomes slide, which grip then cancels out.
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
        /// How much of TurnSpeed is available at this speed:
        ///  - a standing kart can't turn, so it ramps up to FullSteerSpeed,
        ///  - at speed the tyres are the limit. Going round a corner of radius r at speed v
        ///    needs a sideways acceleration of v²/r (= v × turn rate). The tyres can give at
        ///    most CornerGrip, so the fastest you can turn is CornerGrip / v.
        /// Double the speed and you can only turn half as sharply. So a hairpin needs hard
        /// braking, a medium corner a lift, and a sweeper is flat out.
        /// </summary>
        public static float TurnFactor(float speed, KartTuning t) => TurnFactor(speed, t.CornerGrip, t);

        static float TurnFactor(float speed, float grip, KartTuning t)
        {
            float lowSpeed = Clamp(speed / t.FullSteerSpeed, 0f, 1f);
            float maxTurnRate = t.TurnSpeed * (float)Math.PI / 180f;    // rad/s
            float gripTurnRate = grip / Math.Max(speed, 0.1f);           // rad/s
            return lowSpeed * Math.Min(1f, gripTurnRate / maxTurnRate);
        }

        /// <summary>
        /// Roughly the fastest speed (m/s) at which this kart can follow a corner of the
        /// given radius. Used to check tracks have fast and slow parts.
        /// </summary>
        public static float MaxCornerSpeed(float radius, KartTuning t)
        {
            // Find v where turning radius v / turnRate(v) equals the corner radius.
            float lo = 0f, hi = t.MaxSpeed;
            for (int i = 0; i < 30; i++)
            {
                float v = (lo + hi) * 0.5f;
                float turnRate = t.TurnSpeed * TurnFactor(v, t) * (float)Math.PI / 180f;
                if (turnRate > 1e-4f && v / turnRate <= radius) lo = v;
                else hi = v;
            }
            return lo;
        }

        static KartMotion ApplyGrip(KartMotion m, KartTuning t, float dt)
        {
            float speedBefore = (float)Math.Sqrt(m.ForwardSpeed * m.ForwardSpeed + m.LateralSpeed * m.LateralSpeed);

            // Each second, grip removes a share of the slide (exponential decay).
            m.LateralSpeed *= (float)Math.Exp(-t.Grip * dt);

            // Grip *redirects* the slide towards the nose instead of just deleting it, so
            // corners don't kill your speed. CornerSpeedKeep < 1 still costs a little,
            // more the more sideways you are.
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
