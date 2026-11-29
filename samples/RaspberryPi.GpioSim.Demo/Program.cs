using System.Device.Gpio;
using RaspberryPi.GpioSim;

// Real GPIO on a Raspberry Pi, the simulator everywhere else.
// Override with --simulate or --real; simulator options: --display board|log, --script <file>.
using var hw = GpioHost.Create(args);
var gpio = hw.Controller;

const int LedPin = 24;
const int ButtonPin = 17;
int[] chasePins = [5, 6, 13, 19, 26];                 // physical pins 29, 31, 33, 35, 37
var step = TimeSpan.FromMilliseconds(400);

// 1. Blink GPIO 24
Console.WriteLine($"Blinking GPIO {LedPin} three times");
gpio.OpenPin(LedPin, PinMode.Output);
for (int i = 0; i < 3; i++)
{
    gpio.Write(LedPin, PinValue.High);
    await Task.Delay(step);
    gpio.Write(LedPin, PinValue.Low);
    await Task.Delay(step);
}

// 2. A light chasing down the left column
Console.WriteLine("LED chase on GPIO 5, 6, 13, 19, 26");
foreach (var pin in chasePins) gpio.OpenPin(pin, PinMode.Output);
for (int round = 0; round < 2; round++)
{
    foreach (var pin in chasePins)
    {
        gpio.Write(pin, PinValue.High);
        await Task.Delay(step / 2);
        gpio.Write(pin, PinValue.Low);
    }
}

// 3. Button on GPIO 17, wired to GND with the internal pull-up (pressed = Low)
gpio.OpenPin(ButtonPin, PinMode.InputPullUp);
gpio.RegisterCallbackForPinValueChangedEvent(ButtonPin, PinEventTypes.Falling,
    (_, e) => Console.WriteLine($"Button on GPIO {e.PinNumber} pressed"));

Console.WriteLine($"Waiting up to 30 s for the button on GPIO {ButtonPin}...");
var result = gpio.WaitForEvent(ButtonPin, PinEventTypes.Falling, TimeSpan.FromSeconds(30));
if (result.TimedOut)
{
    Console.WriteLine("No press, giving up.");
}
else
{
    Console.WriteLine($"Got it - lighting GPIO {LedPin} for 2 s");
    gpio.Write(LedPin, PinValue.High);
    await Task.Delay(TimeSpan.FromSeconds(2));
    gpio.Write(LedPin, PinValue.Low);
}

Console.WriteLine("Done.");
