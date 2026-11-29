using System.Device.Gpio;

namespace RaspberryPi.GpioSim.Tests;

public class SimulatedGpioDriverTests
{
    private readonly SimulatedGpioDriver _sim = new();
    private readonly GpioController _gpio;

    public SimulatedGpioDriverTests() => _gpio = new GpioController(_sim);

    [Fact]
    public void Write_sets_output_level_and_records_history()
    {
        _gpio.OpenPin(24, PinMode.Output);
        _gpio.Write(24, PinValue.High);
        _gpio.Write(24, PinValue.Low);

        Assert.Equal(PinValue.Low, _sim.GetLevel(24));
        Assert.Equal([PinValue.High, PinValue.Low], _sim.History.Where(h => h.Pin == 24).Select(h => h.Value));
    }

    [Fact]
    public void Writing_the_same_value_twice_records_one_change()
    {
        _gpio.OpenPin(24, PinMode.Output);
        _gpio.Write(24, PinValue.High);
        _gpio.Write(24, PinValue.High);

        Assert.Single(_sim.History);
    }

    [Fact]
    public void Write_to_an_input_pin_is_ignored_like_on_real_hardware()
    {
        // GpioController itself drops writes to input pins; they never reach the driver.
        _gpio.OpenPin(17, PinMode.Input);
        _gpio.Write(17, PinValue.High);

        Assert.Equal(PinValue.Low, _gpio.Read(17));
        Assert.Empty(_sim.History);
    }

    [Fact]
    public void Pull_up_input_reads_high_until_driven_low_and_returns_when_released()
    {
        _gpio.OpenPin(17, PinMode.InputPullUp);
        Assert.Equal(PinValue.High, _gpio.Read(17));

        _sim.DriveInput(17, PinValue.Low);
        Assert.Equal(PinValue.Low, _gpio.Read(17));

        _sim.DriveInput(17, null);
        Assert.Equal(PinValue.High, _gpio.Read(17));
    }

    [Theory]
    [InlineData(PinMode.InputPullUp, 0)]      // button to GND: pressed = Low
    [InlineData(PinMode.InputPullDown, 1)]    // button to 3V3: pressed = High
    public void PressedLevel_matches_the_pull_resistor(PinMode mode, int expected)
    {
        _gpio.OpenPin(17, mode);
        Assert.Equal((PinValue)expected, _sim.PressedLevel(17));
    }

    [Fact]
    public void Callback_fires_only_for_the_registered_edge()
    {
        _gpio.OpenPin(17, PinMode.InputPullUp);
        var edges = new List<PinEventTypes>();
        _gpio.RegisterCallbackForPinValueChangedEvent(17, PinEventTypes.Falling, (_, e) => edges.Add(e.ChangeType));

        _sim.DriveInput(17, PinValue.Low);     // falling
        _sim.DriveInput(17, null);             // rising: not registered

        Assert.Equal([PinEventTypes.Falling], edges);
    }

    [Fact]
    public void Unregistered_callback_no_longer_fires()
    {
        _gpio.OpenPin(17, PinMode.InputPullUp);
        int calls = 0;
        PinChangeEventHandler handler = (_, _) => calls++;
        _gpio.RegisterCallbackForPinValueChangedEvent(17, PinEventTypes.Falling, handler);
        _gpio.UnregisterCallbackForPinValueChangedEvent(17, handler);

        _sim.DriveInput(17, PinValue.Low);

        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task WaitForEvent_returns_when_input_is_driven_from_another_thread()
    {
        _gpio.OpenPin(17, PinMode.InputPullUp);
        var press = Task.Run(async () => { await Task.Delay(100); _sim.DriveInput(17, PinValue.Low); });

        var result = _gpio.WaitForEvent(17, PinEventTypes.Falling, TimeSpan.FromSeconds(5));
        await press;

        Assert.False(result.TimedOut);
        Assert.Equal(PinEventTypes.Falling, result.EventTypes);
    }

    [Fact]
    public void WaitForEvent_times_out_when_nothing_happens()
    {
        _gpio.OpenPin(17, PinMode.InputPullUp);
        var result = _gpio.WaitForEvent(17, PinEventTypes.Falling, TimeSpan.FromMilliseconds(100));
        Assert.True(result.TimedOut);
    }

    [Fact]
    public void Snapshot_lists_open_pins_with_mode_and_level()
    {
        _gpio.OpenPin(24, PinMode.Output);
        _gpio.Write(24, PinValue.High);
        _gpio.OpenPin(17, PinMode.InputPullUp);

        var snap = _sim.Snapshot();

        Assert.Equal((PinMode.Output, PinValue.High), snap[24]);
        Assert.Equal((PinMode.InputPullUp, PinValue.High), snap[17]);
        Assert.Equal(2, snap.Count);
    }

    [Fact]
    public void Opening_a_pin_outside_the_header_range_throws()
    {
        Assert.ThrowsAny<ArgumentException>(() => _gpio.OpenPin(40, PinMode.Output));
    }
}
