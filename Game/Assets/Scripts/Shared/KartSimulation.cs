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

        /// <summary>True while the drift button is held.</summary>
        public bool Drift;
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

        public bool IsDrifting;

        /// <summary>-1 = drifting left, 1 = drifting right.</summary>
        public int DriftDirection;

        /// <summary>How long the current drift has been held, in seconds.</summary>
        public float DriftTime;
    }

    /// <summary>
    /// Every number that decides how the kart feels. Public fields so Unity
    /// shows them in the Inspector and you can tune them while the game runs.
    /// Later, each "kart of the day" will simply be a different KartTuning.
    /// </summary>
    [Serializable]
    public sealed class KartTuning
    {
        // Speed
        public float MaxSpeed = 27f;          // m/s (about 97 km/h)
        public float MaxReverseSpeed = 6f;    // m/s
        public float Acceleration = 16f;      // m/s gained per second from a standstill...
        public float TopEndAcceleration = 0.08f; // ...fading to this share of it near top speed
        public float BrakeDeceleration = 17f; // m/s lost per second when braking
        public float CoastDeceleration = 5f;  // m/s lost per second with no throttle

        // Steering
        public float TurnSpeed = 135f;        // degrees per second at full lock, at low speed
        public float CornerGrip = 17f;        // most sideways acceleration (m/s²) the tyres can take: this decides how fast a corner can be taken
        public float DriftCornerGrip = 21f;   // same, while drifting: a drift lets you carry more speed through a corner...
        public float DriftDrag = 2.2f;        // ...but scrubs this much speed per second (m/s²)
        public float FullSteerSpeed = 6f;     // below this speed, steering is reduced
        public float SteerResponse = 900f;    // how fast turning ramps up/down (deg/s per s)

        // Grip: how strongly sideways sliding is turned back into forward speed (per second).
        public float Grip = 40f;
        public float DriftGrip = 4.5f;
        public float CornerSpeedKeep = 0.5f;  // share of speed kept per second when fully sideways (1 = no loss)

        // Drifting
        public float MinDriftSpeed = 10f;     // m/s needed to start or keep a drift
        public float DriftMinTurn = 0.5f;     // turn amount when steering "out" of the drift
        public float DriftMaxTurn = 1.1f;     // turn amount when steering "into" the drift
        public float DriftBoostTime = 0.7f;   // seconds of drifting for a small boost (blue sparks turn orange)
        public float DriftBoostSpeed = 3f;    // m/s added when the small boost is released
        public float DriftSuperBoostTime = 1.6f; // seconds of drifting for the big boost (sparks turn purple)
        public float DriftSuperBoostSpeed = 5.5f; // m/s added when the big boost is released

        /// <summary>The fastest the kart can ever go: top speed plus the biggest boost.</summary>
        public float AbsoluteMaxSpeed => MaxSpeed + Math.Max(DriftBoostSpeed, DriftSuperBoostSpeed);
    }

    /// <summary>
    /// The kart's driving rules as pure math. No Unity code in here on purpose:
    ///  - it is easy to read and unit test on its own,
    ///  - the same file can later be shared with the ASP.NET Core server so it
    ///    can re-run a lap from recorded inputs and check the time is real.
    /// Given the same inputs and the same dt, Step always returns the same result.
    /// </summary>
    public static class KartSimulation
    {
        public static KartMotion Step(KartMotion m, KartInputFrame input, KartTuning t, float dt)
        {
            float throttle = Clamp(input.Throttle, -1f, 1f);
            float steer = Clamp(input.Steer, -1f, 1f);

            m = UpdateSpeed(m, throttle, t, dt);
            m = UpdateDrift(m, input.Drift, steer, t, dt);
            m = UpdateSteering(m, steer, t, dt);
            m = ApplyGrip(m, t, dt);
            return m;
        }

        static KartMotion UpdateSpeed(KartMotion m, float throttle, KartTuning t, float dt)
        {
            // Where does the player want the speed to go?
            float target = throttle >= 0f ? throttle * t.MaxSpeed : throttle * t.MaxReverseSpeed;

            // Total speed, including any sideways slide. Using this (not just forward
            // speed) stops drifting from pushing you past top speed.
            float totalSpeed = (float)Math.Sqrt(m.ForwardSpeed * m.ForwardSpeed + m.LateralSpeed * m.LateralSpeed);

            bool braking = (throttle < -0.01f && m.ForwardSpeed > 0.1f) ||
                           (throttle > 0.01f && m.ForwardSpeed < -0.1f);

            if (braking)
            {
                m.ForwardSpeed = MoveTowards(m.ForwardSpeed, target, t.BrakeDeceleration * dt);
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
                // No throttle, or going faster than allowed (e.g. after a drift boost): slow down.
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

        /// <summary>0 = no boost yet, 1 = small boost ready (orange sparks), 2 = big boost ready (purple).</summary>
        public static int BoostLevel(KartMotion m, KartTuning t)
        {
            if (!m.IsDrifting) return 0;
            if (m.DriftTime >= t.DriftSuperBoostTime) return 2;
            return m.DriftTime >= t.DriftBoostTime ? 1 : 0;
        }

        static KartMotion UpdateDrift(KartMotion m, bool driftHeld, float steer, KartTuning t, float dt)
        {
            if (!m.IsDrifting)
            {
                bool canStart = driftHeld && Math.Abs(steer) > 0.1f && m.ForwardSpeed >= t.MinDriftSpeed;
                if (canStart)
                {
                    m.IsDrifting = true;
                    m.DriftDirection = steer > 0f ? 1 : -1;
                    m.DriftTime = 0f;
                }
                return m;
            }

            m.DriftTime += dt;

            // The price of a drift: the tyres scrub off speed the whole time you slide.
            if (m.ForwardSpeed > 0f) m.ForwardSpeed = Math.Max(0f, m.ForwardSpeed - t.DriftDrag * dt);

            bool shouldEnd = !driftHeld || m.ForwardSpeed < t.MinDriftSpeed;
            if (shouldEnd)
            {
                // The reward: let go after a long enough drift for a boost. Too short and you
                // paid the scrub for nothing. Hold on to the end for the big one.
                int level = driftHeld ? 0 : BoostLevel(m, t);
                if (level > 0)
                {
                    float boost = level == 2 ? t.DriftSuperBoostSpeed : t.DriftBoostSpeed;
                    // Never past top speed + one boost (counting any sideways slide too),
                    // so boosts can't be stacked forever.
                    float cap = (float)Math.Sqrt(Math.Max(0f, t.AbsoluteMaxSpeed * t.AbsoluteMaxSpeed - m.LateralSpeed * m.LateralSpeed));
                    m.ForwardSpeed = Math.Min(m.ForwardSpeed + boost, cap);
                }

                m.IsDrifting = false;
                m.DriftTime = 0f;
            }
            return m;
        }

        static KartMotion UpdateSteering(KartMotion m, float steer, KartTuning t, float dt)
        {
            float turnAmount;
            if (m.IsDrifting)
            {
                // While drifting you always turn in the drift direction.
                // Steering into the drift tightens it, steering out of it widens it.
                float intoDrift = steer * m.DriftDirection;          // -1..1
                float blend = (intoDrift + 1f) * 0.5f;               // 0..1
                turnAmount = m.DriftDirection * Lerp(t.DriftMinTurn, t.DriftMaxTurn, blend);
            }
            else
            {
                turnAmount = steer;
            }

            float speedFactor = TurnFactor(Math.Abs(m.ForwardSpeed), m.IsDrifting, t);
            // When reversing, steering flips, just like a real car.
            float direction = m.ForwardSpeed >= 0f ? 1f : -1f;

            float targetYawRate = turnAmount * t.TurnSpeed * speedFactor * direction;
            m.YawRate = MoveTowards(m.YawRate, targetYawRate, t.SteerResponse * dt);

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
        /// braking, a medium corner a lift, and a sweeper is flat out. Drifting raises the
        /// limit (DriftCornerGrip), at the cost of DriftDrag.
        /// </summary>
        public static float TurnFactor(float speed, bool drifting, KartTuning t)
        {
            float lowSpeed = Clamp(speed / t.FullSteerSpeed, 0f, 1f);
            float grip = drifting ? t.DriftCornerGrip : t.CornerGrip;
            float maxTurnRate = t.TurnSpeed * (float)Math.PI / 180f;    // rad/s
            float gripTurnRate = grip / Math.Max(speed, 0.1f);           // rad/s
            return lowSpeed * Math.Min(1f, gripTurnRate / maxTurnRate);
        }

        /// <summary>
        /// Roughly the fastest speed (m/s) at which this kart can follow a corner of the
        /// given radius without drifting. Used to check tracks have fast and slow parts.
        /// </summary>
        public static float MaxCornerSpeed(float radius, KartTuning t)
        {
            // Find v where turning radius v / turnRate(v) equals the corner radius.
            float lo = 0f, hi = t.MaxSpeed;
            for (int i = 0; i < 30; i++)
            {
                float v = (lo + hi) * 0.5f;
                float turnRate = t.TurnSpeed * TurnFactor(v, false, t) * (float)Math.PI / 180f;
                if (turnRate > 1e-4f && v / turnRate <= radius) lo = v;
                else hi = v;
            }
            return lo;
        }

        static KartMotion ApplyGrip(KartMotion m, KartTuning t, float dt)
        {
            float speedBefore = (float)Math.Sqrt(m.ForwardSpeed * m.ForwardSpeed + m.LateralSpeed * m.LateralSpeed);

            // Each second, grip removes a share of the slide (exponential decay).
            // High grip = the kart goes where it points. Low grip = it slides.
            // The balance between turn speed and grip decides the drift angle.
            float grip = m.IsDrifting ? t.DriftGrip : t.Grip;
            m.LateralSpeed *= (float)Math.Exp(-grip * dt);

            // Arcade trick: grip *redirects* the slide towards the nose instead of
            // just deleting it, so corners and drifts don't kill your speed.
            // CornerSpeedKeep < 1 still costs a little speed, more the more sideways you are.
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
