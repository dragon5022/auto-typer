using System;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;

namespace AutoTyper
{
    /// <summary>User settings stored as key=value lines (invariant culture). The text itself is never saved.</summary>
    public sealed class AppSettings
    {
        public const int DelayMin = 0;
        public const int DelayMax = 10000;
        public const int DelayDefault = 50;
        public const int VariationMin = 0;
        public const int VariationMax = 5000;
        public const int VariationDefault = 0;
        public const int CountdownMin = 0;
        public const int CountdownMax = 60;
        public const int CountdownDefault = 3;

        private int delayMs = DelayDefault;
        private int variationMs = VariationDefault;
        private int countdownSeconds = CountdownDefault;
        private Hotkey startHotkey = DefaultStartHotkey;
        private Hotkey pauseHotkey = DefaultPauseHotkey;
        private Hotkey stopHotkey = DefaultStopHotkey;
        private TypingMode mode = TypingMode.Unicode;
        private NewLineKey newLine = NewLineKey.Enter;
        private Rectangle windowBounds = Rectangle.Empty;

        public static Hotkey DefaultStartHotkey
        {
            get { return new Hotkey(System.Windows.Forms.Keys.F6, HotkeyModifiers.None); }
        }

        public static Hotkey DefaultPauseHotkey
        {
            get { return new Hotkey(System.Windows.Forms.Keys.F7, HotkeyModifiers.None); }
        }

        public static Hotkey DefaultStopHotkey
        {
            get { return new Hotkey(System.Windows.Forms.Keys.F8, HotkeyModifiers.None); }
        }

        public int DelayMs
        {
            get { return delayMs; }
            set { delayMs = Clamp(value, DelayMin, DelayMax); }
        }

        public int VariationMs
        {
            get { return variationMs; }
            set { variationMs = Clamp(value, VariationMin, VariationMax); }
        }

        public int CountdownSeconds
        {
            get { return countdownSeconds; }
            set { countdownSeconds = Clamp(value, CountdownMin, CountdownMax); }
        }

        public Hotkey StartHotkey
        {
            get { return startHotkey; }
            set { startHotkey = value ?? Hotkey.None; }
        }

        public Hotkey PauseHotkey
        {
            get { return pauseHotkey; }
            set { pauseHotkey = value ?? Hotkey.None; }
        }

        public Hotkey StopHotkey
        {
            get { return stopHotkey; }
            set { stopHotkey = value ?? Hotkey.None; }
        }

        public TypingMode Mode
        {
            get { return mode; }
            set { mode = value == TypingMode.KeyPress ? TypingMode.KeyPress : TypingMode.Unicode; }
        }

        public NewLineKey NewLine
        {
            get { return newLine; }
            set { newLine = value == NewLineKey.ShiftEnter ? NewLineKey.ShiftEnter : NewLineKey.Enter; }
        }

        public bool ClickAtPointer;
        public bool CountdownForHotkey;
        public bool AlwaysOnTop;
        public bool WindowMaximized;

        /// <summary>Normal (restored) window bounds; Rectangle.Empty when unknown.</summary>
        public Rectangle WindowBounds
        {
            get { return windowBounds; }
            set { windowBounds = (value.Width > 0 && value.Height > 0) ? value : Rectangle.Empty; }
        }

        public static string DefaultPath
        {
            get
            {
                string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                return Path.Combine(Path.Combine(appData, "AutoTyper"), "settings.ini");
            }
        }

        public static int Clamp(long value, int min, int max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return (int)value;
        }

        /// <summary>
        /// Loads settings. A missing or unreadable file gives defaults; bad values fall back to
        /// defaults, out-of-range numbers are clamped and unknown keys are ignored. Never throws.
        /// </summary>
        public static AppSettings Load(string path)
        {
            AppSettings s = new AppSettings();
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return s;
                string[] lines = File.ReadAllLines(path, Encoding.UTF8);
                foreach (string line in lines)
                {
                    try
                    {
                        s.ApplyLine(line);
                    }
                    catch (Exception)
                    {
                        // ignore a single bad line
                    }
                }
            }
            catch (Exception)
            {
                // unreadable file: keep what we have (defaults for the rest)
            }
            s.ResolveHotkeyConflicts();
            return s;
        }

        private void ApplyLine(string line)
        {
            if (line == null) return;
            string t = line.Trim();
            if (t.Length == 0 || t[0] == '#' || t[0] == ';' || t[0] == '[') return;
            int eq = t.IndexOf('=');
            if (eq <= 0) return;
            string key = t.Substring(0, eq).Trim().ToLowerInvariant();
            string value = t.Substring(eq + 1).Trim();

            switch (key)
            {
                case "delay_ms":
                    DelayMs = ParseInt(value, DelayDefault, DelayMin, DelayMax);
                    break;
                case "variation_ms":
                    VariationMs = ParseInt(value, VariationDefault, VariationMin, VariationMax);
                    break;
                case "countdown_seconds":
                    CountdownSeconds = ParseInt(value, CountdownDefault, CountdownMin, CountdownMax);
                    break;
                case "hotkey_start":
                    StartHotkey = ParseHotkey(value, DefaultStartHotkey);
                    break;
                case "hotkey_pause":
                    PauseHotkey = ParseHotkey(value, DefaultPauseHotkey);
                    break;
                case "hotkey_stop":
                    StopHotkey = ParseHotkey(value, DefaultStopHotkey);
                    break;
                case "typing_mode":
                    if (value.Equals("KeyPress", StringComparison.OrdinalIgnoreCase) || value == "1") Mode = TypingMode.KeyPress;
                    else Mode = TypingMode.Unicode;
                    break;
                case "new_line_key":
                    if (value.Equals("ShiftEnter", StringComparison.OrdinalIgnoreCase) || value == "1") NewLine = NewLineKey.ShiftEnter;
                    else NewLine = NewLineKey.Enter;
                    break;
                case "click_at_pointer":
                    ClickAtPointer = ParseBool(value, false);
                    break;
                case "countdown_for_hotkey":
                    CountdownForHotkey = ParseBool(value, false);
                    break;
                case "always_on_top":
                    AlwaysOnTop = ParseBool(value, false);
                    break;
                case "window_maximized":
                    WindowMaximized = ParseBool(value, false);
                    break;
                case "window_bounds":
                    WindowBounds = ParseBounds(value);
                    break;
                default:
                    break; // unknown keys are ignored
            }
        }

