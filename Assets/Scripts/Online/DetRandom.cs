using System;

namespace SiegeLines.Online
{
    /// <summary>Anything that hands out doubles in [0, 1). Lets the AI run on either generator.</summary>
    public interface IRandomSource
    {
        double NextDouble();
    }

    /// <summary>Wraps System.Random (campaign, daily and quick battles keep using it so baked levels don't change).</summary>
    public sealed class SystemRandomSource : IRandomSource
    {
        readonly Random rng;
        public SystemRandomSource(int seed) { rng = new Random(seed); }
        public double NextDouble() => rng.NextDouble();
    }

    /// <summary>
    /// Seeded generator for everything that must replay bit-for-bit on another device: online
    /// battles, tournament maps. SplitMix64 for seeding, xoshiro128** for the stream. Pure integer
    /// arithmetic, so it doesn't depend on the runtime's System.Random implementation (Mono, IL2CPP
    /// and .NET are only promised to match for the legacy seeded algorithm, not guaranteed forever).
    /// </summary>
    public sealed class DetRandom : IRandomSource
    {
        uint s0, s1, s2, s3;

        public DetRandom(ulong seed)
        {
            ulong x = seed;
            ulong a = SplitMix(ref x), b = SplitMix(ref x);
            s0 = (uint)a; s1 = (uint)(a >> 32); s2 = (uint)b; s3 = (uint)(b >> 32);
            if ((s0 | s1 | s2 | s3) == 0) s0 = 1;
        }

        static ulong SplitMix(ref ulong x)
        {
            ulong z = (x += 0x9E3779B97F4A7C15UL);
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }

        static uint Rotl(uint x, int k) => (x << k) | (x >> (32 - k));

        public uint NextUInt()
        {
            uint result = Rotl(s1 * 5, 7) * 9;
            uint t = s1 << 9;
            s2 ^= s0; s3 ^= s1; s1 ^= s2; s0 ^= s3;
            s2 ^= t;
            s3 = Rotl(s3, 11);
            return result;
        }

        /// <summary>[0, 1) with 24 bits: exactly representable as a float too, so float maths on it is portable.</summary>
        public double NextDouble() => (NextUInt() >> 8) * (1.0 / 16777216.0);

        public float NextFloat() => (NextUInt() >> 8) * (1f / 16777216f);

        /// <summary>Integer in [min, max).</summary>
        public int Next(int min, int max)
        {
            if (max <= min) return min;
            return min + (int)(NextUInt() % (uint)(max - min));
        }

        /// <summary>FNV-1a 64 of a string: stable seed from ids (no string.GetHashCode, which differs per runtime).</summary>
        public static ulong Hash(string s)
        {
            ulong h = 14695981039346656037UL;
            if (s != null)
                foreach (char c in s) { h ^= c; h *= 1099511628211UL; }
            return h;
        }
    }
}
