using System;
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
            if (Audio) ValidateSound(SoundFile);
        }

        internal static bool IsLogo(string cue)
        {
            return cue == "READY" || cue == "TITLE" || cue == "NONE";
        }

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
                Lights == other.Lights && FirstLogo == other.FirstLogo && SecondLogo == other.SecondLogo && SoundFile == other.SoundFile;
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
        private readonly Button checkUpdates;
        private readonly TextBlock soundName = new TextBlock { TextWrapping = TextWrapping.Wrap };
        private readonly ComboBox firstLogo;
        private readonly ComboBox secondLogo;
        private readonly Button testAudio;
        private string soundFile;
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
            checkUpdates.HorizontalAlignment = HorizontalAlignment.Left;
            panel.Children.Add(checkUpdates);
            panel.Children.Add(updateStatus);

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
            Loaded += delegate { RefreshPorts(); RefreshStatus(); timer.Start(); };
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
            versions.Text = "Plugin " + UpdateCheck.PluginVersion.ToString(3) + " · TFT " +
                (firmware == null ? "venter på versionssvar" : firmware.ToString(3));
            testAudio.IsEnabled = phase != IntroPhase.Playing;
            start.IsEnabled = phase == IntroPhase.Ready;
            skip.IsEnabled = phase == IntroPhase.Playing;
            reset.IsEnabled = phase == IntroPhase.Playing || phase == IntroPhase.Race;
        }

        private async void CheckUpdates()
        {
            checkUpdates.IsEnabled = false;
            updateStatus.Text = "Søger på GitHub…";
            try
            {
                Version latest = await Task.Run((Func<Version>)UpdateCheck.LatestStable);
                if (latest == null)
                {
                    updateStatus.Text = "Der er endnu ingen offentlig stabil udgivelse.";
                    return;
                }
                Version firmware = plugin.FirmwareVersion;
                bool pluginNew = UpdateCheck.IsNewer(latest, UpdateCheck.PluginVersion);
                bool firmwareNew = firmware != null && UpdateCheck.IsNewer(latest, firmware);
                string available = pluginNew && firmwareNew ? "Plugin og TFT kan opdateres." :
                    pluginNew ? "Pluginet kan opdateres." : firmwareNew ? "TFT kan opdateres." : "De rapporterede versioner er opdateret.";
                updateStatus.Text = "Seneste stabile: " + latest.ToString(3) + " · " + available;
            }
            catch (Exception error) { updateStatus.Text = "Opdateringstjek fejlede: " + error.Message; }
            finally { checkUpdates.IsEnabled = true; }
        }

        private void Save()
        {
            try
            {
                plugin.ApplySettings(new IntroSettings {
                    Port = port.Text.Trim(), Wled = wled.Text.Trim(),
                    Audio = audio.IsChecked == true, Lights = lights.IsChecked == true,
                    FirstLogo = (string)firstLogo.SelectedValue, SecondLogo = (string)secondLogo.SelectedValue,
                    SoundFile = soundFile
                });
                feedback.Text = "Indstillinger gemt";
            }
            catch (Exception error)
            {
                feedback.Text = error.Message;
            }
        }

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
