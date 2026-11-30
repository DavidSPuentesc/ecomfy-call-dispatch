namespace Dispatch.Simulator;

internal static class SimulatorTests
{
    public static void Run()
    {
        for (var run = 0; run < 50; run++)
        {
            var first = new Decisions(42);
            var second = new Decisions(42);
            foreach (var profile in new[] { "fast", "slow", "selective", "unstable", "manual" })
            for (var i = 0; i < 100; i++)
            {
                var a = first.Next(profile, .2, 150);
                var b = second.Next(profile, .2, 150);
                if (a != b) throw new InvalidOperationException("simulator_same_seed_same_decisions");
                if (profile == "fast" && (a.DelayMs < 100 || a.DelayMs > 650 || a.Action != "accept" && a.Action != "disconnect"))
                    throw new InvalidOperationException("fast profile bounds");
                if (profile == "manual" && a.Action != "skip") throw new InvalidOperationException("manual profile");
            }
        }
        Console.WriteLine("simulator_same_seed_same_decisions: PASS (50 runs)");
    }
}
