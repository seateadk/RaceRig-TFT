using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Reflection;
using System.Web.Script.Serialization;

[assembly: AssemblyVersion("1.2.1.0")]

namespace RaceRig.SimHub
{
    internal static class UpdateCheck
    {
        internal const string Repository = "seateadk/RaceRig-TFT-SimHub";
        internal static readonly Version PluginVersion = typeof(UpdateCheck).Assembly.GetName().Version;

        internal static Version LatestStable()
        {
            var request = (HttpWebRequest)WebRequest.Create("https://api.github.com/repos/" + Repository + "/releases/latest");
            request.UserAgent = "RaceRig-SimHub/" + PluginVersion.ToString(3);
            request.Accept = "application/vnd.github+json";
            request.Timeout = request.ReadWriteTimeout = 8000;
            try
            {
                using (var response = request.GetResponse())
                using (var reader = new StreamReader(response.GetResponseStream()))
                {
                    var release = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(reader.ReadToEnd());
                    object tag;
                    Version newest;
                    if (release == null || !release.TryGetValue("tag_name", out tag) ||
                        !TryVersion(tag as string, out newest))
                        throw new InvalidDataException("GitHub-udgivelsen har et ukendt versionsnummer.");
                    return newest;
                }
            }
            catch (WebException failure)
            {
                using (var response = failure.Response as HttpWebResponse)
                {
                    if (response != null && response.StatusCode == HttpStatusCode.NotFound) return null;
                }
                throw;
            }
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
            return candidate.CompareTo(new Version(installed.Major, installed.Minor, Math.Max(installed.Build, 0))) > 0;
        }
    }
}
