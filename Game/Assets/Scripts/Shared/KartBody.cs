using System;
using DailyKartCup.Core;

namespace DailyKartCup.Kart
{
    /// <summary>
    /// A kart moving around a track, without any game engine: KartSimulation decides
    /// speed and heading, this class moves the kart and keeps it inside the barriers.
    ///
    /// The browser game uses this instead of Unity's Rigidbody. The barriers are simply
    /// "you can't be further than X metres from the centre line", which is exactly the
    /// rule the server's LapValidator checks, so a lap driven here is always accepted.
    /// </summary>
    public sealed class KartBody
    {
        /// <summary>Roughly half the kart's width: how close its centre gets to a barrier.</summary>
        public const float Radius = 0.8f;

        /// <summary>Share of speed lost per second while scraping along a barrier.</summary>
        public const float WallFriction = 2.5f;

        /// <summary>
        /// Extra share of speed lost per m/s of impact when hitting a barrier. A glancing touch
        /// costs a little, a head-on crash at 10 m/s costs 40% of your speed.
        /// </summary>
        public const float WallImpactLoss = 0.04f;
        public const float MaxWallImpactLoss = 0.6f;

        /// <summary>Share of speed lost per second on the grass or gravel beyond the kerbs.</summary>
        public const float RunOffDrag = 2f;

        /// <summary>Kerbs: this far past the white line is still kerb (bumpy but grippy), then run-off.</summary>
        public const float KerbWidth = 1f;

        readonly Track track;
        int nearest;

        public Vec2 Position;
        public KartMotion Motion;

        /// <summary>True if the kart touched a barrier during the last step.</summary>
        public bool HitWall { get; private set; }

        /// <summary>How fast the kart hit the barrier (m/s into the wall), for sounds and shakes.</summary>
        public float LastImpactSpeed { get; private set; }

        /// <summary>Distance from the kart's centre to the centre line after the last step.</summary>
        public float DistanceFromCenter { get; private set; }

        /// <summary>True when all four wheels are past the white line (the lap won't count).</summary>
        public bool BeyondTrackLimits => DistanceFromCenter > track.TrackLimit;

        /// <summary>True when on the grass or gravel beyond the kerbs (slows the kart down).</summary>
        public bool InRunOff => DistanceFromCenter > track.HalfWidth + KerbWidth;

        public float SpeedKmh => (float)Math.Sqrt(Motion.ForwardSpeed * Motion.ForwardSpeed + Motion.LateralSpeed * Motion.LateralSpeed) * 3.6f;

        /// <summary>Furthest the kart's centre may be from the centre line.</summary>
        public float Limit => track.HalfWidth + Track.BarrierMargin - Radius;

        public KartBody(Track track)
        {
            this.track = track;
            Reset();
        }

        /// <summary>Back on the start line, standing still, facing the right way.</summary>
        public void Reset()
        {
            Position = track.StartPosition;
            Motion = new KartMotion { Yaw = track.StartYawDegrees };
            nearest = 0;
            DistanceFromCenter = 0f;
            HitWall = false;
            LastImpactSpeed = 0f;
        }

        public void Step(KartInputFrame input, KartTuning tuning, float dt)
        {
            Motion = KartSimulation.Step(Motion, input, tuning, dt);

            Vec2 forward = Vec2.FromYawDegrees(Motion.Yaw);
            Vec2 right = forward.Right;
            Vec2 velocity = forward * Motion.ForwardSpeed + right * Motion.LateralSpeed;
            Position += velocity * dt;

            HitWall = false;
            LastImpactSpeed = 0f;

            Vec2 closest = ClosestCenterlinePoint(Position);
            Vec2 offset = Position - closest;
            float distance = offset.Length;
            DistanceFromCenter = distance;

            // Grass and gravel slow you down, like a gravel trap.
            if (InRunOff)
            {
                float drag = (float)Math.Exp(-RunOffDrag * dt);
                Motion.ForwardSpeed *= drag;
                Motion.LateralSpeed *= drag;
                velocity *= drag;
                LoseDrift(); // no grip to hold a drift on the grass
            }

            if (distance <= Limit || distance < 1e-5f) return;

            // Outside the barrier: put the kart back against it, cancel the part of the
            // velocity going into the wall, and slow down a little for scraping along it.
            Vec2 normal = offset * (1f / distance);
            Position = closest + normal * Limit;
            DistanceFromCenter = Limit;

            float intoWall = Vec2.Dot(velocity, normal);
            if (intoWall > 0f)
            {
                velocity -= normal * intoWall;
                velocity *= 1f - Math.Min(MaxWallImpactLoss, intoWall * WallImpactLoss);
                LastImpactSpeed = intoWall;
            }
            velocity *= (float)Math.Exp(-WallFriction * dt);
            LoseDrift(); // a drift that hits the wall is lost, and so is its boost

            Motion.ForwardSpeed = Vec2.Dot(velocity, forward);
            Motion.LateralSpeed = Vec2.Dot(velocity, right);
            HitWall = true;
        }

        void LoseDrift()
        {
            Motion.IsDrifting = false;
            Motion.DriftTime = 0f;
        }

        /// <summary>Index of the centre-line point nearest the kart (from the last step).</summary>
        public int NearestPoint => nearest;

        /// <summary>
        /// The nearest point on the centre line. Only searches near where the kart was last
        /// step (it can't move far in 1/60 s), so it stays cheap on long tracks.
        /// </summary>
        Vec2 ClosestCenterlinePoint(Vec2 p)
        {
            const int window = 12;
            float best = float.MaxValue;
            Vec2 bestPoint = p;
            int bestIndex = nearest;
            for (int k = -window; k <= window; k++)
            {
                int i = track.Wrap(nearest + k);
                Vec2 a = track.Points[i], b = track.Point(i + 1);
                Vec2 c = ClosestOnSegment(p, a, b);
                float d = (p - c).LengthSquared;
                if (d < best)
                {
                    best = d;
                    bestPoint = c;
                    bestIndex = i;
                }
            }
            nearest = bestIndex;
            return bestPoint;
        }

        static Vec2 ClosestOnSegment(Vec2 p, Vec2 a, Vec2 b)
        {
            Vec2 ab = b - a;
            float lenSq = ab.LengthSquared;
            if (lenSq < 1e-9f) return a;
            float t = Vec2.Dot(p - a, ab) / lenSq;
            t = t < 0f ? 0f : (t > 1f ? 1f : t);
            return a + ab * t;
        }
    }
}
