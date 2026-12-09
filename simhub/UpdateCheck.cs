using System;
using System.IO;
using System.Net;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

[assembly: AssemblyVersion("1.3.2.0")]

namespace RaceRig.SimHub
{
    internal static class UpdateCheck
    {
        internal const string Repository = "seateadk/RaceRig-TFT";
        internal static readonly Version PluginVersion = typeof(UpdateCheck).Assembly.GetName().Version;
        internal const int PluginPreview = 1;
        private static readonly Regex ReleaseTag = new Regex(@"\Av(\d+\.\d+\.\d+)(?:-preview\.([1-9]\d*))?\z");
        private static readonly Regex FirmwareAsset = new Regex(@"\ARaceRig-TFT-(\d+\.\d+\.\d+)-firmware\.zip\z");

        public sealed class GitHubRelease
        {
            public string tag_name { get; set; }
            public bool draft { get; set; }
            public bool prerelease { get; set; }
            public GitHubAsset[] assets { get; set; }
        }

        public sealed class GitHubAsset
        {
            public string name { get; set; }
            public string digest { get; set; }
        }

        internal sealed class Release
        {
            internal string Tag;
            internal Version Plugin;
            internal int Preview;
            internal Version Firmware;
            internal GitHubAsset FirmwareFile;
            internal string Url { get { return "https://github.com/" + Repository + "/releases/tag/" + Tag; } }
            internal bool HasNewPlugin
            {
                get { return Compare(Plugin, Preview, PluginVersion, PluginPreview) > 0; }
            }
        }

        internal static Release Latest()
        {
            var request = CreateRequest("https://api.github.com/repos/" + Repository + "/releases?per_page=30");
            request.Accept = "application/vnd.github+json";
            request.CachePolicy = new System.Net.Cache.RequestCachePolicy(System.Net.Cache.RequestCacheLevel.Reload);
            using (var response = request.GetResponse())
            using (var reader = new StreamReader(response.GetResponseStream()))
            {
                return SelectLatest(new JavaScriptSerializer().Deserialize<GitHubRelease[]>(reader.ReadToEnd()));
            }
        }

        internal static Release SelectLatest(GitHubRelease[] releases)
        {
            Release latest = null;
            foreach (var item in releases ?? new GitHubRelease[0])
            {
                if (item == null || item.draft) continue;
                var match = ReleaseTag.Match(item.tag_name ?? "");
                Version version;
                int preview = 0;
                if (!match.Success || !TryVersion(match.Groups[1].Value, out version) ||
                    (match.Groups[2].Success && !int.TryParse(match.Groups[2].Value, out preview)) ||
                    item.prerelease != (preview != 0)) continue;
                if (latest != null && Compare(version, preview, latest.Plugin, latest.Preview) <= 0) continue;
                latest = new Release { Tag = item.tag_name, Plugin = version, Preview = preview };
                foreach (var asset in item.assets ?? new GitHubAsset[0])
                {
                    var firmwareMatch = FirmwareAsset.Match(asset == null ? "" : asset.name ?? "");
                    Version firmware;
                    if (firmwareMatch.Success && TryVersion(firmwareMatch.Groups[1].Value, out firmware) &&
                        (latest.Firmware == null || firmware > latest.Firmware))
                    {
                        latest.Firmware = firmware;
                        latest.FirmwareFile = asset;
                    }
                }
            }
            return latest;
        }

        internal static FirmwareImage DownloadFirmware(Release release)
        {
            var asset = release.FirmwareFile;
            string url = "https://github.com/" + Repository + "/releases/download/" + release.Tag + "/" + asset.name;
            var request = CreateRequest(url);
            using (var response = request.GetResponse())
            using (var input = response.GetResponseStream())
            using (var package = new MemoryStream())
            {
                if (response.ContentLength > FirmwareImage.PackageLimit)
                    throw new InvalidDataException("Firmwarepakken er for stor.");
                var buffer = new byte[8192];
                int count;
                while ((count = input.Read(buffer, 0, buffer.Length)) > 0)
                {
                    if (package.Length + count > FirmwareImage.PackageLimit)
                        throw new InvalidDataException("Firmwarepakken er for stor.");
                    package.Write(buffer, 0, count);
                }
                if (!string.IsNullOrEmpty(asset.digest) &&
                    !string.Equals(asset.digest, "sha256:" + FirmwareImage.Hash(package.GetBuffer(), 0, (int)package.Length),
                        StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Firmwarepakken matcher ikke kontrolsummen på GitHub.");
                package.Position = 0;
                FirmwareImage image = FirmwareImage.Open(package);
                if (!image.Version.Equals(release.Firmware))
                    throw new InvalidDataException("Firmwarepakken matcher ikke den viste version.");
                return image;
            }
        }

        private static HttpWebRequest CreateRequest(string url)
        {
            var request = (HttpWebRequest)WebRequest.Create(url);
            request.UserAgent = "RaceRig-SimHub/" + PluginVersion.ToString(3);
            request.Timeout = request.ReadWriteTimeout = 15000;
            return request;
        }

        private static int Compare(Version left, int leftPreview, Version right, int rightPreview)
        {
            int version = Normalize(left).CompareTo(Normalize(right));
            if (version != 0) return version;
            if (leftPreview == 0) return rightPreview == 0 ? 0 : 1;
            return rightPreview == 0 ? -1 : leftPreview.CompareTo(rightPreview);
        }

        internal static string Label(Version version, int preview)
        {
            return version.ToString(3) + (preview == 0 ? "" : " preview " + preview);
        }

        internal static bool TryVersion(string text, out Version version)
        {
            version = null;
            if (string.IsNullOrWhiteSpace(text)) return false;
            string value = text.Trim();
            if (value.StartsWith("v", StringComparison.OrdinalIgnoreCase)) value = value.Substring(1);
            Version parsed;
            if (!Version.TryParse(value, out parsed) || parsed.Revision > 0) return false;
            version = new Version(parsed.Major, parsed.Minor, Math.Max(parsed.Build, 0));
            return true;
        }

        internal static bool IsNewer(Version candidate, Version installed)
        {
            return Normalize(candidate) > Normalize(installed);
        }

        private static Version Normalize(Version version)
        {
            return new Version(version.Major, version.Minor, Math.Max(version.Build, 0));
        }
    }
}
