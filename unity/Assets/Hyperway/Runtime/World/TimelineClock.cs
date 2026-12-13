using System;

namespace Hyperway.World
{
    /// <summary>Advances defined stages only. Physics time is owned by the engine.</summary>
    public sealed class TimelineClock
    {
        private double _elapsed;
        public double IntervalSeconds { get; }
        public int Direction { get; private set; }
        public bool Playing => Direction != 0;

        public TimelineClock(double intervalSeconds)
        {
            if (
                double.IsNaN(intervalSeconds)
                || double.IsInfinity(intervalSeconds)
                || intervalSeconds <= 0
            )
                throw new ArgumentOutOfRangeException(nameof(intervalSeconds));
            IntervalSeconds = intervalSeconds;
        }

        public void Play(int direction)
        {
            if (direction != -1 && direction != 1)
                throw new ArgumentOutOfRangeException(nameof(direction));
            Direction = direction;
            _elapsed = 0;
        }

        public void Pause()
        {
            Direction = 0;
            _elapsed = 0;
        }

        public bool Tick(double seconds, out int direction)
        {
            if (double.IsNaN(seconds) || double.IsInfinity(seconds) || seconds < 0)
                throw new ArgumentOutOfRangeException(nameof(seconds));
            direction = Direction;
            if (!Playing)
                return false;
            _elapsed += seconds;
            if (_elapsed < IntervalSeconds)
                return false;
            _elapsed = 0; // Do not replay accumulated transitions after a long stall.
            return true;
        }
    }
}
