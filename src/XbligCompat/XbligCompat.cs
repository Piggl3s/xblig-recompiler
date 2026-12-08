// Runtime helpers injected into converted Xbox Live Indie Games by XbligPort.
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace XbligCompat
{
    /// <summary>Reads xblig.ini next to the game exe.</summary>
    public static class Settings
    {
        static Dictionary<string, string> values;

        static void Load()
        {
            values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "xblig.ini");
                if (!File.Exists(path)) return;
                string section = "";
                foreach (string raw in File.ReadAllLines(path))
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line[0] == ';' || line[0] == '#') continue;
                    if (line[0] == '[' && line.EndsWith("]")) { section = line.Substring(1, line.Length - 2).Trim(); continue; }
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    values[section + "." + line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim();
                }
            }
            catch { }
        }

        public static string Get(string section, string key, string def)
        {
            if (values == null) Load();
            string v;
            return values.TryGetValue(section + "." + key, out v) ? v : def;
        }

        public static bool GetBool(string section, string key, bool def)
        {
            string v = Get(section, key, null);
            if (v == null) return def;
            v = v.ToLowerInvariant();
            return v == "true" || v == "1" || v == "yes" || v == "on";
        }

        public static int GetInt(string section, string key, int def)
        {
            int n;
            return int.TryParse(Get(section, key, null), out n) ? n : def;
        }
    }

    /// <summary>Replaces Guide.IsTrialMode. The player decides via xblig.ini [Game] FullVersion.</summary>
    public static class Trial
    {
        static bool? cached;
        public static bool IsTrialMode
        {
            get
            {
                if (cached == null) cached = !Settings.GetBool("Game", "FullVersion", false);
                return cached.Value;
            }
        }
    }

    /// <summary>Replaces GamePad.GetState: real controllers, plus the keyboard merged into controller 1.</summary>
    public static class Input
    {
        static bool loaded, enabled;
        static readonly Dictionary<string, Keys[]> map = new Dictionary<string, Keys[]>(StringComparer.OrdinalIgnoreCase);

        static void LoadMap()
        {
            loaded = true;
            enabled = Settings.GetBool("Keyboard", "Enabled", true);
            string[] names = { "A", "B", "X", "Y", "Start", "Back", "LeftShoulder", "RightShoulder", "LeftTrigger", "RightTrigger",
                               "LeftStickClick", "RightStickClick", "DPadUp", "DPadDown", "DPadLeft", "DPadRight",
                               "LeftStickUp", "LeftStickDown", "LeftStickLeft", "LeftStickRight",
                               "RightStickUp", "RightStickDown", "RightStickLeft", "RightStickRight" };
            foreach (string n in names)
            {
                var keys = new List<Keys>();
                foreach (string part in Settings.Get("Keyboard", n, "").Split(','))
                {
                    string p = part.Trim();
                    if (p.Length == 0) continue;
                    try { keys.Add((Keys)Enum.Parse(typeof(Keys), p, true)); } catch { }
                }
                map[n] = keys.ToArray();
            }
        }

        static bool Down(KeyboardState k, string name)
        {
            Keys[] keys;
            if (!map.TryGetValue(name, out keys)) return false;
            foreach (Keys key in keys) if (k.IsKeyDown(key)) return true;
            return false;
        }

        public static GamePadState GetState(PlayerIndex player)
        {
            return Merge(player, GamePad.GetState(player));
        }

        public static GamePadState GetState(PlayerIndex player, GamePadDeadZone deadZone)
        {
            return Merge(player, GamePad.GetState(player, deadZone));
        }

        public static GamePadCapabilities GetCapabilities(PlayerIndex player)
        {
            GamePadCapabilities caps = GamePad.GetCapabilities(player);
            if (!loaded) LoadMap();
            if (player != PlayerIndex.One || !enabled || caps.IsConnected) return caps;
            // Pretend controller 1 is plugged in so games that check for a pad don't stall.
            object boxed = caps;
            SetProp(boxed, "IsConnected", true);
            SetProp(boxed, "GamePadType", GamePadType.GamePad);
            foreach (string p in new[] { "HasAButton", "HasBButton", "HasXButton", "HasYButton", "HasStartButton", "HasBackButton",
                                         "HasDPadUpButton", "HasDPadDownButton", "HasDPadLeftButton", "HasDPadRightButton",
                                         "HasLeftShoulderButton", "HasRightShoulderButton", "HasLeftTrigger", "HasRightTrigger",
                                         "HasLeftXThumbStick", "HasLeftYThumbStick", "HasRightXThumbStick", "HasRightYThumbStick",
                                         "HasLeftStickButton", "HasRightStickButton" })
                SetProp(boxed, p, true);
            return (GamePadCapabilities)boxed;
        }

        static void SetProp(object boxed, string name, object value)
        {
            try
            {
                PropertyInfo pi = boxed.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                MethodInfo setter = pi != null ? pi.GetSetMethod(true) : null;
                if (setter != null) { setter.Invoke(boxed, new[] { value }); return; }
                FieldInfo fi = boxed.GetType().GetField("<" + name + ">k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)
                               ?? boxed.GetType().GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (fi != null) fi.SetValue(boxed, value);
            }
            catch { }
        }

        static GamePadState Merge(PlayerIndex player, GamePadState real)
        {
            if (player == PlayerIndex.One) Display.Poll();
            if (!loaded) LoadMap();
            if (player != PlayerIndex.One || !enabled) return real;
            KeyboardState k = Keyboard.GetState();

            Buttons b = 0;
            foreach (Buttons btn in new[] { Buttons.A, Buttons.B, Buttons.X, Buttons.Y, Buttons.Start, Buttons.Back,
                                             Buttons.LeftShoulder, Buttons.RightShoulder, Buttons.LeftStick, Buttons.RightStick, Buttons.BigButton })
                if (real.IsButtonDown(btn)) b |= btn;
            if (Down(k, "A")) b |= Buttons.A;
            if (Down(k, "B")) b |= Buttons.B;
            if (Down(k, "X")) b |= Buttons.X;
            if (Down(k, "Y")) b |= Buttons.Y;
            if (Down(k, "Start") && !(k.IsKeyDown(Keys.LeftAlt) || k.IsKeyDown(Keys.RightAlt))) b |= Buttons.Start;
            if (Down(k, "Back")) b |= Buttons.Back;
            if (Down(k, "LeftShoulder")) b |= Buttons.LeftShoulder;
            if (Down(k, "RightShoulder")) b |= Buttons.RightShoulder;
            if (Down(k, "LeftStickClick")) b |= Buttons.LeftStick;
            if (Down(k, "RightStickClick")) b |= Buttons.RightStick;

            float lt = Math.Max(real.Triggers.Left, Down(k, "LeftTrigger") ? 1f : 0f);
            float rt = Math.Max(real.Triggers.Right, Down(k, "RightTrigger") ? 1f : 0f);
            if (lt > 0.5f) b |= Buttons.LeftTrigger;
            if (rt > 0.5f) b |= Buttons.RightTrigger;

            Vector2 ls = real.ThumbSticks.Left, rs = real.ThumbSticks.Right;
            if (Down(k, "LeftStickLeft")) ls.X = -1f; else if (Down(k, "LeftStickRight")) ls.X = 1f;
            if (Down(k, "LeftStickUp")) ls.Y = 1f; else if (Down(k, "LeftStickDown")) ls.Y = -1f;
            if (Down(k, "RightStickLeft")) rs.X = -1f; else if (Down(k, "RightStickRight")) rs.X = 1f;
            if (Down(k, "RightStickUp")) rs.Y = 1f; else if (Down(k, "RightStickDown")) rs.Y = -1f;
            if (ls.LengthSquared() > 1f) ls.Normalize();
            if (rs.LengthSquared() > 1f) rs.Normalize();
            if (ls.X < -0.5f) b |= Buttons.LeftThumbstickLeft; if (ls.X > 0.5f) b |= Buttons.LeftThumbstickRight;
            if (ls.Y > 0.5f) b |= Buttons.LeftThumbstickUp; if (ls.Y < -0.5f) b |= Buttons.LeftThumbstickDown;
            if (rs.X < -0.5f) b |= Buttons.RightThumbstickLeft; if (rs.X > 0.5f) b |= Buttons.RightThumbstickRight;
            if (rs.Y > 0.5f) b |= Buttons.RightThumbstickUp; if (rs.Y < -0.5f) b |= Buttons.RightThumbstickDown;

            bool up = Down(k, "DPadUp") || real.DPad.Up == ButtonState.Pressed;
            bool down = Down(k, "DPadDown") || real.DPad.Down == ButtonState.Pressed;
            bool left = Down(k, "DPadLeft") || real.DPad.Left == ButtonState.Pressed;
            bool right = Down(k, "DPadRight") || real.DPad.Right == ButtonState.Pressed;
            if (up) b |= Buttons.DPadUp; if (down) b |= Buttons.DPadDown; if (left) b |= Buttons.DPadLeft; if (right) b |= Buttons.DPadRight;

            return new GamePadState(new GamePadThumbSticks(ls, rs), new GamePadTriggers(lt, rt), new GamePadButtons(b),
                new GamePadDPad(up ? ButtonState.Pressed : ButtonState.Released, down ? ButtonState.Pressed : ButtonState.Released,
                                left ? ButtonState.Pressed : ButtonState.Released, right ? ButtonState.Pressed : ButtonState.Released));
        }
    }

    /// <summary>Called first thing in the game's Main (injected by XbligPort).</summary>
    public static class Boot
    {
        static bool done;
        /// <summary>Game code has no line numbers, so list each frame's IL offset to find the failing instruction.</summary>
        static string IlOffsets(Exception ex)
        {
            var sb = new System.Text.StringBuilder();
            try
            {
                for (; ex != null; ex = ex.InnerException)
                {
                    sb.Append("\r\n\r\nIL offsets (" + ex.GetType().Name + "):");
                    foreach (var f in new System.Diagnostics.StackTrace(ex, false).GetFrames() ?? new System.Diagnostics.StackFrame[0])
                    {
                        var m = f.GetMethod();
                        sb.Append("\r\n   " + (m == null ? "?" : m.DeclaringType + "." + m.Name) + " IL_" + f.GetILOffset().ToString("x4"));
                    }
                }
            }
            catch { }
            return sb.ToString();
        }

        public static void Init()
        {
            if (done) return;
            done = true;
            try { Environment.CurrentDirectory = AppDomain.CurrentDomain.BaseDirectory; } catch { }
            AppDomain.CurrentDomain.UnhandledException += delegate (object sender, UnhandledExceptionEventArgs e)
            {
                try
                {
                    File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "crash.log"),
                        DateTime.Now + "\r\n" + e.ExceptionObject + IlOffsets(e.ExceptionObject as Exception));
                }
                catch { }
            };
            StartHangWatchdog();
            try { File.Delete(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "exit.log")); } catch { }
            Note("Game started.");
            AppDomain.CurrentDomain.ProcessExit += delegate { Note("Process exiting normally."); };
            if (Settings.GetBool("Debug", "LogExceptions", false)) LogFirstChanceExceptions();
            if (Settings.GetBool("Debug", "WatchStack", false)) StartStackWatch();
            // [Network] Mode=Steam: start Steam before the window exists so the Steam overlay (invites) works
            try
            {
                var steam = Type.GetType("Microsoft.Xna.Framework.Net.SteamLink, FNA.NetStub", false);
                var init = steam == null ? null : steam.GetMethod("EnsureInit", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
                if (init != null) init.Invoke(null, null);
            }
            catch { }
        }

        /// <summary>
        /// Debug aid for silent crashes: samples the main thread and writes deep_stack.log when its call stack
        /// grows unusually deep, which is what code calling itself forever (a stack overflow) looks like.
        /// </summary>
        static void StartStackWatch()
        {
            Thread main = Thread.CurrentThread;
            var t = new Thread(() =>
            {
                while (main.IsAlive)
                {
                    Thread.Sleep(15);
#pragma warning disable 618
                    System.Diagnostics.StackTrace st = null;
                    try
                    {
                        main.Suspend();
                        try { st = new System.Diagnostics.StackTrace(main, false); }
                        finally { main.Resume(); }
                    }
                    catch { continue; }
#pragma warning restore 618
                    if (st == null || st.FrameCount < 400) continue;
                    var sb = new System.Text.StringBuilder();
                    sb.AppendLine(DateTime.Now + " main thread is " + st.FrameCount + " calls deep. Innermost 60 calls:");
                    for (int i = 0; i < Math.Min(60, st.FrameCount); i++)
                    {
                        var m = st.GetFrame(i).GetMethod();
                        sb.AppendLine("  " + (m == null ? "?" : m.DeclaringType + "." + m.Name));
                    }
                    sb.AppendLine("Outermost 40 calls:");
                    for (int i = Math.Max(0, st.FrameCount - 40); i < st.FrameCount; i++)
                    {
                        var m = st.GetFrame(i).GetMethod();
                        sb.AppendLine("  " + (m == null ? "?" : m.DeclaringType + "." + m.Name));
                    }
                    try { File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "deep_stack.log"), sb.ToString()); } catch { }
                    return;
                }
            });
            t.IsBackground = true;
            t.Name = "XbligPort stack watch";
            t.Start();
        }

        /// <summary>
        /// Replaces game.Run(). An Xbox game is simply killed when the player quits, so some games never
        /// finish shutting down (they wait for worker threads that are already gone). Once Run returns,
        /// the game gets a few seconds to clean up, then the process is ended.
        /// </summary>
        /// <summary>Appends a line to exit.log, which shows how a game stopped.</summary>
        internal static void Note(string line)
        {
            try { File.AppendAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "exit.log"), DateTime.Now.ToString("HH:mm:ss.fff") + " " + line + "\r\n"); }
            catch { }
        }

        /// <summary>Replaces game.Exit(): records which code asked the game to quit (exit.log), then quits.</summary>
        public static void ExitGame(Microsoft.Xna.Framework.Game game)
        {
            try
            {
                var pad = Input.GetState(Microsoft.Xna.Framework.PlayerIndex.One);
                Note("Game.Exit() called. Pad 1 buttons: " + pad.Buttons + "\r\n" + new System.Diagnostics.StackTrace(1, false));
            }
            catch { }
            game.Exit();
        }

        /// <summary>
        /// Replaces game.IsFixedTimeStep = value. The Xbox always ran games at the TV's 60 Hz, so a game that switched
        /// the fixed time step off still saw ~16 ms frames. On a PC an uncapped game can run at 1000+ frames a second,
        /// and games that move by whole milliseconds per frame then crawl. Keep the fixed 60 Hz step unless
        /// [Game] AllowVariableTimeStep=true.
        /// </summary>
        public static void SetFixedTimeStep(Microsoft.Xna.Framework.Game game, bool value)
        {
            if (!value && !Settings.GetBool("Game", "AllowVariableTimeStep", false))
            {
                value = true;
                if (game.TargetElapsedTime.Ticks <= 0 || game.TargetElapsedTime.TotalMilliseconds < 8)
                    game.TargetElapsedTime = TimeSpan.FromTicks(10000000L / 60);
            }
            game.IsFixedTimeStep = value;
        }

        /// <summary>
        /// Replaces content.Load&lt;T&gt;(name). A failed load gets the asset name added to its message (and logged
        /// to content_errors.log) so a broken converted file can be found.
        /// </summary>
        /// <summary>On Xbox a path starting with one slash (or "game:\") is relative to the game folder.</summary>
        public static string XboxPath(string path)
        {
            if (string.IsNullOrEmpty(path)) return path;
            if (path.StartsWith("game:", StringComparison.OrdinalIgnoreCase)) path = path.Substring(5);
            else if (path.Length < 2 || (path[0] != '\\' && path[0] != '/') || path[1] == '\\' || path[1] == '/') return path;
            return System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, path.TrimStart('\\', '/'));
        }

        public static T ContentLoad<T>(Microsoft.Xna.Framework.Content.ContentManager content, string assetName)
        {
            try { return content.Load<T>(assetName); }
            catch (Exception e) when (!(e is ContentLoadNamedException))
            {
                string msg = $"{e.Message} (asset '{assetName}' as {typeof(T).Name})";
                try { File.AppendAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "content_errors.log"), DateTime.Now + "  " + msg + "\r\n" + e + "\r\n\r\n"); } catch { }
                throw new ContentLoadNamedException(msg, e);
            }
        }

        /// <summary>
        /// Replaces graphics.PreferredBackBufferHeight = value. The Xbox ran games at standard TV sizes, so a height
        /// computed as width / aspect + 1 (e.g. 1280 x 721) still came out as 720. Some games then pick assets by
        /// "height &gt; 720", so snap heights within two pixels of the 16:9 (or 4:3) size for the current width.
        /// </summary>
        public static void SetPreferredBackBufferHeight(Microsoft.Xna.Framework.GraphicsDeviceManager gdm, int value)
        {
            int w = gdm.PreferredBackBufferWidth;
            foreach (int h in new[] { w * 9 / 16, w * 3 / 4 })
                if (h > 0 && value != h && Math.Abs(value - h) <= 2) { value = h; break; }
            gdm.PreferredBackBufferHeight = value;
        }

        /// <summary>The running game, for shims that need its GraphicsDevice.</summary>
        public static Microsoft.Xna.Framework.Game CurrentGame;

        public static void RunGame(Microsoft.Xna.Framework.Game game)
        {
            CurrentGame = game;
            try { Display.Attach(game); } catch (Exception e) { Note("Display settings not applied: " + e.Message); }
            game.Run();
            Note("Game.Run() returned (the game window closed or the game quit).");
            int seconds = Settings.GetInt("Debug", "ExitTimeoutSeconds", 4);
            var t = new Thread(() =>
            {
                Thread.Sleep(seconds * 1000);
                try { System.Diagnostics.Process.GetCurrentProcess().Kill(); } catch { Environment.Exit(0); }
            });
            t.IsBackground = true;
            t.Name = "XbligPort exit timer";
            t.Start();
        }

        /// <summary>Records every exception as it is thrown (even ones the game catches) to exceptions.log - the first 300.</summary>
        [ThreadStatic] static bool inExceptionLog;

        static void LogFirstChanceExceptions()
        {
            string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "exceptions.log");
            StreamWriter log;
            try { log = new StreamWriter(path, false) { AutoFlush = true }; } catch { return; }
            int count = 0;
            object gate = new object();
            AppDomain.CurrentDomain.FirstChanceException += (s, e) =>
            {
                // Writing the log can itself raise exceptions inside .NET; never re-enter, or the stack overflows.
                if (inExceptionLog || count >= 300) return;
                inExceptionLog = true;
                try
                {
                    lock (gate)
                    {
                        if (count >= 300) return;
                        count++;
                        log.Write(DateTime.Now.ToString("HH:mm:ss.fff") + " [" + Thread.CurrentThread.ManagedThreadId + "] " +
                            e.Exception.GetType().FullName + ": " + e.Exception.Message + "\r\n" + new System.Diagnostics.StackTrace(1, false) + "\r\n");
                    }
                }
                catch { }
                finally { inExceptionLog = false; }
            };
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool IsHungAppWindow(IntPtr hwnd);

        /// <summary>Writes hang.log with the main thread's stack when Windows reports the game window as not responding.</summary>
        static void StartHangWatchdog()
        {
            Thread main = Thread.CurrentThread;
            var t = new Thread(() =>
            {
                DateTime? hungSince = null; bool written = false;
                while (main.IsAlive)
                {
                    Thread.Sleep(2500);
                    bool hung = false;
                    try
                    {
                        IntPtr hwnd = System.Diagnostics.Process.GetCurrentProcess().MainWindowHandle;
                        hung = hwnd != IntPtr.Zero && IsHungAppWindow(hwnd);
                    }
                    catch { }
                    if (!hung) { hungSince = null; written = false; continue; }
                    if (hungSince == null) hungSince = DateTime.Now;
                    if (written || (DateTime.Now - hungSince.Value).TotalSeconds < 10) continue;
                    written = true;
                    string stack = "(could not read the main thread stack)";
#pragma warning disable 618
                    try
                    {
                        main.Suspend();
                        try { stack = new System.Diagnostics.StackTrace(main, false).ToString(); }
                        finally { main.Resume(); }
                    }
                    catch (Exception ex) { stack += " " + ex.Message; }
#pragma warning restore 618
                    try
                    {
                        File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "hang.log"),
                            DateTime.Now + " - the game stopped responding; main thread is here:\r\n" + stack);
                    }
                    catch { }
                }
            });
            t.IsBackground = true;
            t.Name = "XbligPort hang watchdog";
            t.Start();
        }
    }

    /// <summary>Stand-ins for Xbox 360-only .NET Compact Framework APIs.</summary>
    public static class XboxApi
    {
        public static void SetProcessorAffinity(Thread thread, int[] processorAffinity) { }
    }

    /// <summary>A ContentLoadException whose message names the asset that failed.</summary>
    public sealed class ContentLoadNamedException : Microsoft.Xna.Framework.Content.ContentLoadException
    {
        public ContentLoadNamedException(string message, Exception inner) : base(message, inner) { }
    }
    /// <summary>
    /// [Display] in xblig.ini: open the game windowed or fullscreen whatever it asks for, choose the window size,
    /// and switch with F11 or Alt+Enter while playing. The game keeps drawing at its own resolution; FNA stretches
    /// that picture to the window or screen, so games that assume 1280x720 still lay out correctly.
    /// </summary>
    public static class Display
    {
        [DllImport("SDL3", CallingConvention = CallingConvention.Cdecl)]
        [return: MarshalAs(UnmanagedType.I1)]
        static extern bool SDL_SetWindowSize(IntPtr window, int w, int h);

        [DllImport("SDL3", CallingConvention = CallingConvention.Cdecl)]
        [return: MarshalAs(UnmanagedType.I1)]
        static extern bool SDL_SetWindowPosition(IntPtr window, int x, int y);

        const int WindowPosCentered = 0x2FFF0000;

        static Game game;
        static GraphicsDeviceManager gdm;
        static bool? forced;            // null: whatever the game asks for
        static int sizeW, sizeH;        // fixed window size, or 0
        static float sizeScale;         // window size as a multiple of the game's resolution, or 0
        static bool hotkey, hotkeyWasDown;
        static int mainThread;

        public static void Attach(Game g)
        {
            game = g;
            mainThread = Thread.CurrentThread.ManagedThreadId;
            string mode = Settings.Get("Display", "Mode", "Game").Trim().ToLowerInvariant();
            if (mode == "windowed" || mode == "window") forced = false;
            else if (mode == "fullscreen") forced = true;
            ParseSize(Settings.Get("Display", "WindowSize", ""));
            hotkey = Settings.GetBool("Display", "FullscreenKey", true);

            gdm = g.Services.GetService(typeof(IGraphicsDeviceManager)) as GraphicsDeviceManager;
            if (gdm == null) return;
            gdm.PreparingDeviceSettings += delegate (object s, PreparingDeviceSettingsEventArgs e)
            {
                if (forced.HasValue) e.GraphicsDeviceInformation.PresentationParameters.IsFullScreen = forced.Value;
            };
            // Both fire after FNA has sized the window to the game's resolution
            gdm.DeviceCreated += delegate { ApplyWindowSize(); };
            gdm.DeviceReset += delegate { ApplyWindowSize(); };
            if (forced.HasValue) gdm.IsFullScreen = forced.Value;

            // A game that called ApplyChanges in its constructor already has a device
            if (gdm.GraphicsDevice != null)
            {
                if (forced.HasValue && gdm.GraphicsDevice.PresentationParameters.IsFullScreen != forced.Value) gdm.ApplyChanges();
                else ApplyWindowSize();
            }
        }

        static void ParseSize(string v)
        {
            v = (v ?? "").Trim().ToLowerInvariant().Replace(" ", "");
            if (v.Length == 0) return;
            try
            {
                if (v.EndsWith("x") || v.StartsWith("x"))
                {
                    sizeScale = float.Parse(v.Trim('x'), System.Globalization.CultureInfo.InvariantCulture);
                    if (sizeScale <= 0.1f || sizeScale > 8f) sizeScale = 0;
                    return;
                }
                string[] parts = v.Split('x', '*', ',');
                if (parts.Length == 2)
                {
                    sizeW = int.Parse(parts[0]);
                    sizeH = int.Parse(parts[1]);
                    if (sizeW < 160 || sizeH < 120) sizeW = sizeH = 0;
                }
            }
            catch { sizeW = sizeH = 0; sizeScale = 0; }
        }

        static void ApplyWindowSize()
        {
            try
            {
                if (gdm == null || game == null) return;
                GraphicsDevice device = gdm.GraphicsDevice;
                if (device == null || device.PresentationParameters.IsFullScreen) return;
                int w = sizeW, h = sizeH;
                if (sizeScale > 0)
                {
                    w = (int)(device.PresentationParameters.BackBufferWidth * sizeScale);
                    h = (int)(device.PresentationParameters.BackBufferHeight * sizeScale);
                }
                if (w <= 0 || h <= 0) return;
                // Keep the window on the screen, with the same shape
                DisplayMode screen = GraphicsAdapter.DefaultAdapter.CurrentDisplayMode;
                float fit = Math.Min(1f, Math.Min(screen.Width * 0.95f / w, screen.Height * 0.90f / h));
                w = (int)(w * fit);
                h = (int)(h * fit);
                IntPtr window = game.Window.Handle;
                SDL_SetWindowSize(window, w, h);
                SDL_SetWindowPosition(window, WindowPosCentered, WindowPosCentered);
            }
            catch (Exception e)
            {
                Boot.Note("Display: could not size the window: " + e.Message);
            }
        }

        /// <summary>Called once per frame from the controller code (the game's main thread).</summary>
        public static void Poll()
        {
            if (!hotkey || gdm == null || Thread.CurrentThread.ManagedThreadId != mainThread) return;
            KeyboardState k = Keyboard.GetState();
            bool alt = k.IsKeyDown(Keys.LeftAlt) || k.IsKeyDown(Keys.RightAlt);
            bool down = k.IsKeyDown(Keys.F11) || (alt && k.IsKeyDown(Keys.Enter));
            if (down && !hotkeyWasDown) Toggle();
            hotkeyWasDown = down;
        }

        static void Toggle()
        {
            try
            {
                bool now = gdm.GraphicsDevice != null ? gdm.GraphicsDevice.PresentationParameters.IsFullScreen : gdm.IsFullScreen;
                forced = !now;
                gdm.IsFullScreen = forced.Value;
                gdm.ApplyChanges();
            }
            catch (Exception e)
            {
                Boot.Note("Display: could not switch fullscreen: " + e.Message);
            }
        }
    }
}
