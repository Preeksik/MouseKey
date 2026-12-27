// MouseKey - control the mouse from the keyboard, enabled automatically when no mouse is connected.
// Sticks to C# 5 / .NET Framework 4.x so the compiler built into Windows can build it (build.bat).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;
using Timer = System.Windows.Forms.Timer;

[assembly: AssemblyTitle("MouseKey")]
[assembly: AssemblyProduct("MouseKey")]
[assembly: AssemblyVersion("1.2.0.0")]

namespace MouseKey
{
    enum Act { Up, Down, Left, Right, LeftClick, RightClick, MiddleClick, ScrollUp, ScrollDown }

    // ---------------------------------------------------------------- Windows API
    static class Native
    {
        public delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)]
        public struct KBDLLHOOKSTRUCT { public int vkCode, scanCode, flags, time; public IntPtr extra; }
        [StructLayout(LayoutKind.Sequential)]
        public struct MOUSEINPUT { public int dx, dy, data; public uint flags, time; public IntPtr extra; }
        [StructLayout(LayoutKind.Sequential)] public struct INPUT { public int type; public MOUSEINPUT mi; }
        [StructLayout(LayoutKind.Sequential)] public struct RAWDEV { public IntPtr handle; public uint type; }
        [StructLayout(LayoutKind.Sequential)]
        public struct MOUSEKEYS { public int cbSize, flags, maxSpeed, timeToMax, ctrlSpeed, r1, r2; }

        [DllImport("user32.dll", SetLastError = true)]
        public static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr module, uint thread);
        [DllImport("user32.dll")] public static extern bool UnhookWindowsHookEx(IntPtr hook);
        [DllImport("user32.dll")] public static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr w, IntPtr l);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr GetModuleHandle(string name);
        [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int vk);
        [DllImport("user32.dll")] public static extern short GetKeyState(int vk);
        [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
        [DllImport("user32.dll")] public static extern int GetSystemMetrics(int i);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll", SetLastError = true)] public static extern uint SendInput(uint n, INPUT[] inputs, int size);
        [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, IntPtr extra);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern uint MapVirtualKey(uint code, uint type);
        [DllImport("user32.dll", SetLastError = true)]
        public static extern int GetRawInputDeviceList([In, Out] RAWDEV[] list, ref uint count, uint size);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern int GetRawInputDeviceInfo(IntPtr dev, uint cmd, StringBuilder data, ref uint size);
        [DllImport("user32.dll")]
        public static extern bool SystemParametersInfo(uint action, uint param, ref MOUSEKEYS data, uint ini);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int RegisterWindowMessage(string s);
        [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr ctx);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr CreateFile(string name, uint access, uint share, IntPtr sec, uint disp, uint flags, IntPtr tmpl);
        [DllImport("kernel32.dll")] public static extern bool CloseHandle(IntPtr h);
        [DllImport("hid.dll")] public static extern bool HidD_GetProductString(IntPtr h, byte[] buf, int len);
    }

    // ---------------------------------------------------------------- key names
    static class KeyNames
    {
        static readonly Dictionary<int, string> Names = new Dictionary<int, string>
        {
            {0x08,"Backspace"},{0x09,"Tab"},{0x0D,"Enter"},{0x13,"Pause"},{0x14,"Caps Lock"},{0x1B,"Esc"},{0x20,"Space"},
            {0x21,"Page Up"},{0x22,"Page Down"},{0x23,"End"},{0x24,"Home"},
            {0x25,"Left Arrow"},{0x26,"Up Arrow"},{0x27,"Right Arrow"},{0x28,"Down Arrow"},
            {0x2C,"Print Screen"},{0x2D,"Insert"},{0x2E,"Delete"},{0x5B,"Left Win"},{0x5C,"Right Win"},{0x5D,"Menu"},
            {0x6A,"Num *"},{0x6B,"Num +"},{0x6D,"Num -"},{0x6E,"Num ."},{0x6F,"Num /"},{0x90,"Num Lock"},{0x91,"Scroll Lock"},
            {0xA0,"Left Shift"},{0xA1,"Right Shift"},{0xA2,"Left Ctrl"},{0xA3,"Right Ctrl"},{0xA4,"Left Alt"},{0xA5,"Right Alt"}
        };

        public static string Get(int vk)
        {
            string s;
            if (vk == 0) return "(none)";
            if (Names.TryGetValue(vk, out s)) return s;
            if (vk >= 0x60 && vk <= 0x69) return "Num " + (vk - 0x60);
            if (vk >= 0x70 && vk <= 0x87) return "F" + (vk - 0x6F);
            uint c = Native.MapVirtualKey((uint)vk, 2) & 0x7FFF;
            if (c > 32) return char.ToUpper((char)c).ToString();
            return ((Keys)vk).ToString();
        }

        public static string Combo(int mods, int vk)
        {
            return ((mods & 1) != 0 ? "Ctrl + " : "") + ((mods & 2) != 0 ? "Alt + " : "") +
                   ((mods & 4) != 0 ? "Shift + " : "") + ((mods & 8) != 0 ? "Win + " : "") + Get(vk);
        }
    }

    // ---------------------------------------------------------------- settings
    class Settings
    {
        public Dictionary<Act, int> Keys = new Dictionary<Act, int>();
        public int ToggleMods, ToggleKey, Speed;   // mods: 1 Ctrl, 2 Alt, 4 Shift, 8 Win
        public bool Auto, QuitForGames;
        public List<string> Games = new List<string>(GameGuard.Defaults);
        // user's choices in the device list: unticked / ticked by hand
        public HashSet<string> Ignored = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> Accepted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public bool CountsAsMouse(MouseDevice d)
        {
            if (Accepted.Contains(d.Id)) return true;
            return !Ignored.Contains(d.Id) && !d.LooksLikeKeyboard;
        }

        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string RunName = "MouseKey";

        static string FilePath
        {
            get
            {
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                                    "MouseKey", "settings.ini");
            }
        }

        public Settings() { ResetKeys(); Speed = 5; Auto = true; QuitForGames = true; }

        public void ResetKeys()
        {
            ToggleMods = 1 | 2; ToggleKey = 'M';
            Keys[Act.Up] = 0x26; Keys[Act.Down] = 0x28; Keys[Act.Left] = 0x25; Keys[Act.Right] = 0x27;
            Keys[Act.LeftClick] = 0xA3;   // Right Ctrl
            Keys[Act.RightClick] = 0xA1;  // Right Shift
            Keys[Act.MiddleClick] = 0;
            Keys[Act.ScrollUp] = 0x21; Keys[Act.ScrollDown] = 0x22;
        }

        public static Settings Load()
        {
            Settings s = new Settings();
            try
            {
                if (!File.Exists(FilePath)) return s;
                foreach (string line in File.ReadAllLines(FilePath))
                {
                    int eq = line.IndexOf('=');
                    if (eq < 0) continue;
                    string k = line.Substring(0, eq), v = line.Substring(eq + 1);
                    if (k == "Ignored") { s.Ignored.Add(v); continue; }
                    if (k == "Accepted") { s.Accepted.Add(v); continue; }
                    if (k == "Game") { s.Games.Add(v); continue; }
                    int n; Act a;
                    if (!int.TryParse(v, out n)) continue;
                    if (k == "ToggleMods") { if ((n & 15) != 0) s.ToggleMods = n & 15; }
                    else if (k == "ToggleKey") { if (n > 0 && n < 255) s.ToggleKey = n; }
                    else if (k == "Speed") s.Speed = Math.Max(1, Math.Min(10, n));
                    else if (k == "Auto") s.Auto = n != 0;
                    else if (k == "QuitForGames") s.QuitForGames = n != 0;
                    else if (k == "GameListSaved") s.Games.Clear();   // the saved list replaces the defaults
                    else if (Enum.TryParse(k, out a) && Enum.IsDefined(typeof(Act), a) && n >= 0 && n < 255) s.Keys[a] = n;
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return s;
        }

        public void Save()
        {
            List<string> l = new List<string>();
            l.Add("ToggleMods=" + ToggleMods); l.Add("ToggleKey=" + ToggleKey);
            l.Add("Speed=" + Speed); l.Add("Auto=" + (Auto ? 1 : 0));
            foreach (KeyValuePair<Act, int> p in Keys) l.Add(p.Key + "=" + p.Value);
            l.Add("QuitForGames=" + (QuitForGames ? 1 : 0));
            l.Add("GameListSaved=1");
            foreach (string g in Games) l.Add("Game=" + g);
            foreach (string i in Ignored) l.Add("Ignored=" + i);
            foreach (string i in Accepted) l.Add("Accepted=" + i);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                File.WriteAllLines(FilePath, l.ToArray());
            }
            catch (Exception e) { MessageBox.Show("Could not save settings: " + e.Message, "MouseKey"); }
        }

        public static bool Autostart
        {
            get
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey))
                    return k != null && k.GetValue(RunName) != null;
            }
            set
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (value) k.SetValue(RunName, "\"" + Application.ExecutablePath + "\" --tray");
                    else k.DeleteValue(RunName, false);
                }
            }
        }
    }

    // ---------------------------------------------------------------- games with anti-cheat
    // MouseKey does not hide from anti-cheat software. It gets out of the way: it quits when a listed game runs.
    static class GameGuard
    {
        public static readonly string[] Defaults =
        {
            "cs2", "VALORANT", "VALORANT-Win64-Shipping", "LeagueClient", "League of Legends",
            "FortniteClient-Win64-Shipping", "r5apex", "r5apex_dx12", "RainbowSix", "RainbowSix_Vulkan",
            "TslGame", "EscapeFromTarkov", "RustClient", "Overwatch", "cod", "destiny2"
        };

        // Accepts "game", "game.exe" or a full path.
        public static string Clean(string line)
        {
            string n = line.Trim().Trim('"');
            n = n.Substring(n.LastIndexOfAny(new[] { '\\', '/' }) + 1);
            if (n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) n = n.Substring(0, n.Length - 4);
            return n.Trim();
        }

        // Name of a running game from the list, or null.
        public static string FindRunning(Settings cfg)
        {
            if (!cfg.QuitForGames || cfg.Games.Count == 0) return null;
            HashSet<string> games = new HashSet<string>(cfg.Games, StringComparer.OrdinalIgnoreCase);
            string found = null;
            foreach (Process p in Process.GetProcesses())
            {
                try { if (found == null && games.Contains(p.ProcessName)) found = p.ProcessName; }
                catch (InvalidOperationException) { }         // the process has just exited
                finally { p.Dispose(); }
            }
            return found;
        }
    }

    class GameListForm : Form
    {
        readonly TextBox box = new TextBox { Multiline = true, AcceptsReturn = true, ScrollBars = ScrollBars.Vertical, Width = 340, Height = 260, AccessibleName = "Game list" };

        public GameListForm(IEnumerable<string> games)
        {
            SuspendLayout();
            Text = "Games";
            Font = new Font("Segoe UI", 9f);
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Padding = new Padding(12);

            FlowLayoutPanel f = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false, Dock = DockStyle.Fill };
            f.Controls.Add(new Label { Text = "One program name per line, e.g. cs2.exe.\nYou can find the name in Task Manager, on the Details tab.", AutoSize = true, Margin = new Padding(3, 0, 3, 6) });
            f.Controls.Add(box);
            FlowLayoutPanel b = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0, 6, 0, 0) };
            Button ok = new Button { Text = "Save", DialogResult = DialogResult.OK, AutoSize = true };
            Button cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };
            Button defaults = new Button { Text = "Restore default list", AutoSize = true };
            defaults.Click += delegate { Fill(GameGuard.Defaults); };
            b.Controls.Add(ok); b.Controls.Add(cancel); b.Controls.Add(defaults);
            f.Controls.Add(b);
            Controls.Add(f);
            CancelButton = cancel;
            ResumeLayout(true);
            Fill(games);
        }

        void Fill(IEnumerable<string> games)
        {
            StringBuilder sb = new StringBuilder();
            foreach (string g in games) sb.Append(g).Append(".exe\r\n");
            box.Text = sb.ToString();
            box.Select(0, 0);
        }

        public List<string> Games
        {
            get
            {
                List<string> l = new List<string>();
                foreach (string line in box.Lines)
                {
                    string n = GameGuard.Clean(line);
                    if (n != "" && !n.Equals("MouseKey", StringComparison.OrdinalIgnoreCase) && !l.Contains(n)) l.Add(n);
                }
                return l;
            }
        }
    }

    // ---------------------------------------------------------------- mouse detection
    class MouseDevice
    {
        public string Id, Name;

        // Gaming keyboards often also register as a mouse. We recognize them by name.
        public bool LooksLikeKeyboard
        {
            get
            {
                string n = Name.ToLowerInvariant();
                return (n.Contains("keyboard") || n.Contains("klawiatura")) &&
                       !n.Contains("mouse") && !n.Contains("mysz") && !n.Contains("touchpad") && !n.Contains("trackpad");
            }
        }
    }

    static class MouseDetector
    {
        static readonly Dictionary<string, string> NameCache = new Dictionary<string, string>();

        // null = the list could not be read (nothing is changed then)
        public static List<MouseDevice> List()
        {
            uint size = (uint)Marshal.SizeOf(typeof(Native.RAWDEV)), count = 0;
            if (Native.GetRawInputDeviceList(null, ref count, size) < 0) return null;
            count += 8;
            Native.RAWDEV[] devs = new Native.RAWDEV[count];
            int got = Native.GetRawInputDeviceList(devs, ref count, size);
            if (got < 0) return null;

            List<MouseDevice> result = new List<MouseDevice>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < got; i++)
            {
                if (devs[i].type != 0) continue;             // 0 = mouse, 1 = keyboard, 2 = other HID
                uint len = 1024;
                StringBuilder sb = new StringBuilder(1024);
                if (Native.GetRawInputDeviceInfo(devs[i].handle, 0x20000007, sb, ref len) <= 0) continue;
                string path = sb.ToString();
                string upper = path.ToUpperInvariant();
                if (upper.Contains("ROOT#")) continue;       // virtual system mouse (e.g. Remote Desktop)
                string[] p = path.Split('#');
                string id = p.Length >= 2 ? p[0] + "#" + p[1] : path;
                if (!seen.Add(id)) continue;
                result.Add(new MouseDevice { Id = id, Name = FriendlyName(path, p) });
            }
            return result;
        }

        static string FriendlyName(string path, string[] parts)
        {
            string name;
            if (NameCache.TryGetValue(path, out name)) return name;
            name = "";
            IntPtr h = Native.CreateFile(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
            if (h != new IntPtr(-1))
            {
                try
                {
                    byte[] buf = new byte[252];
                    if (Native.HidD_GetProductString(h, buf, buf.Length))
                        name = Encoding.Unicode.GetString(buf).Split('\0')[0].Trim();
                }
                finally { Native.CloseHandle(h); }
            }
            if (name == "" && parts.Length >= 3)
            {
                try
                {
                    string bus = parts[0].Substring(parts[0].LastIndexOf('\\') + 1);
                    using (RegistryKey k = Registry.LocalMachine.OpenSubKey(
                        @"SYSTEM\CurrentControlSet\Enum\" + bus + "\\" + parts[1] + "\\" + parts[2]))
                    {
                        string d = k == null ? null : k.GetValue("DeviceDesc") as string;
                        if (d != null) name = d.Substring(d.LastIndexOf(';') + 1);
                    }
                }
                catch (Exception) { }                         // display name only, not critical
            }
            if (name == "") name = "Mouse";
            if (parts.Length >= 2) name += "   [" + parts[1] + "]";
            NameCache[path] = name;
            return name;
        }
    }

    // ---------------------------------------------------------------- engine: keyboard -> mouse
    class Engine : IDisposable
    {
        readonly Settings cfg;
        readonly Native.HookProc proc;               // keeps the delegate alive for the GC
        readonly IntPtr hook;
        readonly HashSet<int> down = new HashSet<int>();       // physically pressed
        readonly HashSet<int> swallowed = new HashSet<int>();  // intercepted, so the system never sees them
        readonly HashSet<Act> held = new HashSet<Act>();
        readonly Dictionary<int, Act> heldKey = new Dictionary<int, Act>();
        readonly Dictionary<Act, uint> pressed = new Dictionary<Act, uint>(); // button -> release flag
        readonly Timer timer = new Timer { Interval = 10 };
        readonly Stopwatch clock = Stopwatch.StartNew();
        double last, moveStart, nextScroll, fracX, fracY;
        bool moving;
        IntPtr foreground;
        Native.MOUSEKEYS oldMouseKeys;
        bool cursorForced, forcedNumLock;

        public bool Active { get; private set; }
        public event Action ToggleRequested;

        // Key capture for the settings window: (mods, key); key 0 = cancelled.
        Action<int, int> capture;
        bool captureCombo;
        public Action CaptureNeedsModifier;

        public Engine(Settings s)
        {
            cfg = s;
            proc = Hook;
            hook = Native.SetWindowsHookEx(13, proc, Native.GetModuleHandle(null), 0);
            if (hook == IntPtr.Zero) throw new System.ComponentModel.Win32Exception();
            timer.Tick += delegate { Tick(); };
        }

        public void Capture(bool combo, Action<int, int> done) { ReleaseAll(); captureCombo = combo; capture = done; }
        public void CancelCapture() { capture = null; }

        public void SetActive(bool on)
        {
            if (on == Active) return;
            Active = on;
            if (!on) ReleaseAll();
            ForceCursor(on);
        }

        static bool IsDown(int vk) { return (Native.GetAsyncKeyState(vk) & 0x8000) != 0; }

        // Right Alt (AltGr) deliberately does not count: it types accented letters.
        static int Mods()
        {
            bool altGr = IsDown(0xA5);
            return ((IsDown(0xA3) || (IsDown(0xA2) && !altGr)) ? 1 : 0) | (IsDown(0xA4) ? 2 : 0) |
                   (IsDown(0x10) ? 4 : 0) | ((IsDown(0x5B) || IsDown(0x5C)) ? 8 : 0);
        }

        static bool IsModifier(int vk) { return (vk >= 0xA0 && vk <= 0xA5) || (vk >= 0x10 && vk <= 0x12) || vk == 0x5B || vk == 0x5C; }
        static bool IsMove(Act a) { return a <= Act.Right; }

        IntPtr Hook(int code, IntPtr w, IntPtr l)
        {
            if (code >= 0)
            {
                Native.KBDLLHOOKSTRUCT k = (Native.KBDLLHOOKSTRUCT)Marshal.PtrToStructure(l, typeof(Native.KBDLLHOOKSTRUCT));
                int vk = k.vkCode;
                if ((vk == 0xA2 || vk == 0xA4) && (k.flags & 1) != 0) vk++;   // "extended" flag = right Ctrl / Alt
                if (Handle(vk, (k.flags & 0x80) == 0)) return new IntPtr(1);
            }
            return Native.CallNextHookEx(hook, code, w, l);
        }

        // true = key intercepted
        bool Handle(int vk, bool isDown)
        {
            if (vk == 0xE8) return false;
            if (!isDown)
            {
                down.Remove(vk);
                Act a;
                if (heldKey.TryGetValue(vk, out a)) { heldKey.Remove(vk); Release(a); }
                return swallowed.Remove(vk);
            }

            bool repeat = !down.Add(vk);
            if (repeat)
            {
                Act a;
                // auto-repeat resumes movement stopped by a window change
                if (heldKey.TryGetValue(vk, out a) && IsMove(a) && Active) StartMove(a);
                return swallowed.Contains(vk);
            }

            if (capture != null)
            {
                int m = Mods();
                if (captureCombo && IsModifier(vk)) return false;
                swallowed.Add(vk);
                if (vk == 0x1B) FinishCapture(0, 0);
                else if (captureCombo && m == 0) { if (CaptureNeedsModifier != null) CaptureNeedsModifier(); }
                else FinishCapture(captureCombo ? m : 0, vk);
                return true;
            }

            int mods = Mods();
            if (vk == cfg.ToggleKey && mods == cfg.ToggleMods)
            {
                swallowed.Add(vk);
                // dummy key: without it, releasing Alt/Win would open a menu
                Native.keybd_event(0xE8, 0, 0, IntPtr.Zero);
                Native.keybd_event(0xE8, 0, 2, IntPtr.Zero);
                if (ToggleRequested != null) ToggleRequested();
                return true;
            }

            if (!Active) return false;
            foreach (KeyValuePair<Act, int> p in cfg.Keys)
            {
                if (p.Value != vk) continue;
                // Ctrl/Alt/Win + a movement or scroll key is a system shortcut, e.g. Win+Arrow
                bool click = p.Key >= Act.LeftClick && p.Key <= Act.MiddleClick;
                if (!click && (mods & (1 | 2 | 8)) != 0) return false;
                swallowed.Add(vk);
                heldKey[vk] = p.Key;
                Press(p.Key);
                return true;
            }
            return false;
        }

        void FinishCapture(int mods, int vk)
        {
            Action<int, int> c = capture;
            capture = null;
            c(mods, vk);
        }

        double Now { get { return clock.Elapsed.TotalSeconds; } }

        void Press(Act a)
        {
            if (IsMove(a)) StartMove(a);
            else if (a == Act.ScrollUp || a == Act.ScrollDown)
            {
                held.Add(a);
                Scroll(a);
                nextScroll = Now + 0.3;
            }
            else
            {
                bool swap = Native.GetSystemMetrics(23) != 0;  // buttons swapped in Windows settings
                bool left = (a == Act.LeftClick) != swap;
                uint f = a == Act.MiddleClick ? 0x20u : left ? 0x2u : 0x8u;
                pressed[a] = f << 1;
                held.Add(a);
                Send(0, 0, 0, f);
            }
            if (!timer.Enabled) { last = Now; foreground = Native.GetForegroundWindow(); timer.Start(); }
        }

        void StartMove(Act a)
        {
            if (!held.Add(a)) return;
            if (!moving)
            {
                moving = true;
                moveStart = Now;
                fracX = fracY = 0;
                Move(a == Act.Left ? -1 : a == Act.Right ? 1 : 0, a == Act.Up ? -1 : a == Act.Down ? 1 : 0);
            }
            if (!timer.Enabled) { last = Now; foreground = Native.GetForegroundWindow(); timer.Start(); }
        }

        void Release(Act a)
        {
            held.Remove(a);
            uint f;
            if (pressed.TryGetValue(a, out f)) { pressed.Remove(a); Send(0, 0, 0, f); }
        }

        void ReleaseAll()
        {
            foreach (Act a in new List<Act>(held)) Release(a);
            heldKey.Clear();
        }

        void Tick()
        {
            double now = Now, dt = Math.Min(0.05, now - last);
            last = now;

            Native.POINT p;
            if (!Native.GetCursorPos(out p)) ReleaseAll();     // lock screen or UAC prompt

            // After a window change we may have missed the key release: stop moving.
            IntPtr fg = Native.GetForegroundWindow();
            if (fg != foreground)
            {
                foreground = fg;
                foreach (Act a in new List<Act>(held)) if (!pressed.ContainsKey(a)) held.Remove(a);
            }

            if (held.Count == 0) { moving = false; timer.Stop(); return; }

            int dx = (held.Contains(Act.Right) ? 1 : 0) - (held.Contains(Act.Left) ? 1 : 0);
            int dy = (held.Contains(Act.Down) ? 1 : 0) - (held.Contains(Act.Up) ? 1 : 0);
            moving = held.Contains(Act.Up) || held.Contains(Act.Down) || held.Contains(Act.Left) || held.Contains(Act.Right);
            if (dx != 0 || dy != 0)
            {
                double t = Math.Min(1, (now - moveStart) / 0.9), max = 250.0 * cfg.Speed;
                double v = (60 + (max - 60) * t * t) * dt;
                if (dx != 0 && dy != 0) v *= 0.7071;
                fracX += dx * v; fracY += dy * v;
                int ix = (int)fracX, iy = (int)fracY;
                fracX -= ix; fracY -= iy;
                if (ix != 0 || iy != 0) Move(ix, iy);
            }

            if (now >= nextScroll)
            {
                if (held.Contains(Act.ScrollUp)) Scroll(Act.ScrollUp);
                if (held.Contains(Act.ScrollDown)) Scroll(Act.ScrollDown);
                nextScroll = now + 0.06;
            }
        }

        static void Scroll(Act a) { Send(0, 0, a == Act.ScrollUp ? 120 : -120, 0x800); }

        static void Move(int dx, int dy)
        {
            // Physical pixels, so movement is even across monitors with different scaling (Windows 10+).
            IntPtr old = IntPtr.Zero;
            try { old = Native.SetThreadDpiAwarenessContext(new IntPtr(-4)); } catch (EntryPointNotFoundException) { }
            try
            {
                Native.POINT p;
                if (!Native.GetCursorPos(out p)) return;
                int vx = Native.GetSystemMetrics(76), vy = Native.GetSystemMetrics(77);
                int vw = Native.GetSystemMetrics(78), vh = Native.GetSystemMetrics(79);
                if (vw <= 0 || vh <= 0) return;
                long x = Math.Max(0, Math.Min(vw - 1, p.X + dx - vx)), y = Math.Max(0, Math.Min(vh - 1, p.Y + dy - vy));
                Send((int)((x * 65536 + vw - 1) / vw), (int)((y * 65536 + vh - 1) / vh), 0, 0x1 | 0x8000 | 0x4000);
            }
            finally { if (old != IntPtr.Zero) Native.SetThreadDpiAwarenessContext(old); }
        }

        static void Send(int x, int y, int data, uint flags)
        {
            Native.INPUT[] i = new Native.INPUT[1];
            i[0].mi.dx = x; i[0].mi.dy = y; i[0].mi.data = data; i[0].mi.flags = flags;
            Native.SendInput(1, i, Marshal.SizeOf(typeof(Native.INPUT)));
        }

        // With no mouse, Windows hides the cursor. Turning on the built-in Mouse Keys shows it.
        // Flag 0x80 is chosen so the numeric keypad keeps working normally. Nothing is saved permanently.
        public void ForceCursor(bool on)
        {
            uint size = (uint)Marshal.SizeOf(typeof(Native.MOUSEKEYS));
            bool num = (Native.GetKeyState(0x90) & 1) != 0;
            if (on)
            {
                if (cursorForced && num == forcedNumLock) return;
                if (!cursorForced)
                {
                    oldMouseKeys = new Native.MOUSEKEYS { cbSize = (int)size };
                    if (!Native.SystemParametersInfo(0x36, size, ref oldMouseKeys, 0)) return;
                    if ((oldMouseKeys.flags & 1) != 0) return;  // already enabled by the user
                }
                Native.MOUSEKEYS mk = oldMouseKeys;
                mk.flags = (mk.flags | 1 | 2) & ~0x80;
                if (!num) mk.flags |= 0x80;
                cursorForced = Native.SystemParametersInfo(0x37, size, ref mk, 0);
                forcedNumLock = num;
            }
            else if (cursorForced)
            {
                Native.SystemParametersInfo(0x37, size, ref oldMouseKeys, 0);
                cursorForced = false;
            }
        }

        public void Dispose()
        {
            SetActive(false);
            timer.Dispose();
            Native.UnhookWindowsHookEx(hook);
        }
    }

    // ---------------------------------------------------------------- short on-screen message
    class Overlay : Form
    {
        readonly Timer hide = new Timer { Interval = 1600 };
        readonly Label text = new Label { AutoSize = true, ForeColor = Color.White, Padding = new Padding(18, 11, 18, 11) };

        public Overlay()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            BackColor = Color.FromArgb(32, 32, 32);
            Opacity = 0.92;
            Font = new Font("Segoe UI", 12f);
            Controls.Add(text);
            hide.Tick += delegate { hide.Stop(); Hide(); };
        }

        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams
        {
            get { CreateParams c = base.CreateParams; c.ExStyle |= 0x08000000 | 0x80 | 0x20 | 0x8; return c; }
        }

        public void Popup(string s)
        {
            text.Text = s;
            ClientSize = text.PreferredSize;
            Rectangle r = Screen.PrimaryScreen.WorkingArea;
            Location = new Point(r.Left + (r.Width - Width) / 2, r.Bottom - Height - 40);
            hide.Stop();
            Show();
            hide.Start();
        }
    }

    // ---------------------------------------------------------------- settings window and app logic
    class MainForm : Form
    {
        static readonly KeyValuePair<Act, string>[] Rows =
        {
            new KeyValuePair<Act, string>(Act.Up, "Move up"),
            new KeyValuePair<Act, string>(Act.Down, "Move down"),
            new KeyValuePair<Act, string>(Act.Left, "Move left"),
            new KeyValuePair<Act, string>(Act.Right, "Move right"),
            new KeyValuePair<Act, string>(Act.LeftClick, "Left click"),
            new KeyValuePair<Act, string>(Act.RightClick, "Right click"),
            new KeyValuePair<Act, string>(Act.MiddleClick, "Middle click"),
            new KeyValuePair<Act, string>(Act.ScrollUp, "Scroll up"),
            new KeyValuePair<Act, string>(Act.ScrollDown, "Scroll down")
        };
        public static readonly int ShowMsg = Native.RegisterWindowMessage("MouseKey.Show");

        readonly Settings cfg = Settings.Load();
        readonly Engine engine;
        readonly Overlay overlay = new Overlay();
        readonly NotifyIcon tray = new NotifyIcon();
        readonly Icon iconOn = MakeIcon(Color.FromArgb(22, 150, 80)), iconOff = MakeIcon(Color.FromArgb(110, 110, 110));
        readonly Timer poll = new Timer { Interval = 1500 }, debounce = new Timer { Interval = 600 };
        readonly Dictionary<Act, Button> keyButtons = new Dictionary<Act, Button>();
        readonly Button toggleKeyButton = KeyButton("Turn mouse mode on / off");
        readonly Button modeButton = new Button { AutoSize = true, Padding = new Padding(8, 3, 8, 3), Anchor = AnchorStyles.Left };
        readonly Label status = new Label { AutoSize = true, Margin = new Padding(3, 0, 3, 6) };
        readonly Label hint = new Label { AutoSize = true, Margin = new Padding(3, 6, 3, 6) };
        readonly CheckedListBox devices = new CheckedListBox { CheckOnClick = true, IntegralHeight = false, Dock = DockStyle.Fill };
        readonly ToolStripMenuItem trayToggle = new ToolStripMenuItem();
        const string DefaultHint = "Click a key field and press the new key. Esc cancels.";
        List<MouseDevice> mice = new List<MouseDevice>();
        string deviceKey;
        bool? present;
        bool startHidden, exiting, fillingList, trayTipShown, leaving;

        public MainForm(bool hidden)
        {
            startHidden = hidden;
            engine = new Engine(cfg);
            engine.ToggleRequested += delegate { SetMode(!engine.Active, null); };
            engine.CaptureNeedsModifier = delegate
            {
                hint.Text = "This must be a combination, e.g. Ctrl + Alt + M (Right Alt does not count).";
                hint.ForeColor = Color.Firebrick;
            };
            BuildUi();
            IntPtr force = Handle;    // the handle is needed even while the window is hidden
            GC.KeepAlive(force);

            debounce.Tick += delegate { debounce.Stop(); CheckMouse(); };
            poll.Tick += delegate { if (CheckGames()) return; CheckMouse(); if (engine.Active) engine.ForceCursor(true); };
            CheckMouse();
            poll.Start();
        }

        static Button KeyButton(string name)
        {
            return new Button { AccessibleName = name, Width = 190, Height = 27, Margin = new Padding(3, 2, 3, 2) };
        }

        static TableLayoutPanel Table(int cols)
        {
            return new TableLayoutPanel { ColumnCount = cols, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill };
        }

        static Label Lbl(string s) { return new Label { Text = s, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 3, 16, 3) }; }

        void BuildUi()
        {
            SuspendLayout();
            Text = "MouseKey";
            Font = new Font("Segoe UI", 9f);
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Padding = new Padding(12);

            TableLayoutPanel root = Table(2);
            Controls.Add(root);

            status.Font = new Font("Segoe UI", 11f, FontStyle.Bold);
            root.Controls.Add(status, 0, 0); root.SetColumnSpan(status, 2);
            root.Controls.Add(modeButton, 0, 1); root.SetColumnSpan(modeButton, 2);
            modeButton.Click += delegate { SetMode(!engine.Active, null); };

            // left column: keys
            GroupBox g1 = new GroupBox { Text = "Keys", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill, Padding = new Padding(8), Margin = new Padding(3, 10, 6, 3) };
            TableLayoutPanel t = Table(2);
            g1.Controls.Add(t);
            t.Controls.Add(Lbl("Turn mouse mode on / off"), 0, 0);
            t.Controls.Add(toggleKeyButton, 1, 0);
            toggleKeyButton.Click += delegate { StartCapture(toggleKeyButton, null); };
            for (int i = 0; i < Rows.Length; i++)
            {
                Act a = Rows[i].Key;
                Button b = KeyButton(Rows[i].Value);
                keyButtons[a] = b;
                b.Click += delegate { StartCapture(b, a); };
                t.Controls.Add(Lbl(Rows[i].Value), 0, i + 1);
                t.Controls.Add(b, 1, i + 1);
            }
            Button reset = new Button { Text = "Restore default keys", AutoSize = true, Margin = new Padding(3, 8, 3, 3) };
            reset.Click += delegate { EndCapture(); cfg.ResetKeys(); cfg.Save(); RefreshUi(); };
            t.Controls.Add(reset, 0, Rows.Length + 1); t.SetColumnSpan(reset, 2);
            root.Controls.Add(g1, 0, 2);

            // right column: everything else
            GroupBox g2 = new GroupBox { Text = "Behavior", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill, Padding = new Padding(8), Margin = new Padding(6, 10, 3, 3) };
            TableLayoutPanel r = Table(1);
            g2.Controls.Add(r);
            CheckBox auto = new CheckBox { Text = "Turn on automatically when there is no mouse", AutoSize = true, Checked = cfg.Auto };
            auto.CheckedChanged += delegate { cfg.Auto = auto.Checked; cfg.Save(); present = null; CheckMouse(); };
            CheckBox start = new CheckBox { Text = "Start with Windows", AutoSize = true, Checked = Settings.Autostart };
            start.CheckedChanged += delegate
            {
                try { Settings.Autostart = start.Checked; }
                catch (Exception e) { MessageBox.Show(this, "Could not change the startup setting: " + e.Message, Text); }
            };
            CheckBox games = new CheckBox { Text = "Quit when a listed game is running", AutoSize = true, Checked = cfg.QuitForGames, Margin = new Padding(3, 5, 3, 3) };
            games.CheckedChanged += delegate { cfg.QuitForGames = games.Checked; cfg.Save(); };
            Button editGames = new Button { Text = "Edit list...", AutoSize = true, AccessibleName = "Edit game list" };
            editGames.Click += delegate
            {
                using (GameListForm g = new GameListForm(cfg.Games))
                    if (g.ShowDialog(this) == DialogResult.OK) { cfg.Games = g.Games; cfg.Save(); }
            };
            FlowLayoutPanel gp = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0) };
            gp.Controls.Add(games); gp.Controls.Add(editGames);
            FlowLayoutPanel sp = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0, 4, 0, 10) };
            NumericUpDown speed = new NumericUpDown { Minimum = 1, Maximum = 10, Value = cfg.Speed, Width = 55, AccessibleName = "Cursor speed" };
            speed.ValueChanged += delegate { cfg.Speed = (int)speed.Value; cfg.Save(); };
            sp.Controls.Add(new Label { Text = "Cursor speed (1-10)", AutoSize = true, Margin = new Padding(3, 6, 6, 0) });
            sp.Controls.Add(speed);
            r.Controls.Add(auto); r.Controls.Add(start); r.Controls.Add(gp); r.Controls.Add(sp);
            r.Controls.Add(new Label { Text = "Ticked devices count as a mouse.\nUntick anything that is not one or should be ignored:", AutoSize = true, Margin = new Padding(3, 0, 3, 4) });
            devices.MinimumSize = new Size(330, 120);
            devices.HorizontalScrollbar = true;
            devices.AccessibleName = "Detected mice";
            devices.ItemCheck += DeviceChecked;
            r.Controls.Add(devices);
            r.RowStyles.Add(new RowStyle()); r.RowStyles.Add(new RowStyle()); r.RowStyles.Add(new RowStyle());
            r.RowStyles.Add(new RowStyle()); r.RowStyles.Add(new RowStyle()); r.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.Controls.Add(g2, 1, 2);

            hint.Text = DefaultHint;
            root.Controls.Add(hint, 0, 3); root.SetColumnSpan(hint, 2);

            FlowLayoutPanel bottom = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill, Margin = new Padding(0) };
            Button exit = new Button { Text = "Quit", AutoSize = true };
            exit.Click += delegate { Exit(); };
            Button hide = new Button { Text = "Hide window (keeps running)", AutoSize = true };
            hide.Click += delegate { Close(); };
            bottom.Controls.Add(exit); bottom.Controls.Add(hide);
            root.Controls.Add(bottom, 0, 4); root.SetColumnSpan(bottom, 2);

            ContextMenuStrip menu = new ContextMenuStrip();
            trayToggle.Click += delegate { SetMode(!engine.Active, null); };
            menu.Items.Add(trayToggle);
            menu.Items.Add("Settings", null, delegate { ShowWindow(); });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Quit", null, delegate { Exit(); });
            tray.ContextMenuStrip = menu;
            tray.DoubleClick += delegate { ShowWindow(); };
            ResumeLayout(true);
            RefreshUi();
            tray.Visible = true;
        }

        static Icon MakeIcon(Color c)
        {
            using (Bitmap b = new Bitmap(32, 32))
            {
                using (Graphics g = Graphics.FromImage(b))
                using (Brush bg = new SolidBrush(c))
                {
                    g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                    g.FillEllipse(bg, 0, 0, 31, 31);
                    g.FillPolygon(Brushes.White, new[] { new Point(11, 6), new Point(11, 24), new Point(15, 20), new Point(18, 27), new Point(21, 25), new Point(18, 19), new Point(24, 19) });
                }
                return Icon.FromHandle(b.GetHicon());
            }
        }

        // ---- key assignment
        void StartCapture(Button b, Act? a)
        {
            EndCapture();
            b.Text = a == null ? "Press a combination..." : "Press a key...";
            engine.Capture(a == null, delegate(int mods, int vk)
            {
                // called from the keyboard hook, so the real work is deferred
                BeginInvoke((MethodInvoker)delegate { Captured(a, mods, vk); });
            });
        }

        void EndCapture() { engine.CancelCapture(); RefreshUi(); }

        void Captured(Act? a, int mods, int vk)
        {
            string note = null;
            if (vk != 0)
            {
                if (a == null) { cfg.ToggleMods = mods; cfg.ToggleKey = vk; }
                else
                {
                    foreach (KeyValuePair<Act, string> row in Rows)
                        if (row.Key != a.Value && cfg.Keys[row.Key] == vk)
                        {
                            cfg.Keys[row.Key] = 0;
                            note = KeyNames.Get(vk) + " was already in use. Now without a key: " + row.Value + ".";
                        }
                    cfg.Keys[a.Value] = vk;
                }
                cfg.Save();
            }
            RefreshUi();
            if (note != null) { hint.Text = note; hint.ForeColor = Color.Firebrick; }
        }

        protected override void OnDeactivate(EventArgs e) { base.OnDeactivate(e); EndCapture(); }

        void RefreshUi()
        {
            foreach (KeyValuePair<Act, Button> p in keyButtons) p.Value.Text = KeyNames.Get(cfg.Keys[p.Key]);
            string combo = KeyNames.Combo(cfg.ToggleMods, cfg.ToggleKey);
            toggleKeyButton.Text = combo;
            hint.Text = DefaultHint;
            hint.ForeColor = SystemColors.ControlText;
            bool on = engine.Active;
            status.Text = (on ? "Mouse mode: ON" : "Mouse mode: off") + "   |   " +
                          (present == false ? "No mouse detected" : "Mouse connected");
            status.ForeColor = on ? Color.FromArgb(16, 120, 62) : SystemColors.ControlText;
            modeButton.Text = (on ? "Turn mouse mode off" : "Turn mouse mode on") + "  (" + combo + ")";
            trayToggle.Text = modeButton.Text;
            tray.Icon = on ? iconOn : iconOff;
            Icon = tray.Icon;
            tray.Text = on ? "MouseKey: on" : "MouseKey: off";
        }

        // ---- mode and detection
        void SetMode(bool on, string reason)
        {
            if (leaving || engine.Active == on) return;
            engine.SetActive(on);
            RefreshUi();
            overlay.Popup((reason == null ? "" : reason + "\n") + (on ? "Mouse mode on" : "Mouse mode off") +
                          "  (" + KeyNames.Combo(cfg.ToggleMods, cfg.ToggleKey) + ")");
        }

        // The keyboard hook is removed at once; the app itself closes after showing the reason.
        bool CheckGames()
        {
            if (leaving) return true;
            string game = GameGuard.FindRunning(cfg);
            if (game == null) return false;
            leaving = true;
            poll.Stop();
            debounce.Stop();
            engine.Dispose();
            foreach (Form f in OwnedForms) f.Close();
            Hide();
            overlay.Popup(game + " is running, so MouseKey is closing");
            Timer t = new Timer { Interval = 1700 };
            t.Tick += delegate { t.Stop(); Exit(); };
            t.Start();
            return true;
        }

        void CheckMouse()
        {
            if (leaving) return;
            List<MouseDevice> now = MouseDetector.List();
            if (now == null) return;
            mice = now;

            StringBuilder key = new StringBuilder();
            foreach (MouseDevice d in mice) key.Append(d.Id).Append('|');
            if (key.ToString() != deviceKey)
            {
                deviceKey = key.ToString();
                fillingList = true;
                devices.Items.Clear();
                foreach (MouseDevice d in mice) devices.Items.Add(d.Name, cfg.CountsAsMouse(d));
                fillingList = false;
            }

            bool any = false;
            foreach (MouseDevice d in mice) if (cfg.CountsAsMouse(d)) any = true;
            if (present == any) return;
            bool first = present == null;
            present = any;
            // React only to changes, so a manual switch lasts until the next change.
            if (cfg.Auto && !any) SetMode(true, "No mouse detected");
            else if (cfg.Auto && !first) SetMode(false, "Mouse connected");
            RefreshUi();
        }

        void DeviceChecked(object sender, ItemCheckEventArgs e)
        {
            if (fillingList || e.Index >= mice.Count) return;
            string id = mice[e.Index].Id;
            if (e.NewValue == CheckState.Checked) { cfg.Ignored.Remove(id); cfg.Accepted.Add(id); }
            else { cfg.Accepted.Remove(id); cfg.Ignored.Add(id); }
            cfg.Save();
            BeginInvoke((MethodInvoker)CheckMouse);
        }

        // ---- window
        void ShowWindow()
        {
            if (leaving) return;
            startHidden = false;
            Show();
            WindowState = FormWindowState.Normal;
            Activate();
            Native.SetForegroundWindow(Handle);
        }

        protected override void SetVisibleCore(bool value) { base.SetVisibleCore(value && !startHidden); }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == ShowMsg && ShowMsg != 0) ShowWindow();
            else if (m.Msg == 0x219) { debounce.Stop(); debounce.Start(); }   // WM_DEVICECHANGE
            base.WndProc(ref m);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!exiting && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                EndCapture();
                Hide();
                if (!trayTipShown)
                {
                    trayTipShown = true;
                    tray.ShowBalloonTip(4000, "MouseKey", "Still running in the background. Start it again to open the settings.", ToolTipIcon.Info);
                }
            }
            base.OnFormClosing(e);
        }

        void Exit() { exiting = true; Close(); Application.Exit(); }

        public void Cleanup() { poll.Stop(); debounce.Stop(); engine.Dispose(); tray.Visible = false; tray.Dispose(); }
    }

    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            bool first;
            using (Mutex mutex = new Mutex(true, "MouseKey.SingleInstance", out first))
            {
                if (!first) { Native.PostMessage(new IntPtr(0xFFFF), MainForm.ShowMsg, IntPtr.Zero, IntPtr.Zero); return; }
                Native.SetProcessDPIAware();
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                bool hidden = Array.IndexOf(args, "--tray") >= 0;
                string game = GameGuard.FindRunning(Settings.Load());   // checked before the keyboard hook exists
                if (game != null)
                {
                    if (!hidden) MessageBox.Show(game + " is on your game list and is running, so MouseKey will not start.", "MouseKey");
                    return;
                }
                MainForm f = new MainForm(hidden);
                try { Application.Run(f); }
                finally { f.Cleanup(); }
                GC.KeepAlive(mutex);
            }
        }
    }
}
