using System;
using System.Drawing;
using System.Windows.Forms;

namespace AutoTyper
{
    public sealed class HotkeyMessageEventArgs : EventArgs
    {
        private readonly string message;

        public HotkeyMessageEventArgs(string message)
        {
            this.message = message;
        }

        public string Message
        {
            get { return message; }
        }
    }

    /// <summary>
    /// A box that captures a key combination. Escape cancels, Backspace/Delete sets None.
    /// Captures keys WinForms normally swallows (F10, Tab, Alt+key) through ProcessCmdKey/IsInputKey.
    /// </summary>
    public sealed class HotkeyBox : TextBox
    {
        public const string Prompt = "Press a key combination...";

        private const int WM_KEYDOWN = 0x0100;
        private const int WM_KEYUP = 0x0101;
        private const int WM_CHAR = 0x0102;
        private const int WM_DEADCHAR = 0x0103;
        private const int WM_SYSKEYDOWN = 0x0104;
        private const int WM_SYSKEYUP = 0x0105;
        private const int WM_SYSCHAR = 0x0106;
        private const int WM_SYSDEADCHAR = 0x0107;

        private Hotkey hotkey = Hotkey.None;
        private bool capturing;

        public HotkeyBox()
        {
            ReadOnly = true;
            BackColor = SystemColors.Window;
            ShortcutsEnabled = false;
            TextAlign = HorizontalAlignment.Center;
            Cursor = Cursors.Hand;
            ContextMenu = new ContextMenu();
            Text = hotkey.ToString();
        }

        /// <summary>Returns null to accept a candidate, or a short message to reject it (e.g. duplicates).</summary>
        public Func<Hotkey, string> Validator { get; set; }

        /// <summary>Focus arrived: capture mode began (global hotkeys should be unregistered).</summary>
        public event EventHandler CaptureStarted;

        /// <summary>Focus left: capture mode ended (global hotkeys should be registered again).</summary>
        public event EventHandler CaptureEnded;

        /// <summary>A new combination was accepted (or cleared to None).</summary>
        public event EventHandler HotkeyChanged;

        /// <summary>The user finished (accepted, cleared or cancelled); the owner may move focus away.</summary>
        public event EventHandler CaptureCompleted;

        /// <summary>A candidate was rejected; the message explains why.</summary>
        public event EventHandler<HotkeyMessageEventArgs> Rejected;

        public Hotkey Hotkey
        {
            get { return hotkey; }
            set
            {
                hotkey = value ?? Hotkey.None;
                if (!capturing) Text = hotkey.ToString();
            }
        }

        public bool IsCapturing
        {
            get { return capturing; }
        }

        protected override void OnGotFocus(EventArgs e)
        {
            base.OnGotFocus(e);
            capturing = true;
            Text = Prompt;
            NativeMethods.HideCaret(Handle);
            Raise(CaptureStarted);
        }

        protected override void OnLostFocus(EventArgs e)
        {
            base.OnLostFocus(e);
            bool was = capturing;
            capturing = false;
            Text = hotkey.ToString();
            if (was) Raise(CaptureEnded);
        }

        protected override void OnMouseUp(MouseEventArgs mevent)
        {
            base.OnMouseUp(mevent);
            SelectionLength = 0;
            if (Focused) NativeMethods.HideCaret(Handle);
        }

        protected override bool IsInputKey(Keys keyData)
        {
            if (capturing) return true;
            return base.IsInputKey(keyData);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (capturing && (msg.Msg == WM_KEYDOWN || msg.Msg == WM_SYSKEYDOWN))
            {
                HandleKeyDown(keyData);
                return true; // not translated: no WM_CHAR beep, no menu activation
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void WndProc(ref Message m)
        {
            if (capturing)
            {
                switch (m.Msg)
                {
                    case WM_KEYUP:
                    case WM_SYSKEYUP:
                        ShowHeldModifiers();
                        return; // swallowing WM_SYSKEYUP keeps Alt/F10 from opening the window menu
                    case WM_CHAR:
                    case WM_DEADCHAR:
                    case WM_SYSCHAR:
                    case WM_SYSDEADCHAR:
                        return;
                }
            }
            base.WndProc(ref m);
        }

        private static HotkeyModifiers CurrentModifiers(Keys keyData)
        {
            HotkeyModifiers mods = HotkeyModifiers.None;
            if ((keyData & Keys.Control) == Keys.Control) mods |= HotkeyModifiers.Control;
            if ((keyData & Keys.Alt) == Keys.Alt) mods |= HotkeyModifiers.Alt;
            if ((keyData & Keys.Shift) == Keys.Shift) mods |= HotkeyModifiers.Shift;
            if ((NativeMethods.GetKeyState(NativeMethods.VK_LWIN) & 0x8000) != 0
                || (NativeMethods.GetKeyState(NativeMethods.VK_RWIN) & 0x8000) != 0)
                mods |= HotkeyModifiers.Win;
            return mods;
        }

        private void HandleKeyDown(Keys keyData)
        {
            Keys code = keyData & Keys.KeyCode;
            HotkeyModifiers mods = CurrentModifiers(keyData);

            if (Hotkey.IsModifierKey(code))
            {
                ShowPending(mods);
                return;
            }
            if (code == Keys.Escape)
            {
                Text = hotkey.ToString();
                Raise(CaptureCompleted);
                return;
            }
            if (mods == HotkeyModifiers.None && (code == Keys.Back || code == Keys.Delete))
            {
                Commit(Hotkey.None);
                return;
            }

            Hotkey candidate = new Hotkey(code, mods);
            string problem = Hotkey.Validate(candidate);
            if (problem == null && Validator != null) problem = Validator(candidate);
            if (problem != null)
            {
                Text = Prompt;
                EventHandler<HotkeyMessageEventArgs> h = Rejected;
                if (h != null) h(this, new HotkeyMessageEventArgs(problem));
                return;
            }
            Commit(candidate);
        }

        private void Commit(Hotkey value)
        {
            bool changed = !value.Equals(hotkey);
            hotkey = value;
            Text = hotkey.ToString();
            if (changed) Raise(HotkeyChanged);
            Raise(CaptureCompleted);
        }

        private void ShowHeldModifiers()
        {
            Keys held = Control.ModifierKeys;
            ShowPending(CurrentModifiers(held));
        }

        private void ShowPending(HotkeyModifiers mods)
        {
            if (mods == HotkeyModifiers.None)
            {
                Text = Prompt;
                return;
            }
            string s = string.Empty;
            if ((mods & HotkeyModifiers.Control) != 0) s += "Ctrl + ";
            if ((mods & HotkeyModifiers.Alt) != 0) s += "Alt + ";
            if ((mods & HotkeyModifiers.Shift) != 0) s += "Shift + ";
            if ((mods & HotkeyModifiers.Win) != 0) s += "Win + ";
            Text = s + "...";
        }

        private void Raise(EventHandler handler)
        {
            if (handler != null) handler(this, EventArgs.Empty);
        }
    }
}
