namespace RaspberryPi.GpioSim;

/// <summary>Minimal ANSI colour helpers. Colour is off when output is redirected or NO_COLOR is set.</summary>
public static class Ansi
{
    public static bool Enabled { get; set; } =
        !Console.IsOutputRedirected && Environment.GetEnvironmentVariable("NO_COLOR") is null;

    // 256-colour palette indexes
    public const int Green = 46, Gray = 240, DarkGray = 237, Yellow = 214, Red = 196,
                     Cyan = 81, White = 252, Silver = 245;

    public static string Paint(string text, int color, bool bold = false) =>
        Enabled ? $"\e[{(bold ? "1;" : "")}38;5;{color}m{text}\e[0m" : text;

    public const string Home = "\e[H", ClearScreen = "\e[2J", ClearToLineEnd = "\e[K",
                        ClearBelow = "\e[J", HideCursor = "\e[?25l", ShowCursor = "\e[?25h";
}
