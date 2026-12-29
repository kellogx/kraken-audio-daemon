using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace KrakenAudioDaemon
{
    static class Program
    {
        private const string MutexName = "Local\\KrakenV3ProAudioDaemon_v1";
        private const string LogFileName = "daemon.log";
        internal const string ConfigFileName = "config.ini";

        private static readonly string AppDir = AppDomain.CurrentDomain.BaseDirectory;
        internal static readonly string LogPath = Path.Combine(AppDir, LogFileName);
        internal static readonly string ConfigPath = Path.Combine(AppDir, ConfigFileName);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool AttachConsole(int dwProcessId);

        [STAThread]
        static int Main(string[] args)
        {
            if (args != null)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    if (string.Equals(args[i], "--list-devices", StringComparison.OrdinalIgnoreCase))
                    {
                        try
                        {
                            if (!Console.IsOutputRedirected)
                                AttachConsole(-1);
                        }
                        catch { }

                        PrintDeviceList();
                        return 0;
                    }
                }
            }

            bool createdNew;
            using (var mutex = new Mutex(true, MutexName, out createdNew))
            {
                if (!createdNew)
                    return 0;

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new TrayApp());
            }

            return 0;
        }

        private static void PrintDeviceList()
        {
            try
            {
                Console.WriteLine("Active Playback Endpoints:");
                List<string> playback = AudioSwitcher.ListActiveEndpoints(0);
                if (playback.Count == 0)
                    Console.WriteLine("  (none)");
                foreach (string item in playback)
                    Console.WriteLine("  - " + item);

                Console.WriteLine();
                Console.WriteLine("Active Recording Endpoints:");
                List<string> recording = AudioSwitcher.ListActiveEndpoints(1);
                if (recording.Count == 0)
                    Console.WriteLine("  (none)");
                foreach (string item in recording)
                    Console.WriteLine("  - " + item);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("Error listing audio endpoints: " + ex.Message);
            }
        }

        internal static void Log(string msg)
        {
            try
            {
                if (File.Exists(LogPath) && new FileInfo(LogPath).Length > 200 * 1024)
                    File.WriteAllText(LogPath, "");
                File.AppendAllText(LogPath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + msg + Environment.NewLine);
            }
            catch { }
        }

        private class TrayApp : ApplicationContext
        {
            private readonly NotifyIcon _tray;
            private readonly ToolStripMenuItem _statusItem;
            private readonly ToolStripMenuItem _pauseItem;
            private readonly Icon _iconOn;
            private readonly Icon _iconOff;
            private readonly ManualResetEvent _stopEvent = new ManualResetEvent(false);
            private readonly Thread _worker;
            private readonly object _stateLock = new object();

            private volatile DaemonConfig _config;
            private volatile bool _paused = false;
            private bool? _lastOnline = null;
            private int _consecutiveMisses = 0;

            public TrayApp()
            {
                _config = DaemonConfig.Load(ConfigPath);

                _iconOn = CreateDotIcon(Color.FromArgb(68, 214, 44));    // Razer green
                _iconOff = CreateDotIcon(Color.FromArgb(128, 128, 128)); // Neutral grey

                _statusItem = new ToolStripMenuItem("Kraken V3 Pro: Checking...") { Enabled = false };
                _pauseItem = new ToolStripMenuItem("Pause Auto-Switch") { CheckOnClick = true };
                _pauseItem.CheckedChanged += (s, e) =>
                {
                    _paused = _pauseItem.Checked;
                    Log(_paused ? "Auto-switch paused by user" : "Auto-switch resumed by user");
                };

                var menu = new ContextMenuStrip();
                menu.Items.Add(_statusItem);
                menu.Items.Add(new ToolStripSeparator());
                menu.Items.Add("Switch to Kraken now", null, (s, e) => SwitchAudio(true, "manual", true, true));
                menu.Items.Add("Switch to Speakers now", null, (s, e) => SwitchAudio(false, "manual", true, true));
                menu.Items.Add(new ToolStripSeparator());
                menu.Items.Add(_pauseItem);
                menu.Items.Add("Edit Config", null, (s, e) => OpenConfigFile());
                menu.Items.Add("Reload Config", null, (s, e) => ReloadConfig());
                menu.Items.Add("Open Log", null, (s, e) =>
                {
                    try { Process.Start("notepad.exe", LogPath); } catch { }
                });
                menu.Items.Add("Exit", null, (s, e) => ExitApp());

                _tray = new NotifyIcon
                {
                    Icon = _iconOff,
                    Text = "Kraken V3 Pro: Starting...",
                    ContextMenuStrip = menu,
                    Visible = true
                };

                SystemEvents.PowerModeChanged += OnPowerModeChanged;

                Log(string.Format(
                    "Daemon started (config={0}, pb={1}, cap={2}, fallbackPb={3}, fallbackCap={4}, poll={5}ms, misses={6})",
                    File.Exists(ConfigPath) ? "config.ini" : "defaults",
                    _config.HeadsetPlaybackMatch,
                    _config.HeadsetCaptureMatch,
                    _config.FallbackPlaybackMatch,
                    string.IsNullOrEmpty(_config.FallbackCaptureMatch) ? "(disabled)" : _config.FallbackCaptureMatch,
                    _config.PollIntervalMs,
                    _config.MissesBeforeOff));

                _worker = new Thread(PollLoop) { IsBackground = true };
                _worker.Start();
            }

            private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
            {
                if (e.Mode == PowerModes.Resume)
                {
                    lock (_stateLock)
                    {
                        _lastOnline = null;
                        _consecutiveMisses = 0;
                    }
                    Log("System resumed \u2014 re-evaluating headset state");
                }
            }

            private void OpenConfigFile()
            {
                try
                {
                    if (!File.Exists(ConfigPath))
                        DaemonConfig.WriteDefaultTemplate(ConfigPath);
                    Process.Start("notepad.exe", ConfigPath);
                }
                catch (Exception ex)
                {
                    Log("OpenConfig error: " + ex.Message);
                }
            }

            private void ReloadConfig()
            {
                try
                {
                    _config = DaemonConfig.Load(ConfigPath);
                    Log(string.Format(
                        "Config reloaded (pb={0}, cap={1}, fallbackPb={2}, fallbackCap={3}, poll={4}ms, misses={5})",
                        _config.HeadsetPlaybackMatch,
                        _config.HeadsetCaptureMatch,
                        _config.FallbackPlaybackMatch,
                        string.IsNullOrEmpty(_config.FallbackCaptureMatch) ? "(disabled)" : _config.FallbackCaptureMatch,
                        _config.PollIntervalMs,
                        _config.MissesBeforeOff));
                }
                catch (Exception ex)
                {
                    Log("ReloadConfig error: " + ex.Message);
                }
            }

            private static bool MatchesEndpoint(string currentName, string matchSubstring)
            {
                return !string.IsNullOrWhiteSpace(currentName) &&
                       !string.IsNullOrWhiteSpace(matchSubstring) &&
                       currentName.IndexOf(matchSubstring, StringComparison.OrdinalIgnoreCase) >= 0;
            }

            private void PollLoop()
            {
                while (!_stopEvent.WaitOne(0))
                {
                    DaemonConfig cfg = _config;
                    try
                    {
                        string port = KrakenSerial.FindActiveKrakenPort();
                        KrakenStatus st = port != null ? KrakenSerial.QueryStatus(port) : null;

                        if (st != null && st.Online)
                        {
                            bool shouldSwitch = false;
                            bool wasNull = false;

                            lock (_stateLock)
                            {
                                _consecutiveMisses = 0;
                                if (_lastOnline != true)
                                {
                                    wasNull = (_lastOnline == null);
                                    _lastOnline = true;
                                    shouldSwitch = true;
                                }
                            }

                            string text = string.Format("Kraken V3 Pro: ON ({0}%{1})", st.Battery, st.Charging ? ", chg" : "");
                            UpdateTray(true, text);

                            if (shouldSwitch)
                            {
                                Log(string.Format("State -> ON (port={0}, battery={1}%, signal={2}, chg={3})",
                                    port, st.Battery, st.Signal, st.Charging));
                                if (!_paused)
                                    SwitchAudio(true, wasNull ? "startup-on" : "headset-on", true, true);
                            }
                        }
                        else
                        {
                            bool startupReached = false;
                            bool runtimeOffReached = false;
                            int misses = 0;

                            lock (_stateLock)
                            {
                                _consecutiveMisses++;
                                misses = _consecutiveMisses;

                                if (_lastOnline == null && _consecutiveMisses >= cfg.MissesBeforeOff)
                                {
                                    _lastOnline = false;
                                    startupReached = true;
                                }
                                else if (_lastOnline == true && _consecutiveMisses >= cfg.MissesBeforeOff)
                                {
                                    _lastOnline = false;
                                    runtimeOffReached = true;
                                }
                            }

                            string offText = port == null ? "Kraken V3 Pro: No Dongle" : "Kraken V3 Pro: OFF";

                            if (startupReached)
                            {
                                UpdateTray(false, offText);
                                bool pbOnHeadset = MatchesEndpoint(AudioSwitcher.GetDefaultFriendlyName(0), cfg.HeadsetPlaybackMatch);
                                bool capOnHeadset = MatchesEndpoint(AudioSwitcher.GetDefaultFriendlyName(1), cfg.HeadsetCaptureMatch);

                                if (!_paused && (pbOnHeadset || capOnHeadset))
                                {
                                    Log("Initial state -> OFF (default audio was still on headset; switching to fallback)");
                                    SwitchAudio(false, "startup-off", pbOnHeadset, capOnHeadset);
                                }
                                else
                                {
                                    Log("Initial state -> OFF (already on non-headset devices; leaving unchanged)");
                                }
                            }
                            else if (runtimeOffReached)
                            {
                                UpdateTray(false, offText);
                                Log("State -> OFF (missed " + misses + " polls)");
                                if (!_paused)
                                    SwitchAudio(false, "headset-off", true, true);
                            }
                            else if (_lastOnline == false)
                            {
                                UpdateTray(false, offText);
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        Log("Poll error: " + ex.Message);
                    }

                    if (_stopEvent.WaitOne(cfg.PollIntervalMs))
                        break;
                }
            }

            private void UpdateTray(bool online, string text)
            {
                try
                {
                    if (_tray.ContextMenuStrip != null && _tray.ContextMenuStrip.InvokeRequired)
                    {
                        _tray.ContextMenuStrip.BeginInvoke(new Action(() => ApplyTray(online, text)));
                    }
                    else
                    {
                        ApplyTray(online, text);
                    }
                }
                catch { }
            }

            private void ApplyTray(bool online, string text)
            {
                _tray.Icon = online ? _iconOn : _iconOff;
                _tray.Text = text.Length > 63 ? text.Substring(0, 63) : text;
                _statusItem.Text = text;
            }

            private void SwitchAudio(bool toHeadset, string reason, bool switchPlayback, bool switchCapture)
            {
                DaemonConfig cfg = _config;
                try
                {
                    string pbTarget = toHeadset ? cfg.HeadsetPlaybackMatch : cfg.FallbackPlaybackMatch;
                    string capTarget = toHeadset ? cfg.HeadsetCaptureMatch : cfg.FallbackCaptureMatch;

                    string pbResult;
                    if (!switchPlayback || string.IsNullOrWhiteSpace(pbTarget))
                    {
                        pbResult = "unchanged";
                    }
                    else
                    {
                        string pbName = toHeadset
                            ? AudioSwitcher.SetDefaultByName(0, pbTarget)
                            : AudioSwitcher.SetDefaultByName(0, pbTarget, cfg.FallbackPlaybackExclude, cfg.HeadsetPlaybackMatch);
                        pbResult = pbName ?? "NOT FOUND";
                    }

                    string capResult;
                    if (!switchCapture || string.IsNullOrWhiteSpace(capTarget))
                    {
                        capResult = "unchanged";
                    }
                    else
                    {
                        string capName = toHeadset
                            ? AudioSwitcher.SetDefaultByName(1, capTarget)
                            : AudioSwitcher.SetDefaultByName(1, capTarget, cfg.HeadsetCaptureMatch);
                        capResult = capName ?? "NOT FOUND";
                    }

                    Log(string.Format("Switched ({0}) -> Playback: [{1}] | Recording: [{2}]",
                        reason, pbResult, capResult));
                }
                catch (Exception ex)
                {
                    Log("SwitchAudio error: " + ex.Message);
                }
            }

            private void ExitApp()
            {
                Log("Daemon exiting");
                SystemEvents.PowerModeChanged -= OnPowerModeChanged;
                _stopEvent.Set();
                _tray.Visible = false;
                _tray.Dispose();
                _iconOn.Dispose();
                _iconOff.Dispose();
                Application.Exit();
            }

            [DllImport("user32.dll", SetLastError = true)]
            private static extern bool DestroyIcon(IntPtr hIcon);

            private static Icon CreateDotIcon(Color color)
            {
                using (var bmp = new Bitmap(16, 16))
                using (var g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                    g.Clear(Color.Transparent);
                    using (var border = new SolidBrush(Color.FromArgb(30, 30, 30)))
                        g.FillEllipse(border, 1, 1, 14, 14);
                    using (var fill = new SolidBrush(color))
                        g.FillEllipse(fill, 3, 3, 10, 10);
                    IntPtr hIcon = bmp.GetHicon();
                    try
                    {
                        return (Icon)Icon.FromHandle(hIcon).Clone();
                    }
                    finally
                    {
                        DestroyIcon(hIcon);
                    }
                }
            }
        }
    }

    internal class DaemonConfig
    {
        public string HeadsetPlaybackMatch = "Razer Kraken V3 Pro";
        public string HeadsetCaptureMatch = "Razer Kraken V3 Pro";
        public string FallbackPlaybackMatch = "Speakers";
        public string FallbackPlaybackExclude = "Digital Output";
        public string FallbackCaptureMatch = "";
        public int PollIntervalMs = 2500;
        public int MissesBeforeOff = 2;

        public static DaemonConfig Load(string path)
        {
            var cfg = new DaemonConfig();
            if (!File.Exists(path))
                return cfg;

            try
            {
                string[] lines = File.ReadAllLines(path);
                foreach (string rawLine in lines)
                {
                    string line = rawLine.Trim();
                    if (line.Length == 0 || line.StartsWith("#") || line.StartsWith(";"))
                        continue;

                    int eq = line.IndexOf('=');
                    if (eq <= 0)
                        continue;

                    string key = line.Substring(0, eq).Trim();
                    string val = line.Substring(eq + 1).Trim();

                    if (string.Equals(key, "HeadsetPlaybackMatch", StringComparison.OrdinalIgnoreCase))
                        cfg.HeadsetPlaybackMatch = val;
                    else if (string.Equals(key, "HeadsetCaptureMatch", StringComparison.OrdinalIgnoreCase))
                        cfg.HeadsetCaptureMatch = val;
                    else if (string.Equals(key, "FallbackPlaybackMatch", StringComparison.OrdinalIgnoreCase))
                        cfg.FallbackPlaybackMatch = val;
                    else if (string.Equals(key, "FallbackPlaybackExclude", StringComparison.OrdinalIgnoreCase))
                        cfg.FallbackPlaybackExclude = val;
                    else if (string.Equals(key, "FallbackCaptureMatch", StringComparison.OrdinalIgnoreCase))
                        cfg.FallbackCaptureMatch = val;
                    else if (string.Equals(key, "PollIntervalMs", StringComparison.OrdinalIgnoreCase))
                    {
                        int parsed;
                        if (int.TryParse(val, out parsed))
                            cfg.PollIntervalMs = parsed < 500 ? 500 : parsed;
                    }
                    else if (string.Equals(key, "MissesBeforeOff", StringComparison.OrdinalIgnoreCase))
                    {
                        int parsed;
                        if (int.TryParse(val, out parsed))
                            cfg.MissesBeforeOff = parsed < 1 ? 1 : parsed;
                    }
                }
            }
            catch (Exception ex)
            {
                Program.Log("Config load warning: " + ex.Message);
            }

            return cfg;
        }

        public static void WriteDefaultTemplate(string path)
        {
            string content =
                "# Configuration for KrakenAudioDaemon" + Environment.NewLine +
                "# Substrings are matched case-insensitively against Windows audio endpoint names." + Environment.NewLine +
                "# Run \".\\KrakenAudioDaemon.exe --list-devices\" to inspect your exact device names." + Environment.NewLine +
                Environment.NewLine +
                "HeadsetPlaybackMatch=Razer Kraken V3 Pro" + Environment.NewLine +
                "HeadsetCaptureMatch=Razer Kraken V3 Pro" + Environment.NewLine +
                "FallbackPlaybackMatch=Speakers" + Environment.NewLine +
                "FallbackPlaybackExclude=Digital Output" + Environment.NewLine +
                "FallbackCaptureMatch=" + Environment.NewLine +
                Environment.NewLine +
                "PollIntervalMs=2500" + Environment.NewLine +
                "MissesBeforeOff=2" + Environment.NewLine;
            File.WriteAllText(path, content);
        }
    }

    internal class KrakenStatus
    {
        public bool Online;
        public int Battery;
        public int Signal;
        public bool Charging;
    }

    internal static class KrakenSerial
    {
        private const uint GENERIC_READ = 0x80000000;
        private const uint GENERIC_WRITE = 0x40000000;
        private const uint OPEN_EXISTING = 3;
        private static readonly IntPtr INVALID_HANDLE_VALUE = new IntPtr(-1);

        [StructLayout(LayoutKind.Sequential)]
        private struct DCB
        {
            public uint DCBlength;
            public uint BaudRate;
            public uint Flags;
            public ushort wReserved;
            public ushort XonLim;
            public ushort XoffLim;
            public byte ByteSize;
            public byte Parity;
            public byte StopBits;
            public byte XonChar;
            public byte XoffChar;
            public byte ErrorChar;
            public byte EofChar;
            public byte EvtChar;
            public ushort wReserved1;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct COMMTIMEOUTS
        {
            public uint ReadIntervalTimeout;
            public uint ReadTotalTimeoutMultiplier;
            public uint ReadTotalTimeoutConstant;
            public uint WriteTotalTimeoutMultiplier;
            public uint WriteTotalTimeoutConstant;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateFileW(string lpFileName, uint dwDesiredAccess, uint dwShareMode,
            IntPtr lpSecurityAttributes, uint dwCreationDisposition, uint dwFlagsAndAttributes, IntPtr hTemplateFile);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr hObject);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetCommState(IntPtr hFile, ref DCB lpDCB);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetCommState(IntPtr hFile, ref DCB lpDCB);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetCommTimeouts(IntPtr hFile, ref COMMTIMEOUTS lpCommTimeouts);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool PurgeComm(IntPtr hFile, uint dwFlags);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool WriteFile(IntPtr hFile, byte[] lpBuffer, uint nNumberOfBytesToWrite,
            out uint lpNumberOfBytesWritten, IntPtr lpOverlapped);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool ReadFile(IntPtr hFile, byte[] lpBuffer, uint nNumberOfBytesToRead,
            out uint lpNumberOfBytesRead, IntPtr lpOverlapped);

        public static string FindActiveKrakenPort()
        {
            var activePorts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using (var serialComm = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DEVICEMAP\SERIALCOMM"))
            {
                if (serialComm == null) return null;
                foreach (string valName in serialComm.GetValueNames())
                {
                    var v = serialComm.GetValue(valName) as string;
                    if (!string.IsNullOrEmpty(v)) activePorts.Add(v);
                }
            }

            using (var usbKey = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\USB\VID_1532&PID_052C&MI_04"))
            {
                if (usbKey == null) return null;
                foreach (string inst in usbKey.GetSubKeyNames())
                {
                    using (var dp = usbKey.OpenSubKey(inst + @"\Device Parameters"))
                    {
                        var p = dp != null ? dp.GetValue("PortName") as string : null;
                        if (!string.IsNullOrEmpty(p) && activePorts.Contains(p))
                            return p;
                    }
                }
            }
            return null;
        }

        public static KrakenStatus QueryStatus(string portName)
        {
            IntPtr h = CreateFileW(@"\\.\" + portName, GENERIC_READ | GENERIC_WRITE, 0, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
            if (h == INVALID_HANDLE_VALUE || h == IntPtr.Zero)
                return null;

            try
            {
                var dcb = new DCB { DCBlength = (uint)Marshal.SizeOf(typeof(DCB)) };
                if (!GetCommState(h, ref dcb)) return null;
                dcb.BaudRate = 9600;
                dcb.ByteSize = 8;
                dcb.Parity = 0;
                dcb.StopBits = 0;
                dcb.Flags = 0x1011; // fBinary=1, DTR=ENABLE, RTS=ENABLE, no flow control
                SetCommState(h, ref dcb);

                var timeouts = new COMMTIMEOUTS
                {
                    ReadIntervalTimeout = 50,
                    ReadTotalTimeoutMultiplier = 0,
                    ReadTotalTimeoutConstant = 500,
                    WriteTotalTimeoutMultiplier = 0,
                    WriteTotalTimeoutConstant = 500
                };
                SetCommTimeouts(h, ref timeouts);
                PurgeComm(h, 0x000F);

                byte[] pkt = new byte[28];
                pkt[0] = 0x01; pkt[1] = 0xF3; pkt[2] = 0xFF; pkt[3] = 0x18;
                pkt[4] = 0x02; pkt[5] = 0x20; pkt[6] = 0x24;
                // checksum of bytes 7..26 (all 0) is 0x00

                uint written;
                if (!WriteFile(h, pkt, 28, out written, IntPtr.Zero) || written != 28)
                    return null;

                byte[] buf = new byte[128];
                uint read;
                if (!ReadFile(h, buf, (uint)buf.Length, out read, IntPtr.Zero) || read < 14)
                    return new KrakenStatus { Online = false };

                for (int i = 0; i <= (int)read - 14; i++)
                {
                    if (buf[i] == 0x04 && buf[i + 1] == 0x0E &&
                        buf[i + 4] == 0xF3 && buf[i + 5] == 0xFF &&
                        buf[i + 8] == 0x20 && buf[i + 9] == 0x24)
                    {
                        if (buf[i + 6] != 0x00)
                            return new KrakenStatus { Online = false };

                        return new KrakenStatus
                        {
                            Online = true,
                            Charging = (buf[i + 10] & 0x04) != 0,
                            Signal = buf[i + 12],
                            Battery = buf[i + 13]
                        };
                    }
                }
                return new KrakenStatus { Online = false };
            }
            finally
            {
                CloseHandle(h);
            }
        }
    }

    internal static class AudioSwitcher
    {
        private const int DEVICE_STATE_ACTIVE = 1;
        private const int RoleConsole = 0;
        private const int RoleMultimedia = 1;
        private const int RoleCommunications = 2;

        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        private class MMDeviceEnumerator { }

        [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceEnumerator
        {
            [PreserveSig] int EnumAudioEndpoints(int dataFlow, int dwStateMask, out IMMDeviceCollection ppDevices);
            [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice ppEndpoint);
        }

        [Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceCollection
        {
            [PreserveSig] int GetCount(out uint pcDevices);
            [PreserveSig] int Item(uint nDevice, out IMMDevice ppDevice);
        }

        [Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDevice
        {
            [PreserveSig] int Activate(ref Guid iid, int dwClsCtx, IntPtr pActivationParams, out IntPtr ppInterface);
            [PreserveSig] int OpenPropertyStore(int stgmAccess, out IPropertyStore ppProperties);
            [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string ppstrId);
            [PreserveSig] int GetState(out int pdwState);
        }

        [Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPropertyStore
        {
            [PreserveSig] int GetCount(out uint cProps);
            [PreserveSig] int GetAt(uint iProp, out PROPERTYKEY pkey);
            [PreserveSig] int GetValue(ref PROPERTYKEY key, out PROPVARIANT pv);
        }

        [ComImport, Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9")]
        private class PolicyConfigClient { }

        [Guid("f8679f50-850a-41cf-9c72-430f290290c8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPolicyConfig
        {
            [PreserveSig] int GetMixFormat(string pszDeviceName, IntPtr ppFormat);
            [PreserveSig] int GetDeviceFormat(string pszDeviceName, int bDefault, IntPtr ppFormat);
            [PreserveSig] int ResetDeviceFormat(string pszDeviceName);
            [PreserveSig] int SetDeviceFormat(string pszDeviceName, IntPtr pEndpointFormat, IntPtr mixFormat);
            [PreserveSig] int GetProcessingPeriod(string pszDeviceName, int bDefault, IntPtr pmftDefaultPeriod, IntPtr pmftMinimumPeriod);
            [PreserveSig] int SetProcessingPeriod(string pszDeviceName, IntPtr pmftPeriod);
            [PreserveSig] int GetShareMode(string pszDeviceName, IntPtr pMode);
            [PreserveSig] int SetShareMode(string pszDeviceName, IntPtr mode);
            [PreserveSig] int GetPropertyValue(string pszDeviceName, ref PROPERTYKEY key, out PROPVARIANT pv);
            [PreserveSig] int SetPropertyValue(string pszDeviceName, ref PROPERTYKEY key, ref PROPVARIANT pv);
            [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, int role);
            [PreserveSig] int SetEndpointVisibility([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, int bVisible);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PROPERTYKEY { public Guid fmtid; public uint pid; }

        [StructLayout(LayoutKind.Sequential)]
        private struct PROPVARIANT
        {
            public ushort vt; public ushort r1; public ushort r2; public ushort r3;
            public IntPtr p; public IntPtr p2;
        }

        [DllImport("ole32.dll")]
        private static extern int PropVariantClear(ref PROPVARIANT pvar);

        private static string GetFriendlyName(IMMDevice dev)
        {
            IPropertyStore ps = null;
            var pv = new PROPVARIANT();
            try
            {
                if (dev == null) return "";
                int hr = dev.OpenPropertyStore(0, out ps);
                if (hr != 0 || ps == null) return "";
                var key = new PROPERTYKEY { fmtid = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), pid = 14 };
                hr = ps.GetValue(ref key, out pv);
                if (hr != 0) return "";
                return pv.vt == 31 && pv.p != IntPtr.Zero ? (Marshal.PtrToStringUni(pv.p) ?? "") : "";
            }
            finally
            {
                PropVariantClear(ref pv);
                if (ps != null) Marshal.ReleaseComObject(ps);
            }
        }

        public static string GetDefaultFriendlyName(int dataFlow)
        {
            IMMDeviceEnumerator enumerator = null;
            IMMDevice dev = null;
            try
            {
                enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
                int hr = enumerator.GetDefaultAudioEndpoint(dataFlow, RoleConsole, out dev);
                if (hr != 0 || dev == null) return null;
                return GetFriendlyName(dev);
            }
            finally
            {
                if (dev != null) Marshal.ReleaseComObject(dev);
                if (enumerator != null) Marshal.ReleaseComObject(enumerator);
            }
        }

        public static List<string> ListActiveEndpoints(int dataFlow)
        {
            var results = new List<string>();
            IMMDeviceEnumerator enumerator = null;
            IMMDevice defaultDev = null;
            IMMDeviceCollection col = null;
            try
            {
                enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
                string defaultId = null;
                if (enumerator.GetDefaultAudioEndpoint(dataFlow, RoleConsole, out defaultDev) == 0 && defaultDev != null)
                {
                    defaultDev.GetId(out defaultId);
                }

                if (enumerator.EnumAudioEndpoints(dataFlow, DEVICE_STATE_ACTIVE, out col) != 0 || col == null)
                    return results;

                uint count;
                if (col.GetCount(out count) != 0)
                    return results;

                for (uint i = 0; i < count; i++)
                {
                    IMMDevice dev = null;
                    try
                    {
                        if (col.Item(i, out dev) != 0 || dev == null)
                            continue;
                        string id;
                        dev.GetId(out id);
                        string name = GetFriendlyName(dev);
                        bool isDefault = !string.IsNullOrEmpty(defaultId) &&
                                         string.Equals(id, defaultId, StringComparison.OrdinalIgnoreCase);
                        results.Add(isDefault ? name + " [DEFAULT]" : name);
                    }
                    finally
                    {
                        if (dev != null) Marshal.ReleaseComObject(dev);
                    }
                }
            }
            finally
            {
                if (col != null) Marshal.ReleaseComObject(col);
                if (defaultDev != null) Marshal.ReleaseComObject(defaultDev);
                if (enumerator != null) Marshal.ReleaseComObject(enumerator);
            }
            return results;
        }

        public static string SetDefaultByName(int dataFlow, string matchSubstring, params string[] excludeSubstrings)
        {
            if (string.IsNullOrWhiteSpace(matchSubstring))
                return null;

            IMMDeviceEnumerator enumerator = null;
            IMMDeviceCollection col = null;
            IPolicyConfig policy = null;
            try
            {
                enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
                if (enumerator.EnumAudioEndpoints(dataFlow, DEVICE_STATE_ACTIVE, out col) != 0 || col == null)
                    return null;

                uint count;
                if (col.GetCount(out count) != 0)
                    return null;

                string targetId = null;
                string targetName = null;

                for (uint i = 0; i < count; i++)
                {
                    IMMDevice dev = null;
                    try
                    {
                        if (col.Item(i, out dev) != 0 || dev == null)
                            continue;

                        string name = GetFriendlyName(dev);
                        if (name.IndexOf(matchSubstring, StringComparison.OrdinalIgnoreCase) < 0)
                            continue;

                        bool excluded = false;
                        if (excludeSubstrings != null)
                        {
                            for (int j = 0; j < excludeSubstrings.Length; j++)
                            {
                                string ex = excludeSubstrings[j];
                                if (!string.IsNullOrWhiteSpace(ex) &&
                                    name.IndexOf(ex, StringComparison.OrdinalIgnoreCase) >= 0)
                                {
                                    excluded = true;
                                    break;
                                }
                            }
                        }

                        if (!excluded)
                        {
                            if (dev.GetId(out targetId) == 0 && !string.IsNullOrEmpty(targetId))
                            {
                                targetName = name;
                                break;
                            }
                        }
                    }
                    finally
                    {
                        if (dev != null) Marshal.ReleaseComObject(dev);
                    }
                }

                if (targetId == null)
                    return null;

                policy = (IPolicyConfig)new PolicyConfigClient();
                int hr0 = policy.SetDefaultEndpoint(targetId, RoleConsole);
                int hr1 = policy.SetDefaultEndpoint(targetId, RoleMultimedia);
                int hr2 = policy.SetDefaultEndpoint(targetId, RoleCommunications);
                if (hr0 != 0 || hr1 != 0 || hr2 != 0)
                    Program.Log(string.Format("SetDefaultEndpoint warning for [{0}]: hr=0x{1:X8},0x{2:X8},0x{3:X8}",
                        targetName, hr0, hr1, hr2));
                return targetName;
            }
            finally
            {
                if (policy != null) Marshal.ReleaseComObject(policy);
                if (col != null) Marshal.ReleaseComObject(col);
                if (enumerator != null) Marshal.ReleaseComObject(enumerator);
            }
        }
    }
}
