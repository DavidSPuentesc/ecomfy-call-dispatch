using System.Diagnostics;
using Dispatch.Application;

namespace Dispatch.Infrastructure;

/// <summary>Production clock. Tests use FakeClock instead.</summary>
public sealed class SystemClock : IClock
{
    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;

    public TimeSpan Monotonic() => Stopwatch.GetElapsedTime(0);
}
