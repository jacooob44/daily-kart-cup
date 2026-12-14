using System;
using System.Collections.Generic;
using System.IO;

namespace DailyKartCup.Core
{
    /// <summary>Where the kart was during one physics step.</summary>
    public struct GhostSample
    {
        public float X;
        public float Z;
        public float Yaw;

        public GhostSample(float x, float z, float yaw)
        {
            X = x;
            Z = z;
            Yaw = yaw;
        }

        public Vec2 Position => new Vec2(X, Z);
    }

    /// <summary>
    /// Packs a lap's samples into a compact byte array and back.
    ///
    /// Each sample is 6 bytes: x and z in centimetres (16-bit) and the heading
    /// in 1/180ths of a degree. A 45 second lap is about 16 KB, small enough to
    /// upload, store and download as a friend's ghost.
    ///
    /// The server checks the lap from these exact bytes, so the uploaded ghost IS the proof.
    /// </summary>
    public static class GhostCodec
    {
        const byte Version = 1;
        public const int MaxSamples = DailyChallenge.StepsPerSecond * 60 * 10; // 10 minutes

        public static byte[] Encode(IReadOnlyList<GhostSample> samples)
        {
            if (samples.Count > MaxSamples) throw new ArgumentException("Lap is too long to store.");
            using (var stream = new MemoryStream(5 + samples.Count * 6))
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write(Version);
                writer.Write(samples.Count);
                foreach (var s in samples)
                {
                    writer.Write(ToCentimetres(s.X));
                    writer.Write(ToCentimetres(s.Z));
                    float yaw = s.Yaw % 360f;
                    if (yaw < 0f) yaw += 360f;
                    writer.Write((ushort)Math.Min(ushort.MaxValue, Math.Round(yaw * 180f)));
                }
                writer.Flush();
                return stream.ToArray();
            }
        }

        public static List<GhostSample> Decode(byte[] data)
        {
            if (data == null || data.Length < 5) throw new FormatException("Ghost data is empty.");
            using (var stream = new MemoryStream(data))
            using (var reader = new BinaryReader(stream))
            {
                byte version = reader.ReadByte();
                if (version != Version) throw new FormatException($"Unknown ghost version {version}.");
                int count = reader.ReadInt32();
                if (count < 0 || count > MaxSamples || data.Length != 5 + count * 6)
                    throw new FormatException("Ghost data has the wrong length.");

                var samples = new List<GhostSample>(count);
                for (int i = 0; i < count; i++)
                {
                    float x = reader.ReadInt16() / 100f;
                    float z = reader.ReadInt16() / 100f;
                    float yaw = reader.ReadUInt16() / 180f;
                    samples.Add(new GhostSample(x, z, yaw));
                }
                return samples;
            }
        }

        /// <summary>
        /// The sample exactly as it will look after Encode + Decode. The game records
        /// rounded samples, so the game and the server see identical positions and agree
        /// on exactly which step crossed the finish line.
        /// </summary>
        public static GhostSample Round(GhostSample s)
        {
            float yaw = s.Yaw % 360f;
            if (yaw < 0f) yaw += 360f;
            return new GhostSample(
                ToCentimetres(s.X) / 100f,
                ToCentimetres(s.Z) / 100f,
                (ushort)Math.Min(ushort.MaxValue, Math.Round(yaw * 180f)) / 180f);
        }

        public static string ToBase64(IReadOnlyList<GhostSample> samples) => Convert.ToBase64String(Encode(samples));

        public static List<GhostSample> FromBase64(string base64) => Decode(Convert.FromBase64String(base64));

        static short ToCentimetres(float metres)
        {
            double cm = Math.Round(metres * 100.0);
            if (cm > short.MaxValue) cm = short.MaxValue;
            if (cm < short.MinValue) cm = short.MinValue;
            return (short)cm;
        }
    }
}
