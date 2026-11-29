using System.Device.Gpio;
using System.Text;

namespace RaspberryPi.GpioSim;

internal static class EventFormat
{
    private static string Time(DateTime t) => Ansi.Paint(t.ToString("HH:mm:ss.fff"), Ansi.DarkGray);

    public static string Change(DateTime time, int gpio, PinValue value)
    {
        var phys = PiHeader.PhysicalPinOf(gpio) is int p ? $"pin {p,2}" : "      ";
        var state = value == PinValue.High
            ? Ansi.Paint("▲ HIGH", Ansi.Green, bold: true)
            : Ansi.Paint("▼ LOW", Ansi.Gray);
        return $"{Time(time)}  {Ansi.Paint($"GPIO{gpio}".PadRight(6), Ansi.White)} {Ansi.Paint($"({phys})", Ansi.Gray)}  {state}";
    }

    /// <summary>A line the app wrote with Console.WriteLine.</summary>
    public static string AppLine(DateTime time, string message) =>
        $"{Time(time)}  {Ansi.Paint("» " + message, Ansi.Cyan)}";

    public static string Keys(KeyboardInput keys)
    {
        var b = keys.Bindings();
        if (b.Count == 0) return Ansi.Paint("Keys: (no input pins open yet)", Ansi.Gray);
        return Ansi.Paint("Keys:", Ansi.White, bold: true) + string.Concat(b.Select(k =>
            "  " + Ansi.Paint($"[{k.Key}]", Ansi.Cyan) + " " +
            (k.Pressed ? Ansi.Paint($"GPIO{k.Gpio} pressed", Ansi.Green, bold: true) : $"GPIO{k.Gpio}")));
    }
}

/// <summary>Collects text written to Console.Out and hands it on one complete line at a time.</summary>
internal sealed class LineCaptureWriter(Action<string> onLine) : TextWriter
{
    private readonly StringBuilder _buffer = new();
    public override Encoding Encoding => Encoding.UTF8;

    public override void Write(char value)
    {
        string? line = null;
        lock (_buffer)
        {
            if (value == '\n') { line = _buffer.ToString().TrimEnd('\r'); _buffer.Clear(); }
            else _buffer.Append(value);
        }
        if (line is not null) onLine(line);
    }

    public override void Write(string? value)
    {
        if (value is null) return;
        foreach (var c in value) Write(c);
    }
}

/// <summary>Scrolling, timestamped, coloured log of pin changes and app output.</summary>
public sealed class ConsoleLogDisplay : IDisposable
{
    private readonly SimulatedGpioDriver _sim;
    private readonly KeyboardInput? _keys;
    private readonly TextWriter _out;
    private readonly object _gate = new();

    public ConsoleLogDisplay(SimulatedGpioDriver sim, KeyboardInput? keys)
    {
        _sim = sim;
        _keys = keys;
        _out = Console.Out;
        _sim.PinChanged += OnPinChanged;
        if (_keys is not null) _keys.MappingChanged += OnMappingChanged;
        Console.SetOut(new LineCaptureWriter(line => WriteLine(EventFormat.AppLine(DateTime.Now, line))));
    }

    private void OnPinChanged(int gpio, PinValue value) => WriteLine(EventFormat.Change(DateTime.Now, gpio, value));
    private void OnMappingChanged() => WriteLine("              " + EventFormat.Keys(_keys!));

    private void WriteLine(string line)
    {
        lock (_gate) _out.WriteLine(line);
    }

    public void Dispose()
    {
        _sim.PinChanged -= OnPinChanged;
        if (_keys is not null) _keys.MappingChanged -= OnMappingChanged;
        Console.SetOut(_out);
    }
}

/// <summary>Live drawing of the 40-pin header, redrawn in place, with recent events in a column to its right.</summary>
public sealed class ConsoleBoardDisplay : IDisposable
{
    private const int HeaderWidth = 41;                  // visible width of one header row, including its indent
    private const string Gap = "   ";                     // between the header and the events column
    private const int MinEventWidth = 29;                 // a pin-change event needs this many columns
    private const int MaxEvents = 21;                     // one per header row plus the bottom border row

