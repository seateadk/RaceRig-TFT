using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.IO.Ports;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace RaceRig.SimHub
{
    public sealed class PackManifest
    {
        public int Schema { get; set; }
        public string Name { get; set; }
        public PackLogo First { get; set; }
        public PackLogo Second { get; set; }
        public string Sound { get; set; }
    }

    public sealed class PackLogo
    {
        public string File { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
    }

    internal sealed class IntroPack
    {
        private const int LogoLimit = 120000;
        private const int SoundLimit = 16 * 1024 * 1024;
        private readonly PackManifest manifest;
        internal readonly string Folder;
        internal string Name { get { return manifest.Name; } }
        internal bool HasFirst { get { return manifest.First != null; } }
        internal bool HasSecond { get { return manifest.Second != null; } }
        internal string Sound { get { return string.IsNullOrEmpty(manifest.Sound) ? null : Path.Combine(Folder, manifest.Sound); } }

        private IntroPack(string folder, PackManifest manifest) { Folder = folder; this.manifest = manifest; }

        internal static IntroPack Import(string zip)
        {
            if (new FileInfo(zip).Length > SoundLimit + LogoLimit + 65536)
                throw new InvalidDataException("Intropakken er for stor.");
            string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "RaceRig", "IntroPacks", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(path);
            try
            {
                using (var archive = ZipFile.OpenRead(zip))
                {
                    SaveEntry(archive, "intro.json", path, 8192, false);
                    PackManifest content = ReadManifest(path);
                    if (content.First != null) SaveEntry(archive, content.First.File, path, Size(content.First), true);
                    if (content.Second != null && !string.Equals(content.Second.File, content.First == null ? null : content.First.File, StringComparison.OrdinalIgnoreCase))
                        SaveEntry(archive, content.Second.File, path, Size(content.Second), true);
                    if (!string.IsNullOrEmpty(content.Sound)) SaveEntry(archive, content.Sound, path, SoundLimit, false);
                    return Load(path);
                }
            }
            catch
            {
                Directory.Delete(path, true);
                throw;
            }
        }

        internal static IntroPack Load(string folder)
        {
            if (string.IsNullOrEmpty(folder)) return null;
            PackManifest content = ReadManifest(folder);
            var pack = new IntroPack(folder, content);
            if (pack.HasFirst) pack.CheckLogo(content.First);
            if (pack.HasSecond) pack.CheckLogo(content.Second);
            if (pack.Sound != null && (new FileInfo(pack.Sound).Length <= 0 || new FileInfo(pack.Sound).Length > SoundLimit))
                throw new InvalidDataException("Lydfilen i pakken har en ugyldig størrelse.");
            return pack;
        }

        private static PackManifest ReadManifest(string folder)
        {
            string path = Path.Combine(folder, "intro.json");
            if (new FileInfo(path).Length > 8192) throw new InvalidDataException("intro.json er for stor.");
            var content = new JavaScriptSerializer().Deserialize<PackManifest>(File.ReadAllText(path));
            if (content == null || content.Schema != 1 || string.IsNullOrWhiteSpace(content.Name) || content.Name.Length > 80)
                throw new InvalidDataException("Intropakken skal have et navn og bruge format 1.");
            if (Size(content.First) + Size(content.Second) > LogoLimit)
                throw new InvalidDataException("De to logoer må tilsammen højst fylde 120.000 bytes.");
            if (!string.IsNullOrEmpty(content.Sound) && !NameOnly(content.Sound, "mp3|wav"))
                throw new InvalidDataException("Lydfilen skal være en MP3- eller WAV-fil ved siden af intro.json.");
            if (content.First == null && content.Second == null && string.IsNullOrEmpty(content.Sound))
                throw new InvalidDataException("Pakken skal indeholde mindst ét logo eller en lydfil.");
            return content;
        }

        private static bool NameOnly(string path, string extensions)
        {
            return path != null && Regex.IsMatch(path, "\\A[A-Za-z0-9][A-Za-z0-9_.-]{0,80}\\.(?:" + extensions + ")\\z", RegexOptions.IgnoreCase);
        }

        private static int Size(PackLogo logo)
        {
            if (logo == null) return 0;
            if (!NameOnly(logo.File, "rgb565") || logo.Width < 1 || logo.Width > 320 || logo.Height < 1 || logo.Height > 240)
                throw new InvalidDataException("Angiv et RGB565-logo og dets dimensioner, højst 320 × 240.");
            return logo.Width * logo.Height * 2;
        }

        private void CheckLogo(PackLogo logo)
        {
            if (new FileInfo(Path.Combine(Folder, logo.File)).Length != Size(logo))
                throw new InvalidDataException("Logoets filstørrelse passer ikke med dimensionerne: " + logo.File);
        }

        private static void SaveEntry(ZipArchive zip, string name, string folder, int limit, bool exact)
        {
            ZipArchiveEntry entry = null;
            foreach (var candidate in zip.Entries)
            {
                if (!string.Equals(candidate.FullName, name, StringComparison.Ordinal)) continue;
                if (entry != null) throw new InvalidDataException("Filen findes flere gange i pakken: " + name);
                entry = candidate;
            }
            if (entry == null || entry.Length < 1 || entry.Length > limit || (exact && entry.Length != limit))
                throw new InvalidDataException("Filen mangler eller har en ugyldig størrelse: " + name);
            using (var source = entry.Open())
            using (var target = File.Create(Path.Combine(folder, name)))
            {
                var buffer = new byte[8192];
                int total = 0;
                int count;
                while ((count = source.Read(buffer, 0, buffer.Length)) != 0)
                {
                    total += count;
                    if (total > limit) throw new InvalidDataException("Filen overskrider størrelsesgrænsen: " + name);
                    target.Write(buffer, 0, count);
                }
                if (total != entry.Length) throw new InvalidDataException("Filen kunne ikke læses helt: " + name);
            }
        }

        internal void SendLogos(SerialPort port, Func<bool> running)
        {
            int previousTimeout = port.ReadTimeout;
            port.ReadTimeout = 400;
            var clock = Stopwatch.StartNew();
            long nextPing = 0;
            try
            {
                Exchange(port, "MEDIA CLEAR", "MEDIA OK 0", running);
                SendLogo(port, 1, manifest.First, clock, ref nextPing, running);
                SendLogo(port, 2, manifest.Second, clock, ref nextPing, running);
            }
            finally { port.ReadTimeout = previousTimeout; }
        }

        private void SendLogo(SerialPort port, int slot, PackLogo logo, Stopwatch clock, ref long nextPing, Func<bool> running)
        {
            if (logo == null) return;
            byte[] data = File.ReadAllBytes(Path.Combine(Folder, logo.File));
            if (data.Length != Size(logo)) throw new InvalidDataException("Logoet er ændret efter import.");
            Exchange(port, string.Format(CultureInfo.InvariantCulture, "MEDIA BEGIN {0} {1} {2} {3:X8}",
                slot, logo.Width, logo.Height, Checksum(data)), "MEDIA OK 0", running);
            for (int offset = 0; offset < data.Length;)
            {
                long now = clock.ElapsedMilliseconds;
                if (now >= nextPing)
                {
                    port.Write("PING\n");
                    nextPing = now + 750;
                }
                int size = Math.Min(216, data.Length - offset);
                string encoded = Convert.ToBase64String(data, offset, size);
                offset += size;
                Exchange(port, "MEDIA DATA " + encoded, "MEDIA OK " + offset, running);
            }
            Exchange(port, "MEDIA END", "MEDIA STORED " + slot, running);
        }

        private static void Exchange(SerialPort port, string message, string expected, Func<bool> running)
        {
            if (!running()) throw new OperationCanceledException();
            port.Write(message + "\n");
            Stopwatch wait = Stopwatch.StartNew();
            while (running() && wait.ElapsedMilliseconds < 1200)
            {
                string line;
                try { line = port.ReadLine().TrimEnd('\r'); }
                catch (TimeoutException) { continue; }
                if (line == expected) return;
                if (line == "MEDIA ERROR") throw new IOException("TFT'en afviste logoet eller kontrolsummen.");
            }
            if (!running()) throw new OperationCanceledException();
            throw new TimeoutException("TFT'en kvitterede ikke for logoet.");
        }

        internal static uint Checksum(byte[] bytes)
        {
            uint crc = 0xFFFFFFFFu;
            foreach (byte value in bytes)
            {
                crc ^= value;
                for (int bit = 0; bit < 8; ++bit) crc = (crc >> 1) ^ ((crc & 1) != 0 ? 0xEDB88320u : 0u);
            }
            return crc ^ 0xFFFFFFFFu;
        }
    }
}
