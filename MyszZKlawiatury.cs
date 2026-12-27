// MyszZKlawiatury - sterowanie myszą z klawiatury, włączane automatycznie po odłączeniu myszy.
// Zgodne z C# 5 / .NET Framework 4.x, więc skompiluje je kompilator wbudowany w Windows (kompiluj.bat).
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

[assembly: AssemblyTitle("Mysz z klawiatury")]
[assembly: AssemblyProduct("Mysz z klawiatury")]
[assembly: AssemblyVersion("1.0.1.0")]

namespace MyszZKlawiatury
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

    // ---------------------------------------------------------------- nazwy klawiszy
    static class KeyNames
    {
        static readonly Dictionary<int, string> Names = new Dictionary<int, string>
        {
            {0x08,"Backspace"},{0x09,"Tab"},{0x0D,"Enter"},{0x13,"Pause"},{0x14,"Caps Lock"},{0x1B,"Esc"},{0x20,"Spacja"},
            {0x21,"Page Up"},{0x22,"Page Down"},{0x23,"End"},{0x24,"Home"},
            {0x25,"Strzałka w lewo"},{0x26,"Strzałka w górę"},{0x27,"Strzałka w prawo"},{0x28,"Strzałka w dół"},
            {0x2C,"Print Screen"},{0x2D,"Insert"},{0x2E,"Delete"},{0x5B,"Lewy Win"},{0x5C,"Prawy Win"},{0x5D,"Menu"},
            {0x6A,"Num *"},{0x6B,"Num +"},{0x6D,"Num -"},{0x6E,"Num ,"},{0x6F,"Num /"},{0x90,"Num Lock"},{0x91,"Scroll Lock"},
            {0xA0,"Lewy Shift"},{0xA1,"Prawy Shift"},{0xA2,"Lewy Ctrl"},{0xA3,"Prawy Ctrl"},{0xA4,"Lewy Alt"},{0xA5,"Prawy Alt"}
        };

        public static string Get(int vk)
        {
            string s;
            if (vk == 0) return "(brak)";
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

    // ---------------------------------------------------------------- ustawienia
    class Settings
    {
        public Dictionary<Act, int> Keys = new Dictionary<Act, int>();
        public int ToggleMods, ToggleKey, Speed;   // mody: 1 Ctrl, 2 Alt, 4 Shift, 8 Win
        public bool Auto;
        // wybór użytkownika na liście urządzeń: odznaczone / zaznaczone ręcznie
        public HashSet<string> Ignored = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> Accepted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public bool CountsAsMouse(MouseDevice d)
        {
            if (Accepted.Contains(d.Id)) return true;
            return !Ignored.Contains(d.Id) && !d.LooksLikeKeyboard;
        }

        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string RunName = "MyszZKlawiatury";

        static string FilePath
        {
            get
            {
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                                    "MyszZKlawiatury", "ustawienia.ini");
            }
        }

        public Settings() { ResetKeys(); Speed = 5; Auto = true; }

        public void ResetKeys()
        {
            ToggleMods = 1 | 2; ToggleKey = 'M';
            Keys[Act.Up] = 0x26; Keys[Act.Down] = 0x28; Keys[Act.Left] = 0x25; Keys[Act.Right] = 0x27;
            Keys[Act.LeftClick] = 0x14;   // Caps Lock
            Keys[Act.RightClick] = 0xA1;  // prawy Shift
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
                    int n; Act a;
                    if (!int.TryParse(v, out n)) continue;
                    if (k == "ToggleMods") { if ((n & 15) != 0) s.ToggleMods = n & 15; }
                    else if (k == "ToggleKey") { if (n > 0 && n < 255) s.ToggleKey = n; }
                    else if (k == "Speed") s.Speed = Math.Max(1, Math.Min(10, n));
                    else if (k == "Auto") s.Auto = n != 0;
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
            foreach (string i in Ignored) l.Add("Ignored=" + i);
            foreach (string i in Accepted) l.Add("Accepted=" + i);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                File.WriteAllLines(FilePath, l.ToArray());
            }
            catch (Exception e) { MessageBox.Show("Nie udało się zapisać ustawień: " + e.Message, "Mysz z klawiatury"); }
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
                    if (value) k.SetValue(RunName, "\"" + Application.ExecutablePath + "\" --zasobnik");
                    else k.DeleteValue(RunName, false);
                }
            }
        }
    }

    // ---------------------------------------------------------------- wykrywanie myszy
    class MouseDevice
    {
        public string Id, Name;

        // Klawiatury gamingowe często zgłaszają się w systemie także jako mysz. Poznajemy je po nazwie.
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

        // null = nie udało się odczytać listy (wtedy nic nie zmieniamy)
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
                if (devs[i].type != 0) continue;             // 0 = mysz, 1 = klawiatura, 2 = inne HID
                uint len = 1024;
                StringBuilder sb = new StringBuilder(1024);
                if (Native.GetRawInputDeviceInfo(devs[i].handle, 0x20000007, sb, ref len) <= 0) continue;
                string path = sb.ToString();
                string upper = path.ToUpperInvariant();
                if (upper.Contains("ROOT#")) continue;       // wirtualna mysz systemu (np. pulpit zdalny)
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
                catch (Exception) { }                         // sama nazwa do wyświetlenia, nie jest krytyczna
            }
            if (name == "") name = "Mysz";
            if (parts.Length >= 2) name += "   [" + parts[1] + "]";
            NameCache[path] = name;
            return name;
        }
    }

    // ---------------------------------------------------------------- silnik: klawiatura -> mysz
    class Engine : IDisposable
    {
        readonly Settings cfg;
        readonly Native.HookProc proc;               // referencja, żeby GC nie usunął delegata
        readonly IntPtr hook;
        readonly HashSet<int> down = new HashSet<int>();       // fizycznie wciśnięte
        readonly HashSet<int> swallowed = new HashSet<int>();  // przejęte, więc system ich nie widzi
        readonly HashSet<Act> held = new HashSet<Act>();
        readonly Dictionary<int, Act> heldKey = new Dictionary<int, Act>();
        readonly Dictionary<Act, uint> pressed = new Dictionary<Act, uint>(); // przycisk -> flaga zwolnienia
        readonly Timer timer = new Timer { Interval = 10 };
        readonly Stopwatch clock = Stopwatch.StartNew();
        double last, moveStart, nextScroll, fracX, fracY;
        bool moving;
        IntPtr foreground;
        Native.MOUSEKEYS oldMouseKeys;
        bool cursorForced, forcedNumLock;

        public bool Active { get; private set; }
        public event Action ToggleRequested;

        // Przechwytywanie klawisza dla okna ustawień: (mody, klawisz); klawisz 0 = anulowano.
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

        // Prawy Alt (AltGr) celowo się nie liczy: służy do polskich liter.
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
                if ((vk == 0xA2 || vk == 0xA4) && (k.flags & 1) != 0) vk++;   // flaga "extended" = prawy Ctrl / Alt
                if (Handle(vk, (k.flags & 0x80) == 0)) return new IntPtr(1);
            }
            return Native.CallNextHookEx(hook, code, w, l);
        }

        // true = klawisz przejęty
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
                // autopowtarzanie wznawia ruch przerwany zmianą okna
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
                // pusty klawisz: bez niego puszczenie Alt/Win otworzyłoby menu
                Native.keybd_event(0xE8, 0, 0, IntPtr.Zero);
                Native.keybd_event(0xE8, 0, 2, IntPtr.Zero);
                if (ToggleRequested != null) ToggleRequested();
                return true;
            }

            if (!Active) return false;
            foreach (KeyValuePair<Act, int> p in cfg.Keys)
            {
                if (p.Value != vk) continue;
                // Ctrl/Alt/Win + klawisz ruchu lub przewijania to skrót systemowy, np. Win+strzałka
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
                bool swap = Native.GetSystemMetrics(23) != 0;  // zamienione przyciski w ustawieniach Windows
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
            if (!Native.GetCursorPos(out p)) ReleaseAll();     // ekran blokady lub monit UAC

            // Po zmianie okna puszczenie klawisza mogło do nas nie dotrzeć: zatrzymaj ruch.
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
            // Piksele fizyczne, żeby ruch był równy przy różnym skalowaniu monitorów (Windows 10+).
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

        // Bez żadnej myszy Windows chowa kursor. Włączenie systemowych "Klawiszy myszy" go pokazuje.
        // Flaga 0x80 jest dobrana tak, żeby klawiatura numeryczna nadal pisała cyfry. Nic nie zapisujemy na stałe.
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
                    if ((oldMouseKeys.flags & 1) != 0) return;  // użytkownik sam ma je włączone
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

    // ---------------------------------------------------------------- krótki napis na ekranie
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

    // ---------------------------------------------------------------- okno ustawień i logika programu
    class MainForm : Form
    {
        static readonly KeyValuePair<Act, string>[] Rows =
        {
            new KeyValuePair<Act, string>(Act.Up, "Ruch w górę"),
            new KeyValuePair<Act, string>(Act.Down, "Ruch w dół"),
            new KeyValuePair<Act, string>(Act.Left, "Ruch w lewo"),
            new KeyValuePair<Act, string>(Act.Right, "Ruch w prawo"),
            new KeyValuePair<Act, string>(Act.LeftClick, "Lewy przycisk"),
            new KeyValuePair<Act, string>(Act.RightClick, "Prawy przycisk"),
            new KeyValuePair<Act, string>(Act.MiddleClick, "Środkowy przycisk"),
            new KeyValuePair<Act, string>(Act.ScrollUp, "Przewijanie w górę"),
            new KeyValuePair<Act, string>(Act.ScrollDown, "Przewijanie w dół")
        };
        public static readonly int ShowMsg = Native.RegisterWindowMessage("MyszZKlawiatury.Pokaz");

        readonly Settings cfg = Settings.Load();
        readonly Engine engine;
        readonly Overlay overlay = new Overlay();
        readonly NotifyIcon tray = new NotifyIcon();
        readonly Icon iconOn = MakeIcon(Color.FromArgb(22, 150, 80)), iconOff = MakeIcon(Color.FromArgb(110, 110, 110));
        readonly Timer poll = new Timer { Interval = 1500 }, debounce = new Timer { Interval = 600 };
        readonly Dictionary<Act, Button> keyButtons = new Dictionary<Act, Button>();
        readonly Button toggleKeyButton = KeyButton("Włącz / wyłącz tryb myszy");
        readonly Button modeButton = new Button { AutoSize = true, Padding = new Padding(8, 3, 8, 3), Anchor = AnchorStyles.Left };
        readonly Label status = new Label { AutoSize = true, Margin = new Padding(3, 0, 3, 6) };
        readonly Label hint = new Label { AutoSize = true, Margin = new Padding(3, 6, 3, 6) };
        readonly CheckedListBox devices = new CheckedListBox { CheckOnClick = true, IntegralHeight = false, Dock = DockStyle.Fill };
        readonly ToolStripMenuItem trayToggle = new ToolStripMenuItem();
        const string DefaultHint = "Kliknij pole klawisza i naciśnij nowy klawisz. Esc anuluje.";
        List<MouseDevice> mice = new List<MouseDevice>();
        string deviceKey;
        bool? present;
        bool startHidden, exiting, fillingList, trayTipShown;

        public MainForm(bool hidden)
        {
            startHidden = hidden;
            engine = new Engine(cfg);
            engine.ToggleRequested += delegate { SetMode(!engine.Active, null); };
            engine.CaptureNeedsModifier = delegate
            {
                hint.Text = "To musi być kombinacja, np. Ctrl + Alt + M (prawy Alt się nie liczy).";
                hint.ForeColor = Color.Firebrick;
            };
            BuildUi();
            IntPtr force = Handle;    // uchwyt potrzebny też wtedy, gdy okno jest ukryte
            GC.KeepAlive(force);

            debounce.Tick += delegate { debounce.Stop(); CheckMouse(); };
            poll.Tick += delegate { CheckMouse(); if (engine.Active) engine.ForceCursor(true); };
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
            Text = "Mysz z klawiatury";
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

            // lewa kolumna: klawisze
            GroupBox g1 = new GroupBox { Text = "Klawisze", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill, Padding = new Padding(8), Margin = new Padding(3, 10, 6, 3) };
            TableLayoutPanel t = Table(2);
            g1.Controls.Add(t);
            t.Controls.Add(Lbl("Włącz / wyłącz tryb myszy"), 0, 0);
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
            Button reset = new Button { Text = "Przywróć domyślne klawisze", AutoSize = true, Margin = new Padding(3, 8, 3, 3) };
            reset.Click += delegate { EndCapture(); cfg.ResetKeys(); cfg.Save(); RefreshUi(); };
            t.Controls.Add(reset, 0, Rows.Length + 1); t.SetColumnSpan(reset, 2);
            root.Controls.Add(g1, 0, 2);

            // prawa kolumna: reszta
            GroupBox g2 = new GroupBox { Text = "Działanie", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill, Padding = new Padding(8), Margin = new Padding(6, 10, 3, 3) };
            TableLayoutPanel r = Table(1);
            g2.Controls.Add(r);
            CheckBox auto = new CheckBox { Text = "Włączaj sam, gdy nie ma myszy", AutoSize = true, Checked = cfg.Auto };
            auto.CheckedChanged += delegate { cfg.Auto = auto.Checked; cfg.Save(); present = null; CheckMouse(); };
            CheckBox start = new CheckBox { Text = "Uruchamiaj razem z Windows", AutoSize = true, Checked = Settings.Autostart };
            start.CheckedChanged += delegate
            {
                try { Settings.Autostart = start.Checked; }
                catch (Exception e) { MessageBox.Show(this, "Nie udało się zmienić autostartu: " + e.Message, Text); }
            };
            FlowLayoutPanel sp = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0, 4, 0, 10) };
            NumericUpDown speed = new NumericUpDown { Minimum = 1, Maximum = 10, Value = cfg.Speed, Width = 55, AccessibleName = "Szybkość kursora" };
            speed.ValueChanged += delegate { cfg.Speed = (int)speed.Value; cfg.Save(); };
            sp.Controls.Add(new Label { Text = "Szybkość kursora (1-10)", AutoSize = true, Margin = new Padding(3, 6, 6, 0) });
            sp.Controls.Add(speed);
            r.Controls.Add(auto); r.Controls.Add(start); r.Controls.Add(sp);
            r.Controls.Add(new Label { Text = "Te urządzenia liczą się jako mysz.\nOdznacz to, co myszą nie jest lub ma być pomijane:", AutoSize = true, Margin = new Padding(3, 0, 3, 4) });
            devices.MinimumSize = new Size(330, 120);
            devices.HorizontalScrollbar = true;
            devices.AccessibleName = "Wykryte myszy";
            devices.ItemCheck += DeviceChecked;
            r.Controls.Add(devices);
            r.RowStyles.Add(new RowStyle()); r.RowStyles.Add(new RowStyle()); r.RowStyles.Add(new RowStyle());
            r.RowStyles.Add(new RowStyle()); r.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.Controls.Add(g2, 1, 2);

            hint.Text = DefaultHint;
            root.Controls.Add(hint, 0, 3); root.SetColumnSpan(hint, 2);

            FlowLayoutPanel bottom = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill, Margin = new Padding(0) };
            Button exit = new Button { Text = "Zakończ program", AutoSize = true };
            exit.Click += delegate { Exit(); };
            Button hide = new Button { Text = "Ukryj okno (działa w tle)", AutoSize = true };
            hide.Click += delegate { Close(); };
            bottom.Controls.Add(exit); bottom.Controls.Add(hide);
            root.Controls.Add(bottom, 0, 4); root.SetColumnSpan(bottom, 2);

            ContextMenuStrip menu = new ContextMenuStrip();
            trayToggle.Click += delegate { SetMode(!engine.Active, null); };
            menu.Items.Add(trayToggle);
            menu.Items.Add("Ustawienia", null, delegate { ShowWindow(); });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Zakończ", null, delegate { Exit(); });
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

        // ---- przypisywanie klawiszy
        void StartCapture(Button b, Act? a)
        {
            EndCapture();
            b.Text = a == null ? "Naciśnij kombinację..." : "Naciśnij klawisz...";
            engine.Capture(a == null, delegate(int mods, int vk)
            {
                // wywoływane z hooka klawiatury, więc właściwą pracę robimy chwilę później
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
                            note = KeyNames.Get(vk) + " był już używany. Bez klawisza zostało: " + row.Value + ".";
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
            status.Text = (on ? "Tryb myszy: WŁĄCZONY" : "Tryb myszy: wyłączony") + "   |   " +
                          (present == false ? "Nie wykryto myszy" : "Mysz podłączona");
            status.ForeColor = on ? Color.FromArgb(16, 120, 62) : SystemColors.ControlText;
            modeButton.Text = (on ? "Wyłącz tryb myszy" : "Włącz tryb myszy") + "  (" + combo + ")";
            trayToggle.Text = modeButton.Text;
            tray.Icon = on ? iconOn : iconOff;
            Icon = tray.Icon;
            tray.Text = on ? "Mysz z klawiatury: włączona" : "Mysz z klawiatury: wyłączona";
        }

        // ---- tryb i wykrywanie
        void SetMode(bool on, string reason)
        {
            if (engine.Active == on) return;
            engine.SetActive(on);
            RefreshUi();
            overlay.Popup((reason == null ? "" : reason + "\n") + (on ? "Tryb myszy włączony" : "Tryb myszy wyłączony") +
                          "  (" + KeyNames.Combo(cfg.ToggleMods, cfg.ToggleKey) + ")");
        }

        void CheckMouse()
        {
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
            // Reagujemy tylko na zmianę, więc ręczne przełączenie działa aż do następnej zmiany.
            if (cfg.Auto && !any) SetMode(true, "Nie wykryto myszy");
            else if (cfg.Auto && !first) SetMode(false, "Mysz podłączona");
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

        // ---- okno
        void ShowWindow()
        {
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
                    tray.ShowBalloonTip(4000, "Mysz z klawiatury", "Program działa dalej w tle. Uruchom go ponownie, aby otworzyć ustawienia.", ToolTipIcon.Info);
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
            using (Mutex mutex = new Mutex(true, "MyszZKlawiatury.Jedna", out first))
            {
                if (!first) { Native.PostMessage(new IntPtr(0xFFFF), MainForm.ShowMsg, IntPtr.Zero, IntPtr.Zero); return; }
                Native.SetProcessDPIAware();
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                MainForm f = new MainForm(Array.IndexOf(args, "--zasobnik") >= 0);
                try { Application.Run(f); }
                finally { f.Cleanup(); }
                GC.KeepAlive(mutex);
            }
        }
    }
}