    private sealed record BoardEvent(DateTime Time, string? Text, int Gpio = -1, PinValue Value = default);

    private readonly SimulatedGpioDriver _sim;
    private readonly KeyboardInput? _keys;
    private readonly TextWriter _out;
    private readonly object _gate = new();
    private readonly Queue<BoardEvent> _events = new();
    private bool _disposed;

    public ConsoleBoardDisplay(SimulatedGpioDriver sim, KeyboardInput? keys)
    {
        _sim = sim;
        _keys = keys;
        _out = Console.Out;
        _sim.PinChanged += OnPinChanged;
        _sim.StateChanged += Render;
        Console.CancelKeyPress += OnCancel;               // don't leave the cursor hidden on Ctrl+C
        Console.SetOut(new LineCaptureWriter(OnAppLine));  // app's Console.WriteLine goes to the events pane
        _out.Write(Ansi.HideCursor + Ansi.ClearScreen);
        Render();
    }

    private void OnAppLine(string line)
    {
        AddEvent(new BoardEvent(DateTime.Now, line));
        Render();
    }

    private void OnPinChanged(int gpio, PinValue value) => AddEvent(new BoardEvent(DateTime.Now, null, gpio, value));

    private void AddEvent(BoardEvent e)
    {
        lock (_gate)
        {
            _events.Enqueue(e);
            while (_events.Count > MaxEvents) _events.Dequeue();
        }
    }

    private void Render()
    {
        lock (_gate)
        {
            if (_disposed) return;
            var pins = _sim.Snapshot();

            // Right-hand column: title on the top border row, then one event per row.
            // Lines are cut to the terminal width, because a wrapped line would push the drawing down.
            int eventWidth = TerminalWidth() - HeaderWidth - Gap.Length - 1;
            bool showEvents = eventWidth >= MinEventWidth;
            var right = new string[PiHeader.Pins.Count / 2 + 2];
            if (showEvents)
            {
                right[0] = Ansi.Paint("Recent events", Ansi.White, bold: true);
                int i = 1;
                foreach (var e in _events) right[i++] = FormatEvent(e, eventWidth);
            }
            string Right(int row) => showEvents ? Gap + (right[row] ?? "") : "";

            var sb = new StringBuilder(Ansi.Home);
            void Line(string s = "") => sb.Append(s).Append(Ansi.ClearToLineEnd).Append('\n');

            Line("  " + Ansi.Paint("Raspberry Pi 40-pin header", Ansi.White, bold: true) + Ansi.Paint("  (simulated)", Ansi.Gray));
            Line();
            const string pad = "                  ";   // width of one side column
            var fill = new string(' ', HeaderWidth - pad.Length - "┌─────┐".Length);
            Line(pad + Ansi.Paint("┌─────┐", Ansi.Silver) + fill + Right(0));
            for (int i = 0; i < PiHeader.Pins.Count; i += 2)
            {
                var l = PiHeader.Pins[i];
                var r = PiHeader.Pins[i + 1];
                var bar = Ansi.Paint("│", Ansi.Silver);
                Line("  " + Side(l, pins, left: true) + " " + bar + " " + Dot(l, pins) + " " + Dot(r, pins) + " " + bar + " " +
                     Side(r, pins, left: false) + Right(i / 2 + 1));
            }
            Line(pad + Ansi.Paint("└─────┘", Ansi.Silver) + fill + Right(right.Length - 1));
            Line();
            Line("  " + Ansi.Paint("●", Ansi.Green) + " HIGH   " + Ansi.Paint("●", Ansi.Gray) + " LOW   " +
                 Ansi.Paint("○", Ansi.DarkGray) + " unused   " + Ansi.Paint("■", Ansi.Yellow) + " 3V3   " +
                 Ansi.Paint("■", Ansi.Red) + " 5V   " + Ansi.Paint("■", Ansi.Silver) + " GND");
            if (_keys is not null) Line("  " + EventFormat.Keys(_keys));
            if (!showEvents)
                Line("  " + Ansi.Paint($"(widen the terminal to {HeaderWidth + Gap.Length + MinEventWidth + 1} columns to see events)", Ansi.Gray));
            sb.Append(Ansi.ClearBelow);
            _out.Write(sb.ToString());
            _out.Flush();
        }
    }

