using System;
using System.Diagnostics;
using System.IO;
using System.IO.Ports;
using System.Management;
using System.Net;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using GameReaderCommon;
using SimHub.Plugins;

namespace RaceRig.SimHub
{
    [PluginName("RaceRig Intro")]
    [PluginAuthor("seateadk")]
    [PluginDescription("Starts the RaceRig TFT, Halo, audio and WLED intro from the rig button.")]
    public sealed class RaceRigIntro : IPlugin, IDataPlugin, IWPFSettingsV2
    {
        private readonly ManualResetEvent stopping = new ManualResetEvent(false);
        private Thread worker;
        private volatile IntroSettings settings;
        private volatile string status = "Starter RaceRig";
        private volatile string audioStatus = "Venter på lyd";
        private volatile Version firmwareVersion;
        private readonly object flashLock = new object();
        private volatile FirmwareFlash pendingFlash;
        private volatile bool flashBusy;
        private volatile string connectedTftPort;
        private volatile string flashStatus = "Flashning er tilgængelig, når TFT-controlleren har meldt klar.";
        private Version expectedFirmware;
        private string flashBackup;
        private string flashPort;
        private Stopwatch flashVerification;
        private volatile IntroPhase phase = IntroPhase.Waiting;
        private IntroAudio audioPlayer;
        private readonly LiveTelemetry telemetry = new LiveTelemetry();
        private int pending;

        public PluginManager PluginManager { get; set; }
        public string LeftMenuTitle { get { return "RaceRig Intro"; } }
        public ImageSource PictureIcon { get { return null; } }
        internal IntroSettings Settings { get { return settings ?? new IntroSettings(); } }
        internal string Status { get { return status; } }
        internal string AudioStatus { get { return audioStatus; } }
        internal Version FirmwareVersion { get { return firmwareVersion; } }
        internal string TftPort { get { return connectedTftPort; } }
        internal string FlashStatus { get { return flashStatus; } }
        internal bool CanFlash
        {
            get { return !flashBusy && phase == IntroPhase.Ready && connectedTftPort != null && firmwareVersion != null; }
        }
        internal IntroPhase Phase { get { return phase; } }

