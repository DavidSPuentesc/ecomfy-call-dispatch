using Dispatch.Simulator;

try
{
    var options = new Options(args);
    var seed = options.Number("seed", 42);
    Console.WriteLine($"Seed: {seed}");
    using var stop = new CancellationTokenSource();
    Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };
    if (options.Command == "self-test") { SimulatorTests.Run(); return 0; }
    if (options.Command == "check-invariants")
    {
        var connection = options.Text("connection-string", Environment.GetEnvironmentVariable("ConnectionStrings__Postgres") ?? "");
        if (connection.Length == 0) throw new ArgumentException("Set ConnectionStrings__Postgres or --connection-string.");
        return await Invariants.Check(connection, stop.Token) == 0 ? 0 : 1;
    }
    if (options.Command is not ("load" or "simulate" or "demo-race"))
    {
        Console.WriteLine("Commands: simulate, load, demo-race, check-invariants, self-test\nOptions: --base-url http://localhost:5000/ --agents 50 --calls 500 --seed 42 --warmup 50 --ramp 500,1000,2000,5000 --json out.json\nSimulation: --rate 5/s --duration 60 --profiles fast,slow,selective,unstable,manual\nChaos: --dup-webhook-rate 0.1 --disconnect-rate 0.1 --notify-jitter-ms 100\nDatabase (checker only): --connection-string <value> or ConnectionStrings__Postgres");
        return options.Command == "help" ? 0 : 2;
    }
    using var api = new Api(new Uri(options.Text("base-url", "http://localhost:5000").TrimEnd('/') + "/"));
    var runner = new Runner(api, options, seed);
    if (options.Command == "demo-race") await runner.Race(stop.Token);
    else await runner.Run(options.Command == "simulate", stop.Token);
    return 0;
}
catch (OperationCanceledException) { Console.Error.WriteLine("Cancelled."); return 130; }
catch (Exception ex) { Console.Error.WriteLine($"{ex.GetType().Name}: {ex.Message}"); return 1; }
