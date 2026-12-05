**This is provided as is. It's good enough for my needs right, and I don't plan to add to it as of now. If you are making use of this project, please let me know.** 

# RaspberryPi.GpioSim: a Raspberry Pi GPIO simulator for .NET

[![build](https://github.com/bryanjhogan/RaspberryPi-GPIO-Simulator/actions/workflows/build.yml/badge.svg)](https://github.com/bryanjhogan/RaspberryPi-GPIO-Simulator/actions/workflows/build.yml)

Write and test Raspberry Pi GPIO code on any machine (Windows, macOS or Linux) without a Pi.
The same app runs unchanged on a real Pi.

Your app uses the standard [`System.Device.Gpio`](https://www.nuget.org/packages/System.Device.Gpio)
`GpioController`. Off the Pi, the simulated driver sits behind it. You can watch
the pins change on a live drawing of the 40-pin header, press simulated buttons from the keyboard,
or play inputs from a script. On a Pi, the real driver is used automatically.

```
  Raspberry Pi 40-pin header  (simulated)

                  ┌─────┐                   Recent events
           3V3  1 │ ■ ■ │ 2  5V             16:46:07.7 » Waiting up to 30 s for the button…
         ...                                16:46:09.3 GPIO17 (11) ▼ LOW
  IN↑   GPIO17 11 │ ● ○ │ 12 GPIO18         16:46:09.3 » Button on GPIO 17 pressed
         ...                                16:46:09.3 GPIO24 (18) ▲ HIGH
           3V3 17 │ ■ ● │ 18 GPIO24   OUT
         ...
                  └─────┘

  ● HIGH   ● LOW   ○ unused   ■ 3V3   ■ 5V   ■ GND
  Keys:  [1] GPIO17
```

![GpioSim demo running in a terminal](https://raw.githubusercontent.com/bryanjhogan/RaspberryPi-GPIO-Simulator/main/gpio-sim.gif)

## Contents

- [Quick start](#quick-start)
- [Using RaspberryPi.GpioSim in your app](#using-raspberrypigpiosim-in-your-app)
- [How it works](#how-it-works)
- [Command-line options](#command-line-options)
- [Simulated inputs](#simulated-inputs)
- [Using the simulator in unit tests](#using-the-simulator-in-unit-tests)
- [Running on a real Raspberry Pi](#running-on-a-real-raspberry-pi)
- [Repository layout](#repository-layout)
- [Limitations](#limitations)
- [License](#license)

## Quick start

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```bash
git clone https://github.com/bryanjhogan/RaspberryPi-GPIO-Simulator.git
cd RaspberryPi-GPIO-Simulator
dotnet run --project samples/RaspberryPi.GpioSim.Demo
```

The demo app does four things:

1. Blinks GPIO 24.
2. Runs a light down GPIO 5, 6, 13, 19 and 26.
3. Waits up to 30 seconds for a button on GPIO 17. Press **`1`** to press the button.
4. Lights GPIO 24 for 2 seconds when the button is pressed.

Other ways to run it:

```bash
dotnet run --project samples/RaspberryPi.GpioSim.Demo -- --display log      # scrolling log instead of the board
cd samples/RaspberryPi.GpioSim.Demo && dotnet run -- --script scripts/press-button.txt   # a script presses the button
```

## Using the simulator in your app

Add the [RaspberryPi.GpioSim package](https://www.nuget.org/packages/RaspberryPi.GpioSim) to your app:

```bash
dotnet add package RaspberryPi.GpioSim
```

Then get your `GpioController` from `GpioHost`:

```csharp
using System.Device.Gpio;
using RaspberryPi.GpioSim;

using var hw = GpioHost.Create(args);   // real GPIO on a Pi, the simulator everywhere else
var gpio = hw.Controller;               // a normal System.Device.Gpio.GpioController

gpio.OpenPin(24, PinMode.Output);
gpio.Write(24, PinValue.High);
await Task.Delay(1000);
gpio.Write(24, PinValue.Low);
```

From that line on, your code is plain `GpioController` code with nothing simulator-specific.
Print messages with `Console.WriteLine` as usual; the simulator's displays capture them and show
them among the pin events.

Dispose the **host**, not the controller. The host owns the controller and, in simulator mode,
the display and inputs.

## How it works

### `GpioHost` chooses real or simulated

| Situation | Result |
|---|---|
| `--real` passed | real hardware: `new GpioController()` |
| `--simulate` passed | simulator |
| Neither flag, running on a Raspberry Pi | real hardware |
| Neither flag, anywhere else | simulator |

The Pi check reads `/proc/device-tree/model` and looks for "Raspberry Pi". It doesn't rely on
`/dev/gpiochip*` existing, because many ordinary Linux PCs have chipset GPIO controllers that show
up there too.

### `SimulatedGpioDriver` stands in for the hardware

`GpioController` sends every call to a `GpioDriver`. The simulator is a `GpioDriver` subclass that
keeps each pin's mode and level in memory. It supports:

- `Output`, `Input`, `InputPullUp` and `InputPullDown` modes. A pull-up input reads High until
  something drives it Low.
- `Read` and `Write`. As on real hardware, `GpioController` ignores a write to a pin that is set
  as an input.
- Value-changed callbacks (`RegisterCallbackForPinValueChangedEvent`) and `WaitForEvent`, which
  fire on rising and falling edges.

It also has an "outside world" API for displays, inputs and tests:

| Member | Purpose |
|---|---|
| `DriveInput(pin, value)` | drive an input High or Low; `null` releases it back to its pull-up or pull-down |
| `PressedLevel(pin)` | the level a button press produces: Low for a pull-up input, High otherwise |
| `GetLevel(pin)` | the current level of an open pin |
| `Snapshot()` | the mode and level of every open pin |
| `History` | every level change, with timestamps |
| `PinChanged`, `StateChanged` | events raised when anything changes |

### Displays

| `--display` | What you see |
|---|---|
| `board` (default in a terminal) | a live drawing of the 40-pin header, redrawn in place, with recent events in a column to its right |
| `log` (default when output is redirected to a file or pipe) | a scrolling, timestamped, coloured log |

The board needs a terminal at least 74 columns wide to show the events column, and about 26 lines
tall to avoid scrolling. Lines that are too long are cut off with `…` so they don't wrap.

Colour turns off automatically when output is redirected or the `NO_COLOR` environment variable is
set.

### Pin numbers

`System.Device.Gpio` uses **GPIO (BCM) numbers**, not physical pin numbers.
`gpio.OpenPin(24, ...)` means GPIO 24, which is **physical pin 18** on the header.
RaspberryPi.GpioSim works the same way. The board and the log show both numbers (`GPIO24 (18)`),
so you can see where to connect the wire. `PiHeader.PhysicalPinOf(gpio)` gives you the mapping in
code.

## Command-line options

| Option | Meaning |
|---|---|
| `--simulate` | force the simulator, even on a Pi |
| `--real` | force real hardware |
| `--display board\|log` | choose the simulator display |
| `--script <file>` | run a simulator input script |

`GpioHost` ignores options it doesn't recognise, so your app can have its own. With `dotnet run`,
put the options after `--`, for example `dotnet run -- --display log`.

## Simulated inputs

### Keyboard

Keys `1`–`9` are assigned to your app's open input pins in GPIO-number order. The board shows the
assignments (`[1] GPIO17`), and log mode prints them whenever they change. Each key press toggles
that button: the first press presses it, the next releases it.

### Scripts

`--script <file>` plays a list of inputs. One command per line, and `#` starts a comment:

```text
wait-open 17     # wait until the app opens GPIO 17
wait 1500        # pause 1500 ms
press 17         # press the button (Low for a pull-up input, High otherwise)
wait 300
release 17       # let go, back to the pull-up or pull-down
set 27 high      # drive a pin to an exact level (high or low)
```

`press` and `set` wait for the app to open the pin first. The whole script is checked before the
app starts, and a mistake is reported with its line number. The keyboard and a script can be used
at the same time.

## Using the simulator in unit tests

Reference `RaspberryPi.GpioSim` from your test project and use the driver directly:

```csharp
var sim = new SimulatedGpioDriver();
using var gpio = new GpioController(sim);

gpio.OpenPin(24, PinMode.Output);
gpio.Write(24, PinValue.High);
Assert.Equal(PinValue.High, sim.GetLevel(24));

gpio.OpenPin(17, PinMode.InputPullUp);
bool pressed = false;
gpio.RegisterCallbackForPinValueChangedEvent(17, PinEventTypes.Falling, (_, _) => pressed = true);
sim.DriveInput(17, sim.PressedLevel(17));      // press the button
Assert.True(pressed);
```

Scripts work in tests too:

```csharp
await SimScript.RunAsync(sim, SimScript.Parse(["press 17", "wait 100", "release 17"]));
```

See [`tests/RaspberryPi.GpioSim.Tests`](https://github.com/bryanjhogan/RaspberryPi-GPIO-Simulator/tree/main/tests/RaspberryPi.GpioSim.Tests) for more examples.

## Running on a real Raspberry Pi

### Option 1: leave the simulator in (simplest)

Nothing needs to change. On a Pi, `GpioHost` detects the hardware and uses the real driver, and the
simulator code is never used. Publish and copy the app:

```bash
# 64-bit Raspberry Pi OS; use linux-arm for 32-bit
dotnet publish samples/RaspberryPi.GpioSim.Demo -c Release -r linux-arm64 --self-contained -o publish
scp -r publish/ <user>@<your-pi>:~/gpio-app/
```

Then on the Pi run `~/gpio-app/RaspberryPi.GpioSim.Demo`. Add `--real` if you want it to fail loudly instead of
ever falling back to the simulator.

On the Pi:

- **libgpiod must be installed.** `System.Device.Gpio` 4.2.0 talks to the GPIO chip through
  libgpiod and looks for `libgpiod.so.3` (libgpiod v2) first. If you get a `DllNotFoundException`
  mentioning libgpiod, install it (`sudo apt install libgpiod3`, or `libgpiod2` on older releases)
  and check which version your OS provides.
- **Your user needs GPIO access.** That normally means membership in the `gpio` group, which the
  default user already has.

The only cost of this option is that `RaspberryPi.GpioSim.dll` is copied to the Pi along with your app.

### Option 2: remove the simulator from the build entirely

If you don't want any simulator code on the Pi, make two small changes to your app:

1. Replace the host with a plain controller, and remove `using RaspberryPi.GpioSim;`:

   ```csharp
   // using var hw = GpioHost.Create(args);
   // var gpio = hw.Controller;
   using var gpio = new GpioController();
   ```

2. In your `.csproj`, replace the `RaspberryPi.GpioSim` package reference with a direct reference to
   `System.Device.Gpio`:

   ```xml
   <PackageReference Include="System.Device.Gpio" Version="4.2.0" />
   ```

The rest of your code is plain `GpioController` code and builds unchanged.

## Repository layout

```
RaspberryPi-GPIO-Simulator/
├── RaspberryPi.GpioSim.slnx            solution
├── Directory.Build.props               settings shared by all projects (net10.0, nullable, …)
├── src/RaspberryPi.GpioSim/            the library
│   ├── GpioHost.cs                     chooses real hardware or the simulator and sets it up
│   ├── SimulatedGpioDriver.cs          the in-memory GPIO driver
│   ├── KeyboardInput.cs                keys 1–9 press and release simulated buttons
│   ├── SimScript.cs                    script runner for simulated inputs
│   └── Display/                        board and log displays, 40-pin header layout, colours
├── samples/RaspberryPi.GpioSim.Demo/   demo app
│   └── scripts/press-button.txt        example input script
├── tests/RaspberryPi.GpioSim.Tests/    xUnit tests
└── .github/workflows/build.yml         CI: build, test and pack on every push and pull request;
                                        publish to nuget.org on v* tags
```

Build and test everything:

```bash
dotnet build
dotnet test
```

## Limitations

The simulator models pin **logic** only:

- Timing is approximate (it follows `Task.Delay` and thread scheduling, not hardware timing).
- No PWM, I2C, SPI, UART or 1-Wire.
- No electrical behaviour (current, voltage levels, short circuits, switch bounce).
- A floating input (`PinMode.Input` with nothing driving it) reads Low, whereas real hardware may
  read either value at random.

## License

Released under the
[MIT License](https://github.com/bryanjhogan/RaspberryPi-GPIO-Simulator/blob/main/LICENSE).
You can copy, modify, use and distribute it for any purpose, as long as you keep the copyright and
license notice.
