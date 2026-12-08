using System;
using System.Runtime.InteropServices;

namespace AutoTyper
{
    /// <summary>Keyboard-layout queries needed for key-press mode (abstracted so tests can use a fake layout).</summary>
    public interface IKeyboardLayoutInfo
    {
        /// <summary>VkKeyScanEx result: low byte = virtual key, high byte = shift state; -1 if unmappable.</summary>
        short VkKeyScan(char c);

        /// <summary>Scan code for the virtual key; 0xE0xx / 0xE1xx for extended keys; 0 if none.</summary>
        uint ScanCode(int vk);

        /// <summary>
        /// What the layout really produces when the key is pressed with these modifiers and Caps Lock
        /// state: the resulting text (empty when the press gives nothing) with isDeadKey set for a dead
        /// key. VkKeyScanEx cannot answer this - it reports neither dead keys on the Shift/AltGr levels
        /// nor the per-key Caps Lock rules (CAPLOK, CAPLOKALTGR, SGCAPS).
        /// </summary>
        string Produces(int vk, uint scan, bool shift, bool ctrl, bool alt, bool capsLock, out bool isDeadKey);

        bool CapsLockOn { get; }
    }

    /// <summary>The real keyboard layout of the foreground window's thread.</summary>
    public sealed class SystemKeyboardLayout : IKeyboardLayoutInfo
    {
        private readonly byte[] keyState = new byte[256];
        private readonly char[] charBuffer = new char[8];
        private IntPtr hkl;
        private bool capsLock;

        public SystemKeyboardLayout()
        {
            Refresh();
        }

        public IntPtr Handle
        {
            get { return hkl; }
        }

        /// <summary>Re-reads the foreground window's keyboard layout and the Caps Lock state.</summary>
        public void Refresh()
        {
            uint threadId = 0;
            IntPtr fg = NativeMethods.GetForegroundWindow();
            if (fg != IntPtr.Zero)
            {
                uint pid;
                threadId = NativeMethods.GetWindowThreadProcessId(fg, out pid);
            }
            hkl = NativeMethods.GetKeyboardLayout(threadId);
            if (hkl == IntPtr.Zero) hkl = NativeMethods.GetKeyboardLayout(0);
            capsLock = (NativeMethods.GetKeyState(NativeMethods.VK_CAPITAL) & 1) != 0;
        }

        public short VkKeyScan(char c)
        {
            return NativeMethods.VkKeyScanEx(c, hkl);
        }

        public uint ScanCode(int vk)
        {
            return NativeMethods.MapVirtualKeyEx((uint)vk, NativeMethods.MAPVK_VK_TO_VSC_EX, hkl);
        }

        public string Produces(int vk, uint scan, bool shift, bool ctrl, bool alt, bool capsLock, out bool isDeadKey)
        {
            isDeadKey = false;
            if (vk <= 0 || vk > 0xFE) return string.Empty;
            Array.Clear(keyState, 0, keyState.Length);
            if (shift)
            {
                keyState[NativeMethods.VK_SHIFT] = 0x80;
                keyState[NativeMethods.VK_LSHIFT] = 0x80;
            }
            if (ctrl)
            {
                keyState[NativeMethods.VK_CONTROL] = 0x80;
                keyState[NativeMethods.VK_LCONTROL] = 0x80;
            }
            if (alt)
            {
                keyState[NativeMethods.VK_MENU] = 0x80;
                keyState[NativeMethods.VK_RMENU] = 0x80;
            }
            if (capsLock) keyState[NativeMethods.VK_CAPITAL] = 0x01;

            int r = NativeMethods.ToUnicodeEx((uint)vk, scan & 0xFF, keyState, charBuffer, charBuffer.Length,
                NativeMethods.TOUNICODE_NO_STATE_CHANGE, hkl);
            if (r < 0)
            {
                isDeadKey = true;
                return string.Empty;
            }
            if (r <= 0) return string.Empty;
            if (r > charBuffer.Length) r = charBuffer.Length;
            return new string(charBuffer, 0, r);
        }

        public bool CapsLockOn
        {
            get { return capsLock; }
        }
    }

    /// <summary>Builds the complete SendInput batch for one character and sends it in one call.</summary>
    public static class KeySender
    {
        /// <summary>Largest batch: 3 modifier downs + key down + key up + 3 modifier ups.</summary>
        public const int MaxEventsPerAction = 8;

