using System;
using System.Diagnostics;
using System.IO;
using System.IO.Ports;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Win32;

namespace RaceRig.SimHub
{
    public sealed class IntroSettings
    {
        public string Port { get; set; }
        public string Wled { get; set; }
        public bool Audio { get; set; }
        public bool Lights { get; set; }
        public string FirstLogo { get; set; }
        public string SecondLogo { get; set; }
        public string SoundFile { get; set; }
        public string PackFolder { get; set; }
        public string PackName { get; set; }

        public IntroSettings()
        {
            Port = "auto";
            Wled = "";
            Audio = false;
            Lights = false;
            FirstLogo = "TITLE";
            SecondLogo = "READY";
            SoundFile = "";
        }

        internal void Validate()
        {
            if (!Regex.IsMatch(Port ?? "", @"\A(?:auto|COM[1-9][0-9]*)\z", RegexOptions.IgnoreCase))
                throw new ArgumentException("Vælg auto eller skriv en COM-port, fx COM4.");
            Uri address;
            if (Lights && (!Uri.TryCreate(Wled, UriKind.Absolute, out address) ||
                (address.Scheme != Uri.UriSchemeHttp && address.Scheme != Uri.UriSchemeHttps) ||
                address.AbsolutePath != "/" || address.Query.Length != 0 || address.Fragment.Length != 0 ||
                address.UserInfo.Length != 0))
                throw new ArgumentException("Skriv WLED-adressen som fx http://wled.local.");
            if (!IsLogo(FirstLogo) || !IsLogo(SecondLogo))
                throw new ArgumentException("Vælg et logo til hver plads i introen.");
            if (IsPackLogo(FirstLogo) || IsPackLogo(SecondLogo))
            {
                IntroPack pack = IntroPack.Load(PackFolder);
                if (pack == null || ((!pack.HasFirst) && (FirstLogo == "PACK1" || SecondLogo == "PACK1")) ||
                    ((!pack.HasSecond) && (FirstLogo == "PACK2" || SecondLogo == "PACK2")))
                    throw new ArgumentException("Importér en pakke, der indeholder det valgte logo.");
            }
            if (Audio) ValidateSound(SoundFile);
        }

        internal static bool IsLogo(string cue)
        {
            return cue == "READY" || cue == "TITLE" || cue == "NONE" || IsPackLogo(cue);
        }

        internal static bool IsPackLogo(string cue) { return cue == "PACK1" || cue == "PACK2"; }

        internal static void ValidateSound(string selection)
        {
            string path = RaceRigIntro.SoundPath(selection);
            string extension = Path.GetExtension(path);
            if (!Path.IsPathRooted(path) || !File.Exists(path) ||
                !(string.Equals(extension, ".mp3", StringComparison.OrdinalIgnoreCase) ||
                  string.Equals(extension, ".wav", StringComparison.OrdinalIgnoreCase)))
                throw new ArgumentException("Vælg en lokal MP3- eller WAV-fil.");
        }

        internal bool Matches(IntroSettings other)
        {
            return other != null && Port == other.Port && Wled == other.Wled && Audio == other.Audio &&
                Lights == other.Lights && FirstLogo == other.FirstLogo && SecondLogo == other.SecondLogo && SoundFile == other.SoundFile &&
                PackFolder == other.PackFolder && PackName == other.PackName;
        }
    }

    internal enum IntroPhase { Waiting, Ready, Playing, Race }
    internal enum IntroAction { None, Start, Skip, Reset }

    internal sealed class IntroMenu : UserControl
    {
        private readonly RaceRigIntro plugin;
        private readonly ComboBox port = new ComboBox { IsEditable = true };
        private readonly TextBox wled = new TextBox();
        private readonly CheckBox audio = new CheckBox { Content = "Afspil introlyd" };
        private readonly CheckBox lights = new CheckBox { Content = "Start introen på WLED" };
        private readonly TextBlock status = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 17 };
        private readonly TextBlock feedback = new TextBlock { TextWrapping = TextWrapping.Wrap };
        private readonly TextBlock audioStatus = new TextBlock { TextWrapping = TextWrapping.Wrap };
        private readonly TextBlock versions = new TextBlock { TextWrapping = TextWrapping.Wrap };
        private readonly TextBlock updateStatus = new TextBlock { TextWrapping = TextWrapping.Wrap };
        private readonly TextBlock flashStatus = new TextBlock { TextWrapping = TextWrapping.Wrap };
        private readonly TextBlock packStatus = new TextBlock { TextWrapping = TextWrapping.Wrap };
        private readonly Button importPack;
        private readonly Button checkUpdates;
        private readonly Button flashFirmware;
        private readonly Button updateFirmware;
        private readonly Button openRelease;
        private UpdateCheck.Release latestRelease;
        private bool checkedOnOpen;
        private bool choosingFirmware;
        private string firmwareWork;
        private string esptoolPath;
        private string flashSelectionError;
        private readonly TextBlock soundName = new TextBlock { TextWrapping = TextWrapping.Wrap };
        private readonly ComboBox firstLogo;
        private readonly ComboBox secondLogo;
        private readonly Button testAudio;
        private string soundFile;
        private string packFolder;
        private string packName;
        private readonly Button start;
        private readonly Button skip;
        private readonly Button reset;
        private readonly DispatcherTimer timer;

