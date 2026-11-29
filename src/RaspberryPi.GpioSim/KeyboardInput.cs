using System.Device.Gpio;

namespace RaspberryPi.GpioSim;

/// <summary>
/// Lets you press simulated buttons from the keyboard. Keys 1-9 map to the app's open
/// input pins in GPIO-number order; each key press toggles that button pressed/released.
/// </summary>
public sealed class KeyboardInput : IDisposable
{
    private readonly SimulatedGpioDriver _sim;
    private readonly CancellationTokenSource _cts = new();
    private readonly object _lock = new();
    private readonly HashSet<int> _pressed = new();
    private int[] _mapping = [];

    /// <summary>Raised when the set of input pins (and so the key mapping) changes.</summary>
    public event Action? MappingChanged;

    public static bool IsAvailable => !Console.IsInputRedirected;

    public KeyboardInput(SimulatedGpioDriver sim)
    {
        _sim = sim;
        _sim.StateChanged += OnStateChanged;
        _ = Task.Run(() => ReadKeysAsync(_cts.Token));
    }

    /// <summary>Current key → GPIO bindings, and whether each button is held down.</summary>
    public IReadOnlyList<(char Key, int Gpio, bool Pressed)> Bindings()
    {
        lock (_lock)
            return _mapping.Select((gpio, i) => ((char)('1' + i), gpio, _pressed.Contains(gpio))).ToList();
    }

    private void OnStateChanged()
    {
        var pins = _sim.Snapshot()
            .Where(kv => kv.Value.Mode != PinMode.Output)
            .Select(kv => kv.Key).Order().Take(9).ToArray();
        bool changed;
        lock (_lock)
        {
            changed = !pins.SequenceEqual(_mapping);
            _mapping = pins;
            _pressed.IntersectWith(pins);
        }
        if (changed) MappingChanged?.Invoke();
    }

    private async Task ReadKeysAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                if (!Console.KeyAvailable) { await Task.Delay(30, ct); continue; }
                var key = Console.ReadKey(intercept: true);
                if (key.KeyChar is >= '1' and <= '9') Toggle(key.KeyChar - '1');
            }
        }
        catch (OperationCanceledException) { }
        catch (InvalidOperationException) { }            // no usable console after all
    }

    private void Toggle(int index)
    {
        int gpio;
        bool press;
        lock (_lock)
        {
            if (index >= _mapping.Length) return;
            gpio = _mapping[index];
            press = _pressed.Add(gpio);
            if (!press) _pressed.Remove(gpio);
        }
        try { _sim.DriveInput(gpio, press ? _sim.PressedLevel(gpio) : null); }
        catch (InvalidOperationException) { }            // pin closed in the meantime
    }

    public void Dispose()
    {
        _cts.Cancel();
        _sim.StateChanged -= OnStateChanged;
    }
}
