using System.Device.Gpio;

namespace RaspberryPi.GpioSim;

/// <summary>
/// An in-memory GPIO driver. Pass it to <c>new GpioController(driver)</c> and your
/// app code runs unchanged off the Pi. Use <see cref="DriveInput"/> to simulate the
/// outside world (buttons, sensors) and <see cref="History"/> / <see cref="PinChanged"/>
/// to observe what the app did.
/// </summary>
public sealed class SimulatedGpioDriver : GpioDriver
{
    private sealed class SimPin
    {
        public PinMode Mode = PinMode.Input;
        public PinValue OutputValue = PinValue.Low;
        public PinValue? External;                       // driven by the "outside world"
        public List<(PinEventTypes Types, PinChangeEventHandler Handler)> Callbacks = new();
    }

    private sealed class Waiter(int pin, PinEventTypes types)
    {
        public int Pin { get; } = pin;
        public PinEventTypes Types { get; } = types;
        public TaskCompletionSource<PinEventTypes> Tcs { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private readonly object _lock = new();
    private readonly Dictionary<int, SimPin> _pins = new();
    private readonly List<Waiter> _waiters = new();
    private readonly List<(DateTime Time, int Pin, PinValue Value)> _history = new();
    private readonly int _pinCount;

    public SimulatedGpioDriver(int pinCount = 28) => _pinCount = pinCount;

    // ---------- Test / outside-world API ----------

    /// <summary>Raised whenever a pin's level changes (app writes or simulated inputs).</summary>
    public event Action<int, PinValue>? PinChanged;

    /// <summary>Raised after any change a display might care about: open, close, mode or level.</summary>
    public event Action? StateChanged;

    /// <summary>Mode and level of every open pin, keyed by GPIO number.</summary>
    public IReadOnlyDictionary<int, (PinMode Mode, PinValue Level)> Snapshot()
    {
        lock (_lock) return _pins.ToDictionary(kv => kv.Key, kv => (kv.Value.Mode, Level(kv.Value)));
    }

    /// <summary>Snapshot of every level change, in order.</summary>
    public IReadOnlyList<(DateTime Time, int Pin, PinValue Value)> History
    {
        get { lock (_lock) return _history.ToList(); }
    }

    /// <summary>Current level of an open pin.</summary>
    public PinValue GetLevel(int pin) { lock (_lock) return Level(Get(pin)); }

    /// <summary>
    /// The level a button press produces on this pin: Low for a pull-up input
    /// (button wired to GND), High otherwise (button wired to 3V3).
    /// </summary>
    public PinValue PressedLevel(int pin)
    {
        lock (_lock) return Get(pin).Mode == PinMode.InputPullUp ? PinValue.Low : PinValue.High;
    }

    /// <summary>Drive an input from outside (e.g. a button). null releases it back to its pull-up/down.</summary>
    public void DriveInput(int pin, PinValue? value)
    {
        PinValue before, after;
        lock (_lock)
        {
            var p = Get(pin);
            before = Level(p);
            p.External = value;
            after = Level(p);
        }
        if (before != after)
        {
            Record(pin, after);
            FireEdge(pin, after);
        }
    }

    // ---------- GpioDriver overrides ----------

    protected override int PinCount => _pinCount;

    protected override void OpenPin(int pinNumber)
    {
        if (pinNumber < 0 || pinNumber >= _pinCount)
            throw new ArgumentOutOfRangeException(nameof(pinNumber), $"Simulator has pins 0..{_pinCount - 1}.");
        lock (_lock) _pins.TryAdd(pinNumber, new SimPin());
        StateChanged?.Invoke();
    }

    protected override void ClosePin(int pinNumber)
    {
        lock (_lock) _pins.Remove(pinNumber);
        StateChanged?.Invoke();
    }

    protected override bool IsPinModeSupported(int pinNumber, PinMode mode) =>
        mode is PinMode.Input or PinMode.Output or PinMode.InputPullUp or PinMode.InputPullDown;

    protected override PinMode GetPinMode(int pinNumber)
    {
        lock (_lock) return Get(pinNumber).Mode;
    }

    protected override void SetPinMode(int pinNumber, PinMode mode)
    {
        lock (_lock) Get(pinNumber).Mode = mode;
        StateChanged?.Invoke();
    }

    protected override PinValue Read(int pinNumber)
    {
        lock (_lock) return Level(Get(pinNumber));
    }

    protected override void Write(int pinNumber, PinValue value)
    {
        lock (_lock)
        {
            var p = Get(pinNumber);
            if (p.Mode != PinMode.Output)
                throw new InvalidOperationException($"GPIO {pinNumber} is not an output (mode is {p.Mode}).");
            if (p.OutputValue == value) return;
            p.OutputValue = value;
        }
        Record(pinNumber, value);
    }

    protected override void AddCallbackForPinValueChangedEvent(int pinNumber, PinEventTypes eventTypes, PinChangeEventHandler callback)
    {
        lock (_lock) Get(pinNumber).Callbacks.Add((eventTypes, callback));
    }

    protected override void RemoveCallbackForPinValueChangedEvent(int pinNumber, PinChangeEventHandler callback)
    {
        lock (_lock) Get(pinNumber).Callbacks.RemoveAll(c => c.Handler == callback);
    }

    protected override WaitForEventResult WaitForEvent(int pinNumber, PinEventTypes eventTypes, CancellationToken cancellationToken)
    {
        var w = new Waiter(pinNumber, eventTypes);
        lock (_lock) _waiters.Add(w);
        try
        {
            w.Tcs.Task.Wait(cancellationToken);
            return new WaitForEventResult { EventTypes = w.Tcs.Task.Result, TimedOut = false };
        }
        catch (OperationCanceledException)
        {
            return new WaitForEventResult { EventTypes = PinEventTypes.None, TimedOut = true };
        }
        finally
        {
            lock (_lock) _waiters.Remove(w);
        }
    }

    // ---------- helpers ----------

    private SimPin Get(int pin) =>
        _pins.TryGetValue(pin, out var p) ? p : throw new InvalidOperationException($"GPIO {pin} is not open.");

    private static PinValue Level(SimPin p) => p.Mode switch
    {
        PinMode.Output => p.OutputValue,
        PinMode.InputPullUp => p.External ?? PinValue.High,
        _ => p.External ?? PinValue.Low,                 // pull-down or floating input reads Low
    };

    private void Record(int pin, PinValue value)
    {
        lock (_lock) _history.Add((DateTime.Now, pin, value));
        PinChanged?.Invoke(pin, value);
        StateChanged?.Invoke();
    }

    private void FireEdge(int pin, PinValue level)
    {
        var edge = level == PinValue.High ? PinEventTypes.Rising : PinEventTypes.Falling;
        List<PinChangeEventHandler> handlers;
        List<Waiter> waiters;
        lock (_lock)
        {
            handlers = _pins.TryGetValue(pin, out var p)
                ? p.Callbacks.Where(c => c.Types.HasFlag(edge)).Select(c => c.Handler).ToList()
                : new();
            waiters = _waiters.Where(w => w.Pin == pin && w.Types.HasFlag(edge)).ToList();
        }
        foreach (var w in waiters) w.Tcs.TrySetResult(edge);
        // Invoke outside the lock so callbacks can call back into the controller safely.
        foreach (var h in handlers) h(this, new PinValueChangedEventArgs(edge, pin));
    }
}
