namespace Quotes.Tests.Integration.Infrastructure;

// Replaces the app's SystemClock. The time never moves on its own: it changes only
// when a test calls Advance, so every timestamp the app writes is predictable.
//
// It starts at the current time, cut to whole seconds, because the app also signs
// access tokens with IClock and the real JWT handler checks their lifetime against
// the real time. A fixed date in the past would make every login token expired.
public sealed class FakeClock : IClock
{
    private readonly Lock _gate = new();
    private DateTimeOffset _utcNow;

    public FakeClock(DateTimeOffset utcNow) => _utcNow = utcNow;

    public DateTimeOffset UtcNow
    {
        get
        {
            lock (_gate)
            {
                return _utcNow;
            }
        }
    }

    public static FakeClock StartingAtCurrentSecond()
    {
        long ticks = DateTimeOffset.UtcNow.UtcTicks;
        return new FakeClock(new DateTimeOffset(ticks - ticks % TimeSpan.TicksPerSecond, TimeSpan.Zero));
    }

    public void Advance(TimeSpan by)
    {
        lock (_gate)
        {
            _utcNow = _utcNow.Add(by);
        }
    }
}
