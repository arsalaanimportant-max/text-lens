using System;

namespace TextLens
{
    internal sealed class ScrollGesture
    {
        internal static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(300);
        private long delta;
        private uint latest;
        private Native.Point point;
        private IntPtr foreground;
        internal bool Pending { get; private set; }

        internal CompletedScroll? Add(short wheelDelta, uint time, Native.Point pointer, IntPtr source)
        {
            if (wheelDelta == 0) return null;
            CompletedScroll? previous = Pending && unchecked(time - latest) >= Pause.TotalMilliseconds ? Finish() : null;
            if (!Pending)
            {
                point = pointer;
                foreground = source;
                Pending = true;
            }
            delta += wheelDelta;
            latest = time;
            return previous;
        }

        internal CompletedScroll? Finish()
        {
            CompletedScroll? result = delta == 0 ? (CompletedScroll?)null : new CompletedScroll
            {
                Direction = Math.Sign(delta),
                Point = point,
                Foreground = foreground
            };
            Reset();
            return result;
        }

        internal void Reset()
        {
            Pending = false;
            delta = 0;
        }
    }

    internal struct CompletedScroll
    {
        internal int Direction;
        internal Native.Point Point;
        internal IntPtr Foreground;
    }
}
