using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace RaceRig.SimHub
{
    public sealed class FirmwareManifest
    {
        public int Schema { get; set; }
        public string Board { get; set; }
        public string Version { get; set; }
        public string Sha256 { get; set; }
    }

    internal sealed class FirmwareImage
    {
        internal const int AppLimit = 0x140000;
        internal const int PackageLimit = AppLimit + 16384;
        internal readonly Version Version;
        internal readonly byte[] Bytes;

        private FirmwareImage(Version version, byte[] bytes) { Version = version; Bytes = bytes; }

        internal static FirmwareImage Open(string filename)
        {
            using (var file = File.OpenRead(filename)) return Open(file);
        }

        internal static FirmwareImage Open(Stream file)
        {
            if (file.Length > PackageLimit)
                throw new InvalidDataException("Firmwarepakken er for stor.");
            using (var zip = new ZipArchive(file, ZipArchiveMode.Read, true))
            {
                if (zip.Entries.Count != 2) throw new InvalidDataException("Vælg en RaceRig TFT-firmwarepakke.");
                byte[] json = Read(zip.GetEntry("firmware.json"), 4096);
                var manifest = new JavaScriptSerializer().Deserialize<FirmwareManifest>(Encoding.UTF8.GetString(json));
                Version version;
                if (manifest == null || manifest.Schema != 1 || manifest.Board != "racerig-tft-esp32dev-4m" ||
                    !UpdateCheck.TryVersion(manifest.Version, out version))
                    throw new InvalidDataException("Firmwarepakken passer ikke til RaceRig TFT ESP32 4 MB.");
                byte[] image = Read(zip.GetEntry("firmware.bin"), AppLimit);
                if (image.Length < 24 || image[0] != 0xE9 || image[12] != 0 || image[13] != 0 ||
                    !string.Equals(Hash(image, 0, image.Length), manifest.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Firmwarefilens ESP32-header eller SHA-256 passer ikke.");
                return new FirmwareImage(version, image);
            }
        }

        private static byte[] Read(ZipArchiveEntry entry, int limit)
        {
            if (entry == null || entry.Length < 1 || entry.Length > limit)
                throw new InvalidDataException("Firmwarepakken mangler firmware.json eller firmware.bin.");
            var data = new byte[(int)entry.Length];
            using (var input = entry.Open())
            {
                for (int offset = 0; offset < data.Length;)
                {
                    int count = input.Read(data, offset, data.Length - offset);
                    if (count < 1) throw new InvalidDataException("Firmwarepakken er afkortet.");
                    offset += count;
                }
                if (input.ReadByte() != -1) throw new InvalidDataException("Firmwarefilens størrelse er ugyldig.");
            }
            return data;
        }

        internal static string Hash(byte[] data, int offset, int count)
        {
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(data, offset, count)).Replace("-", "");
        }
    }

    internal sealed class FirmwareFlash
    {
        private const int FlashSize = 0x400000;
        private const string PartitionHash = "148b959cbff1c38aa8e1d5c0ba9d612c54997b945e56a63f41223eef650653a1";
        private const string BootSelectionHash = "f94c5d786a7a8fab06ac5d10e33bf37711a6697636dc037559ea19cc410a17f0";
        internal readonly FirmwareImage Image;
        internal readonly string Port;
        private readonly string esptool;

        internal FirmwareFlash(FirmwareImage image, string port, string esptool)
        {
            if (!Regex.IsMatch(port ?? "", @"\ACOM[1-9][0-9]*\z", RegexOptions.IgnoreCase))
                throw new InvalidOperationException("TFT'ens COM-port er ukendt.");
            if (!string.Equals(Path.GetFileName(esptool), "esptool.exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(esptool))
                throw new InvalidOperationException("Vælg Espressifs esptool.exe til Windows.");
            Image = image;
            Port = port;
            this.esptool = esptool;
        }

        internal string Run(Action<string> progress, Func<bool> stopping)
        {
            const string baseArgs = "--chip esp32";
            progress("Kontrollerer ESP32 og flashstørrelse…");
            string conn = baseArgs + " --port " + Port;
            string version = RunTool("version", 25000);
            var major = Regex.Match(version, @"esptool(?:\.py)?\s+v?(\d+)\.", RegexOptions.IgnoreCase);
            if (!major.Success || int.Parse(major.Groups[1].Value) < 5)
                throw new InvalidOperationException("Brug Espressifs esptool til Windows, version 5 eller nyere.");
            string identity = RunTool(conn + " flash-id", 25000);
            if (!Regex.IsMatch(identity, @"Detected flash size:\s*4\s*MB", RegexOptions.IgnoreCase))
                throw new InvalidOperationException("ESP32 rapporterede ikke 4 MB flash. Opdateringen blev stoppet.");
            if (stopping()) throw new OperationCanceledException();

            string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RaceRig", "FirmwareBackups");
            Directory.CreateDirectory(folder);
            string backup = Path.Combine(folder, DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".bin");
            string file = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".app.bin");
            try
            {
                progress("Tager 4 MB backup før flashning…");
                RunTool(conn + " --baud 460800 read-flash 0x0 0x400000 \"" + backup + "\"", 240000);
                if (new FileInfo(backup).Length != FlashSize)
                    throw new InvalidDataException("Backupfilen indeholder ikke 4 MB.");
                CheckLayout(File.ReadAllBytes(backup));
                if (stopping()) throw new OperationCanceledException();
                File.WriteAllBytes(file, Image.Bytes);

                progress("Flasher TFT " + Image.Version.ToString(3) + " på " + Port + "…");
                RunTool(conn + " --baud 460800 write-flash 0x10000 \"" + file + "\"", 120000);
                return backup;
            }
            catch (Exception error)
            {
                if (File.Exists(backup)) throw new IOException(error.Message + " Backup: " + backup, error);
                throw;
            }
            finally { if (File.Exists(file)) File.Delete(file); }
        }

        internal static void CheckLayout(byte[] backup)
        {
            if (backup.Length != FlashSize ||
                !string.Equals(FirmwareImage.Hash(backup, 0x8000, 0xC00), PartitionHash, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(FirmwareImage.Hash(backup, 0xE000, 0x2000), BootSelectionHash, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Backup eller flashlayout afviger fra det verificerede RaceRig-layout. ESP32'en er ikke overskrevet.");
        }

        private string RunTool(string arguments, int timeout)
        {
            var output = new StringBuilder();
            using (var process = new Process())
            {
                process.StartInfo = new ProcessStartInfo(esptool, arguments) {
                    UseShellExecute = false, CreateNoWindow = true,
                    RedirectStandardOutput = true, RedirectStandardError = true
                };
                DataReceivedEventHandler append = (sender, line) =>
                {
                    if (line.Data == null) return;
                    lock (output) output.AppendLine(line.Data);
                };
                process.OutputDataReceived += append;
                process.ErrorDataReceived += append;
                process.Start();
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();
                if (!process.WaitForExit(timeout))
                {
                    process.Kill();
                    process.WaitForExit();
                    throw new TimeoutException("Espressifs flashværktøj overskred tidsgrænsen.");
                }
                process.WaitForExit();
                string text = output.ToString();
                if (process.ExitCode != 0)
                    throw new IOException("esptool: " + text.Substring(Math.Max(0, text.Length - 600)).Trim());
                return text;
            }
        }
    }
}
