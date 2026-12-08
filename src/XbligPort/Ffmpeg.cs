using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;

namespace XbligPort
{
    /// <summary>
    /// Runs ffmpeg.exe, which decodes Xbox audio (XMA) and video (WMV). If the tool folder has no copy,
    /// the first conversion that needs it downloads one (the LGPL build from github.com/BtbN/FFmpeg-Builds).
    /// </summary>
    public sealed class Ffmpeg
    {
        const string ReleaseApi = "https://api.github.com/repos/BtbN/FFmpeg-Builds/releases/latest";
        const string FallbackUrl = "https://github.com/BtbN/FFmpeg-Builds/releases/download/latest/ffmpeg-master-latest-win64-lgpl.zip";

        /// <summary>Static win64 LGPL builds listed in the latest release, newest FFmpeg first; the fixed URL last.</summary>
        static System.Collections.Generic.List<string> CandidateUrls(HttpClient http)
        {
            var urls = new System.Collections.Generic.List<string>();
            try
            {
                string json = http.GetStringAsync(ReleaseApi).GetAwaiter().GetResult();
                using var doc = System.Text.Json.JsonDocument.Parse(json);
                var re = new System.Text.RegularExpressions.Regex(@"^ffmpeg-(master|n[\d.]+)-latest-win64-lgpl(-[\d.]+)?\.zip$");
                foreach (var a in doc.RootElement.GetProperty("assets").EnumerateArray())
                {
                    string name = a.GetProperty("name").GetString();
                    if (re.IsMatch(name)) urls.Add(a.GetProperty("browser_download_url").GetString());
                }
                urls = urls.OrderBy(u => u.Contains("-master-") ? 0 : 1).ThenByDescending(u => u, StringComparer.Ordinal).ToList();
            }
            catch { }
            if (!urls.Contains(FallbackUrl)) urls.Add(FallbackUrl);
            return urls;
        }

        string exe;
        readonly string downloadTo;
        readonly Action<string> log;
        bool downloadTried;

        public Ffmpeg(string exe, string downloadTo = null, Action<string> log = null)
        {
            this.exe = exe != null && File.Exists(exe) ? exe : null;
            this.downloadTo = downloadTo;
            this.log = log ?? (_ => { });
        }

        public bool Available => exe != null || TryDownload();

        bool TryDownload()
        {
            if (downloadTried || downloadTo == null) return false;
            downloadTried = true;
            string zip = downloadTo + ".zip";
            try
            {
                log("  Downloading FFmpeg (a one-time download, needed for Xbox audio and video)...");
                using (var http = new HttpClient { Timeout = TimeSpan.FromMinutes(15) })
                {
                    http.DefaultRequestHeaders.UserAgent.ParseAdd("XbligPort");
                    string lastError = "no download found";
                    bool got = false;
                    foreach (var url in CandidateUrls(http))
                    {
                        using var resp = http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead).GetAwaiter().GetResult();
                        if (!resp.IsSuccessStatusCode) { lastError = $"{(int)resp.StatusCode} {resp.ReasonPhrase} for {url}"; continue; }
                        long total = resp.Content.Headers.ContentLength ?? 0;
                        using (var src = resp.Content.ReadAsStream())
                        using (var dst = File.Create(zip))
                        {
                            var buf = new byte[1 << 16];
                            long done = 0; int n, lastShown = -1;
                            while ((n = src.Read(buf, 0, buf.Length)) > 0)
                            {
                                dst.Write(buf, 0, n); done += n;
                                int mb = (int)(done >> 20);
                                if (mb / 5 != lastShown)
                                {
                                    lastShown = mb / 5;
                                    Console.Write(total > 0 ? $"\r    {mb} of {total >> 20} MB" : $"\r    {mb} MB");
                                }
                            }
                            Console.WriteLine();
                        }
                        got = true;
                        break;
                    }
                    if (!got) throw new InvalidOperationException(lastError);
                }
                using (var archive = ZipFile.OpenRead(zip))
                {
                    var entry = archive.Entries.FirstOrDefault(e => e.FullName.EndsWith("/bin/ffmpeg.exe", StringComparison.OrdinalIgnoreCase))
                                ?? throw new InvalidDataException("ffmpeg.exe not found in the download");
                    entry.ExtractToFile(downloadTo, overwrite: true);
                }
                exe = downloadTo;
                log("  FFmpeg ready.");
                return true;
            }
            catch (Exception ex)
            {
                log("  WARNING: could not download FFmpeg (" + ex.Message + "). Sound and video will be missing." +
                    " You can put ffmpeg.exe next to XbligPort.exe yourself and convert again.");
                return false;
            }
            finally { try { File.Delete(zip); } catch { } }
        }

        public void Run(string args)
        {
            if (!Available) throw new InvalidOperationException("ffmpeg.exe not found (needed for Xbox audio/video)");
            var psi = new ProcessStartInfo(exe, "-hide_banner -loglevel error -y " + args)
            {
                UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true, CreateNoWindow = true
            };
            using var p = Process.Start(psi);
            var errTask = p.StandardError.ReadToEndAsync();
            p.StandardOutput.ReadToEnd();
            p.WaitForExit();
            string err = errTask.Result;
            if (p.ExitCode != 0) throw new InvalidOperationException("ffmpeg failed: " + err.Trim());
        }
    }
}
