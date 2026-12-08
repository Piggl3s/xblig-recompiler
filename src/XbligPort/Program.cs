// XbligPort - converts Xbox Live Indie Games (XNA, Xbox 360) into native Windows games running on FNA.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Mono.Cecil;

namespace XbligPort
{
    static class Program
    {
        static StreamWriter logFile;
        static void Log(string s) { Console.WriteLine(s); logFile?.WriteLine(s); logFile?.Flush(); }

        static readonly List<(string title, string exe)> converted = new List<(string, string)>();

        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        static extern uint GetConsoleProcessList(uint[] list, uint count);

        /// <summary>True when Windows opened a console just for us (double-click or drag and drop), so it closes when we exit.</summary>
        static bool OwnConsole()
        {
            try { return OperatingSystem.IsWindows() && GetConsoleProcessList(new uint[4], 4) <= 1; } catch { return false; }
        }

        static int Main(string[] args)
        {
            bool pause = OwnConsole();
            int code;
            try { code = Run(args); }
            catch (Exception ex) { Log("ERROR: " + ex); code = 4; }
            if (pause)
            {
                Console.WriteLine();
                Console.WriteLine("Press any key to close this window.");
                try { Console.ReadKey(true); } catch { }
            }
            return code;
        }

        static int Run(string[] args)
        {
            string toolDir = AppContext.BaseDirectory.TrimEnd('\\', '/');
            // Release layout: XbligPort.exe sits in the main folder. Developer layout: it is built into <repo>\tool.
            string home = File.Exists(Path.Combine(toolDir, "..", "rebuild.bat")) ? Path.GetFullPath(Path.Combine(toolDir, "..")) : toolDir;
            string runtimeDir = Path.Combine(toolDir, "runtime");
            string ffmpegExe = Path.Combine(toolDir, "ffmpeg.exe");
            string outRoot = null;
            var inputs = new List<string>();
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--out" && i + 1 < args.Length) outRoot = args[++i];
                else if (args[i] != "convert") inputs.Add(args[i].Trim('"'));
            }

            Console.WriteLine("XbligPort - Xbox 360 Indie Games to Windows");
            Console.WriteLine();
            string gamesDir = Path.Combine(home, "Games");
            if (inputs.Count == 0)
            {
                Directory.CreateDirectory(gamesDir);
                if (!Directory.EnumerateFiles(gamesDir, "*", SearchOption.AllDirectories).Any(Stfs.IsPackage))
                {
                    Console.WriteLine("To convert a game, do one of these:");
                    Console.WriteLine("  - drag the game's package file (or a folder of packages) onto XbligPort.exe, or");
                    Console.WriteLine("  - copy packages into the Games folder and run XbligPort.exe again:");
                    Console.WriteLine("    " + gamesDir);
                    Console.WriteLine();
                    Console.WriteLine("Converted games appear in: " + Path.Combine(home, "Converted"));
                    return 1;
                }
                inputs.Add(gamesDir);
            }
            outRoot ??= Path.Combine(home, "Converted");
            Directory.CreateDirectory(outRoot);
            logFile = new StreamWriter(Path.Combine(outRoot, "convert.log"), append: false) { AutoFlush = true };

            if (!File.Exists(Path.Combine(runtimeDir, "FNA.dll"))) { Log("ERROR: runtime\\FNA.dll is missing. Please download XbligPort again."); return 2; }
            var ffmpeg = new Ffmpeg(ffmpegExe, ffmpegExe, Log);
            var retargeter = new Retargeter(runtimeDir);
            string fxc = Shaders.FindCompiler(toolDir);
            if (fxc == null) Log("NOTE: no shader compiler found (needs Windows 10 or later) - games with custom shaders may look wrong");

            var packages = new List<string>();
            string skipRoot = Path.GetFullPath(outRoot).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
            string toolSkip = runtimeDir + Path.DirectorySeparatorChar;
            foreach (var rawInp in inputs)
            {
                string inp = Path.GetFullPath(rawInp);
                if (File.Exists(inp)) { if (Stfs.IsPackage(inp)) packages.Add(inp); else Log($"Not an Xbox 360 game package: {inp}"); }
                else if (Directory.Exists(inp))
                    packages.AddRange(Directory.EnumerateFiles(inp, "*", SearchOption.AllDirectories)
                        .Where(f => !f.StartsWith(skipRoot, StringComparison.OrdinalIgnoreCase) && !f.StartsWith(toolSkip, StringComparison.OrdinalIgnoreCase) && Stfs.IsPackage(f)));
                else Log($"Not found: {inp}");
            }
            Log($"Found {packages.Count} game package(s)");
            int ok = 0;
            foreach (var pkg in packages)
            {
                try { if (ConvertPackage(pkg, outRoot, runtimeDir, retargeter, ffmpeg, home, fxc)) ok++; }
                catch (Exception ex) { Log($"FAILED {pkg}: {ex}"); }
            }
            Log("");
            Log($"Done: {ok} of {packages.Count} converted.");
            foreach (var (title, exe) in converted) Log($"  {title}: {exe}");
            if (converted.Count > 0) Log("Each game has an xblig.ini next to its .exe for controls and settings.");
            return ok == packages.Count && ok > 0 ? 0 : 3;
        }

