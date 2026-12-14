namespace DailyKartCup.Core
{
    public enum LapEvent
    {
        None,
        Checkpoint,
        Finished,
    }

    /// <summary>
    /// Follows the kart's position, one physics step at a time, and notices when it
    /// crosses the checkpoints in order and then the finish line.
    ///
    /// The game and the server both use this class, so they always agree on
    /// what counts as a finished lap.
    /// </summary>
    public sealed class LapTracker
    {
        readonly Track track;
        Vec2 lastPosition;
        bool hasLast;

        /// <summary>How many physics steps since the start (the lap clock).</summary>
        public int Frame { get; private set; } = -1;

        /// <summary>Index into Track.Gates of the gate we need next. Wraps to 0 = finish.</summary>
        public int NextGate { get; private set; } = 1;

        /// <summary>Frame at which each checkpoint was reached; the last entry is the finish.</summary>
        public int[] SplitFrames { get; }

        public int SplitsReached { get; private set; }
        public bool Finished { get; private set; }
        public int FinishFrame => Finished ? SplitFrames[SplitFrames.Length - 1] : -1;

        public LapTracker(Track track)
        {
            this.track = track;
            SplitFrames = new int[track.Gates.Length];
        }

        /// <summary>Call exactly once per physics step with the kart's position. The first call is frame 0.</summary>
        public LapEvent Step(Vec2 position)
        {
            Frame++;
            if (Finished) return LapEvent.None;

            var result = LapEvent.None;
            if (hasLast)
            {
                Gate gate = track.Gates[NextGate];
                Vec2 move = position - lastPosition;
                bool forwards = Vec2.Dot(move, gate.Forward) > 0f;
                if (forwards && Vec2.SegmentsIntersect(lastPosition, position, gate.Left, gate.Right))
                {
                    SplitFrames[SplitsReached++] = Frame;
                    if (NextGate == 0)
                    {
                        Finished = true;
                        result = LapEvent.Finished;
                    }
                    else
                    {
                        NextGate = (NextGate + 1) % track.Gates.Length;
                        result = LapEvent.Checkpoint;
                    }
                }
            }

            lastPosition = position;
            hasLast = true;
            return result;
        }
    }
}
