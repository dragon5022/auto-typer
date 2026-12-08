using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace AutoTyper.Tests
{
    internal sealed class SkipException : Exception
    {
        public SkipException(string message) : base(message)
        {
        }
    }

    /// <summary>One key of a fake layout, modelled like a row of a real kbd*.dll table.</summary>
    internal sealed class FakeKey
    {
        public int Vk;
        public uint Scan;
        public char Normal;
        public char Shifted;
        public char AltGr;
        public char AltGrShifted;
        public bool NormalDead;
        public bool ShiftedDead;
        public bool AltGrDead;
        public bool AltGrShiftedDead;
        /// <summary>CAPLOK: Caps Lock acts like Shift on this key.</summary>
        public bool CapLok;
        /// <summary>CAPLOKALTGR: Caps Lock acts like Shift on the AltGr levels of this key.</summary>
        public bool CapLokAltGr;
        /// <summary>SGCAPS: what the key gives while Caps Lock is on ('\0' = no Caps Lock row).</summary>
        public char CapsNormal;
        public char CapsShifted;
    }

    /// <summary>
    /// A deterministic keyboard layout so key-press tests do not depend on this machine. It models the
    /// parts of a real layout that key-press mode has to respect: dead keys per shift level, the
    /// per-key Caps Lock rules (CAPLOK, CAPLOKALTGR) and SGCAPS Caps Lock rows.
    /// </summary>
    internal sealed class FakeLayout : IKeyboardLayoutInfo
    {
        public bool Caps;
        private readonly List<FakeKey> keys = new List<FakeKey>();

        /// <summary>US-International-like: AltGr '@', a dead '`' and a dead Shift+6 circumflex.</summary>
        public FakeLayout()
        {
            const string row1 = "QWERTYUIOP";
            const string row2 = "ASDFGHJKL";
            const string row3 = "ZXCVBNM";
            for (int i = 0; i < row1.Length; i++) AddLetter(row1[i], (uint)(0x10 + i));
            for (int i = 0; i < row2.Length; i++) AddLetter(row2[i], (uint)(0x1E + i));
            for (int i = 0; i < row3.Length; i++) AddLetter(row3[i], (uint)(0x2C + i));

            const string shifted = ")!\"#$%^&*(";
            for (int d = 0; d <= 9; d++)
            {
                FakeKey digit = Add(0x30 + d, d == 0 ? 0x0Bu : (uint)(0x01 + d), (char)('0' + d), shifted[d]);
                if (d == 6) digit.ShiftedDead = true;   // US-International: Shift+6 is a dead circumflex
            }
            Add(0x20, 0x39, ' ', '\0');
            Add(0xBD, 0x0C, '-', '_');
            Add(0xC0, 0x29, '`', '~').NormalDead = true;
            Find(0x51).AltGr = '@';                     // AltGr + Q, like many European layouts
        }

        private FakeLayout(bool empty)
        {
        }

        /// <summary>
        /// The cases VkKeyScanEx alone cannot describe: a CAPLOK digit row (German), an AltGr dead key
        /// (French), an SGCAPS capital that exists only with Caps Lock on (Czech), AltGr letters that
        /// follow Caps Lock (Polish) and an accent key that ignores Caps Lock (Italian).
        /// </summary>
        public static FakeLayout Exotic()
        {
            FakeLayout f = new FakeLayout(true);
            f.Add(0x31, 0x02, '1', '!').CapLok = true;
            FakeKey two = f.Add(0x32, 0x03, '2', '"');
            two.AltGr = '~';
            two.AltGrDead = true;
            two.AltGrShifted = '\u02C7';   // Czech / Hungarian style: AltGr+Shift is a dead caron
            two.AltGrShiftedDead = true;
            FakeKey four = f.Add(0x34, 0x05, '\u010D', '4');
            four.CapsNormal = '\u010C';
            four.CapsShifted = '4';
            FakeKey z = f.Add(0x5A, 0x2C, 'z', 'Z');
            z.CapLok = true;
            z.CapLokAltGr = true;
            z.AltGr = '\u017C';
            z.AltGrShifted = '\u017B';
            f.Add(0xBA, 0x27, '\u00E8', '\u00E9');
            return f;
        }

        private FakeKey Add(int vk, uint scan, char normal, char shifted)
        {
            FakeKey k = new FakeKey();
            k.Vk = vk;
            k.Scan = scan;
            k.Normal = normal;
            k.Shifted = shifted;
            keys.Add(k);
            return k;
        }

        private void AddLetter(char upper, uint scan)
        {
            Add(upper, scan, char.ToLowerInvariant(upper), upper).CapLok = true;
        }

        private FakeKey Find(int vk)
        {
            foreach (FakeKey k in keys)
            {
                if (k.Vk == vk) return k;
            }
            return null;
        }

        public short VkKeyScan(char c)
        {
            if (c == '\0') return -1;
            foreach (FakeKey k in keys)
            {
                // Like the real VkKeyScanEx: dead-key and Caps Lock rows map back to the owning key.
                if (c == k.Normal || c == k.CapsNormal) return (short)k.Vk;
                if (c == k.Shifted || c == k.CapsShifted) return (short)(0x100 | k.Vk);
                if (c == k.AltGr) return (short)(0x600 | k.Vk);
                if (c == k.AltGrShifted) return (short)(0x700 | k.Vk);
            }
            return -1;
        }

        public uint ScanCode(int vk)
        {
            FakeKey k = Find(vk);
            return k == null ? 0u : k.Scan;
        }

        public string Produces(int vk, uint scan, bool shift, bool ctrl, bool alt, bool capsLock, out bool isDeadKey)
        {
            isDeadKey = false;
            FakeKey k = Find(vk);
            if (k == null) return string.Empty;
            if (ctrl != alt) return string.Empty; // Ctrl alone gives control characters, Alt alone nothing

            char ch;
            bool dead;
            if (ctrl && alt)
            {
                bool s = shift;
                if (capsLock && k.CapLokAltGr) s = !s;
                ch = s ? k.AltGrShifted : k.AltGr;
                dead = s ? k.AltGrShiftedDead : k.AltGrDead;
            }
            else if (capsLock && (k.CapsNormal != '\0' || k.CapsShifted != '\0'))
            {
                ch = shift ? k.CapsShifted : k.CapsNormal;
                dead = false;
            }
            else
            {
                bool s = shift;
                if (capsLock && k.CapLok) s = !s;
                ch = s ? k.Shifted : k.Normal;
                dead = s ? k.ShiftedDead : k.NormalDead;
            }

            if (dead)
            {
                isDeadKey = true;
                return string.Empty;
            }
            if (ch == '\0') return string.Empty;
            return ch.ToString();
        }

        public bool CapsLockOn
        {
            get { return Caps; }
        }
    }

    internal static class TestHarness
    {
        private static int passed;
        private static int failed;
        private static int skipped;

        [STAThread]
        private static int Main(string[] args)
        {
            bool live = false;
            foreach (string a in args)
            {
                if (string.Equals(a, "--live", StringComparison.OrdinalIgnoreCase)) live = true;
            }

            Console.WriteLine("Auto Typer test harness - " + (IntPtr.Size == 8 ? "x64" : "x86") + " process");
            Console.WriteLine();

            Run("INPUT struct marshals to 40 bytes (x64) / 28 bytes (x86)", TestInputSize);
            Run("Translator: CRLF, lone CR and lone LF each give exactly one new line", TestNewLines);
            Run("Translator: tab kept, other control characters skipped", TestControlChars);
            Run("Translator: surrogate pair is one character sent as two unicode units", TestSurrogatePair);
            Run("Translator: character and line counts for the info line", TestCounts);
            Run("New line key: Enter", TestEnter);
            Run("New line key: Shift+Enter", TestShiftEnter);
            Run("Tab is sent as the Tab key", TestTabKey);
            Run("Unicode mode: character becomes a KEYEVENTF_UNICODE down/up pair", TestUnicodeChar);
            Run("Key-press mode: 'A' = Shift down, A down, A up, Shift up in one batch", TestKeyPressUpperA);
            Run("Key-press mode: Caps Lock inverts Shift for letters only", TestCapsLock);
            Run("Key-press mode: AltGr character uses Ctrl+Alt", TestAltGr);
            Run("Key-press mode: unmappable, dead-key and emoji characters fall back to unicode", TestFallback);
            Run("Key-press mode: a dead key on any shift level falls back to unicode", TestKeyPressDeadKeyLevels);
            Run("Key-press mode: Caps Lock follows the layout (CAPLOK, CAPLOKALTGR, SGCAPS)", TestKeyPressCapsLockRules);
            Run("Every batch releases every key it presses (no stuck modifiers)", TestBalancedBatches);
            Run("Hotkey: format and parse round trip", TestHotkeyRoundTrip);
            Run("Hotkey: validation rejects keys used for typing", TestHotkeyValidation);
            Run("Hotkey: duplicates are detected", TestHotkeyDuplicates);
            Run("Settings: save/load round trip to a temp path", TestSettingsRoundTrip);
            Run("Settings: missing file gives defaults", TestSettingsMissing);
            Run("Settings: corrupt and out-of-range values give defaults / clamps", TestSettingsCorrupt);
            Run("Delay math: never negative, within bounds, estimates", TestDelayMath);
            Run("Duration text for the info line", TestDurationFormat);
            Run("Engine: state machine (countdown, ignore start, pause/resume, stop) without typing", TestEngineStates);
            Run("Close guard: only a real user or system close may end the app", TestCloseRequestFilter);
            Run("Close guard: an SC_CLOSE counts as the user only right after a close gesture", TestCloseGestureWindow);
            Run("Window icon: valid for the life of the form, small copy owns its handle", TestAppIcon);

            if (live)
            {
                Console.WriteLine();
                Console.WriteLine("Live tests (synthetic keyboard input into this harness's own window only)");
                RunLiveTests();
            }

            Console.WriteLine();
            Console.WriteLine("Summary: " + passed + " passed, " + failed + " failed, " + skipped + " skipped");
            Console.WriteLine(failed == 0 ? "ALL TESTS PASSED" : "SOME TESTS FAILED");
            return failed == 0 ? 0 : 1;
        }

        // ---------------------------------------------------------------- helpers

        private static void Run(string name, Action test)
        {
            try
            {
                test();
                passed++;
                Console.WriteLine("PASS     " + name);
            }
            catch (SkipException ex)
            {
                skipped++;
                Console.WriteLine("SKIPPED  " + name + " - " + ex.Message);
            }
            catch (Exception ex)
            {
                failed++;
                Console.WriteLine("FAIL     " + name + " - " + ex.Message);
            }
        }

        private static void Check(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
        }

        private static void Equal<T>(T expected, T actual, string what)
        {
            if (!EqualityComparer<T>.Default.Equals(expected, actual))
                throw new Exception(what + ": expected <" + Printable(Convert.ToString(expected)) + "> but got <" + Printable(Convert.ToString(actual)) + ">");
        }

        private static string Printable(string s)
        {
            if (s == null) return "null";
            StringBuilder sb = new StringBuilder();
            foreach (char c in s)
            {
                if (c == '\r') sb.Append("\\r");
                else if (c == '\n') sb.Append("\\n");
                else if (c == '\t') sb.Append("\\t");
                else if (c < 0x20 || c > 0x7E) sb.Append("\\u").Append(((int)c).ToString("X4"));
                else sb.Append(c);
            }
            return sb.ToString();
        }

        private static List<KeyAction> Actions(string text)
        {
            return new List<KeyAction>(TextTranslator.Translate(text));
        }

        private static string Kinds(List<KeyAction> actions)
        {
            StringBuilder sb = new StringBuilder();
            foreach (KeyAction a in actions)
            {
                if (a.Kind == KeyActionKind.NewLine) sb.Append('N');
                else if (a.Kind == KeyActionKind.Tab) sb.Append('T');
                else sb.Append(a.Unit);
            }
            return sb.ToString();
        }

        private static void ExpectKey(INPUT[] b, int i, int vk, int scan, uint flags)
        {
            Equal(NativeMethods.INPUT_KEYBOARD, b[i].type, "event " + i + " type");
            Equal(vk, (int)b[i].U.ki.wVk, "event " + i + " wVk");
            Equal(scan, (int)b[i].U.ki.wScan, "event " + i + " wScan");
            Equal(flags, b[i].U.ki.dwFlags, "event " + i + " dwFlags");
        }

        // ---------------------------------------------------------------- unit tests

        private static void TestInputSize()
        {
            int expected = IntPtr.Size == 8 ? 40 : 28;
            Equal(expected, Marshal.SizeOf(typeof(INPUT)), "Marshal.SizeOf(INPUT)");
            Equal(expected, KeySender.InputSize, "KeySender.InputSize");
            Equal(IntPtr.Size == 8 ? 8 : 4, (int)Marshal.OffsetOf(typeof(INPUT), "U"), "offset of union");
            Equal(IntPtr.Size == 8 ? 24 : 16, Marshal.SizeOf(typeof(KEYBDINPUT)), "Marshal.SizeOf(KEYBDINPUT)");
            Equal(IntPtr.Size == 8 ? 32 : 24, Marshal.SizeOf(typeof(MOUSEINPUT)), "Marshal.SizeOf(MOUSEINPUT)");
        }

        private static void TestNewLines()
        {
            Equal("aNbNcNd", Kinds(Actions("a\r\nb\rc\nd")), "CRLF / CR / LF");
            Equal("NN", Kinds(Actions("\r\n\r\n")), "two CRLF");
            Equal("NN", Kinds(Actions("\n\r")), "LF then CR");
            Equal("NN", Kinds(Actions("\r\r\n")), "CR then CRLF");
            Equal("N", Kinds(Actions("\r")), "trailing CR");
            Equal(0, Actions(string.Empty).Count, "empty text");
            Equal(0, Actions(null).Count, "null text");
        }

        private static void TestControlChars()
        {
            Equal("aTbcd", Kinds(Actions("a\tb\u0001\u0007\u001Bc\u007F\u0085d")), "tab kept, controls skipped");
            Check(TextTranslator.IsSkippedControl('\u0000'), "NUL should be skipped");
            Check(!TextTranslator.IsSkippedControl('\t'), "tab must not be skipped");
            Check(!TextTranslator.IsSkippedControl('\r') && !TextTranslator.IsSkippedControl('\n'), "CR/LF must not be skipped");
            Check(!TextTranslator.IsSkippedControl('\u00E9'), "letters must not be skipped");
        }

        private static void TestSurrogatePair()
        {
            List<KeyAction> a = Actions("x\uD83D\uDE00y");
            Equal(3, a.Count, "action count");
            Check(a[1].IsSurrogatePair, "middle action should be a surrogate pair");
            Equal('\uD83D', a[1].Unit, "high surrogate");
            Equal('\uDE00', a[1].LowSurrogate, "low surrogate");

            INPUT[] b = KeySender.CreateBuffer();
            int n = KeySender.Build(a[1], TypingMode.Unicode, NewLineKey.Enter, null, b);
            Equal(4, n, "events for surrogate pair");
            ExpectKey(b, 0, 0, 0xD83D, NativeMethods.KEYEVENTF_UNICODE);
            ExpectKey(b, 1, 0, 0xD83D, NativeMethods.KEYEVENTF_UNICODE | NativeMethods.KEYEVENTF_KEYUP);
            ExpectKey(b, 2, 0, 0xDE00, NativeMethods.KEYEVENTF_UNICODE);
            ExpectKey(b, 3, 0, 0xDE00, NativeMethods.KEYEVENTF_UNICODE | NativeMethods.KEYEVENTF_KEYUP);

            List<KeyAction> lone = Actions("\uD83D");
            Equal(1, lone.Count, "lone surrogate count");
            Check(!lone[0].IsSurrogatePair, "lone surrogate is not a pair");
            Equal(2, KeySender.Build(lone[0], TypingMode.Unicode, NewLineKey.Enter, null, b), "lone surrogate events");
        }

        private static void TestCounts()
        {
            TextStats s = TextTranslator.GetStats("Hello\r\nWorld\n\tX");
            Equal(14L, s.Characters, "characters");
            Equal(3L, s.Lines, "lines");

            s = TextTranslator.GetStats(string.Empty);
            Equal(0L, s.Characters, "empty characters");
            Equal(0L, s.Lines, "empty lines");

            s = TextTranslator.GetStats("abc\r\n");
            Equal(4L, s.Characters, "trailing CRLF characters");
            Equal(2L, s.Lines, "trailing CRLF lines");

            s = TextTranslator.GetStats("caf\u00E9 \uD83D\uDE00\u0001");
            Equal(6L, s.Characters, "accent + emoji + skipped control");

            // The count must always equal what Translate() yields.
            Random r = new Random(42);
            char[] pool = { 'a', 'Z', ' ', '\r', '\n', '\t', '\u0001', '\uD83D', '\uDE00', '\u00E9', '\u007F' };
            for (int round = 0; round < 200; round++)
            {
                StringBuilder sb = new StringBuilder();
                int len = r.Next(0, 40);
                for (int i = 0; i < len; i++) sb.Append(pool[r.Next(pool.Length)]);
                string text = sb.ToString();
                Equal((long)Actions(text).Count, TextTranslator.CountCharacters(text), "count vs Translate for \"" + Printable(text) + "\"");
            }
        }

        private static void TestEnter()
        {
            INPUT[] b = KeySender.CreateBuffer();
            int n = KeySender.Build(KeyAction.NewLine(), TypingMode.Unicode, NewLineKey.Enter, null, b);
            Equal(2, n, "event count (unicode mode)");
            ExpectKey(b, 0, NativeMethods.VK_RETURN, 0x1C, 0);
            ExpectKey(b, 1, NativeMethods.VK_RETURN, 0x1C, NativeMethods.KEYEVENTF_KEYUP);

            n = KeySender.Build(KeyAction.NewLine(), TypingMode.KeyPress, NewLineKey.Enter, new FakeLayout(), b);
            Equal(2, n, "event count (key-press mode)");
            ExpectKey(b, 0, NativeMethods.VK_RETURN, 0x1C, NativeMethods.KEYEVENTF_SCANCODE);
            ExpectKey(b, 1, NativeMethods.VK_RETURN, 0x1C, NativeMethods.KEYEVENTF_SCANCODE | NativeMethods.KEYEVENTF_KEYUP);
        }

        private static void TestShiftEnter()
        {
            INPUT[] b = KeySender.CreateBuffer();
            int n = KeySender.Build(KeyAction.NewLine(), TypingMode.Unicode, NewLineKey.ShiftEnter, null, b);
            Equal(4, n, "event count");
            ExpectKey(b, 0, NativeMethods.VK_LSHIFT, 0x2A, 0);
            ExpectKey(b, 1, NativeMethods.VK_RETURN, 0x1C, 0);
            ExpectKey(b, 2, NativeMethods.VK_RETURN, 0x1C, NativeMethods.KEYEVENTF_KEYUP);
            ExpectKey(b, 3, NativeMethods.VK_LSHIFT, 0x2A, NativeMethods.KEYEVENTF_KEYUP);
        }

        private static void TestTabKey()
        {
            INPUT[] b = KeySender.CreateBuffer();
            List<KeyAction> a = Actions("\t");
            Equal(1, a.Count, "tab actions");
            int n = KeySender.Build(a[0], TypingMode.Unicode, NewLineKey.ShiftEnter, null, b);
            Equal(2, n, "event count");
            ExpectKey(b, 0, NativeMethods.VK_TAB, 0x0F, 0);
            ExpectKey(b, 1, NativeMethods.VK_TAB, 0x0F, NativeMethods.KEYEVENTF_KEYUP);
        }

        private static void TestUnicodeChar()
        {
            INPUT[] b = KeySender.CreateBuffer();
            int n = KeySender.Build(KeyAction.ForChar('A'), TypingMode.Unicode, NewLineKey.Enter, new FakeLayout(), b);
            Equal(2, n, "event count");
            ExpectKey(b, 0, 0, 'A', NativeMethods.KEYEVENTF_UNICODE);
            ExpectKey(b, 1, 0, 'A', NativeMethods.KEYEVENTF_UNICODE | NativeMethods.KEYEVENTF_KEYUP);
        }

        private static void TestKeyPressUpperA()
        {
            INPUT[] b = KeySender.CreateBuffer();
            int n = KeySender.Build(KeyAction.ForChar('A'), TypingMode.KeyPress, NewLineKey.Enter, new FakeLayout(), b);
            Equal(4, n, "event count");
            uint sc = NativeMethods.KEYEVENTF_SCANCODE;
            uint up = NativeMethods.KEYEVENTF_KEYUP;
            ExpectKey(b, 0, NativeMethods.VK_LSHIFT, 0x2A, sc);
            ExpectKey(b, 1, 0x41, 0x1E, sc);
            ExpectKey(b, 2, 0x41, 0x1E, sc | up);
            ExpectKey(b, 3, NativeMethods.VK_LSHIFT, 0x2A, sc | up);

            n = KeySender.Build(KeyAction.ForChar('k'), TypingMode.KeyPress, NewLineKey.Enter, new FakeLayout(), b);
            Equal(2, n, "'k' event count");
            ExpectKey(b, 0, 0x4B, 0x25, sc);
            ExpectKey(b, 1, 0x4B, 0x25, sc | up);
        }

        private static void TestCapsLock()
        {
            FakeLayout caps = new FakeLayout();
            caps.Caps = true;
            INPUT[] b = KeySender.CreateBuffer();
            Equal(4, KeySender.Build(KeyAction.ForChar('a'), TypingMode.KeyPress, NewLineKey.Enter, caps, b), "'a' with Caps Lock needs Shift");
            ExpectKey(b, 0, NativeMethods.VK_LSHIFT, 0x2A, NativeMethods.KEYEVENTF_SCANCODE);
            Equal(2, KeySender.Build(KeyAction.ForChar('A'), TypingMode.KeyPress, NewLineKey.Enter, caps, b), "'A' with Caps Lock needs no Shift");
            ExpectKey(b, 0, 0x41, 0x1E, NativeMethods.KEYEVENTF_SCANCODE);
            Equal(2, KeySender.Build(KeyAction.ForChar('1'), TypingMode.KeyPress, NewLineKey.Enter, caps, b), "'1' is not affected by Caps Lock");
            Equal(4, KeySender.Build(KeyAction.ForChar('!'), TypingMode.KeyPress, NewLineKey.Enter, caps, b), "'!' still needs Shift");
            Equal(6, KeySender.Build(KeyAction.ForChar('@'), TypingMode.KeyPress, NewLineKey.Enter, caps, b), "AltGr char ignores Caps Lock");
        }

        private static void TestAltGr()
        {
            INPUT[] b = KeySender.CreateBuffer();
            int n = KeySender.Build(KeyAction.ForChar('@'), TypingMode.KeyPress, NewLineKey.Enter, new FakeLayout(), b);
            Equal(6, n, "event count");
            uint sc = NativeMethods.KEYEVENTF_SCANCODE;
            uint up = NativeMethods.KEYEVENTF_KEYUP;
            ExpectKey(b, 0, NativeMethods.VK_LCONTROL, 0x1D, sc);
            ExpectKey(b, 1, NativeMethods.VK_LMENU, 0x38, sc);
            ExpectKey(b, 2, 0x51, 0x10, sc);
            ExpectKey(b, 3, 0x51, 0x10, sc | up);
            ExpectKey(b, 4, NativeMethods.VK_LMENU, 0x38, sc | up);
            ExpectKey(b, 5, NativeMethods.VK_LCONTROL, 0x1D, sc | up);
        }

        private static void TestFallback()
        {
            INPUT[] b = KeySender.CreateBuffer();
            FakeLayout layout = new FakeLayout();
            int n = KeySender.Build(KeyAction.ForChar('\u00E9'), TypingMode.KeyPress, NewLineKey.Enter, layout, b);
            Equal(2, n, "unmappable char events");
            ExpectKey(b, 0, 0, 0xE9, NativeMethods.KEYEVENTF_UNICODE);
            ExpectKey(b, 1, 0, 0xE9, NativeMethods.KEYEVENTF_UNICODE | NativeMethods.KEYEVENTF_KEYUP);

            n = KeySender.Build(KeyAction.ForChar('`'), TypingMode.KeyPress, NewLineKey.Enter, layout, b);
            Equal(2, n, "dead key events");
            ExpectKey(b, 0, 0, '`', NativeMethods.KEYEVENTF_UNICODE);

            List<KeyAction> emoji = Actions("\uD83D\uDE00");
            n = KeySender.Build(emoji[0], TypingMode.KeyPress, NewLineKey.Enter, layout, b);
            Equal(4, n, "emoji events in key-press mode");
            ExpectKey(b, 0, 0, 0xD83D, NativeMethods.KEYEVENTF_UNICODE);
            ExpectKey(b, 2, 0, 0xDE00, NativeMethods.KEYEVENTF_UNICODE);
        }

        private static void TestKeyPressDeadKeyLevels()
        {
            INPUT[] b = KeySender.CreateBuffer();
            FakeLayout us = new FakeLayout();

            // US-International: '^' lives on Shift+6 as a DEAD key. VkKeyScanEx still reports Shift+6
            // and the unshifted '6' is not dead, so only asking the layout what the press really
            // produces catches it. Pressing it would swallow the next character ("3 ^ 2" -> "3 ^2").
            Equal((short)0x136, us.VkKeyScan('^'), "VkKeyScan reports Shift + 6 for the dead circumflex");
            int n = KeySender.Build(KeyAction.ForChar('^'), TypingMode.KeyPress, NewLineKey.Enter, us, b);
            Equal(2, n, "a dead key on the Shift level must fall back to unicode");
            ExpectKey(b, 0, 0, '^', NativeMethods.KEYEVENTF_UNICODE);
            ExpectKey(b, 1, 0, '^', NativeMethods.KEYEVENTF_UNICODE | NativeMethods.KEYEVENTF_KEYUP);

            // The same key without Shift is still a normal key press.
            n = KeySender.Build(KeyAction.ForChar('6'), TypingMode.KeyPress, NewLineKey.Enter, us, b);
            Equal(2, n, "'6' is still a key press");
            ExpectKey(b, 0, 0x36, 0x07, NativeMethods.KEYEVENTF_SCANCODE);

            // French-style dead tilde on the AltGr level.
            FakeLayout exotic = FakeLayout.Exotic();
            Equal((short)0x632, exotic.VkKeyScan('~'), "VkKeyScan reports AltGr + 2 for the dead tilde");
            n = KeySender.Build(KeyAction.ForChar('~'), TypingMode.KeyPress, NewLineKey.Enter, exotic, b);
            Equal(2, n, "a dead key on the AltGr level must fall back to unicode");
            ExpectKey(b, 0, 0, '~', NativeMethods.KEYEVENTF_UNICODE);

            // ... and on the AltGr+Shift level.
            n = KeySender.Build(KeyAction.ForChar('\u02C7'), TypingMode.KeyPress, NewLineKey.Enter, exotic, b);
            Equal(2, n, "a dead key on the AltGr+Shift level must fall back to unicode");
            ExpectKey(b, 0, 0, 0x02C7, NativeMethods.KEYEVENTF_UNICODE);
        }

        private static void TestKeyPressCapsLockRules()
        {
            INPUT[] b = KeySender.CreateBuffer();
            uint sc = NativeMethods.KEYEVENTF_SCANCODE;
            uint up = NativeMethods.KEYEVENTF_KEYUP;
            FakeLayout f = FakeLayout.Exotic();

            // German-style digit row (CAPLOK): with Caps Lock on the bare key gives '!', so '1' needs Shift.
            Equal(2, KeySender.Build(KeyAction.ForChar('1'), TypingMode.KeyPress, NewLineKey.Enter, f, b),
                "'1' without Caps Lock");
            f.Caps = true;
            Equal(4, KeySender.Build(KeyAction.ForChar('1'), TypingMode.KeyPress, NewLineKey.Enter, f, b),
                "'1' with Caps Lock needs Shift on a CAPLOK digit row");
            ExpectKey(b, 0, NativeMethods.VK_LSHIFT, 0x2A, sc);
            ExpectKey(b, 1, 0x31, 0x02, sc);
            ExpectKey(b, 2, 0x31, 0x02, sc | up);
            ExpectKey(b, 3, NativeMethods.VK_LSHIFT, 0x2A, sc | up);

            // Italian-style accent key: a letter, but the layout does not apply Caps Lock to it.
            Equal(2, KeySender.Build(KeyAction.ForChar('\u00E8'), TypingMode.KeyPress, NewLineKey.Enter, f, b),
                "an accent key without CAPLOK must not invert Shift");
            ExpectKey(b, 0, 0xBA, 0x27, sc);

            // Polish-style AltGr letter (CAPLOKALTGR): Caps Lock flips the case of the AltGr level too.
            Equal(8, KeySender.Build(KeyAction.ForChar('\u017C'), TypingMode.KeyPress, NewLineKey.Enter, f, b),
                "an AltGr letter with Caps Lock needs Shift as well");
            ExpectKey(b, 0, NativeMethods.VK_LCONTROL, 0x1D, sc);
            ExpectKey(b, 1, NativeMethods.VK_LMENU, 0x38, sc);
            ExpectKey(b, 2, NativeMethods.VK_LSHIFT, 0x2A, sc);
            ExpectKey(b, 3, 0x5A, 0x2C, sc);
            ExpectKey(b, 7, NativeMethods.VK_LCONTROL, 0x1D, sc | up);
            f.Caps = false;
            Equal(6, KeySender.Build(KeyAction.ForChar('\u017C'), TypingMode.KeyPress, NewLineKey.Enter, f, b),
                "an AltGr letter without Caps Lock");

            // Czech-style SGCAPS letter: the capital exists only in the Caps Lock row.
            Equal(2, KeySender.Build(KeyAction.ForChar('\u010D'), TypingMode.KeyPress, NewLineKey.Enter, f, b),
                "the small SGCAPS letter is a plain key press");
            Equal((short)0x34, f.VkKeyScan('\u010C'), "VkKeyScan maps the SGCAPS capital back to the bare key");
            Equal(2, KeySender.Build(KeyAction.ForChar('\u010C'), TypingMode.KeyPress, NewLineKey.Enter, f, b),
                "the SGCAPS capital falls back to unicode while Caps Lock is off");
            ExpectKey(b, 0, 0, 0x010C, NativeMethods.KEYEVENTF_UNICODE);
            f.Caps = true;
            Equal(2, KeySender.Build(KeyAction.ForChar('\u010C'), TypingMode.KeyPress, NewLineKey.Enter, f, b),
                "the SGCAPS capital is a plain key press while Caps Lock is on");
            ExpectKey(b, 0, 0x34, 0x05, sc);
        }

        private static void TestBalancedBatches()
        {
            string sample = "Hello, World! @ 123 -`\u00E9\uD83D\uDE00\t\r\nABC xyz ^~\u010C\u010D\u017C\u00E8";
            INPUT[] b = KeySender.CreateBuffer();
            FakeLayout[] layouts = { new FakeLayout(), new FakeLayout(), FakeLayout.Exotic(), FakeLayout.Exotic() };
            layouts[1].Caps = true;
            layouts[3].Caps = true;
            foreach (TypingMode mode in new TypingMode[] { TypingMode.Unicode, TypingMode.KeyPress })
            {
                foreach (NewLineKey nl in new NewLineKey[] { NewLineKey.Enter, NewLineKey.ShiftEnter })
                {
                    foreach (FakeLayout layout in layouts)
                    {
                        foreach (KeyAction a in TextTranslator.Translate(sample))
                        {
                            int n = KeySender.Build(a, mode, nl, layout, b);
                            Check(n > 0 && n <= KeySender.MaxEventsPerAction, "batch size " + n);
                            List<int> held = new List<int>();
                            for (int i = 0; i < n; i++)
                            {
                                KEYBDINPUT ki = b[i].U.ki;
                                int id = (ki.dwFlags & NativeMethods.KEYEVENTF_UNICODE) != 0 ? 0x10000 + ki.wScan : ki.wVk;
                                if ((ki.dwFlags & NativeMethods.KEYEVENTF_KEYUP) == 0)
                                {
                                    held.Add(id);
                                }
                                else
                                {
                                    Check(held.Count > 0 && held[held.Count - 1] == id, "key-up out of order for '" + Printable(a.Unit.ToString()) + "'");
                                    held.RemoveAt(held.Count - 1);
                                }
                            }
                            Check(held.Count == 0, "a key stays pressed after the batch for '" + Printable(a.Unit.ToString()) + "'");
                        }
                    }
                }
            }
        }

        private static void TestHotkeyRoundTrip()
        {
            Hotkey ctrlAltK = new Hotkey(Keys.K, HotkeyModifiers.Control | HotkeyModifiers.Alt);
            Equal("Ctrl + Alt + K", ctrlAltK.ToString(), "format");
            Equal("F6", new Hotkey(Keys.F6, HotkeyModifiers.None).ToString(), "format F6");
            Equal("None", Hotkey.None.ToString(), "format None");
            Equal("Ctrl + Alt + Shift + Win + Page Down",
                new Hotkey(Keys.PageDown, HotkeyModifiers.Win | HotkeyModifiers.Shift | HotkeyModifiers.Alt | HotkeyModifiers.Control).ToString(), "format all modifiers");

            Hotkey[] samples =
            {
                Hotkey.None,
                new Hotkey(Keys.F6, HotkeyModifiers.None),
                ctrlAltK,
                new Hotkey(Keys.F10, HotkeyModifiers.Shift),
                new Hotkey(Keys.PageDown, HotkeyModifiers.Win | HotkeyModifiers.Control),
                new Hotkey(Keys.Add, HotkeyModifiers.Alt),
                new Hotkey(Keys.Oemplus, HotkeyModifiers.Control),
                new Hotkey(Keys.OemBackslash, HotkeyModifiers.Control | HotkeyModifiers.Shift),
                new Hotkey(Keys.VolumeMute, HotkeyModifiers.Control),
                new Hotkey(Keys.D7, HotkeyModifiers.Alt),
                new Hotkey(Keys.Scroll, HotkeyModifiers.None),
                new Hotkey(Keys.Tab, HotkeyModifiers.Control),
                new Hotkey(Keys.OemPipe, HotkeyModifiers.Alt)
            };
            foreach (Hotkey hk in samples)
            {
                Hotkey parsed;
                Check(Hotkey.TryParse(hk.ToString(), out parsed), "could not parse \"" + hk + "\"");
                Equal(hk, parsed, "round trip of \"" + hk + "\"");
            }

            Equal(ctrlAltK, Hotkey.Parse("ctrl+alt+k"), "compact lower-case form");
            Equal(ctrlAltK, Hotkey.Parse("  Control + Alt + K "), "Control alias");
            Check(Hotkey.Parse("").IsNone, "empty is None");
            Hotkey dummy;
            Check(!Hotkey.TryParse("Ctrl + Banana", out dummy), "unknown key must fail");
            Check(!Hotkey.TryParse("Hyper + K", out dummy), "unknown modifier must fail");
            Check(!Hotkey.TryParse("Ctrl + ShiftKey", out dummy), "modifier as key must fail");
            Check(!Hotkey.TryParse("65", out dummy), "numeric key code must fail");
            Check(!Hotkey.TryParse("A, B", out dummy), "flag list must fail");

            // Keys the WinForms Keys enum does not name (ABNT2, Japanese and OEM keys) must still get a
            // name that parses back: k.ToString() would give a flag list such as "LButton, Oemtilde".
            Equal("Ctrl + VK C1", new Hotkey((Keys)0xC1, HotkeyModifiers.Control).ToString(), "unnamed key format");
            Equal(new Hotkey((Keys)0xF3, HotkeyModifiers.Control | HotkeyModifiers.Alt),
                Hotkey.Parse("Ctrl + Alt + VK F3"), "unnamed key parses back");
            Check(!Hotkey.TryParse("VK 00", out dummy), "VK 00 must fail");
            Check(!Hotkey.TryParse("VK FF", out dummy), "VK FF must fail");
            Check(!Hotkey.TryParse("VK A0", out dummy), "a modifier VK must fail");
            Check(!Hotkey.TryParse("VK ZZ", out dummy), "a non-hex VK must fail");

            HotkeyModifiers[] modSets =
            {
                HotkeyModifiers.None,
                HotkeyModifiers.Shift,
                HotkeyModifiers.Control,
                HotkeyModifiers.Control | HotkeyModifiers.Alt
            };
            int combos = 0;
            foreach (HotkeyModifiers mods in modSets)
            {
                for (int code = 1; code <= 254; code++)
                {
                    Hotkey hk = new Hotkey((Keys)code, mods);
                    if (Hotkey.Validate(hk) != null) continue; // a capture box would reject it anyway
                    Hotkey back;
                    Check(Hotkey.TryParse(hk.ToString(), out back), "could not parse \"" + hk + "\" (VK " + code.ToString("X2") + ")");
                    Equal(hk, back, "round trip of VK " + code.ToString("X2") + " with " + mods);
                    combos++;
                }
            }
            Check(combos > 500, "expected several hundred valid combinations, got " + combos);

            // The name also has to survive a real settings file.
            string dir = NewTempDir();
            try
            {
                string path = Path.Combine(dir, "settings.ini");
                int[] unnamed = { 0x88, 0x92, 0x93, 0x94, 0x95, 0x96, 0xC1, 0xC2, 0xE1, 0xE3, 0xE9, 0xF0, 0xF1, 0xF2, 0xF3, 0xF4 };
                foreach (int code in unnamed)
                {
                    AppSettings saved = new AppSettings();
                    saved.StartHotkey = new Hotkey((Keys)code, HotkeyModifiers.Control);
                    Check(Hotkey.Validate(saved.StartHotkey) == null, "Ctrl + VK " + code.ToString("X2") + " should be valid");
                    saved.Save(path);
                    AppSettings reloaded = AppSettings.Load(path);
                    Equal(saved.StartHotkey.ToString(), reloaded.StartHotkey.ToString(),
                        "settings round trip for VK " + code.ToString("X2"));
                }
            }
            finally
            {
                DeleteDir(dir);
            }
        }

        private static void TestHotkeyValidation()
        {
            Keys[] typingKeys = { Keys.K, Keys.D1, Keys.OemMinus, Keys.Oemcomma, Keys.Space, Keys.Enter, Keys.Tab, Keys.NumPad5, Keys.Back };
            foreach (Keys k in typingKeys)
            {
                Check(Hotkey.Validate(new Hotkey(k, HotkeyModifiers.None)) != null, "bare " + k + " must be rejected");
                Check(Hotkey.Validate(new Hotkey(k, HotkeyModifiers.Shift)) != null, "Shift + " + k + " must be rejected");
            }
            Keys[] freeKeys = { Keys.F1, Keys.F6, Keys.F12, Keys.F24, Keys.Insert, Keys.Home, Keys.End, Keys.PageUp, Keys.PageDown, Keys.Pause, Keys.Scroll };
            foreach (Keys k in freeKeys)
            {
                Check(Hotkey.Validate(new Hotkey(k, HotkeyModifiers.None)) == null, "bare " + k + " must be accepted");
                Check(Hotkey.Validate(new Hotkey(k, HotkeyModifiers.Shift)) == null, "Shift + " + k + " must be accepted");
            }
            Check(Hotkey.Validate(new Hotkey(Keys.K, HotkeyModifiers.Control)) == null, "Ctrl + K accepted");
            Check(Hotkey.Validate(new Hotkey(Keys.Space, HotkeyModifiers.Alt)) == null, "Alt + Space accepted");
            Check(Hotkey.Validate(new Hotkey(Keys.Z, HotkeyModifiers.Win | HotkeyModifiers.Shift)) == null, "Win + Shift + Z accepted");
            Check(Hotkey.Validate(new Hotkey(Keys.ShiftKey, HotkeyModifiers.Control)) != null, "modifier-only rejected");
            Check(Hotkey.Validate(Hotkey.None) == null, "None accepted");
        }

        private static void TestHotkeyDuplicates()
        {
            Hotkey a = new Hotkey(Keys.K, HotkeyModifiers.Control);
            Hotkey b = Hotkey.Parse("Ctrl + K");
            Hotkey c = new Hotkey(Keys.K, HotkeyModifiers.Control | HotkeyModifiers.Shift);
            Check(a.ConflictsWith(b), "same combination must conflict");
            Check(!a.ConflictsWith(c), "different modifiers must not conflict");
            Check(!Hotkey.None.ConflictsWith(Hotkey.None), "None never conflicts");
            Equal(a.GetHashCode(), b.GetHashCode(), "hash codes of equal hotkeys");

            string dir = NewTempDir();
            try
            {
                string path = Path.Combine(dir, "settings.ini");
                File.WriteAllText(path, "hotkey_start=F7\r\nhotkey_stop=F7\r\n");
                AppSettings s = AppSettings.Load(path);
                Equal("F7", s.StartHotkey.ToString(), "start");
                Equal("None", s.PauseHotkey.ToString(), "pause (default F7 collides with start)");
                Equal("None", s.StopHotkey.ToString(), "stop (collides with start)");
            }
            finally
            {
                DeleteDir(dir);
            }
        }

        private static string NewTempDir()
        {
            string dir = Path.Combine(Path.GetTempPath(), "AutoTyperTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            return dir;
        }

        private static void DeleteDir(string dir)
        {
            try
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
            catch (Exception)
            {
            }
        }

        private static void TestSettingsRoundTrip()
        {
            string dir = NewTempDir();
            try
            {
                string path = Path.Combine(Path.Combine(dir, "nested folder"), "settings.ini");
                AppSettings s = new AppSettings();
                s.DelayMs = 1234;
                s.VariationMs = 77;
                s.CountdownSeconds = 9;
                s.StartHotkey = Hotkey.Parse("Ctrl + Alt + K");
                s.PauseHotkey = Hotkey.None;
                s.StopHotkey = Hotkey.Parse("Shift + F12");
                s.Mode = TypingMode.KeyPress;
                s.NewLine = NewLineKey.ShiftEnter;
                s.ClickAtPointer = true;
                s.CountdownForHotkey = true;
                s.AlwaysOnTop = true;
                s.WindowMaximized = true;
                s.WindowBounds = new Rectangle(-50, 20, 800, 900);
                s.Save(path);
                s.Save(path); // second save replaces the existing file

                Check(File.Exists(path), "settings file was not created");
                Check(!File.Exists(path + ".tmp"), "temporary file left behind");

                AppSettings l = AppSettings.Load(path);
                Equal(1234, l.DelayMs, "delay");
                Equal(77, l.VariationMs, "variation");
                Equal(9, l.CountdownSeconds, "countdown");
                Equal("Ctrl + Alt + K", l.StartHotkey.ToString(), "start hotkey");
                Equal("None", l.PauseHotkey.ToString(), "pause hotkey");
                Equal("Shift + F12", l.StopHotkey.ToString(), "stop hotkey");
                Equal(TypingMode.KeyPress, l.Mode, "mode");
                Equal(NewLineKey.ShiftEnter, l.NewLine, "new line key");
                Check(l.ClickAtPointer && l.CountdownForHotkey && l.AlwaysOnTop && l.WindowMaximized, "check boxes");
                Equal(new Rectangle(-50, 20, 800, 900), l.WindowBounds, "window bounds");

                string content = File.ReadAllText(path);
                foreach (char ch in content) Check(ch < 0x80, "settings file must be plain ASCII");
            }
            finally
            {
                DeleteDir(dir);
            }
        }

        private static void TestSettingsMissing()
        {
            string dir = NewTempDir();
            try
            {
                AppSettings l = AppSettings.Load(Path.Combine(dir, "does-not-exist.ini"));
                AssertDefaults(l, true);
                AssertDefaults(AppSettings.Load(null), true);
            }
            finally
            {
                DeleteDir(dir);
            }
        }

        private static void AssertDefaults(AppSettings l, bool includeNumbers)
        {
            if (includeNumbers)
            {
                Equal(50, l.DelayMs, "default delay");
                Equal(0, l.VariationMs, "default variation");
                Equal(3, l.CountdownSeconds, "default countdown");
            }
            Equal("F6", l.StartHotkey.ToString(), "default start");
            Equal("F7", l.PauseHotkey.ToString(), "default pause");
            Equal("F8", l.StopHotkey.ToString(), "default stop");
            Equal(TypingMode.Unicode, l.Mode, "default mode");
            Equal(NewLineKey.Enter, l.NewLine, "default new line");
            Check(!l.ClickAtPointer && !l.CountdownForHotkey && !l.AlwaysOnTop && !l.WindowMaximized, "default check boxes");
            Check(l.WindowBounds.IsEmpty, "default bounds");
        }

        private static void TestSettingsCorrupt()
        {
            string dir = NewTempDir();
            try
            {
                string path = Path.Combine(dir, "settings.ini");
                File.WriteAllText(path,
                    "garbage without equals\r\n"
                    + "=novalue\r\n"
                    + "delay_ms=abc\r\n"
                    + "variation_ms=999999\r\n"
                    + "countdown_seconds=-5\r\n"
                    + "hotkey_start=K\r\n"
                    + "hotkey_pause=Ctrl + Banana\r\n"
                    + "hotkey_stop=\r\n"
                    + "typing_mode=Turbo\r\n"
                    + "new_line_key=7\r\n"
                    + "click_at_pointer=maybe\r\n"
                    + "always_on_top=\u0001\u0002\r\n"
                    + "window_bounds=1,2,3\r\n"
                    + "unknown_key=5\r\n"
                    + "[section]\r\n"
                    + "\u0000\u00FF\uFFFD\r\n");
                AppSettings l = AppSettings.Load(path);
                Equal(50, l.DelayMs, "bad delay -> default");
                Equal(5000, l.VariationMs, "variation clamped to max");
                Equal(0, l.CountdownSeconds, "countdown clamped to min");
                Equal("F6", l.StartHotkey.ToString(), "typing-key hotkey -> default");
                Equal("F7", l.PauseHotkey.ToString(), "unparsable hotkey -> default");
                Equal("None", l.StopHotkey.ToString(), "empty hotkey -> None");
                Equal(TypingMode.Unicode, l.Mode, "bad mode -> default");
                Equal(NewLineKey.Enter, l.NewLine, "bad new line -> default");
                Check(!l.ClickAtPointer && !l.AlwaysOnTop, "bad booleans -> default");
                Check(l.WindowBounds.IsEmpty, "bad bounds -> none");

                File.WriteAllText(path, "delay_ms=99999999999999999999999\r\ncountdown_seconds=61\r\nDELAY_MS = 20000 \r\n");
                l = AppSettings.Load(path);
                Equal(10000, l.DelayMs, "huge delay clamped (keys are case-insensitive, last wins)");
                Equal(60, l.CountdownSeconds, "countdown clamped to max");

                File.WriteAllBytes(path, new byte[] { 0xFF, 0xFE, 0x00, 0x00, 0x41, 0x3D, 0x80, 0x0A, 0x0D });
                AssertDefaults(AppSettings.Load(path), true);
            }
            finally
            {
                DeleteDir(dir);
            }
        }

        private static void TestDelayMath()
        {
            Random r = new Random(12345);
            for (int i = 0; i < 200000; i++)
            {
                int delay = r.Next(0, 120);
                int variation = r.Next(0, 600);
                int d = TypingEngine.ComputeDelay(delay, variation, r);
                Check(d >= 0, "negative delay " + d + " for " + delay + " +/- " + variation);
                Check(d <= delay + variation, "delay above upper bound");
                Check(d >= Math.Max(0, delay - variation), "delay below lower bound");
            }
            Equal(0, TypingEngine.ComputeDelay(-5, 0, r), "negative base delay");
            Equal(50, TypingEngine.ComputeDelay(50, 0, r), "no variation");
            Check(TypingEngine.ComputeDelay(0, 5000, r) >= 0, "max variation at zero delay");
            Check(TypingEngine.ComputeDelay(10000, 5000, r) <= 15000, "max variation at max delay");
            Equal(2.5, TypingEngine.ExpectedDelay(0, 10), "expected delay with clamping");
            Equal(50.0, TypingEngine.ExpectedDelay(50, 10), "expected delay without clamping");
            Equal(0.0, TypingEngine.EstimateMilliseconds(0, 50, 0), "estimate for empty text");
            Equal(999.0 * 50, TypingEngine.EstimateMilliseconds(1000, 50, 0), "estimate for 1000 chars");
            Check(TypingEngine.EstimateMilliseconds(1000, 0, 0) > 0, "max speed estimate is not zero");
            Equal(1200.0, TypingEngine.CharsPerMinute(50, 0), "chars per minute");
            Equal(0.0, TypingEngine.CharsPerMinute(0, 0), "max speed");

            TypingEngine e = new TypingEngine();
            try
            {
                e.DelayMs = -5;
                Equal(0, e.DelayMs, "engine clamps delay low");
                e.DelayMs = 999999;
                Equal(10000, e.DelayMs, "engine clamps delay high");
                e.VariationMs = -1;
                Equal(0, e.VariationMs, "engine clamps variation");
            }
            finally
            {
                e.Dispose();
            }
        }

        private static void TestDurationFormat()
        {
            Equal("10 min 17 s", MainForm.FormatDuration(617000), "10 min 17 s");
            Equal("0 s", MainForm.FormatDuration(0), "zero");
            Equal("1 s", MainForm.FormatDuration(1), "rounds up");
            Equal("59 s", MainForm.FormatDuration(59000), "59 s");
            Equal("1 min 0 s", MainForm.FormatDuration(60000), "1 min");
            Equal("1 h 0 min", MainForm.FormatDuration(3600000), "1 h");
            Equal("2 d 3 h", MainForm.FormatDuration((2 * 24 + 3) * 3600000.0), "days");
        }

        private static bool WaitFor(TypingEngine e, EngineState state, int timeoutMs)
        {
            Stopwatch sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                if (e.Snapshot().State == state) return true;
                Thread.Sleep(5);
            }
            return e.Snapshot().State == state;
        }

        private static void TestEngineStates()
        {
            // Only skipped control characters: even if a countdown ever finished, nothing could be typed.
            const string untypeable = "\u0001\u0002\u0003";
            TypingEngine e = new TypingEngine();
            int ended = 0;
            e.RunEnded += delegate { Interlocked.Increment(ref ended); };
            e.ClickAtPointer = false;
            try
            {
                Equal(EngineState.Idle, e.Snapshot().State, "initial state");
                e.CountdownSeconds = 60;
                Check(e.Start(untypeable, true), "start");
                Check(WaitFor(e, EngineState.Countdown, 1000), "should be counting down");
                Check(e.Snapshot().CountdownRemaining > 0, "countdown remaining");
                Check(!e.Start(untypeable, true), "start while running must be ignored");

                e.Pause();
                Check(WaitFor(e, EngineState.Paused, 1000), "pause during countdown");
                Check(e.Start(untypeable, true), "start while paused resumes");
                Check(WaitFor(e, EngineState.Countdown, 1000), "resumed countdown");

                Stopwatch sw = Stopwatch.StartNew();
                e.Stop();
                Check(WaitFor(e, EngineState.Stopped, 1000), "stop");
                Check(sw.ElapsedMilliseconds < 500, "stop took " + sw.ElapsedMilliseconds + " ms");
                Equal(0L, e.Snapshot().Typed, "typed after stop");

                e.CountdownSeconds = 0;
                Check(e.Start(untypeable, false), "start again after stop");
                Check(WaitFor(e, EngineState.Done, 2000), "run without characters completes");
                Equal(0L, e.Snapshot().Total, "total");
                Stopwatch wait = Stopwatch.StartNew();
                while (ended < 2 && wait.ElapsedMilliseconds < 1000) Thread.Sleep(5);
                Equal(2, ended, "RunEnded raised once per run");
            }
            finally
            {
                e.Shutdown(1000);
                e.Dispose();
            }
        }

        private static void TestCloseRequestFilter()
        {
            DateTime t0 = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);

            // Anything the user or Windows starts must always be allowed through.
            Check(CloseRequestFilter.IsExplained(CloseReason.UserClosing, true), "X button / Alt+F4 / system menu");
            Check(CloseRequestFilter.IsExplained(CloseReason.ApplicationExitCall, false), "Application.Exit");
            Check(CloseRequestFilter.IsExplained(CloseReason.WindowsShutDown, false), "Windows shutting down");
            Check(CloseRequestFilter.IsExplained(CloseReason.FormOwnerClosing, false), "owner window closing");
            Check(CloseRequestFilter.IsExplained(CloseReason.MdiFormClosing, false), "MDI parent closing");

            // A bare WM_CLOSE from another program explains nothing: no SC_CLOSE, no shutdown.
            Check(!CloseRequestFilter.IsExplained(CloseReason.UserClosing, false), "UserClosing without SC_CLOSE");
            Check(!CloseRequestFilter.IsExplained(CloseReason.None, false), "no close reason at all");
            Check(!CloseRequestFilter.IsExplained(CloseReason.TaskManagerClosing, false), "raw WM_CLOSE");

            CloseRequestFilter f = new CloseRequestFilter();
            Check(f.Allow(CloseReason.UserClosing, true, t0), "the X button closes the window");
            Check(f.Allow(CloseReason.WindowsShutDown, false, t0), "a shutdown closes the window");
            Check(!f.HasPendingRequest, "a real close leaves nothing pending");

            // One stray request is ignored so the app cannot vanish mid-session; a repeat wins.
            f = new CloseRequestFilter();
            Check(!f.Allow(CloseReason.TaskManagerClosing, false, t0), "first stray close is ignored");
            Check(f.HasPendingRequest, "the ignored request is remembered");
            Check(f.Allow(CloseReason.TaskManagerClosing, false, t0.AddSeconds(3)), "a repeat closes the window");
            Check(!f.HasPendingRequest, "the pending request is cleared again");

            // Too late to count as a repeat: it becomes the first request of a new pair.
            f = new CloseRequestFilter();
            Check(!f.Allow(CloseReason.None, false, t0), "first stray close is ignored");
            DateTime late = t0.AddSeconds(CloseRequestFilter.RepeatSeconds + 1);
            Check(!f.Allow(CloseReason.None, false, late), "a late repeat is ignored again");
            Check(f.Allow(CloseReason.None, false, late.AddSeconds(1)), "the next one closes the window");

            // A clock that jumps backwards must not turn an old request into a repeat.
            f = new CloseRequestFilter();
            Check(!f.Allow(CloseReason.None, false, t0), "first stray close is ignored");
            Check(!f.Allow(CloseReason.None, false, t0.AddSeconds(-60)), "clock jump backwards is not a repeat");

            // A genuine close in between clears the memory of the stray one.
            f = new CloseRequestFilter();
            Check(!f.Allow(CloseReason.None, false, t0), "first stray close is ignored");
            Check(f.Allow(CloseReason.UserClosing, true, t0.AddSeconds(1)), "the X button still works at once");
            Check(!f.HasPendingRequest, "an explained close clears the pending request");
        }

        private static void TestCloseGestureWindow()
        {
            // Nothing happened in the window: an SC_CLOSE that appeared out of nowhere.
            Check(!CloseRequestFilter.IsGestureRecent(false, 0, 0), "no gesture at all");
            Check(!CloseRequestFilter.IsGestureRecent(false, 1000, 1000), "no gesture, same tick");

            const int now = 500000;
            Check(CloseRequestFilter.IsGestureRecent(true, now, now), "gesture in the same message");
            Check(CloseRequestFilter.IsGestureRecent(true, now, now + 200), "gesture 200 ms earlier");
            Check(CloseRequestFilter.IsGestureRecent(true, now, now + CloseRequestFilter.GestureWindowMs),
                "gesture at the edge of the window");
            Check(!CloseRequestFilter.IsGestureRecent(true, now, now + CloseRequestFilter.GestureWindowMs + 1),
                "gesture just too old");
            Check(!CloseRequestFilter.IsGestureRecent(true, now, now - 1), "a gesture in the future is not one");

            // Environment.TickCount wraps every 49.7 days: the difference must survive the wrap.
            Check(CloseRequestFilter.IsGestureRecent(true, int.MaxValue - 100, int.MinValue + 100),
                "gesture across the tick count wrap");
            Check(!CloseRequestFilter.IsGestureRecent(true, int.MaxValue - 100,
                int.MinValue + 100 + CloseRequestFilter.GestureWindowMs), "old gesture across the wrap");
        }

        private static void TestAppIcon()
        {
            Icon icon = MainForm.CreateAppIcon();
            try
            {
                Check(icon != null, "the app icon was created");
                Equal(32, icon.Width, "icon width");
                Equal(32, icon.Height, "icon height");
                Check(icon.Handle != IntPtr.Zero, "icon handle");

                // The form keeps this icon for its whole life and WinForms derives a small title bar
                // icon from it. That copy must own its own handle: if the icon were built on a raw
                // HICON that CreateAppIcon had already destroyed, both would share a freed handle.
                using (Icon small = new Icon(icon, SystemInformation.SmallIconSize))
                {
                    Check(small.Handle != IntPtr.Zero, "small icon handle");
                    Check(small.Handle != icon.Handle, "the small icon must not share the big icon's handle");
                    using (Bitmap b = small.ToBitmap()) Check(b.Width > 0 && b.Height > 0, "small icon draws");
                }
                using (Bitmap bmp = icon.ToBitmap())
                {
                    Equal(32, bmp.Width, "icon bitmap width");
                    Equal(32, bmp.Height, "icon bitmap height");
                }
            }
            finally
            {
                if (icon != null) icon.Dispose();
            }
        }

        // ---------------------------------------------------------------- live tests

        private sealed class LiveForm : Form
        {
            public readonly TextBox Box;

            public LiveForm()
            {
                Text = "Auto Typer live test";
                StartPosition = FormStartPosition.CenterScreen;
                ClientSize = new Size(560, 260);
                TopMost = true;
                ShowInTaskbar = true;
                Box = new TextBox();
                Box.Multiline = true;
                Box.AcceptsReturn = true;
                Box.AcceptsTab = true;
                Box.MaxLength = 0;
                Box.ScrollBars = ScrollBars.Vertical;
                Box.Dock = DockStyle.Fill;
                Box.Font = new Font("Consolas", 10F);
                Controls.Add(Box);
            }
        }

        private static void Pump(int ms)
        {
            Stopwatch sw = Stopwatch.StartNew();
            do
            {
                Application.DoEvents();
                Thread.Sleep(1);
            }
            while (sw.ElapsedMilliseconds < ms);
        }

        private static bool BringToForeground(Form form)
        {
            IntPtr hwnd = form.Handle;
            for (int attempt = 0; attempt < 10; attempt++)
            {
                if (NativeMethods.GetForegroundWindow() == hwnd) return true;
                IntPtr current = NativeMethods.GetForegroundWindow();
                uint pid;
                uint currentThread = current == IntPtr.Zero ? 0 : NativeMethods.GetWindowThreadProcessId(current, out pid);
                uint myThread = NativeMethods.GetCurrentThreadId();
                bool attached = false;
                if (currentThread != 0 && currentThread != myThread)
                    attached = NativeMethods.AttachThreadInput(myThread, currentThread, true);
                try
                {
                    NativeMethods.ShowWindow(hwnd, NativeMethods.SW_RESTORE);
                    NativeMethods.BringWindowToTop(hwnd);
                    NativeMethods.SetForegroundWindow(hwnd);
                    form.Activate();
                }
                finally
                {
                    if (attached) NativeMethods.AttachThreadInput(myThread, currentThread, false);
                }
                Pump(150);
            }
            return NativeMethods.GetForegroundWindow() == hwnd;
        }

        private static void RunLiveTests()
        {
            System.Threading.Timer watchdog = new System.Threading.Timer(delegate
            {
                Console.WriteLine("FAIL     Live watchdog: the live tests took longer than 30 s - exiting");
                Console.Out.Flush();
                Environment.Exit(3);
            }, null, 30000, Timeout.Infinite);

            LiveForm form = new LiveForm();
            try
            {
                form.Show();
                Pump(200);

                string unicodeSample = "Hello World abcXYZ 0123456789 !@#$%^&*()[]{}\tTab\r\nLine two caf\u00E9 \uD83D\uDE00 end";
                string keySample = "The Quick Brown Fox 1234567890 !@#$%()[]-=;,./\tTab\r\nNext Line ok";

                Run("Live: Unicode mode types letters, digits, symbols, tab, new line, accent and emoji",
                    delegate { LiveType(form, TypingMode.Unicode, unicodeSample); });
                Run("Live: Key-press mode types an ASCII sample with tab and new line",
                    delegate { LiveType(form, TypingMode.KeyPress, keySample); });
            }
            finally
            {
                watchdog.Dispose();
                form.Close();
                form.Dispose();
                Pump(50);
            }
        }

        private static void LiveType(LiveForm form, TypingMode mode, string sample)
        {
            if (!BringToForeground(form))
                throw new SkipException("could not make the test window the foreground window (no interactive desktop or focus is locked)");

            form.Box.Clear();
            form.Box.Focus();
            Pump(100);

            Stopwatch modifierWait = Stopwatch.StartNew();
            while (NativeMethods.AnyModifierDown() && modifierWait.ElapsedMilliseconds < 2000) Pump(20);
            if (NativeMethods.AnyModifierDown()) throw new SkipException("a modifier key is held down");

            IntPtr hwnd = form.Handle;
            INPUT[] buffer = KeySender.CreateBuffer();
            SystemKeyboardLayout layout = new SystemKeyboardLayout();
            int index = 0;
            foreach (KeyAction action in TextTranslator.Translate(sample))
            {
                Application.DoEvents();
                // Never send a single key unless our own test window is the foreground window.
                if (NativeMethods.GetForegroundWindow() != hwnd || !form.Box.Focused)
                    throw new SkipException("the test window lost the foreground after " + index + " characters - aborted");

                IKeyboardLayoutInfo info = null;
                if (mode == TypingMode.KeyPress)
                {
                    layout.Refresh();
                    info = layout;
                }
                if (!KeySender.SendAction(action, mode, NewLineKey.Enter, info, buffer))
                    throw new Exception("SendInput injected fewer events than requested at character " + index);
                index++;
                Pump(5);
            }
            Pump(300);

            string actual = form.Box.Text;
            Equal(sample, actual, mode + " mode text");
        }
    }
}
