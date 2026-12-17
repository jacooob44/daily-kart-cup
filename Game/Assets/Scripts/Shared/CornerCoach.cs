using System;
using System.Collections.Generic;
using DailyKartCup.Kart;

namespace DailyKartCup.Core
{
    /// <summary>One corner you have to brake for, worked out from the track's <see cref="SpeedProfile"/>.</summary>
    public readonly struct Corner
    {
        /// <summary>Turn 1, Turn 2, ... counted from the start line.</summary>
        public readonly int Number;
        /// <summary>Track point where a driver at full speed has to start braking.</summary>
        public readonly int BrakeIndex;
        /// <summary>Track point where braking should be done and you turn in.</summary>
        public readonly int TurnInIndex;
        /// <summary>Slowest point of the corner.</summary>
        public readonly int ApexIndex;
        /// <summary>Track point after which the corner counts as done and you get your verdict.</summary>
        public readonly int ExitIndex;
        /// <summary>The speed this corner takes (m/s): the ideal speed at the apex.</summary>
        public readonly float TargetSpeed;
        /// <summary>True for a right-hander.</summary>
        public readonly bool Right;

        public Corner(int number, int brake, int turnIn, int apex, int exit, float target, bool right)
        {
            Number = number;
            BrakeIndex = brake;
            TurnInIndex = turnIn;
            ApexIndex = apex;
            ExitIndex = exit;
            TargetSpeed = target;
            Right = right;
        }

        public float TargetKmh => TargetSpeed * 3.6f;
    }

    public enum CornerVerdict
    {
        None,
        /// <summary>Arrived at about the right speed and stayed on the road.</summary>
        Perfect,
        /// <summary>A little careful: time left on the table.</summary>
        Good,
        /// <summary>Braked far too much.</summary>
        TooSlow,
        /// <summary>Arrived too fast: more than the tyres can take.</summary>
        TooFast,
        /// <summary>Speed was fine, but the kart went past the white line (line or throttle too early).</summary>
        RanWide,
    }

    /// <summary>What happened in the corner you just drove through.</summary>
    public readonly struct CornerResult
    {
        public readonly Corner Corner;
        public readonly CornerVerdict Verdict;
        /// <summary>Your speed at the turn-in point (m/s).</summary>
        public readonly float EntrySpeed;
        /// <summary>True if you went past the white line in this corner.</summary>
        public readonly bool WentWide;

        public CornerResult(Corner corner, CornerVerdict verdict, float entrySpeed, bool wentWide)
        {
            Corner = corner;
            Verdict = verdict;
            EntrySpeed = entrySpeed;
            WentWide = wentWide;
        }

        public float EntryKmh => EntrySpeed * 3.6f;
    }

    /// <summary>
    /// A racing instructor in your ear. It knows every braking zone of today's track, shows
    /// you the next corner and the speed it takes, and after each corner tells you how it
    /// went: "arrived at 104, this corner takes 92, you ran wide".
    ///
    /// The point is to make every corner a small, readable puzzle: brake at the marker, hit
    /// the speed, get on the throttle. You always know what you did wrong and can fix it on
    /// the next lap. The physics are unchanged; this only watches and explains.
    /// </summary>
    public sealed class CornerCoach
    {
        /// <summary>Arriving faster than this share of the target speed runs the kart wide.</summary>
        public const float TooFastRatio = 1.06f;
        /// <summary>At least this share of the target speed counts as a perfect entry.</summary>
        public const float PerfectRatio = 0.96f;
        /// <summary>Below this share you braked far too much.</summary>
        public const float TooSlowRatio = 0.88f;

        /// <summary>How far ahead (metres before the braking point) the next corner is shown.</summary>
        public const float ShowAheadMetres = 90f;

        /// <summary>The corner ends this far past the apex.</summary>
        const float ExitMetres = 14f;

        readonly Track track;
        readonly float[] idealSpeeds;
        int next;            // index in Corners of the corner we're heading for
        bool inCorner;       // past the turn-in point of Corners[next]
        float entrySpeed;
        bool wentWide;
        int lapsSeen;

        public Corner[] Corners { get; }

        /// <summary>The latest verdict, until the next one replaces it.</summary>
        public CornerResult? LastResult { get; private set; }

        /// <summary>Counts verdicts, so the page knows when a new one arrived.</summary>
        public int ResultCount { get; private set; }

        public CornerCoach(Track track, KartTuning kart)
        {
            this.track = track;
            var profile = new SpeedProfile(track, kart);
            idealSpeeds = profile.Speeds;
            Corners = FindCorners(track, profile);
        }

        /// <summary>The corner you are heading for (or are in), or null if the track has none.</summary>
        public Corner? NextCorner => Corners.Length > 0 && next < Corners.Length ? Corners[next] : (Corner?)null;

