using System;

namespace OgConverter.Services
{
    /// <summary>
    /// Recognises a back-and-forth shake during a left-button drag. Pure logic: the Windows mouse hook feeds it cursor
    /// positions once the drag has passed the system drag rectangle, and it reports true on the last reversal of a
    /// shake. A shake needs three direction reversals, each leg at least <see cref="MinLegDistance"/> long and fast
    /// enough to be deliberate, along either the horizontal or the vertical axis.
    /// </summary>
    public sealed class DragShakeDetector
    {
        /// <summary>
        /// Shortest distance from a turning point before the pointer counts as moving the other way, in pixels at 100%
        /// display scaling. The default is long enough that hesitating over where to drop a file isn't a shake.
        /// </summary>
        public int MinLegDistance { get; set; } = LegDistanceFor(DefaultSensitivity);

        /// <summary>The middle of the five sensitivity steps, 1 (needs a big shake) to 5 (a small one is enough).</summary>
        public const int DefaultSensitivity = 3;

        /// <summary>The <see cref="MinLegDistance"/> for a sensitivity step; steps outside 1–5 count as the nearest one.</summary>
        public static int LegDistanceFor(int sensitivity) => Math.Clamp(sensitivity, 1, 5) switch
        {
            1 => 160,
            2 => 115,
            3 => 80,
            4 => 55,
            _ => 35
        };

        /// <summary>Reversals needed to call a back-and-forth movement a shake (four legs in all).</summary>
        public const int RequiredReversals = 3;

        /// <summary>Longest a single leg may take; a slower turn starts a new attempt instead of counting.</summary>
        private const long MaxLegMs = 500;

        /// <summary>Longest the whole shake may take, from the first leg to the last reversal.</summary>
        private const long MaxShakeMs = 1400;

        private readonly Axis _x = new();
        private readonly Axis _y = new();

        /// <summary>The display's scaling (1.5 at 150%), so a shake is the same hand movement on every screen.</summary>
        public double Scale { get; set; } = 1;

        /// <summary>Forgets any movement in progress, e.g. when the button is released or the wheel opened another way.</summary>
        public void Reset()
        {
            _x.Reset();
            _y.Reset();
        }

        /// <summary>
        /// Adds one cursor position. Returns true when the positions form a shake; the detector then starts over, so
        /// the caller doesn't need to reset it before tracking another one.
        /// </summary>
        public bool Track(int x, int y, long timestampMs)
        {
            int minLeg = (int)Math.Round(MinLegDistance * Scale);
            bool hit = _x.Track(x, timestampMs, minLeg);
            hit |= _y.Track(y, timestampMs, minLeg);
            if (hit) Reset();
            return hit;
        }

        /// <summary>One axis of the movement: tracks direction, the far point of each leg and recent reversals.</summary>
        private sealed class Axis
        {
            private bool _hasAnchor;
            private long _lastTime;
            private int _anchor;
            private int _extreme;
            private int _direction; // +1 right/down, -1 left/up, 0 before the first leg
            private int _reversals;
            private long _legStart;
            private long _shakeStart;

            public void Reset()
            {
                _hasAnchor = false;
                _direction = 0;
                _reversals = 0;
            }

            public bool Track(int position, long now, int minLeg)
            {
                if (!_hasAnchor)
                {
                    _hasAnchor = true;
                    _anchor = position;
                    _extreme = position;
                    _direction = 0;
                    _reversals = 0;
                    _lastTime = now;
                    return false;
                }

                if (now < _lastTime)
                {
                    // A clock that went backwards (shouldn't happen with a monotonic time source) starts a fresh gesture.
                    Reset();
                    return Track(position, now, minLeg);
                }
                _lastTime = now;

                if (_direction == 0)
                {
                    int delta = position - _anchor;
                    if (Math.Abs(delta) < minLeg) return false;
                    _direction = Math.Sign(delta);
                    _extreme = position;
                    _legStart = now;
                    _shakeStart = now;
                    _reversals = 0;
                    return false;
                }

                if (_direction > 0)
                {
                    if (position > _extreme) { _extreme = position; return false; }
                    if (position > _extreme - minLeg) return false;
                }
                else
                {
                    if (position < _extreme) { _extreme = position; return false; }
                    if (position < _extreme + minLeg) return false;
                }

                // The pointer moved a full leg away from the turning point: this is a reversal.
                if (CountReversal(now)) return true;
                _direction = -_direction;
                _extreme = position;
                return false;
            }

            private bool CountReversal(long now)
            {
                long legTime = now - _legStart;
                long shakeTime = now - _shakeStart;
                _legStart = now;

                if (legTime > MaxLegMs || shakeTime > MaxShakeMs)
                {
                    // Too slow to be a shake: the reversal starts a new attempt.
                    _reversals = 0;
                    _shakeStart = now;
                    return false;
                }

                _reversals++;
                return _reversals >= RequiredReversals;
            }
        }
    }
}
