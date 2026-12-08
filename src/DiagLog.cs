using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace AutoTyper
{
    /// <summary>
    /// Opt-in diagnostic log. It is off unless the app is started with --diag or the environment
    /// variable AUTOTYPER_DIAG is set to something other than 0/false. When it is on, Auto Typer
    /// records the events that can end the process - WM_CLOSE, WM_SYSCOMMAND / SC_CLOSE, the session
    /// end messages, the close reason and the return of the message loop - to
    /// %TEMP%\AutoTyper-diag.log, so an exit nobody asked for can be traced to the message that
    /// caused it. Every member is safe to call at any time and never throws.
    /// </summary>
    public static class DiagLog
    {
        private static readonly object Sync = new object();
        private static bool enabled;
        private static string filePath;

        public static bool IsEnabled
        {
            get { return enabled; }
        }

        /// <summary>Full path of the log file, or null while logging is off.</summary>
        public static string FilePath
        {
            get { lock (Sync) { return filePath; } }
        }

        /// <summary>Turns logging on if --diag was passed or AUTOTYPER_DIAG is set.</summary>
        public static void Enable(string[] args)
        {
            if (enabled) return;
            bool on = false;
            try
            {
                string v = Environment.GetEnvironmentVariable("AUTOTYPER_DIAG");
                if (!string.IsNullOrEmpty(v))
                {
                    v = v.Trim();
                    on = v != "0" && !string.Equals(v, "false", StringComparison.OrdinalIgnoreCase);
                }
            }
            catch (Exception)
            {
                // an unreadable environment just means "off"
            }
            if (args != null)
            {
                foreach (string a in args)
                {
                    if (a == null) continue;
                    string t = a.Trim();
                    if (string.Equals(t, "--diag", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(t, "/diag", StringComparison.OrdinalIgnoreCase))
                        on = true;
                }
            }
            if (!on) return;

            try
            {
                string file = Path.Combine(Path.GetTempPath(), "AutoTyper-diag.log");
                lock (Sync)
                {
                    filePath = file;
                    enabled = true;
                }
                Write("---- Auto Typer started, pid "
                    + NativeMethods.GetCurrentProcessId().ToString(CultureInfo.InvariantCulture)
                    + ", " + (IntPtr.Size == 8 ? "x64" : "x86") + " ----");
            }
            catch (Exception)
            {
                enabled = false;
            }
        }

        /// <summary>Appends one timestamped line. Does nothing while logging is off.</summary>
        public static void Write(string message)
        {
            if (!enabled) return;
            try
            {
                string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture)
                    + "  " + (message ?? string.Empty) + Environment.NewLine;
                byte[] bytes = Encoding.UTF8.GetBytes(line);
                lock (Sync)
                {
                    if (filePath == null) return;
                    using (FileStream fs = new FileStream(filePath, FileMode.Append, FileAccess.Write,
                        FileShare.ReadWrite | FileShare.Delete))
                    {
                        fs.Write(bytes, 0, bytes.Length);
                    }
                }
            }
            catch (Exception)
            {
                // diagnostics must never disturb the app
            }
        }
    }
}