        private static string AssetFolder
        {
            get { return Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location), "RaceRig.Intro"); }
        }

        public Control GetWPFSettingsControl(PluginManager pluginManager)
        {
            return new IntroMenu(this);
        }

        public void Init(PluginManager pluginManager)
        {
            PluginManager = pluginManager;
            settings = this.ReadCommonSettings<IntroSettings>("IntroSettings", LoadDefaults) ?? new IntroSettings();
            audioPlayer = new IntroAudio(Application.Current.Dispatcher, SetAudioStatus);
            audioPlayer.Prime(settings.Audio ? SoundPath(settings.SoundFile) : null);
            stopping.Reset();
            Interlocked.Exchange(ref pending, 0);
            worker = new Thread(Run) { IsBackground = true, Name = "RaceRig Intro" };
            worker.Start();
        }

        public void End(PluginManager pluginManager)
        {
            stopping.Set();
            if (worker != null) worker.Join(3500);
            if (audioPlayer != null) audioPlayer.Dispose();
        }

        public void DataUpdate(PluginManager pluginManager, ref GameData data)
        {
            telemetry.Capture(pluginManager, ref data);
        }

        private void Run()
        {
            string lastError = null;
            while (!stopping.WaitOne(0))
            {
                FirmwareFlash flash = pendingFlash;
                if (flash != null)
                {
                    pendingFlash = null;
                    RunFlash(flash);
                    continue;
                }
                CheckFlashDeadline();
                IntroSettings active = settings;
                firmwareVersion = null;
                connectedTftPort = null;
                SetStatus(IntroPhase.Waiting, "Søger efter TFT-controlleren");
                try
                {
                    string portName = active.Port.Equals("auto", StringComparison.OrdinalIgnoreCase)
                        ? DetectPort() : active.Port;
                    using (var port = new SerialPort(portName, 115200) { WriteTimeout = 250 })
                    {
                        port.Open();
                        SetStatus(IntroPhase.Waiting, "Venter på TFT-svar på " + portName);
                        var intro = new IntroController(port, audioPlayer, active, SetStatus);
                        intro.Run(stopping, () =>
                        {
                            CheckFlashDeadline();
                            return ReferenceEquals(active, settings) && pendingFlash == null;
                        }, TakeAction, telemetry.Read, version => ReportFirmware(portName, version));
                    }
                    lastError = null;
                }
                catch (Exception error)
                {
                    SetStatus(IntroPhase.Waiting, error.Message);
                    if (lastError != error.Message) Log(error.Message);
                    lastError = error.Message;
                }
                Interlocked.Exchange(ref pending, 0);
                // Apply settings immediately. Back off only when retrying the same configuration.
                if (pendingFlash == null && ReferenceEquals(active, settings)) stopping.WaitOne(2000);
            }
        }

        internal void ApplySettings(IntroSettings next)
        {
            if (flashBusy) throw new InvalidOperationException("Vent, til TFT-opdateringen er færdig.");
            next.Validate();
            this.SaveCommonSettings("IntroSettings", next);
            if (next.Matches(settings)) return;
            Interlocked.Exchange(ref pending, 0);
            settings = next;
            audioPlayer.Prime(next.Audio ? SoundPath(next.SoundFile) : null);
            SetStatus(IntroPhase.Waiting, "Forbinder med de nye indstillinger");
        }

        internal void PreviewSound(string selection) { audioPlayer.Play(SoundPath(selection)); }
        internal void StopSound() { audioPlayer.Stop(); }

        internal static string SoundPath(string selection)
        {
            if (!string.IsNullOrWhiteSpace(selection)) return selection;
            return null;
        }

        private void SetAudioStatus(string message) { audioStatus = message; }

        internal void Request(IntroAction action)
        {
            lock (flashLock)
                if (!flashBusy) Interlocked.Exchange(ref pending, (int)action);
        }

        private IntroAction TakeAction()
        {
            lock (flashLock)
                return flashBusy ? IntroAction.None : (IntroAction)Interlocked.Exchange(ref pending, 0);
        }

        internal void QueueFlash(FirmwareImage image, string esptool, string confirmedPort, Version confirmedVersion)
        {
            lock (flashLock)
            {
                if (!CanFlash || pending != 0 ||
                    !string.Equals(connectedTftPort, confirmedPort, StringComparison.OrdinalIgnoreCase) ||
                    !Equals(firmwareVersion, confirmedVersion))
                    throw new InvalidOperationException("TFT-forbindelsen har ændret sig. Vent på klar og åbn flashmenuen igen.");
                var flash = new FirmwareFlash(image, confirmedPort, esptool);
                flashBusy = true;
                flashStatus = "Frigiver " + flash.Port + "…";
                pendingFlash = flash;
            }
        }

        private void RunFlash(FirmwareFlash flash)
        {
            firmwareVersion = null;
            connectedTftPort = null;
            SetStatus(IntroPhase.Waiting, "TFT-firmware opdateres på " + flash.Port);
            try
            {
                flashBackup = flash.Run(message => flashStatus = message, () => stopping.WaitOne(0));
                flashPort = flash.Port;
                expectedFirmware = flash.Image.Version;
                flashVerification = Stopwatch.StartNew();
                flashStatus = "Flash verificeret. Venter på TFT'ens versionssvar…";
            }
            catch (Exception error)
            {
                flashStatus = "Flashning afbrudt. " + error.Message;
                flashBusy = false;
                Log(flashStatus);
            }
        }

        private void ReportFirmware(string portName, Version version)
        {
            connectedTftPort = portName;
            firmwareVersion = version;
            if (expectedFirmware == null || !string.Equals(portName, flashPort, StringComparison.OrdinalIgnoreCase)) return;
            string versionText = version.ToString(3);
            string result = version.Equals(expectedFirmware)
                ? "TFT " + versionText + " er bekræftet."
                : "TFT svarer " + versionText + ". Forventede " + expectedFirmware.ToString(3) + ".";
            FinishVerification(result);
        }

        private void CheckFlashDeadline()
        {
            if (flashVerification != null && flashVerification.Elapsed.TotalSeconds >= 20)
                FinishVerification("Flash verificeret af esptool. TFT'ens versionssvar udeblev.");
        }

        private void FinishVerification(string result)
        {
            flashStatus = result + " Backup: " + flashBackup;
            expectedFirmware = null;
            flashVerification = null;
            flashBusy = false;
            Log(flashStatus);
        }

        private void SetStatus(IntroPhase nextPhase, string message)
        {
            status = message;
            phase = nextPhase;
        }

        private static IntroSettings LoadDefaults()
        {
            var defaults = new IntroSettings();
            string path = Path.Combine(AssetFolder, "RaceRig.conf");
            if (!File.Exists(path)) return defaults;
            foreach (string line in File.ReadAllLines(path))
            {
                int split = line.IndexOf('=');
                if (split < 0) continue;
                string key = line.Substring(0, split).Trim();
                string value = line.Substring(split + 1).Trim();
                if (key == "port") defaults.Port = value;
                if (key == "wled") defaults.Wled = value;
            }
            return defaults;
        }

        private static string DetectPort()
        {
            string port = null;
            using (var search = new ManagementObjectSearcher("SELECT DeviceID, PNPDeviceID FROM Win32_SerialPort"))
            using (var devices = search.Get())
            {
                foreach (ManagementObject device in devices)
                {
                    using (device)
                    {
                        var id = device["PNPDeviceID"] as string;
                        if (id == null || id.IndexOf("VID_10C4&PID_EA60", StringComparison.OrdinalIgnoreCase) < 0)
                            continue;
                        if (port != null) throw new IOException("Flere CP2102-porte. Vælg den rigtige COM-port i RaceRig-menuen.");
                        port = device["DeviceID"] as string;
                    }
                }
            }
            if (port == null) throw new IOException("Venter på RaceRig ESP32’ens USB-port.");
            return port;
        }

        internal static void Log(string message)
        {
            global::SimHub.Logging.Current.Info("RaceRig Intro: " + message);
        }
    }

    internal sealed class IntroController
    {
        private enum Mode { Idle, Intro, Race }
        private static readonly string[] Cues = { "LOGO2", "PLAY", "PULSE", "TITLE", "CHECK", "READY", "GREEN", "RACE" };
        private static readonly int[] CueTimes = { 2000, 2600, 2700, 5100, 8000, 12000, 14000, 15700 };
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private readonly SerialPort port;
        private readonly IntroAudio audio;
        private readonly IntroSettings settings;
        private readonly string wled;
        private readonly Action<IntroPhase, string> report;
        private Mode mode;
        private bool liveFirmware;
        private bool liveShown;
        private bool packLogosReady;
        private long started;
        private int nextCue;

        internal IntroController(SerialPort port, IntroAudio audio, IntroSettings settings, Action<IntroPhase, string> report)
        {
            this.port = port;
            this.audio = audio;
            this.settings = settings;
            wled = settings.Lights ? settings.Wled.TrimEnd('/') + "/json/state" : null;
            this.report = report;
        }

        internal void Run(WaitHandle stopping, Func<bool> currentSettings, Func<IntroAction> takeAction,
            Func<string> readTelemetry, Action<Version> reportVersion)
        {
            bool connected = false;
            long nextPing = 0;
            long nextFrame = 0;
            long deadline = 8000;
            long firstReadyAt = 0;
            bool needsPack = IntroSettings.IsPackLogo(settings.FirstLogo) || IntroSettings.IsPackLogo(settings.SecondLogo);
            bool canStart = !needsPack;
            bool mediaFirmware = false;
            const int maxReplyLength = 192;
            var line = new StringBuilder(maxReplyLength);
            bool discard = false;
            try
            {
                while (!stopping.WaitOne(0) && currentSettings())
                {
                    long now = clock.ElapsedMilliseconds;
                    if (now >= nextPing)
                    {
                        Send("PING");
                        nextPing = now + 1000;
                    }
                    foreach (char ch in port.ReadExisting())
                    {
                        if (ch == '\r') continue;
                        if (ch != '\n')
                        {
                            if (line.Length == maxReplyLength) discard = true;
                            if (!discard) line.Append(ch);
                            continue;
                        }
                        string cue = discard ? "" : line.ToString();
                        line.Clear();
                        discard = false;
                        if (cue == "RACERIG READY")
                        {
                            if (!connected)
                            {
                                Send("IDLE");
                                Send("STATUS");
                                firstReadyAt = clock.ElapsedMilliseconds;
                                Report(canStart ? IntroPhase.Ready : IntroPhase.Waiting, canStart ? "RIG READY" : "Forbereder intropakke");
                            }
                            connected = true;
                            deadline = clock.ElapsedMilliseconds + 4000;
                        }
                        else if (cue == "RACERIG LIVE READY") liveFirmware = true;
                        else if (cue == "RACERIG MEDIA READY") mediaFirmware = true;
                        else if (cue.StartsWith("RACERIG TFT ", StringComparison.Ordinal))
                        {
                            const int start = 12;
                            int stop = cue.IndexOf(' ', start);
                            string token = stop < 0 ? cue.Substring(start) : cue.Substring(start, stop - start);
                            Version version;
                            if (UpdateCheck.TryVersion(token, out version)) reportVersion(version);
                        }
                        else if (connected && canStart && cue == "RACE START" && mode == Mode.Idle) Start();
                        else if (connected && cue == "RACE CANCEL") CancelButton();
                    }
                    if (connected && !canStart && (mediaFirmware || now - firstReadyAt >= 700))
                    {
                        string ready = "TFT 1.3 kræves til pakkelogoer";
                        if (mediaFirmware)
                        {
                            Report(IntroPhase.Waiting, "Sender pakkelogoer til TFT");
                            try
                            {
                                IntroPack.Load(settings.PackFolder).SendLogos(port, () => !stopping.WaitOne(0) && currentSettings());
                                packLogosReady = true;
                                ready = "RIG READY · Pakkelogoer indlæst";
                            }
                            catch (OperationCanceledException) { return; }
                            catch (Exception error)
                            {
                                ready = "Pakkelogoer kunne ikke indlæses: " + error.Message;
                                RaceRigIntro.Log(ready);
                            }
                            deadline = clock.ElapsedMilliseconds + 4000;
                        }
                        canStart = true;
                        Report(IntroPhase.Ready, ready);
                    }
                    if (clock.ElapsedMilliseconds >= deadline)
                        throw new IOException("TFT’en svarede ikke på " + port.PortName + ".");
                    if (connected && canStart) HandleAction(takeAction());
                    Tick();
                    if (mode == Mode.Race && liveFirmware && now >= nextFrame)
                    {
                        nextFrame = now + 100;
                        string frame = readTelemetry();
                        if (frame != null) Send(frame);
                        if ((frame != null) != liveShown)
                        {
                            liveShown = frame != null;
                            ReportRace();
                        }
                    }
                    stopping.WaitOne(5);
                }
            }
            finally
            {
                if (mode != Mode.Idle) audio.Stop();
                if (mode == Mode.Intro) ApplyPreset(200);
                if (connected)
                {
                    try { Send("IDLE"); }
                    catch (IOException) { }
                    catch (InvalidOperationException) { }
                    catch (TimeoutException) { }
                }
            }
        }

        private void Start()
        {
            audio.Stop();
            Send("INTRO");
            ShowLogo(settings.FirstLogo, "TITLE");
            mode = Mode.Intro;
            Report(IntroPhase.Playing, "Introen kører");
            nextCue = 0;
            long before = clock.ElapsedMilliseconds;
            ApplyPreset(208);
            started = (before + clock.ElapsedMilliseconds) / 2;
        }

        private void Tick()
        {
            if (mode != Mode.Intro) return;
            long elapsed = clock.ElapsedMilliseconds - started;
            while (nextCue < Cues.Length && elapsed >= CueTimes[nextCue])
            {
                string cue = Cues[nextCue++];
                if (cue == "PLAY")
                {
                    if (settings.Audio) audio.Play(RaceRigIntro.SoundPath(settings.SoundFile));
                }
                else if (cue == "LOGO2") ShowLogo(settings.SecondLogo, "READY");
                else Send(cue);
                if (cue == "RACE")
                {
                    mode = Mode.Race;
                    ReportRace();
                }
            }
        }

        private void CancelButton()
        {
            if (mode == Mode.Intro)
            {
                mode = Mode.Race;
                audio.Stop();
                Send("RACE");
                ApplyPreset(200);
                ReportRace();
            }
            else if (mode == Mode.Race)
            {
                Reset();
            }
        }

        private void HandleAction(IntroAction action)
        {
            if (action == IntroAction.Start && mode == Mode.Idle) Start();
            else if (action == IntroAction.Skip && mode == Mode.Intro) CancelButton();
            else if (action == IntroAction.Reset && mode != Mode.Idle) Reset();
        }

        private void Reset()
        {
            bool restoreLights = mode == Mode.Intro;
            audio.Stop();
            Send("IDLE");
            mode = Mode.Idle;
            liveShown = false;
            if (restoreLights) ApplyPreset(200);
            Report(IntroPhase.Ready, "RIG READY");
        }

        private void Report(IntroPhase phase, string text) { report(phase, text + " · " + port.PortName); }

        private void ReportRace()
        {
            Report(IntroPhase.Race, !liveFirmware ? "RACE MODE · TFT-firmware 1.2 kræves til live data" :
                liveShown ? "RACE MODE · Live telemetri" : "RACE MODE · Venter på køredata");
        }

        private void ShowLogo(string selected, string fallback)
        {
            if (selected == "NONE") return;
            if (IntroSettings.IsPackLogo(selected) && !packLogosReady) selected = fallback;
            Send(IntroSettings.IsLogo(selected) ? selected : fallback);
        }

        private void Send(string cue) { port.Write(cue + "\n"); }

        private void ApplyPreset(int preset)
        {
            if (wled == null) return;
            try
            {
                if (preset == 200) Post("{\"playlist\":{}}");
                Post(preset == 208 ? "{\"ps\":208,\"on\":true}" : "{\"ps\":200}");
            }
            catch (Exception error)
            {
                RaceRigIntro.Log("WLED preset " + preset + ": " + error.Message);
            }
        }

        private void Post(string json)
        {
            var req = (HttpWebRequest)WebRequest.Create(wled);
            req.Method = "POST";
            req.ContentType = "application/json";
            req.Timeout = req.ReadWriteTimeout = 1000;
            var data = Encoding.ASCII.GetBytes(json);
            req.ContentLength = data.Length;
            using (var upload = req.GetRequestStream()) upload.Write(data, 0, data.Length);
            using (var response = req.GetResponse())
            using (var reader = new StreamReader(response.GetResponseStream()))
            {
                var payload = new JavaScriptSerializer().DeserializeObject(reader.ReadToEnd()) as System.Collections.IDictionary;
                if (payload == null || !Equals(payload["success"], true))
                    throw new IOException("WLED did not acknowledge the command.");
            }
        }
    }

}
