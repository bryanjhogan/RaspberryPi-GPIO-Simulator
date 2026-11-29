using System.Device.Gpio;

namespace RaspberryPi.GpioSim;

/// <summary>
/// A simple script that plays the "outside world" against the simulator.
/// One command per line; '#' starts a comment.
/// <code>
/// wait 1500          # pause 1500 ms
/// wait-open 17       # wait until the app opens GPIO 17
/// press 17           # press the button on GPIO 17 (waits for the pin to be opened)
/// release 17         # let go (back to its pull-up/pull-down)
/// set 17 high        # drive GPIO 17 to an exact level (high|low)
/// </code>
/// </summary>
public static class SimScript
{
    public sealed record Command(int Line, string Verb, int Gpio = -1, int Milliseconds = 0, PinValue? Level = null);

    /// <summary>Reads and checks a script file; throws FormatException naming the bad line.</summary>
    public static IReadOnlyList<Command> Load(string path) => Parse(File.ReadAllLines(path), path);

    public static IReadOnlyList<Command> Parse(IEnumerable<string> lines, string source = "script")
    {
        var commands = new List<Command>();
        int n = 0;
        foreach (var raw in lines)
        {
            n++;
            var parts = raw.Split('#')[0].Split(' ', '\t', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) continue;

            var verb = parts[0].ToLowerInvariant();
            int expected = verb switch { "wait" or "wait-open" or "press" or "release" => 2, "set" => 3, _ => -1 };
            if (expected < 0) throw Error($"unknown command '{parts[0]}'");
            if (parts.Length != expected) throw Error($"'{verb}' takes {expected - 1} argument(s)");
            if (!int.TryParse(parts[1], out int number) || number < 0)
                throw Error($"'{parts[1]}' is not a valid number");

            commands.Add(verb switch
            {
                "wait" => new Command(n, verb, Milliseconds: number),
                "set" => new Command(n, verb, number, Level: parts[2].ToLowerInvariant() switch
                {
                    "high" or "1" => PinValue.High,
                    "low" or "0" => PinValue.Low,
                    _ => throw Error($"'{parts[2]}' is not high or low"),
                }),
                _ => new Command(n, verb, number),
            });

            FormatException Error(string message) => new($"{source}, line {n}: {message}");
        }
        return commands;
    }

    public static async Task RunAsync(SimulatedGpioDriver sim, IEnumerable<Command> commands, CancellationToken ct = default)
    {
        foreach (var c in commands)
        {
            try
            {
                switch (c.Verb)
                {
                    case "wait":
                        await Task.Delay(c.Milliseconds, ct);
                        break;
                    case "wait-open":
                        await WaitOpenAsync(sim, c.Gpio, ct);
                        break;
                    case "press":
                        await WaitOpenAsync(sim, c.Gpio, ct);
                        sim.DriveInput(c.Gpio, sim.PressedLevel(c.Gpio));
                        break;
                    case "release":
                        sim.DriveInput(c.Gpio, null);
                        break;
                    case "set":
                        await WaitOpenAsync(sim, c.Gpio, ct);
                        sim.DriveInput(c.Gpio, c.Level);
                        break;
                }
            }
            catch (OperationCanceledException) { return; }
            catch (InvalidOperationException e)
            {
                Console.WriteLine($"[script] line {c.Line}: {e.Message} Script stopped.");
                return;
            }
        }
    }

    private static async Task WaitOpenAsync(SimulatedGpioDriver sim, int gpio, CancellationToken ct)
    {
        while (!sim.Snapshot().ContainsKey(gpio))
            await Task.Delay(20, ct);
    }
}