    // Compact event line for the side column, e.g. "20:25:30.0 GPIO24 (18) ▲ HIGH".
    private static string FormatEvent(BoardEvent e, int width)
    {
        var time = Ansi.Paint(e.Time.ToString("HH:mm:ss.f"), Ansi.DarkGray);
        if (e.Text is not null)
            return $"{time} {Ansi.Paint("» " + Ellipsize(e.Text, width - 13), Ansi.Cyan)}";

        var phys = PiHeader.PhysicalPinOf(e.Gpio) is int p ? $"({p})" : "";
        var state = e.Value == PinValue.High
            ? Ansi.Paint("▲ HIGH", Ansi.Green, bold: true)
            : Ansi.Paint("▼ LOW", Ansi.Gray);
        return $"{time} {Ansi.Paint($"GPIO{e.Gpio}".PadRight(6), Ansi.White)} {Ansi.Paint(phys.PadRight(4), Ansi.Gray)} {state}";
    }

    private static string Ellipsize(string s, int max) =>
        max <= 1 ? "" : s.Length <= max ? s : s[..(max - 1)] + "…";

    private static int TerminalWidth()
    {
        try { return Console.WindowWidth > 0 ? Console.WindowWidth : 120; }
        catch (IOException) { return 120; }               // no terminal (output redirected)
    }

    // "OUT   GPIO24 18" on the left, mirrored on the right.
    private static string Side(HeaderPin p, IReadOnlyDictionary<int, (PinMode Mode, PinValue Level)> pins, bool left)
    {
        bool open = p.Kind == HeaderPinKind.Gpio && pins.ContainsKey(p.Gpio);
        bool high = open && pins[p.Gpio].Level == PinValue.High;
        var mode = open ? ModeText(pins[p.Gpio].Mode) : "";

        int labelColor = p.Kind switch
        {
            HeaderPinKind.Power3V3 => Ansi.Yellow,
            HeaderPinKind.Power5V => Ansi.Red,
            HeaderPinKind.Ground => Ansi.DarkGray,
            _ => high ? Ansi.Green : open ? Ansi.White : Ansi.Gray,
        };

        var modeS = Ansi.Paint(left ? mode.PadRight(4) : mode.PadLeft(4), Ansi.Cyan);
        var label = Ansi.Paint(left ? p.Label.PadLeft(7) : p.Label.PadRight(7), labelColor, bold: high);
        var phys = Ansi.Paint(left ? p.Physical.ToString().PadLeft(2) : p.Physical.ToString().PadRight(2), Ansi.DarkGray);
        return left ? $"{modeS} {label} {phys}" : $"{phys} {label} {modeS}";
    }

    private static string Dot(HeaderPin p, IReadOnlyDictionary<int, (PinMode Mode, PinValue Level)> pins) => p.Kind switch
    {
        HeaderPinKind.Power3V3 => Ansi.Paint("■", Ansi.Yellow),
        HeaderPinKind.Power5V => Ansi.Paint("■", Ansi.Red),
        HeaderPinKind.Ground => Ansi.Paint("■", Ansi.Silver),
        _ when !pins.ContainsKey(p.Gpio) => Ansi.Paint("○", Ansi.DarkGray),
        _ when pins[p.Gpio].Level == PinValue.High => Ansi.Paint("●", Ansi.Green, bold: true),
        _ => Ansi.Paint("●", Ansi.Gray),
    };

    private static string ModeText(PinMode mode) => mode switch
    {
        PinMode.Output => "OUT",
        PinMode.InputPullUp => "IN↑",
        PinMode.InputPullDown => "IN↓",
        _ => "IN",
    };

    private void OnCancel(object? sender, ConsoleCancelEventArgs e) => _out.Write(Ansi.ShowCursor);

    public void Dispose()
    {
        Render();                                         // leave the final state on screen
        lock (_gate) _disposed = true;
        _sim.PinChanged -= OnPinChanged;
        _sim.StateChanged -= Render;
        Console.CancelKeyPress -= OnCancel;
        Console.SetOut(_out);
        _out.Write(Ansi.ShowCursor);
    }
}
