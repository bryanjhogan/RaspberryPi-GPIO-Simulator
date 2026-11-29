using System.Device.Gpio;

namespace RaspberryPi.GpioSim.Tests;

public class SimScriptTests
{
    [Fact]
    public void Parse_skips_comments_and_blank_lines()
    {
        var commands = SimScript.Parse(["# comment", "", "wait 100   # pause", "press 17"]);

        Assert.Equal(2, commands.Count);
        Assert.Equal(("wait", 100), (commands[0].Verb, commands[0].Milliseconds));
        Assert.Equal(("press", 17, 4), (commands[1].Verb, commands[1].Gpio, commands[1].Line));
    }

    [Theory]
    [InlineData("push 17", "line 1: unknown command 'push'")]
    [InlineData("press", "'press' takes 1 argument(s)")]
    [InlineData("wait soon", "'soon' is not a valid number")]
    [InlineData("set 17 maybe", "'maybe' is not high or low")]
    public void Parse_reports_errors_with_the_line(string line, string expectedMessage)
    {
        var ex = Assert.Throws<FormatException>(() => SimScript.Parse([line]));
        Assert.Contains(expectedMessage, ex.Message);
    }

    [Fact]
    public async Task Press_waits_for_the_pin_to_open_then_drives_it()
    {
        var sim = new SimulatedGpioDriver();
        using var gpio = new GpioController(sim);
        var run = SimScript.RunAsync(sim, SimScript.Parse(["press 17"]));

        await Task.Delay(100);
        Assert.False(run.IsCompleted);                  // still waiting for GPIO 17 to be opened

        gpio.OpenPin(17, PinMode.InputPullUp);
        await run.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(PinValue.Low, gpio.Read(17));
    }

    [Fact]
    public async Task Set_and_release_drive_exact_levels()
    {
        var sim = new SimulatedGpioDriver();
        using var gpio = new GpioController(sim);
        gpio.OpenPin(27, PinMode.InputPullDown);

        await SimScript.RunAsync(sim, SimScript.Parse(["set 27 high"]));
        Assert.Equal(PinValue.High, gpio.Read(27));

        await SimScript.RunAsync(sim, SimScript.Parse(["release 27"]));
        Assert.Equal(PinValue.Low, gpio.Read(27));
    }
}
