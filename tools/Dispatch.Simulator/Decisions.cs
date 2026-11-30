namespace Dispatch.Simulator;

internal sealed record Decision(string Action, int DelayMs);

internal sealed class Decisions(int seed)
{
    private readonly Random random = new(seed);

    public Decision Next(string profile, double disconnectRate, int jitterMs)
    {
        lock (random)
        {
            if (profile == "manual") return new("skip", 0);
            var delay = profile == "slow" ? random.Next(5000, 10001) : random.Next(100, 501);
            delay += random.Next(jitterMs + 1);
            var disconnect = random.NextDouble() < disconnectRate || profile == "unstable" && random.NextDouble() < .3;
            return new(disconnect ? "disconnect" : profile == "selective" && random.NextDouble() < .4 ? "reject" : "accept", delay);
        }
    }
}
