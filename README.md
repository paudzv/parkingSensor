# Parktronikas UI

Parktronikas UI is a Windows desktop parking sensor system. It combines an Arduino Nano, an HC-SR04 ultrasonic distance sensor, LEDs, a buzzer, an HM-10 Bluetooth Low Energy module, and a .NET WPF application.

The Arduino measures distance and controls the physical LEDs and buzzer. The Windows application connects to the HM-10 over BLE, sends START/STOP commands, displays live distance data, shows the active parking zone, draws a real-time graph, and plays PC-side warning tones.

## System Overview

```text
HC-SR04 + LEDs + buzzer
        |
        v
Arduino Nano -- Serial 9600 -- HM-10 BLE -- Windows WPF application
```

The system does not use a COM port in the Windows application. The PC communicates directly with the HM-10 through BLE GATT.

## Features

- Automatic BLE search for HM-10 / HMSoft devices.
- START and STOP control from the Windows application.
- Live distance display in centimeters.
- Parking zone visualization: green, yellow, red, and critical.
- Real-time graph of the last 100 distance measurements.
- Physical Arduino LED and buzzer output.
- PC-side warning tone generation using NAudio.
- Volume slider for the PC warning sound.
- No Windows Bluetooth pairing required.

## Repository Contents

| File | Purpose |
| --- | --- |
| `ParktronikasUI.sln` | Visual Studio solution file. |
| `ParktronikasUI.csproj` | .NET 8 WPF project configuration. |
| `App.xaml`, `App.xaml.cs` | WPF application entry point. |
| `MainWindow.xaml` | Main desktop UI layout. |
| `MainWindow.xaml.cs` | BLE connection, command handling, data parsing, graph drawing, and sound logic. |
| `Arduino_Fixed.ino` | Arduino firmware for distance measurement, LEDs, buzzer, and serial BLE protocol. |
| `AssemblyInfo.cs` | WPF assembly-level configuration. |

Generated `bin` and `obj` folders may exist after building the project.

## Requirements

### Windows Application

- Windows 10 version 1809 or later, or Windows 11.
- Bluetooth adapter with Bluetooth Low Energy support.
- .NET 8 SDK.
- Visual Studio 2022 or the .NET CLI.

### Hardware

- Arduino Nano or compatible board.
- HC-SR04 ultrasonic distance sensor.
- HM-10 BLE module.
- Green, yellow, and red LEDs.
- Buzzer.
- Jumper wires, resistors for LEDs, and a suitable power source.

Important: this project is built for an HM-10 BLE module. A classic Bluetooth module such as HC-05 will not work with this WPF BLE implementation.

## Arduino Wiring

### HM-10 to Arduino Nano

| HM-10 | Arduino Nano |
| --- | --- |
| VCC | 5V |
| GND | GND |
| TXD | RX / D0 |
| RXD | TX / D1 |

### Sensor and Output Pins

| Component | Arduino Pin |
| --- | --- |
| HC-SR04 TRIG | D9 |
| HC-SR04 ECHO | D10 |
| Red LED | D2 |
| Yellow LED | D3 |
| Green LED | D4 |
| Buzzer | D6 |

If you change these pins, update the constants at the top of `Arduino_Fixed.ino`.

## Communication Protocol

The Arduino uses `Serial.begin(9600)`. The HM-10 bridges that serial data to BLE.

### BLE Details

| Item | Value |
| --- | --- |
| Protocol | Bluetooth Low Energy GATT |
| Service UUID | `0000FFE0-0000-1000-8000-00805F9B34FB` |
| Characteristic UUID | `0000FFE1-0000-1000-8000-00805F9B34FB` |
| Characteristic use | Write commands and receive notifications |

### PC to Arduino

```text
START\n
STOP\n
```

### Arduino to PC

```text
READY
OK_START
OK_STOP
distance:23.5
distance:24.1
```

The WPF application parses newline-terminated messages. Distance values use invariant decimal formatting.

## Parking Zones

| Distance | Zone | Arduino behavior | PC behavior |
| --- | --- | --- | --- |
| `> 50 cm` | Green | Green LED on, buzzer off | Green zone, no tone |
| `30-50 cm` | Yellow | Yellow LED on, buzzer off | Yellow zone, no tone |
| `25-30 cm` | Red | Red LED on, slow 1000 Hz beeps | Red zone, 1000 Hz tone |
| `20-25 cm` | Red | Red LED blinks, 1500 Hz beeps | Red zone, 1500 Hz tone |
| `15-20 cm` | Red | Red LED blinks, 2000 Hz beeps | Red zone, 2000 Hz tone |
| `10-15 cm` | Red | Red LED blinks, 2500 Hz beeps | Red zone, 2500 Hz tone |
| `0-10 cm` | Critical | Red LED on, continuous 3500 Hz tone | Critical zone, 3500 Hz tone |

The Arduino measures every 100 ms while the system is enabled.

## Build and Run

Restore dependencies:

```powershell
dotnet restore
```

Build the application:

```powershell
dotnet build
```

Run the application:

```powershell
dotnet run
```

You can also run the compiled executable after building:

```text
bin\Debug\net8.0-windows10.0.19041.0\ParktronikasUI.exe
```

## Usage

1. Upload `Arduino_Fixed.ino` to the Arduino.
2. Connect the HC-SR04, LEDs, buzzer, and HM-10.
3. Power the Arduino and HM-10.
4. Make sure Bluetooth is enabled on the Windows PC.
5. Do not pair the HM-10 in Windows Settings.
6. Start the WPF application.
7. Click START.
8. The app searches for a BLE device with `HM` or `HMSoft` in its name, connects to the FFE0 service, subscribes to FFE1 notifications, and sends `START`.
9. Watch the live distance, zone indicator, graph, and warning sound.
10. Click STOP to stop measuring and turn off the Arduino outputs.

## Testing

### Test Arduino First

Open the Arduino Serial Monitor at 9600 baud. After reset, the board should print:

```text
READY
```

Send this manually:

```text
START
```

Expected output:

```text
OK_START
distance:45.2
distance:44.8
```

Send this to stop:

```text
STOP
```

Expected output:

```text
OK_STOP
```

### Test the Windows Application

Run:

```powershell
dotnet run
```

Click START. A successful connection should show that the HM-10 was found, connected, and that the app is waiting for Arduino responses.

## Troubleshooting

### HM-10 Not Found

- Confirm that the HM-10 is powered.
- Confirm that Windows Bluetooth is enabled.
- Move the HM-10 closer to the PC.
- Restart the Arduino and try again.
- Check that the BLE device name contains `HM` or `HMSoft`.

### FFE0 Service Not Found

- Confirm that the module is an HM-10 BLE module, not an HC-05.
- Check the HM-10 firmware.
- Restart the Arduino and HM-10.

### Commands Send But No Distance Data Appears

- Open Arduino Serial Monitor at 9600 baud and verify `distance:XX.X` output.
- Check the HM-10 wiring: TXD must go to Arduino RX, and RXD must go to Arduino TX.
- Confirm that the Arduino receives `START` and responds with `OK_START`.
- Make sure the characteristic supports notification.

### No Physical LED or Buzzer Response

- Check the component pins against `Arduino_Fixed.ino`.
- Confirm that the system has received the `START` command.
- Verify HC-SR04 wiring and distance readings.
- Check LED resistor orientation and buzzer polarity.

## Possible Improvements

- Automatic reconnect if BLE connection drops.
- Manual device picker when multiple HM-10 devices are nearby.
- Configurable zone thresholds.
- Distance logging to a file.
- Calibration screen.
- Better handling for modules that require different HM-10 UUIDs.
