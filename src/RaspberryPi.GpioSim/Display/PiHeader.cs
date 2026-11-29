namespace RaspberryPi.GpioSim;

public enum HeaderPinKind { Gpio, Power3V3, Power5V, Ground }

public sealed record HeaderPin(int Physical, HeaderPinKind Kind, int Gpio = -1)
{
    public string Label => Kind switch
    {
        HeaderPinKind.Gpio => $"GPIO{Gpio}",
        HeaderPinKind.Power3V3 => "3V3",
        HeaderPinKind.Power5V => "5V",
        _ => "GND",
    };
}

/// <summary>The Raspberry Pi 40-pin header (Pi 2/3/4/5, Zero), physical pins 1..40.</summary>
public static class PiHeader
{
    private static HeaderPin G(int physical, int gpio) => new(physical, HeaderPinKind.Gpio, gpio);
    private static HeaderPin V3(int physical) => new(physical, HeaderPinKind.Power3V3);
    private static HeaderPin V5(int physical) => new(physical, HeaderPinKind.Power5V);
    private static HeaderPin Gnd(int physical) => new(physical, HeaderPinKind.Ground);

    /// <summary>Index 0 = physical pin 1. Odd pins are the left column, even pins the right.</summary>
    public static readonly IReadOnlyList<HeaderPin> Pins =
    [
        V3(1),      V5(2),
        G(3, 2),    V5(4),
        G(5, 3),    Gnd(6),
        G(7, 4),    G(8, 14),
        Gnd(9),     G(10, 15),
        G(11, 17),  G(12, 18),
        G(13, 27),  Gnd(14),
        G(15, 22),  G(16, 23),
        V3(17),     G(18, 24),
        G(19, 10),  Gnd(20),
        G(21, 9),   G(22, 25),
        G(23, 11),  G(24, 8),
        Gnd(25),    G(26, 7),
        G(27, 0),   G(28, 1),
        G(29, 5),   Gnd(30),
        G(31, 6),   G(32, 12),
        G(33, 13),  Gnd(34),
        G(35, 19),  G(36, 16),
        G(37, 26),  G(38, 20),
        Gnd(39),    G(40, 21),
    ];

    /// <summary>Physical header pin for a GPIO (BCM) number, or null if it isn't on the header.</summary>
    public static int? PhysicalPinOf(int gpio) =>
        Pins.FirstOrDefault(p => p.Kind == HeaderPinKind.Gpio && p.Gpio == gpio)?.Physical;
}
