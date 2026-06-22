using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Shapes;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Devices.Enumeration;
using Windows.Storage.Streams;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace ParktronikasUI
{
    public partial class MainWindow : Window
    {
        private BluetoothLEDevice? _bleDevice;
        private GattCharacteristic? _characteristic;
        private bool _systemRunning = false;
        private string _buffer = "";

        private const int MaxPoints = 100;
        private readonly Queue<double> _history = new();

        // HM-10 BLE UUID'ai
        private static readonly Guid ServiceUuid = new("0000FFE0-0000-1000-8000-00805F9B34FB");
        private static readonly Guid CharUuid = new("0000FFE1-0000-1000-8000-00805F9B34FB");

        // Garso generavimas su NAudio
        private WaveOutEvent? _waveOut;
        private SignalGenerator? _signalGenerator;
        private double _currentDistance = -1;
        private double _volume = 0.5;
        private int _currentFrequency = 0;
        private bool _shouldBeep = false;

        public MainWindow()
        {
            InitializeComponent();
            Loaded += MainWindow_Loaded;
            Closing += MainWindow_Closing;
            SizeChanged += (_, __) => RedrawGraph();
            
            // Inicializuojame garso generatorių
            InitializeAudio();
        }

        private void InitializeAudio()
        {
            _signalGenerator = new SignalGenerator()
            {
                Gain = 0.0,
                Frequency = 1000,
                Type = SignalGeneratorType.Sin
            };

            _waveOut = new WaveOutEvent();
            _waveOut.Init(_signalGenerator);
            _waveOut.Play();
        }

        private void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            StatusText.Text = "Neprisijungta. Paspausk START, kad ieškotum HM-10.";
            UpdateZone(null);
        }

        private void MainWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
        {
            _waveOut?.Stop();
            _waveOut?.Dispose();
            DisconnectBLE();
        }

        // ---- BLE PRISIJUNGIMAS ----
        private async Task<bool> ConnectToBLEAsync()
        {
            try
            {
                StatusText.Text = "Ieškoma HM-10 Bluetooth įrenginio...";

                // Ieškome VISŲ BLE įrenginių (ir suporuotų, ir nesuporuotų)
                string selector = BluetoothLEDevice.GetDeviceSelector();
                var devices = await DeviceInformation.FindAllAsync(selector);

                StatusText.Text = $"Rasta {devices.Count} BLE įrenginių. Ieškoma HMSoft...";

                DeviceInformation? hmDevice = null;
                foreach (var device in devices)
                {
                    // Debug: rodyti visus rastus įrenginius
                    System.Diagnostics.Debug.WriteLine($"Rastas: {device.Name} (ID: {device.Id})");
                    
                    if (!string.IsNullOrEmpty(device.Name) && 
                        (device.Name.Contains("HM", StringComparison.OrdinalIgnoreCase) || 
                         device.Name.Contains("HMSoft", StringComparison.OrdinalIgnoreCase)))
                    {
                        hmDevice = device;
                        break;
                    }
                }

                if (hmDevice == null)
                {
                    StatusText.Text = $"HMSoft nerastas tarp {devices.Count} įrenginių. Patikrink, ar jis įjungtas.";
                    return false;
                }

                StatusText.Text = $"Rastas: {hmDevice.Name}. Jungiamasi...";

                _bleDevice = await BluetoothLEDevice.FromIdAsync(hmDevice.Id);
                if (_bleDevice == null)
                {
                    StatusText.Text = "Nepavyko prisijungti prie įrenginio.";
                    return false;
                }

                // Gauname GATT servisą
                var servicesResult = await _bleDevice.GetGattServicesForUuidAsync(ServiceUuid);
                if (servicesResult.Status != GattCommunicationStatus.Success || servicesResult.Services.Count == 0)
                {
                    StatusText.Text = "Nepavyko rasti FFE0 serviso.";
                    return false;
                }

                var service = servicesResult.Services[0];

                // Gauname charakteristiką
                var charsResult = await service.GetCharacteristicsForUuidAsync(CharUuid);
                if (charsResult.Status != GattCommunicationStatus.Success || charsResult.Characteristics.Count == 0)
                {
                    StatusText.Text = "Nepavyko rasti FFE1 charakteristikos.";
                    return false;
                }

                _characteristic = charsResult.Characteristics[0];

                // Patikriname charakteristikos savybes
                var props = _characteristic.CharacteristicProperties;
                System.Diagnostics.Debug.WriteLine($"Charakteristikos savybės: {props}");

                bool canWrite = props.HasFlag(GattCharacteristicProperties.Write) || 
                               props.HasFlag(GattCharacteristicProperties.WriteWithoutResponse);
                bool canNotify = props.HasFlag(GattCharacteristicProperties.Notify);

                if (!canWrite)
                {
                    StatusText.Text = "KLAIDA: Charakteristika nepalaiko rašymo!";
                    return false;
                }

                // Užsiprenumeruojame pranešimus (jei palaiko)
                if (canNotify)
                {
                    _characteristic.ValueChanged += Characteristic_ValueChanged;
                    var notifyResult = await _characteristic.WriteClientCharacteristicConfigurationDescriptorAsync(
                        GattClientCharacteristicConfigurationDescriptorValue.Notify);

                    if (notifyResult != GattCommunicationStatus.Success)
                    {
                        StatusText.Text = "Įspėjimas: Nepavyko įjungti pranešimų, bet bandysime siųsti komandas.";
                    }
                }

                StatusText.Text = "Prisijungta prie HM-10! Galima siųsti komandas.";
                return true;
            }
            catch (Exception ex)
            {
                StatusText.Text = $"Klaida jungiantis: {ex.Message}";
                return false;
            }
        }

        private void DisconnectBLE()
        {
            if (_characteristic != null)
            {
                _characteristic.ValueChanged -= Characteristic_ValueChanged;
                _characteristic = null;
            }

            _bleDevice?.Dispose();
            _bleDevice = null;
        }

        // ---- GAUNAMI DUOMENYS IŠ ARDUINO ----
        private void Characteristic_ValueChanged(GattCharacteristic sender, GattValueChangedEventArgs args)
        {
            try
            {
                var reader = DataReader.FromBuffer(args.CharacteristicValue);
                byte[] data = new byte[reader.UnconsumedBufferLength];
                reader.ReadBytes(data);

                string incoming = Encoding.UTF8.GetString(data);
                _buffer += incoming;

                // Apdorojame visas pilnas eilutes
                Dispatcher.Invoke(() =>
                {
                    while (_buffer.Contains('\n'))
                    {
                        int idx = _buffer.IndexOf('\n');
                        string line = _buffer[..idx].Trim();
                        _buffer = _buffer[(idx + 1)..];

                        if (!string.IsNullOrEmpty(line))
                        {
                            ProcessIncomingText(line);
                        }
                    }
                });
            }
            catch { }
        }

        private void ProcessIncomingText(string text)
        {
            text = text.Trim();

            if (text.StartsWith("distance:", StringComparison.OrdinalIgnoreCase))
            {
                string number = text["distance:".Length..].Trim();
                if (double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out double d))
                {
                    DistanceText.Text = $"{d:0.0} cm";
                    _currentDistance = d;
                    UpdateZone(d);
                    AddDistancePoint(d);
                    UpdateBeepSound(d);
                }
            }
            else if (text == "OK_START")
            {
                StatusText.Text = "Sistema įjungta (START).";
                _systemRunning = true;
                UpdateZone(null);
            }
            else if (text == "OK_STOP")
            {
                StatusText.Text = "Sistema sustabdyta (STOP).";
                _systemRunning = false;
                DistanceText.Text = "---";
                UpdateZone(null);
            }
            else if (text == "READY")
            {
                StatusText.Text = "Arduino pasiruošęs. Spausk START.";
            }
        }

        // ---- GARSO GENERAVIMAS SU NAUDIO (BE BLOKAVIMO!) ----
        private void UpdateBeepSound(double distance)
        {
            if (_signalGenerator == null || !_systemRunning || _volume <= 0)
            {
                _signalGenerator!.Gain = 0.0;
                _shouldBeep = false;
                return;
            }

            int frequency = 0;
            bool shouldBeep = false;

            // Nustatome dažnį pagal atstumą
            if (distance > 50 || distance <= 0)
            {
                // Žalia zona - tyliai
                shouldBeep = false;
            }
            else if (distance > 30)
            {
                // Geltona zona - tyliai
                shouldBeep = false;
            }
            else if (distance > 25)
            {
                // Raudona zona - 1000 Hz
                frequency = 1000;
                shouldBeep = true;
            }
            else if (distance > 20)
            {
                // Raudona zona - 1500 Hz
                frequency = 1500;
                shouldBeep = true;
            }
            else if (distance > 15)
            {
                // Raudona zona - 2000 Hz
                frequency = 2000;
                shouldBeep = true;
            }
            else if (distance > 10)
            {
                // Raudona zona - 2500 Hz
                frequency = 2500;
                shouldBeep = true;
            }
            else
            {
                // Kritinė zona - 3500 Hz
                frequency = 3500;
                shouldBeep = true;
            }

            // Atnaujiname garso generatorių IŠKART
            if (shouldBeep)
            {
                if (_currentFrequency != frequency)
                {
                    _signalGenerator.Frequency = frequency;
                    _currentFrequency = frequency;
                }
                _signalGenerator.Gain = _volume * 0.2; // 20% max volume
                _shouldBeep = true;
            }
            else
            {
                _signalGenerator.Gain = 0.0;
                _shouldBeep = false;
            }
        }

        private void VolumeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            _volume = e.NewValue / 100.0;
            
            // Patikriname, ar VolumeText jau inicializuotas
            if (VolumeText != null)
            {
                VolumeText.Text = $"{(int)e.NewValue}%";
            }

            // Atnaujiname garsumą iškart
            if (_signalGenerator != null && _shouldBeep)
            {
                _signalGenerator.Gain = _volume * 0.2;
            }
        }

        // ---- START / STOP mygtukai ----
        private async void StartButton_Click(object sender, RoutedEventArgs e)
        {
            if (_bleDevice == null || _characteristic == null)
            {
                bool connected = await ConnectToBLEAsync();
                if (!connected)
                {
                    MessageBox.Show("Nepavyko prisijungti prie HM-10. Patikrink, ar jis įjungtas ir arti.", 
                        "Klaida", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }
            }

            await SendCommandAsync("START\n");
            StatusText.Text = "Siunčiama START komanda...";
        }

        private async void StopButton_Click(object sender, RoutedEventArgs e)
        {
            if (_characteristic == null) return;

            await SendCommandAsync("STOP\n");
            StatusText.Text = "Siunčiama STOP komanda...";
        }

        private async Task SendCommandAsync(string cmd)
        {
            try
            {
                if (_characteristic == null)
                {
                    StatusText.Text = "Klaida: charakteristika neegzistuoja";
                    return;
                }

                var writer = new DataWriter();
                writer.WriteString(cmd);
                var buffer = writer.DetachBuffer();

                StatusText.Text = $"Siunčiama komanda: {cmd.Trim()}";

                // Naudojame WriteWithoutResponse, kad nebūtų timeout
                var result = await _characteristic.WriteValueAsync(buffer, GattWriteOption.WriteWithoutResponse);

                if (result == GattCommunicationStatus.Success)
                {
                    StatusText.Text = $"Komanda išsiųsta: {cmd.Trim()}. Laukiama atsakymo...";
                }
                else
                {
                    StatusText.Text = $"Nepavyko išsiųsti komandos: {result}";
                }
            }
            catch (Exception ex)
            {
                StatusText.Text = "Klaida siunčiant komandą: " + ex.Message;
                MessageBox.Show($"Klaida: {ex.Message}\n\nStack: {ex.StackTrace}", "BLE Klaida", 
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        // ---- ZONOS SPALVA PAGAL ATSTUMĄ (pagal Arduino logiką) ----
        private void UpdateZone(double? distanceCm)
        {
            string text;
            Brush color;

            if (!_systemRunning)
            {
                text = "Sistema išjungta";
                color = Brushes.Gray;
            }
            else if (!distanceCm.HasValue)
            {
                text = "Laukiama duomenų...";
                color = Brushes.LightGray;
            }
            else
            {
                double d = distanceCm.Value;

                if (d > 50)
                {
                    text = "ŽALIA zona (>50 cm)";
                    color = Brushes.LimeGreen;
                }
                else if (d > 30)
                {
                    text = "GELTONA zona (30–50 cm)";
                    color = Brushes.Yellow;
                }
                else if (d > 10)
                {
                    text = "RAUDONA zona (10–30 cm)";
                    color = Brushes.Red;
                }
                else if (d > 0)
                {
                    text = "KRITINĖ zona (≤10 cm)";
                    color = Brushes.DarkRed;
                }
                else
                {
                    text = "Klaida matavime";
                    color = Brushes.DarkGray;
                }
            }

            ZoneText.Text = text;
            ZoneBorder.Background = color;
        }

        // ---- GRAFIKAS ----
        private void AddDistancePoint(double d)
        {
            _history.Enqueue(d);
            while (_history.Count > MaxPoints)
                _history.Dequeue();

            RedrawGraph();
        }

        private void RedrawGraph()
        {
            double width = GraphCanvas.ActualWidth;
            double height = GraphCanvas.ActualHeight;
            if (width <= 0 || height <= 0)
                return;

            GraphCanvas.Children.Clear();

            const double maxDist = 100.0;
            const double leftMargin = 40; // Vieta skalei kairėje
            const double rightMargin = 10;
            const double topMargin = 10;
            const double bottomMargin = 10;

            double graphWidth = width - leftMargin - rightMargin;
            double graphHeight = height - topMargin - bottomMargin;

            // ---- Braižome Y ašies skalę (0-100 cm) ----
            for (int cm = 0; cm <= 100; cm += 10)
            {
                double y = topMargin + graphHeight - (cm / maxDist * graphHeight);

                // Horizontali linija
                Line gridLine = new()
                {
                    X1 = leftMargin,
                    Y1 = y,
                    X2 = leftMargin + graphWidth,
                    Y2 = y,
                    Stroke = Brushes.DarkGray,
                    StrokeThickness = 0.5,
                    Opacity = 0.3
                };
                GraphCanvas.Children.Add(gridLine);

                // Tekstas su centimetrais
                System.Windows.Controls.TextBlock label = new()
                {
                    Text = $"{cm}",
                    Foreground = Brushes.White,
                    FontSize = 10,
                    Width = 30,
                    TextAlignment = TextAlignment.Right
                };
                System.Windows.Controls.Canvas.SetLeft(label, 0);
                System.Windows.Controls.Canvas.SetTop(label, y - 7);
                GraphCanvas.Children.Add(label);
            }

            // ---- Braižome duomenų liniją ----
            if (_history.Count > 0)
            {
                Polyline poly = new()
                {
                    Stroke = Brushes.Cyan,
                    StrokeThickness = 2
                };

                var values = _history.ToArray();
                int n = values.Length;
                if (n < 2) n = 2;

                for (int i = 0; i < values.Length; i++)
                {
                    double x = leftMargin + graphWidth * i / (n - 1);
                    double d = values[i];
                    if (d < 0) d = 0;
                    if (d > maxDist) d = maxDist;
                    double y = topMargin + graphHeight - (d / maxDist * graphHeight);
                    poly.Points.Add(new Point(x, y));
                }

                GraphCanvas.Children.Add(poly);
            }

            // ---- "cm" užrašas viršuje ----
            System.Windows.Controls.TextBlock cmLabel = new()
            {
                Text = "cm",
                Foreground = Brushes.LightGray,
                FontSize = 11,
                FontWeight = FontWeights.Bold
            };
            System.Windows.Controls.Canvas.SetLeft(cmLabel, 5);
            System.Windows.Controls.Canvas.SetTop(cmLabel, 5);
            GraphCanvas.Children.Add(cmLabel);
        }
    }
}
