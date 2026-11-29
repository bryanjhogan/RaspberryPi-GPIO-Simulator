namespace RaspberryPi.GpioSim.Tests;

public class PiHeaderTests
{
    [Fact]
    public void Header_has_40_pins_in_physical_order()
    {
        Assert.Equal(Enumerable.Range(1, 40), PiHeader.Pins.Select(p => p.Physical));
    }

    [Fact]
    public void Header_exposes_GPIO_0_to_27_exactly_once()
    {
        var gpios = PiHeader.Pins.Where(p => p.Kind == HeaderPinKind.Gpio).Select(p => p.Gpio).Order();
        Assert.Equal(Enumerable.Range(0, 28), gpios);
    }

    [Theory]
    [InlineData(24, 18)]
    [InlineData(17, 11)]
    [InlineData(2, 3)]
    [InlineData(21, 40)]
    public void PhysicalPinOf_maps_GPIO_to_header_pin(int gpio, int physical)
    {
        Assert.Equal(physical, PiHeader.PhysicalPinOf(gpio));
    }

    [Fact]
    public void PhysicalPinOf_returns_null_for_GPIO_not_on_the_header()
    {
        Assert.Null(PiHeader.PhysicalPinOf(40));
    }
}
