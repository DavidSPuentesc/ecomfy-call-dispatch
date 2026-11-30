namespace Dispatch.Application;

/// <summary>"Dispatch" configuration section (docs/02-contracts.md, Configuración). Defaults are the documented assumptions.</summary>
public sealed class DispatchOptions
{
    public int RingTimeoutSeconds { get; set; } = 30;
    public int HeartbeatTtlSeconds { get; set; } = 15;
    public int AssignedGraceSeconds { get; set; } = 60;
    public int SweepIntervalMs { get; set; } = 1000;

    public TimeSpan RingTimeout => TimeSpan.FromSeconds(RingTimeoutSeconds);
    public TimeSpan HeartbeatTtl => TimeSpan.FromSeconds(HeartbeatTtlSeconds);
    public TimeSpan AssignedGrace => TimeSpan.FromSeconds(AssignedGraceSeconds);
}