        public const ushort ScanLShift = 0x2A;
        public const ushort ScanLCtrl = 0x1D;
        public const ushort ScanLAlt = 0x38;
        public const ushort ScanEnter = 0x1C;
        public const ushort ScanTab = 0x0F;

        private static readonly int inputSize = Marshal.SizeOf(typeof(INPUT));

        /// <summary>Marshal.SizeOf(INPUT): 28 on x86, 40 on x64. Passed as cbSize.</summary>
        public static int InputSize
        {
            get { return inputSize; }
        }

        public static INPUT[] CreateBuffer()
        {
            return new INPUT[MaxEventsPerAction];
        }

        /// <summary>
        /// Writes the full event sequence for the action into buffer and returns the event count.
        /// Never sends anything.
        /// </summary>
        public static int Build(KeyAction action, TypingMode mode, NewLineKey newLineKey,
            IKeyboardLayoutInfo layout, INPUT[] buffer)
        {
            if (buffer == null || buffer.Length < MaxEventsPerAction)
                throw new ArgumentException("The buffer must hold at least " + MaxEventsPerAction + " events.", "buffer");

            bool useScan = mode == TypingMode.KeyPress;
            int n = 0;

            if (action.Kind == KeyActionKind.NewLine)
            {
                bool shift = newLineKey == NewLineKey.ShiftEnter;
                if (shift) AddKey(buffer, ref n, NativeMethods.VK_LSHIFT, ScanLShift, false, useScan);
                AddKey(buffer, ref n, NativeMethods.VK_RETURN, ScanEnter, false, useScan);
                AddKey(buffer, ref n, NativeMethods.VK_RETURN, ScanEnter, true, useScan);
                if (shift) AddKey(buffer, ref n, NativeMethods.VK_LSHIFT, ScanLShift, true, useScan);
                return n;
            }

            if (action.Kind == KeyActionKind.Tab)
            {
                AddKey(buffer, ref n, NativeMethods.VK_TAB, ScanTab, false, useScan);
                AddKey(buffer, ref n, NativeMethods.VK_TAB, ScanTab, true, useScan);
                return n;
            }

            if (mode == TypingMode.KeyPress && layout != null)
            {
                n = BuildKeyPress(action, layout, buffer);
                if (n > 0) return n;
            }

            return BuildUnicode(action, buffer);
        }

        /// <summary>KEYEVENTF_UNICODE down/up for each UTF-16 unit (a surrogate pair gives four events).</summary>
        public static int BuildUnicode(KeyAction action, INPUT[] buffer)
        {
            int n = 0;
            AddUnicode(buffer, ref n, action.Unit, false);
            AddUnicode(buffer, ref n, action.Unit, true);
            if (action.IsSurrogatePair)
            {
                AddUnicode(buffer, ref n, action.LowSurrogate, false);
                AddUnicode(buffer, ref n, action.LowSurrogate, true);
            }
            return n;
        }

        /// <summary>Scan-code key presses with the needed modifiers; returns 0 if the layout cannot produce the char.</summary>
        public static int BuildKeyPress(KeyAction action, IKeyboardLayoutInfo layout, INPUT[] buffer)
        {
            if (action.Kind != KeyActionKind.Text || action.IsSurrogatePair) return 0;
            char c = action.Unit;
            if (char.IsSurrogate(c)) return 0;

            short r = layout.VkKeyScan(c);
            if (r == -1) return 0;
            int vk = r & 0xFF;
            int state = (r >> 8) & 0xFF;
            if (vk == 0 || vk == 0xFF || state == 0xFF) return 0;
            if ((state & ~0x07) != 0) return 0; // Hankaku / reserved shift states

            uint scan = layout.ScanCode(vk);
            if ((scan & 0xFF) == 0) return 0;

            bool ctrl = (state & 2) != 0;
            bool alt = (state & 4) != 0;
            bool caps = layout.CapsLockOn;
            bool wantShift = (state & 1) != 0;

            // VkKeyScanEx also points at dead-key and Caps-Lock (SGCAPS) rows, and Caps Lock applies per
            // key (CAPLOK / CAPLOKALTGR), so ask the layout what the press really produces. If neither
            // Shift state gives exactly this character, the caller falls back to a unicode packet.
            bool shift;
            if (Yields(layout, c, vk, scan, wantShift, ctrl, alt, caps)) shift = wantShift;
            else if (Yields(layout, c, vk, scan, !wantShift, ctrl, alt, caps)) shift = !wantShift;
            else return 0;

            int n = 0;
            if (ctrl) AddKey(buffer, ref n, NativeMethods.VK_LCONTROL, ScanLCtrl, false, true);
            if (alt) AddKey(buffer, ref n, NativeMethods.VK_LMENU, ScanLAlt, false, true);
            if (shift) AddKey(buffer, ref n, NativeMethods.VK_LSHIFT, ScanLShift, false, true);
            AddKey(buffer, ref n, vk, scan, false, true);
            AddKey(buffer, ref n, vk, scan, true, true);
            if (shift) AddKey(buffer, ref n, NativeMethods.VK_LSHIFT, ScanLShift, true, true);
            if (alt) AddKey(buffer, ref n, NativeMethods.VK_LMENU, ScanLAlt, true, true);
            if (ctrl) AddKey(buffer, ref n, NativeMethods.VK_LCONTROL, ScanLCtrl, true, true);
            return n;
        }

