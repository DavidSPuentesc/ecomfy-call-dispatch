using Dispatch.Application;

namespace Dispatch.Tests.Support;

/// <summary>Manually advanced clock: tests move time instead of sleeping. Also compiled into Integration.Tests.</summary>
public sealed class FakeClock(DateTimeOffset start) : IClock
{
    private readonly object _gate = new();
    private DateTimeOffset _now = start;
    private TimeSpan _elapsed;

    public FakeClock() : this(new DateTimeOffset(2026, 11, 28, 22, 0, 0, TimeSpan.Zero)) { }

    public DateTimeOffset UtcNow { get { lock (_gate) return _now; } }

    public TimeSpan Monotonic() { lock (_gate) return _elapsed; }

    public void Advance(TimeSpan by)
    {
        if (by < TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(by), "Time only moves forward.");
        lock (_gate) { _now += by; _elapsed += by; }
    }
}