        static string SafeName(string s)
        {
            s = Regex.Replace(s ?? "Game", @"[^\p{L}\p{N} ._-]", "").Trim();
            return string.IsNullOrEmpty(s) ? "Game" : s;
        }

        static bool IsManagedAssembly(string path)
        {
            try { using var m = ModuleDefinition.ReadModule(path); return true; } catch { return false; }
        }

        static bool ConvertPackage(string pkg, string outRoot, string runtimeDir, Retargeter retargeter, Ffmpeg ffmpeg, string toolRoot, string fxc)
        {
            string temp = Path.Combine(Path.GetTempPath(), "xbligport_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temp);
            try
            {
                string display = Stfs.Extract(pkg, temp, Log);
                string title = display;
                string gi = Path.Combine(temp, "GameInfo.xml");
                if (File.Exists(gi))
                {
                    var m = Regex.Match(File.ReadAllText(gi), "<TitleName>(.*?)</TitleName>");
                    if (m.Success) title = System.Net.WebUtility.HtmlDecode(m.Groups[1].Value);
                }
                title = SafeName(title);
                Log("");
                Log($"=== {title} ===  ({pkg})");

                // locate the game folder (the one holding the entry-point exe)
                var exes = Directory.EnumerateFiles(temp, "*.exe", SearchOption.AllDirectories).Where(IsManagedAssembly).ToList();
                if (exes.Count == 0) { Log("No managed .exe in package - not an XNA game?"); return false; }
                string gameRoot = Path.GetDirectoryName(exes.OrderBy(e => e.Count(c => c == Path.DirectorySeparatorChar)).ThenByDescending(e => new FileInfo(e).Length).First());

                string outDir = Path.Combine(outRoot, title);
                string savedIni = null;
                if (Directory.Exists(outDir))
                {
                    string iniPath = Path.Combine(outDir, "xblig.ini");
                    if (File.Exists(iniPath)) savedIni = File.ReadAllText(iniPath);
                    Directory.Delete(outDir, true);
                }
                CopyDir(gameRoot, outDir);
                foreach (var img in new[] { "DashboardIcon.png", "TitleImage.png", "GameInfo.xml" })
                    if (File.Exists(Path.Combine(temp, img))) File.Copy(Path.Combine(temp, img), Path.Combine(outDir, "_" + img), true);

                // ---- content ----
                var xrep = new XnbReport();
                var conv = new XnbConverter(ffmpeg, xrep) { Fxc = fxc, GameDir = outDir };
                string work = Path.Combine(temp, "_work"); Directory.CreateDirectory(work);
                var xnbs = Directory.EnumerateFiles(outDir, "*.xnb", SearchOption.AllDirectories).ToList();
                foreach (var x in xnbs)
                {
                    try { conv.ConvertFile(x, work); }
                    catch (Exception ex) { xrep.Warnings.Add($"{Rel(outDir, x)}: {ex.Message}"); }
                }
                Log($"Content: {xrep.Converted} converted, {xrep.Skipped} skipped of {xnbs.Count}  [{string.Join(", ", xrep.Kinds.Select(k => k.Key + " " + k.Value))}]");
                if (conv.ShadersTranslated > 0) Log($"  shaders: {conv.ShadersTranslated} Xbox shader(s) translated to PC automatically (sources in _translated_shaders)");
                if (conv.FallbackShaders > 0) Log($"  shaders: {conv.FallbackShaders} could not be translated - simple stand-ins installed (see conversion_report.txt)");
                var other = new List<string>();
                foreach (var pak in Directory.EnumerateFiles(outDir, "*.pak", SearchOption.AllDirectories).ToList())
                {
                    if (!Pak.TryConvertEasyPak(pak, conv, work, xrep, Log)) other.Add($"{Rel(outDir, pak)}: unknown archive format - not converted");
                }
                foreach (var xwb in Directory.EnumerateFiles(outDir, "*.xwb", SearchOption.AllDirectories).ToList())
                {
                    try { Xact.ConvertWaveBank(xwb, ffmpeg, work, xrep, Log); }
                    catch (Exception ex) { other.Add($"{Rel(outDir, xwb)}: XACT wave bank conversion failed: {ex.Message}"); }
                }

                // ---- shader overrides (hand-written PC versions of Xbox shaders) ----
                var replacedFx = Shaders.ApplyOverrides(Path.Combine(toolRoot, "shaders", title), outDir, fxc, work, xrep, Log);
                xrep.Warnings.RemoveAll(w => replacedFx.Any(r => w.StartsWith(r, StringComparison.OrdinalIgnoreCase)));
                int xboxShaders = xrep.Warnings.Count(w => w.Contains("custom shader compiled for Xbox 360"));
                if (xboxShaders > 0) other.Add($"{xboxShaders} Xbox-only shader(s) still need PC versions (see conversion_report.txt)");

                // ---- code ----
                var asms = Directory.EnumerateFiles(outDir, "*.*", SearchOption.AllDirectories)
                    .Where(f => f.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                    .Where(IsManagedAssembly).ToList();
                int embedded = 0;
                foreach (var a in asms)
                {
                    try { embedded += EmbeddedContent.Convert(a, conv, outDir, work, xrep); }
                    catch (Exception ex) { xrep.Warnings.Add($"{Rel(outDir, a)}: embedded content: {ex.Message}"); }
                }
                if (embedded > 0) Log($"  embedded content: {embedded} resource(s) inside game assemblies converted (content and shaders)");
                var local = new HashSet<string>(asms.Select(a => { using var m = ModuleDefinition.ReadModule(a); return m.Assembly?.Name.Name ?? Path.GetFileNameWithoutExtension(a); }), StringComparer.OrdinalIgnoreCase);
                var rrep = new RetargetReport();
                var unsafeAsms = asms.Where(Retargeter.HasUnsafeCode).Select(Path.GetFileName).ToList();
                if (unsafeAsms.Count > 0)
                {
                    rrep.Requires32Bit = true;
                    Log($"  running as 32-bit: {string.Join(", ", unsafeAsms)} use(s) pointer code written for the Xbox's 32-bit CPU");
                }
                foreach (var a in asms)
                {
                    try { retargeter.Process(a, local, rrep); }
                    catch (Exception ex) { rrep.Lines.Add($"{Rel(outDir, a)}: FAILED {ex.Message}"); }
                }
                foreach (var l in rrep.Lines) Log("  " + l);
                Log($"Hooks: trial={rrep.TrialHooks} gamepad={rrep.InputHooks} xbox-api={rrep.XboxApiHooks} xna3-shims={rrep.Xna3Shims} spin-loops={rrep.SpinLoops}; APIs missing on PC: {rrep.Missing.Count}");

                // ---- runtime ----
                foreach (var f in new[] { "FNA.dll", "FNA.NetStub.dll", "XbligCompat.dll" })
                    File.Copy(Path.Combine(runtimeDir, f), Path.Combine(outDir, f), true);
                string natives = Path.Combine(runtimeDir, rrep.Requires32Bit ? "x86" : "x64");
                if (Directory.Exists(natives))
                    foreach (var f in Directory.GetFiles(natives)) File.Copy(f, Path.Combine(outDir, Path.GetFileName(f)), true);
                else Log("WARNING: native libraries folder missing: " + natives);
                foreach (var exe in Directory.GetFiles(outDir, "*.exe"))
                    File.WriteAllText(exe + ".config",
@"<?xml version=""1.0"" encoding=""utf-8""?>
<configuration>
  <startup useLegacyV2RuntimeActivationPolicy=""true"">
    <supportedRuntime version=""v4.0"" sku="".NETFramework,Version=v4.0"" />
  </startup>
  <runtime>
    <loadFromRemoteSources enabled=""true"" />
  </runtime>
</configuration>
");
                if (savedIni != null && savedIni.IndexOf("[Network]", StringComparison.OrdinalIgnoreCase) < 0) savedIni = savedIni.TrimEnd() + "\r\n" + NetworkIni;
                if (savedIni != null && savedIni.IndexOf("[Display]", StringComparison.OrdinalIgnoreCase) < 0) savedIni = savedIni.TrimEnd() + "\r\n" + DisplayIni;
                File.WriteAllText(Path.Combine(outDir, "xblig.ini"), savedIni ?? DefaultIni(title));
                string mainExe = Path.Combine(outDir, Path.GetRelativePath(gameRoot, exes.OrderBy(e => e.Count(c => c == Path.DirectorySeparatorChar)).ThenByDescending(e => new FileInfo(e).Length).First()));
                converted.Add((title, mainExe));

                // ---- report ----
                var sb = new StringBuilder();
                sb.AppendLine($"XbligPort conversion report: {title}");
                sb.AppendLine($"Source package: {pkg}");
                sb.AppendLine($"XNA version: {rrep.XnaVersion}");
                sb.AppendLine();
                sb.AppendLine("Content: " + string.Join(", ", xrep.Kinds.Select(k => k.Key + " " + k.Value)));
                foreach (var o in other) sb.AppendLine("NOTE: " + o);
                foreach (var w in xrep.Warnings) sb.AppendLine("WARN: " + w.Replace(outDir + Path.DirectorySeparatorChar, ""));
                sb.AppendLine();
                foreach (var l in rrep.Lines) sb.AppendLine(l);
                sb.AppendLine($"Trial checks hooked: {rrep.TrialHooks}   Gamepad reads hooked: {rrep.InputHooks}   Xbox-only calls stubbed: {rrep.XboxApiHooks}");
                sb.AppendLine();
                sb.AppendLine($"APIs used by the game that FNA/.NET don't provide ({rrep.Missing.Count}):");
                foreach (var m in rrep.Missing) sb.AppendLine("  " + m);
                File.WriteAllText(Path.Combine(outDir, "conversion_report.txt"), sb.ToString());
                foreach (var o in other) Log("NOTE: " + o);
                Log($"Warnings: {xrep.Warnings.Count} (see conversion_report.txt)");
                Log($"Output: {outDir}");
                return true;
            }
            finally
            {
                try { Directory.Delete(temp, true); } catch { }
            }
        }

        static string Rel(string root, string p) => p.StartsWith(root) ? p.Substring(root.Length).TrimStart('\\', '/') : p;

        static void CopyDir(string src, string dst)
        {
            Directory.CreateDirectory(dst);
            foreach (var d in Directory.GetDirectories(src, "*", SearchOption.AllDirectories))
                Directory.CreateDirectory(Path.Combine(dst, Path.GetRelativePath(src, d)));
            foreach (var f in Directory.GetFiles(src, "*", SearchOption.AllDirectories))
                File.Copy(f, Path.Combine(dst, Path.GetRelativePath(src, f)), true);
        }

        static string DefaultIni(string title) =>
$@"; XbligPort settings for {title}
; Edit this file with Notepad. It is kept when you re-convert the game.

[Game]
; Trial mode is on by default. Set this to true only if you own the full
; version of this game (you bought it on Xbox Live, or you made it).
FullVersion=false

[Keyboard]
; Keyboard controls for controller 1. List one or more key names per button,
; separated by commas (names from https://learn.microsoft.com/previous-versions/windows/xna/bb197781(v=xnagamestudio.41) ).
; Set Enabled=false to use controllers only.
Enabled=true
A=Space,Z
B=X,Back
X=C
Y=V
Start=Enter
Back=Escape
LeftShoulder=Q
RightShoulder=E
LeftTrigger=D1
RightTrigger=D3
LeftStickClick=F
RightStickClick=H
DPadUp=Up
DPadDown=Down
DPadLeft=Left
DPadRight=Right
LeftStickUp=W,Up
LeftStickDown=S,Down
LeftStickLeft=A,Left
LeftStickRight=D,Right
RightStickUp=I
RightStickDown=K
RightStickLeft=J
RightStickRight=L
" + DisplayIni + NetworkIni;

        const string DisplayIni = @"
[Display]
; Mode: Game = whatever the game asks for (most Xbox games ask for fullscreen),
; Windowed = always open in a window, Fullscreen = always fill the screen.
Mode=Game
; WindowSize: the window's size when windowed, e.g. 1600x900, or 1.5x / 2x for a
; multiple of the game's own size. Empty = the game's own size (usually 1280x720).
; The game still draws at its own resolution; the picture is stretched to fit.
WindowSize=
; F11 or Alt+Enter switches between window and fullscreen while playing.
FullscreenKey=true
";

        const string NetworkIni = @"
[Network]
; Multiplayer over your local network (System Link) or the internet.
; PlayerName: the name other players see (empty = your Windows user name).
PlayerName=
; Port: the UDP port a hosted game uses. To host for friends over the internet,
; forward this UDP port on your router to this PC.
Port=31337
; JoinAddress: to join a friend over the internet, put their IP address here
; (several separated by commas); their game then shows up when you search.
JoinAddress=
; Mode=Steam: host, find and join games through Steam instead (Steam must be
; running; no router setup). Friends can use Join Game or invites in Steam while
; their copy of the game is running. Steam will show you as playing Spacewar.
Mode=
SteamAppId=480
";
    }
}