        internal IntroMenu(RaceRigIntro plugin)
        {
            this.plugin = plugin;
            var settings = plugin.Settings;
            port.Text = settings.Port;
            wled.Text = settings.Wled;
            firstLogo = LogoSelector(settings.FirstLogo, "TITLE");
            secondLogo = LogoSelector(settings.SecondLogo, "READY");
            soundFile = settings.SoundFile ?? "";
            packFolder = settings.PackFolder;
            packName = settings.PackName;
            audio.IsChecked = settings.Audio;
            lights.IsChecked = settings.Lights;
            wled.IsEnabled = settings.Lights;
            lights.Checked += delegate { wled.IsEnabled = true; };
            lights.Unchecked += delegate { wled.IsEnabled = false; };
            port.DropDownOpened += delegate { RefreshPorts(); };

            var panel = new StackPanel { Margin = new Thickness(24), MaxWidth = 540, HorizontalAlignment = HorizontalAlignment.Left };
            panel.Children.Add(new TextBlock { Text = "RaceRig Intro", FontSize = 24, Margin = new Thickness(0, 0, 0, 12) });
            panel.Children.Add(status);
            panel.Children.Add(versions);
            checkUpdates = MakeButton("Søg efter opdateringer", CheckUpdates);
            openRelease = MakeButton("Åbn plugin-udgivelse", OpenRelease);
            var updateControls = new WrapPanel();
            updateControls.Children.Add(checkUpdates);
            updateControls.Children.Add(openRelease);
            panel.Children.Add(updateControls);
            panel.Children.Add(updateStatus);
            updateFirmware = MakeButton("Hent og flash TFT-firmware", UpdateFirmware);
            flashFirmware = MakeButton("Flash TFT-firmware", FlashFirmware);
            var flashControls = new WrapPanel();
            flashControls.Children.Add(updateFirmware);
            flashControls.Children.Add(flashFirmware);
            panel.Children.Add(flashControls);
            panel.Children.Add(flashStatus);
            importPack = MakeButton("Importér intropakke", ImportPackage);
            importPack.HorizontalAlignment = HorizontalAlignment.Left;
            panel.Children.Add(importPack);
            panel.Children.Add(packStatus);
            ShowPackName();

            AddField(panel, "TFT COM-port", port);
            AddField(panel, "WLED-adresse", wled);
            lights.Margin = new Thickness(0, 8, 0, 12);
            panel.Children.Add(lights);
            AddField(panel, "Første intrologo", firstLogo);
            AddField(panel, "Andet intrologo", secondLogo);

            audio.Margin = new Thickness(0, 14, 0, 8);
            panel.Children.Add(audio);
            UpdateSoundName();
            panel.Children.Add(soundName);
            var soundControls = new WrapPanel();
            soundControls.Children.Add(MakeButton("Vælg lydfil", BrowseSound));
            soundControls.Children.Add(MakeButton("Ryd lydvalg", () => { soundFile = ""; UpdateSoundName(); }));
            testAudio = MakeButton("Test lyd", TestSound);
            soundControls.Children.Add(testAudio);
            soundControls.Children.Add(MakeButton("Stop lyd", plugin.StopSound));
            panel.Children.Add(soundControls);
            panel.Children.Add(audioStatus);

            var save = MakeButton("Gem indstillinger", Save);
            save.HorizontalAlignment = HorizontalAlignment.Left;
            panel.Children.Add(save);
            panel.Children.Add(feedback);

            var controls = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
            start = MakeButton("Start intro", () => plugin.Request(IntroAction.Start));
            skip = MakeButton("Spring intro over", () => plugin.Request(IntroAction.Skip));
            reset = MakeButton("Tilbage til klar", () => plugin.Request(IntroAction.Reset));
            controls.Children.Add(start);
            controls.Children.Add(skip);
            controls.Children.Add(reset);
            panel.Children.Add(controls);
            Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };

            timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            timer.Tick += delegate { RefreshStatus(); };
            Loaded += delegate
            {
                RefreshPorts();
                RefreshStatus();
                timer.Start();
                if (!checkedOnOpen)
                {
                    checkedOnOpen = true;
                    CheckUpdates();
                }
            };
            Unloaded += delegate { timer.Stop(); };
            RefreshStatus();
        }

        private void RefreshPorts()
        {
            string current = port.Text;
            string[] devices = SerialPort.GetPortNames();
            Array.Sort(devices, StringComparer.OrdinalIgnoreCase);
            port.Items.Clear();
            port.Items.Add("auto");
            foreach (string device in devices) port.Items.Add(device);
            port.Text = current;
        }

        private void RefreshStatus()
        {
            IntroPhase phase = plugin.Phase;
            status.Text = plugin.Status;
            audioStatus.Text = plugin.AudioStatus;
            Version firmware = plugin.FirmwareVersion;
            versions.Text = "Plugin " + UpdateCheck.Label(UpdateCheck.PluginVersion, UpdateCheck.PluginPreview) + " · TFT " +
                (firmware == null ? "venter på versionssvar" : firmware.ToString(3));
            flashFirmware.IsEnabled = plugin.CanFlash && !choosingFirmware;
            bool onlineFirmware = latestRelease != null && latestRelease.Firmware != null;
            updateFirmware.Visibility = onlineFirmware ? Visibility.Visible : Visibility.Collapsed;
            updateFirmware.IsEnabled = onlineFirmware && flashFirmware.IsEnabled && firmware != null &&
                UpdateCheck.IsNewer(latestRelease.Firmware, firmware);
            openRelease.Visibility = latestRelease != null && latestRelease.HasNewPlugin ? Visibility.Visible : Visibility.Collapsed;
            flashStatus.Text = choosingFirmware ? firmwareWork : flashSelectionError ?? plugin.FlashStatus;
            testAudio.IsEnabled = phase != IntroPhase.Playing;
            start.IsEnabled = phase == IntroPhase.Ready;
            skip.IsEnabled = phase == IntroPhase.Playing;
            reset.IsEnabled = phase == IntroPhase.Playing || phase == IntroPhase.Race;
        }

        private async void FlashFirmware()
        {
            var package = new OpenFileDialog { Filter = "RaceRig TFT-firmware (*.zip)|*.zip", CheckFileExists = true };
            if (package.ShowDialog() != true) return;
            string filename = package.FileName;
            await PrepareFlash(() => FirmwareImage.Open(filename), "Kontrollerer firmwarepakken…");
        }

        private async void UpdateFirmware()
        {
            var release = latestRelease;
            Version current = plugin.FirmwareVersion;
            if (release == null || release.Firmware == null || current == null ||
                !UpdateCheck.IsNewer(release.Firmware, current)) return;
            await PrepareFlash(() => UpdateCheck.DownloadFirmware(release), "Henter TFT-firmware " + release.Firmware.ToString(3) + " fra GitHub…");
        }

        private async Task PrepareFlash(Func<FirmwareImage> loadImage, string progress)
        {
            string connectedPort = plugin.TftPort;
            Version current = plugin.FirmwareVersion;
            if (!plugin.CanFlash || connectedPort == null || current == null || choosingFirmware) return;
            choosingFirmware = true;
            firmwareWork = progress;
            flashSelectionError = null;
            RefreshStatus();
            try
            {
                FirmwareImage image = await Task.Run(loadImage);
                if (!File.Exists(esptoolPath))
                {
                    var tool = new OpenFileDialog {
                        Title = "Vælg Espressifs esptool.exe fra den udpakkede Windows-udgivelse",
                        Filter = "Espressif esptool (esptool.exe)|esptool.exe", CheckFileExists = true
                    };
                    if (tool.ShowDialog() != true) return;
                    esptoolPath = tool.FileName;
                }
                var confirm = MessageBox.Show("Flash TFT på " + connectedPort + " med version " +
                    image.Version.ToString(3) + "? Den nuværende version er " + current.ToString(3) +
                    ".\n\nPluginet tager en backup først. Lad SimHub køre, og lad USB-kablet sidde i, til flashningen er færdig.",
                    "Flash RaceRig TFT", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
                if (confirm == MessageBoxResult.Yes) plugin.QueueFlash(image, esptoolPath, connectedPort, current);
            }
            catch (Exception error)
            {
                flashSelectionError = error.Message;
            }
            finally
            {
                choosingFirmware = false;
                RefreshStatus();
            }
        }

        private async void CheckUpdates()
        {
            if (!checkUpdates.IsEnabled) return;
            checkUpdates.IsEnabled = false;
            updateStatus.Text = "Søger på GitHub…";
            try
            {
                latestRelease = await Task.Run((Func<UpdateCheck.Release>)UpdateCheck.Latest);
                if (latestRelease == null)
                {
                    updateStatus.Text = "Der er ingen tilgængelige RaceRig-udgivelser.";
                    return;
                }
                updateStatus.Text = "På GitHub: Plugin " + UpdateCheck.Label(latestRelease.Plugin, latestRelease.Preview) +
                    (latestRelease.Firmware == null ? "" : " · TFT " + latestRelease.Firmware.ToString(3));
            }
            catch (Exception error) { updateStatus.Text = "Opdateringstjek fejlede: " + error.Message; }
            finally { checkUpdates.IsEnabled = true; RefreshStatus(); }
        }

        private void OpenRelease()
        {
            if (latestRelease == null) return;
            try { Process.Start(latestRelease.Url); }
            catch (Exception error) { updateStatus.Text = error.Message; }
        }

        private void Save()
        {
            try
            {
                plugin.ApplySettings(ReadSettings());
                feedback.Text = "Indstillinger gemt";
            }
            catch (Exception error)
            {
                feedback.Text = error.Message;
            }
        }

        private IntroSettings ReadSettings()
        {
            return new IntroSettings {
                Port = port.Text.Trim(), Wled = wled.Text.Trim(),
                Audio = audio.IsChecked == true, Lights = lights.IsChecked == true,
                FirstLogo = (string)firstLogo.SelectedValue, SecondLogo = (string)secondLogo.SelectedValue,
                SoundFile = soundFile, PackFolder = packFolder, PackName = packName
            };
        }

        private async void ImportPackage()
        {
            var dialog = new OpenFileDialog { Filter = "RaceRig intropakke (*.zip)|*.zip", CheckFileExists = true };
            if (dialog.ShowDialog() != true) return;
            importPack.IsEnabled = false;
            string filename = dialog.FileName;
            try
            {
                IntroPack pack = await Task.Run(() => IntroPack.Import(filename));
                IntroSettings next = ReadSettings();
                next.PackFolder = pack.Folder;
                next.PackName = pack.Name;
                next.FirstLogo = pack.HasFirst ? "PACK1" : "NONE";
                next.SecondLogo = pack.HasSecond ? "PACK2" : "NONE";
                next.SoundFile = pack.Sound ?? "";
                next.Audio = pack.Sound != null;
                plugin.ApplySettings(next);

                packFolder = next.PackFolder;
                packName = next.PackName;
                firstLogo.SelectedValue = next.FirstLogo;
                secondLogo.SelectedValue = next.SecondLogo;
                soundFile = next.SoundFile;
                audio.IsChecked = next.Audio;
                ShowPackName();
                UpdateSoundName();
                feedback.Text = "Pakken er importeret og gemt.";
            }
            catch (Exception error) { feedback.Text = error.Message; }
            finally { importPack.IsEnabled = true; }
        }

        private void ShowPackName() { packStatus.Text = string.IsNullOrEmpty(packName) ? "" : "Intropakke: " + packName; }

        private void BrowseSound()
        {
            var dialog = new OpenFileDialog { Filter = "Lydfiler (*.mp3;*.wav)|*.mp3;*.wav", CheckFileExists = true };
            if (dialog.ShowDialog() != true) return;
            soundFile = dialog.FileName;
            UpdateSoundName();
        }

        private void TestSound()
        {
            try
            {
                IntroSettings.ValidateSound(soundFile);
                plugin.PreviewSound(soundFile);
                feedback.Text = "";
            }
            catch (Exception error) { feedback.Text = error.Message; }
        }

        private void UpdateSoundName()
        {
            soundName.Text = soundFile.Length == 0 ? "Ingen lydfil valgt" : "Lydfil: " + Path.GetFileName(soundFile);
        }

        private static ComboBox LogoSelector(string value, string fallback)
        {
            var selector = new ComboBox { SelectedValuePath = "Tag" };
            selector.Items.Add(new ComboBoxItem { Content = "Klar til start", Tag = "READY" });
            selector.Items.Add(new ComboBoxItem { Content = "RaceRig-titel", Tag = "TITLE" });
            selector.Items.Add(new ComboBoxItem { Content = "Pakkelogo 1", Tag = "PACK1" });
            selector.Items.Add(new ComboBoxItem { Content = "Pakkelogo 2", Tag = "PACK2" });
            selector.Items.Add(new ComboBoxItem { Content = "Ingen", Tag = "NONE" });
            selector.SelectedValue = IntroSettings.IsLogo(value) ? value : fallback;
            return selector;
        }

        private static void AddField(Panel panel, string label, Control field)
        {
            panel.Children.Add(new Label { Content = label, Target = field, Margin = new Thickness(0, 8, 0, 0) });
            field.MinWidth = 280;
            field.HorizontalAlignment = HorizontalAlignment.Left;
            panel.Children.Add(field);
        }

        private static Button MakeButton(string label, Action click)
        {
            var button = new Button { Content = label, Margin = new Thickness(0, 8, 8, 4), Padding = new Thickness(12, 4, 12, 4) };
            button.Click += delegate { click(); };
            return button;
        }
    }
}
