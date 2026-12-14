using System;

namespace DailyKartCup.Core
{
    /// <summary>
    /// A tiny random number generator (SplitMix64) that gives exactly the same
    /// numbers on every machine for the same seed.
    ///
    /// Why not System.Random? Its algorithm differs between .NET versions and
    /// Unity's runtimes, so the server and the game could build different tracks
    /// from the same seed. Owning the algorithm removes that risk.
    /// </summary>
    public sealed class DeterministicRandom
    {
        ulong state;

        public DeterministicRandom(ulong seed)
        {
            state = seed;
        }

        public ulong NextULong()
        {
            ulong z = state += 0x9E3779B97F4A7C15UL;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }

        /// <summary>A number in [0, 1).</summary>
        public double NextDouble() => (NextULong() >> 11) * (1.0 / (1UL << 53));

        /// <summary>A float in [min, max).</summary>
        public float Range(float min, float max) => (float)(min + (max - min) * NextDouble());

        /// <summary>An int in [minInclusive, maxExclusive).</summary>
        public int Range(int minInclusive, int maxExclusive)
        {
            if (maxExclusive <= minInclusive) throw new ArgumentException("max must be greater than min");
            return minInclusive + (int)(NextULong() % (ulong)(maxExclusive - minInclusive));
        }

        public T Pick<T>(T[] items) => items[Range(0, items.Length)];

        /// <summary>FNV-1a: turns a string into a stable 32-bit number (string.GetHashCode is NOT stable between runs).</summary>
        public static uint HashString(string text)
        {
            uint hash = 2166136261;
            foreach (char c in text)
            {
                hash ^= c;
                hash *= 16777619;
            }
            return hash;
        }
    }
}
