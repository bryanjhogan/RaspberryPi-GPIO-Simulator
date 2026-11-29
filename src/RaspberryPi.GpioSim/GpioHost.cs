using System.Device.Gpio;
using System.Text;

namespace RaspberryPi.GpioSim;

/// <summary>
/// Creates the GpioController your app uses: the real hardware on a Pi, or the
/// simulator (with display, keyboard and optional script) everywhere else.
/// The app only ever touches <see cref="Controller"/>; dispose the host, not the controller.
/// </summary>
/// <remarks>
/// Command-line options (unknown options are ignored, so the app can have its own):
///   --simulate              force the simulator, even on a Pi
///   --real                  force real hardware
///   --display board|log     simulator display (default: board in a terminal, log when redirected)
///   --script &lt;file&gt;         run a simulator input script (see <see cref="SimScript"/>)
/// </remarks>
public sealed class GpioHost : IDisposable
{
    private readonly CancellationTokenSource _cts = new();
    private KeyboardInput? _keys;
    private IDisposable? _display;

    public GpioController Controller { get; }

    /// <summary>The simulator, or null when running on real hardware.</summary>
    public SimulatedGpioDriver? Simulator { get; }

    public bool IsSimulated => Simulator is not null;

    private GpioHost(GpioController controller, SimulatedGpioDriver? simulator)
    {
        Controller = controller;
        Simulator = simulator;
    }

    /// <summary>
    /// True when running on a Raspberry Pi, judged by the device-tree model string
    /// (e.g. "Raspberry Pi 4 Model B Rev 1.4"). Merely having /dev/gpiochip* is not enough:
    /// many ordinary Linux PCs expose chipset GPIO controllers that way too.
    /// </summary>
    public static bool IsRaspberryPi()
    {
        if (!OperatingSystem.IsLinux()) return false;
        try
        {
            return File.ReadAllText("/proc/device-tree/model").Contains("Raspberry Pi", StringComparison.OrdinalIgnoreCase);
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    public static GpioHost Create(string[] args)
    {
        bool simulate = args.Contains("--simulate") ? true
                      : args.Contains("--real") ? false
                      : !IsRaspberryPi();

        if (!simulate)
            return new GpioHost(new GpioController(), null);

        var displayMode = Option(args, "--display") ?? (Console.IsOutputRedirected ? "log" : "board");
        if (displayMode is not ("board" or "log"))
            throw new ArgumentException($"Unknown --display '{displayMode}'. Use 'board' or 'log'.");

        // Load the script before the display takes over the console, so errors print cleanly.
        var scriptPath = Option(args, "--script");
        var script = scriptPath is null ? null : SimScript.Load(scriptPath);

        Console.OutputEncoding = Encoding.UTF8;          // must happen before displays grab Console.Out
        var sim = new SimulatedGpioDriver();
        var host = new GpioHost(new GpioController(sim), sim);

        host._keys = KeyboardInput.IsAvailable ? new KeyboardInput(sim) : null;
        host._display = displayMode == "board"
            ? new ConsoleBoardDisplay(sim, host._keys)
            : new ConsoleLogDisplay(sim, host._keys);

        if (script is not null)
            _ = SimScript.RunAsync(sim, script, host._cts.Token);

        return host;
    }

    private static string? Option(string[] args, string name)
    {
        int i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    public void Dispose()
    {
        _cts.Cancel();
        _keys?.Dispose();
        _display?.Dispose();                             // leaves the final screen and restores Console.Out
        var changes = Simulator?.History.Count;
        Controller.Dispose();
        if (changes is not null)
            Console.WriteLine(Ansi.Paint($"[simulator] {changes} pin changes", Ansi.Gray));
    }
}