        /// <summary>True when this exact press yields c and is not a dead key.</summary>
        private static bool Yields(IKeyboardLayoutInfo layout, char c, int vk, uint scan,
            bool shift, bool ctrl, bool alt, bool capsLock)
        {
            bool isDead;
            string produced = layout.Produces(vk, scan, shift, ctrl, alt, capsLock, out isDead);
            if (isDead) return false;
            return produced != null && produced.Length == 1 && produced[0] == c;
        }

        private static void AddKey(INPUT[] buffer, ref int n, int vk, uint scan, bool up, bool useScanCode)
        {
            KEYBDINPUT ki = new KEYBDINPUT();
            ki.wVk = (ushort)vk;
            ki.wScan = (ushort)(scan & 0xFF);
            uint flags = 0;
            if (useScanCode) flags |= NativeMethods.KEYEVENTF_SCANCODE;
            uint prefix = scan & 0xFF00;
            if (prefix == 0xE000 || prefix == 0xE100) flags |= NativeMethods.KEYEVENTF_EXTENDEDKEY;
            if (up) flags |= NativeMethods.KEYEVENTF_KEYUP;
            ki.dwFlags = flags;
            buffer[n].type = NativeMethods.INPUT_KEYBOARD;
            buffer[n].U = new InputUnion();
            buffer[n].U.ki = ki;
            n++;
        }

        private static void AddUnicode(INPUT[] buffer, ref int n, char unit, bool up)
        {
            KEYBDINPUT ki = new KEYBDINPUT();
            ki.wVk = 0;
            ki.wScan = unit;
            ki.dwFlags = NativeMethods.KEYEVENTF_UNICODE | (up ? NativeMethods.KEYEVENTF_KEYUP : 0u);
            buffer[n].type = NativeMethods.INPUT_KEYBOARD;
            buffer[n].U = new InputUnion();
            buffer[n].U.ki = ki;
            n++;
        }

        /// <summary>Sends the first count events in ONE SendInput call. Returns the number Windows injected.</summary>
        public static int Send(INPUT[] buffer, int count)
        {
            if (count <= 0) return 0;
            return (int)NativeMethods.SendInput((uint)count, buffer, inputSize);
        }

        /// <summary>Builds and sends one character in one SendInput call. True if every event was injected.</summary>
        public static bool SendAction(KeyAction action, TypingMode mode, NewLineKey newLineKey,
            IKeyboardLayoutInfo layout, INPUT[] buffer)
        {
            int count = Build(action, mode, newLineKey, layout, buffer);
            return Send(buffer, count) == count;
        }

        /// <summary>One primary-button click at the current pointer position (down and up in one call).</summary>
        public static bool SendPrimaryClick()
        {
            bool swapped = NativeMethods.GetSystemMetrics(NativeMethods.SM_SWAPBUTTON) != 0;
            INPUT[] inputs = new INPUT[2];
            inputs[0].type = NativeMethods.INPUT_MOUSE;
            inputs[0].U.mi.dwFlags = swapped ? NativeMethods.MOUSEEVENTF_RIGHTDOWN : NativeMethods.MOUSEEVENTF_LEFTDOWN;
            inputs[1].type = NativeMethods.INPUT_MOUSE;
            inputs[1].U.mi.dwFlags = swapped ? NativeMethods.MOUSEEVENTF_RIGHTUP : NativeMethods.MOUSEEVENTF_LEFTUP;
            return NativeMethods.SendInput(2, inputs, inputSize) == 2;
        }
    }
}
