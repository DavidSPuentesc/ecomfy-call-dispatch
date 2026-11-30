using System.Globalization;

namespace Dispatch.Simulator;

internal sealed class Options
{
    private readonly Dictionary<string, string> values = new(StringComparer.Ordinal);
    public string Command { get; }
    public Options(string[] args)
    {
        Command = args.Length == 0 ? "help" : args[0];
        for (var i = 1; i < args.Length; i += 2)
        {
            if (!args[i].StartsWith("--", StringComparison.Ordinal) || i + 1 == args.Length)
                throw new ArgumentException("Options require --name value.");
            if (!values.TryAdd(args[i][2..], args[i + 1])) throw new ArgumentException("Duplicate option.");
        }
    }
    public string Text(string key, string fallback) => values.GetValueOrDefault(key, fallback);
    public int Number(string key, int fallback, int min = 0) => int.TryParse(Text(key, fallback.ToString(CultureInfo.InvariantCulture)), out var n) && n >= min
        ? n : throw new ArgumentException($"Invalid --{key}.");
    public double Rate(string key, double fallback) => double.TryParse(Text(key, fallback.ToString(CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture, out var n) && double.IsFinite(n) && n >= 0 && n <= 1
        ? n : throw new ArgumentException($"Invalid --{key}; expected 0..1.");
}