        /// <summary>Metres from <paramref name="lapMetres"/> to the next corner's braking point (negative = already braking).</summary>
        public float MetresToBrake(float lapMetres) =>
            NextCorner is { } c ? c.BrakeIndex * track.Spacing - lapMetres : float.MaxValue;

        /// <summary>True between the braking point and the turn-in point of the next corner.</summary>
        public bool InBrakingZone(float lapMetres) =>
            NextCorner is { } c && lapMetres >= c.BrakeIndex * track.Spacing && lapMetres < c.TurnInIndex * track.Spacing;

        public bool InCorner => inCorner;

        /// <summary>
        /// The fastest you can be going at this point and still make the next corner (m/s).
        /// Faster than this in a braking zone means: brake now.
        /// </summary>
        public float IdealSpeedAt(float lapMetres) =>
            idealSpeeds[track.Wrap((int)Math.Floor(lapMetres / track.Spacing))];

        public void Reset()
        {
            next = 0;
            inCorner = false;
            wentWide = false;
            LastResult = null;
            lapsSeen = 0;
        }

        /// <summary>
        /// Call once per physics step with how far round the lap you are (see <see cref="LapProgress"/>)
        /// and the kart's state.
        /// </summary>
        public void Step(float lapMetres, float forwardSpeed, bool beyondTrackLimits)
        {
            if (Corners.Length == 0 || next >= Corners.Length) return;
            var c = Corners[next];
            float s = track.Spacing;

            if (!inCorner)
            {
                if (lapMetres >= c.TurnInIndex * s)
                {
                    inCorner = true;
                    entrySpeed = forwardSpeed;
                    wentWide = beyondTrackLimits;
                }
                return;
            }

            wentWide |= beyondTrackLimits;
            if (lapMetres < c.ExitIndex * s) return;

            float ratio = entrySpeed / c.TargetSpeed;
            var verdict = ratio > TooFastRatio ? CornerVerdict.TooFast
                : wentWide ? CornerVerdict.RanWide
                : ratio >= PerfectRatio ? CornerVerdict.Perfect
                : ratio >= TooSlowRatio ? CornerVerdict.Good
                : CornerVerdict.TooSlow;
            LastResult = new CornerResult(c, verdict, entrySpeed, wentWide);
            ResultCount++;
            inCorner = false;
            next++;
        }

        /// <summary>
        /// Every braking zone of the speed profile becomes a corner: braking starts where the
        /// ideal speed starts to fall, you turn in where it stops falling, the apex is the
        /// slowest point. Zones are found exactly like <see cref="SpeedProfile.BrakingZones"/>.
        /// </summary>
        public static Corner[] FindCorners(Track track, SpeedProfile profile)
        {
            float[] v = profile.Speeds;
            int n = v.Length;
            int exitPoints = Math.Max(2, (int)(ExitMetres / track.Spacing));
            var found = new List<(int brake, int turnIn, int apex, float target)>();

            // Walk the lap once, from the start line, finding peak -> valley drops.
            int peakIndex = 0;
            for (int i = 1; i < n; i++)
            {
                if (v[i] >= v[peakIndex]) { peakIndex = i; continue; }
                if (v[peakIndex] - v[i] < SpeedProfile.BrakingZoneDrop) continue;

                // A braking zone starts at peakIndex. Follow it down to the valley.
                int apex = i;
                while (apex + 1 < n && v[apex + 1] <= v[apex]) apex++;
                float target = v[apex];

                // Braking ends (turn in) where the speed is almost down to the apex speed.
                int turnIn = peakIndex;
                while (turnIn < apex && v[turnIn] > target + 0.6f) turnIn++;

                found.Add((peakIndex, turnIn, apex, target));

                // Carry on after the corner, once back on the power.
                i = apex;
                peakIndex = apex;
            }

            var corners = new Corner[found.Count];
            for (int k = 0; k < found.Count; k++)
            {
                var f = found[k];
                int exit = f.apex + exitPoints;
                if (k + 1 < found.Count) exit = Math.Min(exit, found[k + 1].brake);
                exit = Math.Min(exit, n - 1);
                corners[k] = new Corner(k + 1, f.brake, f.turnIn, f.apex, Math.Max(exit, f.apex), f.target, IsRight(track, f.apex));
            }
            return corners;
        }

        static bool IsRight(Track track, int apex)
        {
            // Direction change across the corner. Yaw grows clockwise seen from above (x right, z forward).
            Vec2 before = track.Direction(apex - 6);
            Vec2 after = track.Direction(apex + 6);
            return Vec2.Cross(before, after) < 0f;
        }
    }
}