        private void ResolveHotkeyConflicts()
        {
            if (pauseHotkey.ConflictsWith(startHotkey)) pauseHotkey = Hotkey.None;
            if (stopHotkey.ConflictsWith(startHotkey) || stopHotkey.ConflictsWith(pauseHotkey)) stopHotkey = Hotkey.None;
        }

        private static int ParseInt(string value, int fallback, int min, int max)
        {
            long v;
            if (long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out v)) return Clamp(v, min, max);
            return fallback;
        }

        private static bool ParseBool(string value, bool fallback)
        {
            string v = value.ToLowerInvariant();
            if (v == "true" || v == "1" || v == "yes" || v == "on") return true;
            if (v == "false" || v == "0" || v == "no" || v == "off") return false;
            return fallback;
        }

        private static Hotkey ParseHotkey(string value, Hotkey fallback)
        {
            Hotkey hk;
            if (Hotkey.TryParse(value, out hk) && Hotkey.Validate(hk) == null) return hk;
            return fallback;
        }

        private static Rectangle ParseBounds(string value)
        {
            string[] p = value.Split(',');
            if (p.Length != 4) return Rectangle.Empty;
            int[] n = new int[4];
            for (int i = 0; i < 4; i++)
            {
                if (!int.TryParse(p[i].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out n[i])) return Rectangle.Empty;
            }
            if (n[2] <= 0 || n[3] <= 0 || n[2] > 100000 || n[3] > 100000) return Rectangle.Empty;
            if (Math.Abs((long)n[0]) > 1000000 || Math.Abs((long)n[1]) > 1000000) return Rectangle.Empty;
            return new Rectangle(n[0], n[1], n[2], n[3]);
        }

        public string Serialize()
        {
            CultureInfo inv = CultureInfo.InvariantCulture;
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("# Auto Typer settings");
            sb.AppendLine("delay_ms=" + delayMs.ToString(inv));
            sb.AppendLine("variation_ms=" + variationMs.ToString(inv));
            sb.AppendLine("countdown_seconds=" + countdownSeconds.ToString(inv));
            sb.AppendLine("hotkey_start=" + startHotkey.ToString());
            sb.AppendLine("hotkey_pause=" + pauseHotkey.ToString());
            sb.AppendLine("hotkey_stop=" + stopHotkey.ToString());
            sb.AppendLine("typing_mode=" + (mode == TypingMode.KeyPress ? "KeyPress" : "Unicode"));
            sb.AppendLine("new_line_key=" + (newLine == NewLineKey.ShiftEnter ? "ShiftEnter" : "Enter"));
            sb.AppendLine("click_at_pointer=" + (ClickAtPointer ? "true" : "false"));
            sb.AppendLine("countdown_for_hotkey=" + (CountdownForHotkey ? "true" : "false"));
            sb.AppendLine("always_on_top=" + (AlwaysOnTop ? "true" : "false"));
            sb.AppendLine("window_maximized=" + (WindowMaximized ? "true" : "false"));
            if (!windowBounds.IsEmpty)
            {
                sb.AppendLine("window_bounds=" + windowBounds.X.ToString(inv) + "," + windowBounds.Y.ToString(inv) + ","
                    + windowBounds.Width.ToString(inv) + "," + windowBounds.Height.ToString(inv));
            }
            return sb.ToString();
        }

        /// <summary>
        /// Writes to a temporary file first and then replaces the real file, so a crash while saving
        /// cannot leave a half-written settings file. Throws on I/O failure.
        /// </summary>
        public void Save(string path)
        {
            if (string.IsNullOrEmpty(path)) throw new ArgumentException("A settings path is required.", "path");
            string dir = Path.GetDirectoryName(Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            string tmp = path + ".tmp";
            File.WriteAllText(tmp, Serialize(), new UTF8Encoding(false));

            if (File.Exists(path))
            {
                try
                {
                    File.Replace(tmp, path, null, true);
                    return;
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }
                catch (PlatformNotSupportedException)
                {
                }
                File.Copy(tmp, path, true);
                File.Delete(tmp);
            }
            else
            {
                File.Move(tmp, path);
            }
        }

        /// <summary>Save without throwing; returns false with a message on failure.</summary>
        public bool TrySave(string path, out string error)
        {
            error = null;
            try
            {
                Save(path);
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }
    }
}
