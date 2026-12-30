using System;
using OgConverter.Services;

namespace OgConverter.Tests
{
    /// <summary>Drag-shake detection: real back-and-forth drags trigger, ordinary drags and jitter do not.</summary>
    public static class DragShakeVerification
    {
        public static void Run()
        {
            Console.WriteLine("[26] Drag shake");
            const long stepMs = 25;

            // A deliberate shake: right, left, right, left. It fires on the fourth leg (the third reversal).
            var detector = new DragShakeDetector();
            long now = 0;
            int hitLeg = 0;
            int hitCount = 0;
            bool fired = FeedPath(detector, ref now, stepMs, x => x, new[] { 0, 120, 0, 120, 0 }, (leg, _) =>
            {
                hitLeg = leg;
                hitCount++;
            });
            Check(fired && hitCount == 1 && hitLeg == 4, "right-left-right-left shake triggers on the third reversal");

            // Two reversals are not a shake yet.
            detector.Reset();
            now = 0;
            fired = FeedPath(detector, ref now, stepMs, x => x, new[] { 0, 120, 0, 120 }, null);
            Check(!fired, "two reversals do not trigger");

            // A slow drag back and forth is not a shake.
            detector.Reset();
            now = 0;
            fired = FeedPath(detector, ref now, 200, x => x, new[] { 0, 120, 0, 120, 0 }, null);
            Check(!fired, "slow movement does not trigger");

            // Normal drag with small jitter never reaches a full leg against the direction of travel.
            detector.Reset();
            now = 0;
            bool jitterFired = false;
            for (int i = 0; i <= 60; i++)
            {
                int x = i * 10 + (i % 2 == 0 ? 8 : -8);
                now += stepMs;
                if (detector.Track(x, 100, now)) jitterFired = true;
            }
            Check(!jitterFired, "drag with small jitter does not trigger");

            // A straight drag is not a shake.
            detector.Reset();
            now = 0;
            fired = FeedPath(detector, ref now, stepMs, x => x, new[] { 0, 600 }, null);
            Check(!fired, "straight drag does not trigger");

            // Vertical shakes work too (with a little horizontal drift).
            detector.Reset();
            now = 0;
            fired = FeedPath(detector, ref now, stepMs, x => x / 20, new[] { 0, 100, 0, 100, 0 }, null);
            Check(fired, "vertical shake triggers");

            // Reset drops a half-finished shake.
            detector.Reset();
            now = 0;
            FeedPath(detector, ref now, stepMs, x => x, new[] { 0, 120, 0 }, null);
            detector.Reset();
            fired = FeedPath(detector, ref now, stepMs, x => x, new[] { 120 }, null);
            Check(!fired, "reset drops a half-finished shake");

            // After firing, the next move starts a new gesture rather than firing again immediately.
            detector.Reset();
            now = 0;
            FeedPath(detector, ref now, stepMs, x => x, new[] { 0, 120, 0, 120, 0 }, null);
            now += stepMs;
            Check(!detector.Track(120, 0, now), "one shake fires once");
        }

        /// <summary>Walks the axis through each turning point in about 12 px steps and reports whether Track fired.</summary>
        private static bool FeedPath(DragShakeDetector detector, ref long now, long stepMs, Func<int, int> crossAxis, int[] turns, Action<int, int>? onHit)
        {
            bool fired = false;
            int from = turns[0];
            for (int leg = 1; leg < turns.Length; leg++)
            {
                int to = turns[leg];
                int steps = Math.Max(1, Math.Abs(to - from) / 12);
                for (int s = 1; s <= steps; s++)
                {
                    int value = from + (to - from) * s / steps;
                    now += stepMs;
                    if (detector.Track(value, crossAxis(value), now))
                    {
                        fired = true;
                        onHit?.Invoke(leg, value);
                    }
                }
                from = to;
            }
            return fired;
        }

        private static void Check(bool condition, string label)
        {
            Console.WriteLine($"     {label,-70} {(condition ? "OK" : "FAIL")}");
            if (!condition) throw new Exception($"Drag shake check failed: {label}");
        }
    }
}
