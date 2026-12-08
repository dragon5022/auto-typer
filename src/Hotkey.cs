using System;
using System.Collections.Generic;
using System.Windows.Forms;

namespace AutoTyper
{
    /// <summary>Values match the RegisterHotKey MOD_* flags.</summary>
    [Flags]
    public enum HotkeyModifiers
    {
        None = 0,
        Alt = 1,
        Control = 2,
        Shift = 4,
        Win = 8
    }

    /// <summary>An immutable global hotkey: a key plus Ctrl/Alt/Shift/Win. Parse, format and validate.</summary>
    public sealed class Hotkey : IEquatable<Hotkey>
    {
        public static readonly Hotkey None = new Hotkey(Keys.None, HotkeyModifiers.None);

        private const string Separator = " + ";
        private static readonly Dictionary<Keys, string> keyNames = new Dictionary<Keys, string>();
        private static readonly Dictionary<string, Keys> namedKeys = new Dictionary<string, Keys>(StringComparer.OrdinalIgnoreCase);

        private readonly Keys key;
        private readonly HotkeyModifiers modifiers;

        static Hotkey()
        {
            for (Keys k = Keys.A; k <= Keys.Z; k++) AddName(k, k.ToString());
            for (int i = 0; i <= 9; i++)
            {
                AddName(Keys.D0 + i, i.ToString(System.Globalization.CultureInfo.InvariantCulture));
                AddName(Keys.NumPad0 + i, "Num " + i.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
            for (int i = 1; i <= 24; i++)
                AddName(Keys.F1 + (i - 1), "F" + i.ToString(System.Globalization.CultureInfo.InvariantCulture));

            AddName(Keys.Multiply, "Num *");
            AddName(Keys.Add, "Num +");
            AddName(Keys.Subtract, "Num -");
            AddName(Keys.Decimal, "Num .");
            AddName(Keys.Divide, "Num /");
            AddName(Keys.Separator, "Num Separator");
            AddName(Keys.Insert, "Insert");
            AddName(Keys.Delete, "Delete");
            AddName(Keys.Home, "Home");
            AddName(Keys.End, "End");
            AddName(Keys.PageUp, "Page Up");
            AddName(Keys.PageDown, "Page Down");
            AddName(Keys.Pause, "Pause");
            AddName(Keys.Scroll, "Scroll Lock");
            AddName(Keys.PrintScreen, "Print Screen");
            AddName(Keys.Up, "Up");
            AddName(Keys.Down, "Down");
            AddName(Keys.Left, "Left");
            AddName(Keys.Right, "Right");
            AddName(Keys.Space, "Space");
            AddName(Keys.Enter, "Enter");
            AddName(Keys.Tab, "Tab");
            AddName(Keys.Escape, "Esc");
            AddName(Keys.Back, "Backspace");
            AddName(Keys.Apps, "Menu");
            AddName(Keys.CapsLock, "Caps Lock");
            AddName(Keys.NumLock, "Num Lock");
            AddName(Keys.OemMinus, "-");
            AddName(Keys.Oemplus, "=");
            AddName(Keys.Oemcomma, ",");
            AddName(Keys.OemPeriod, ".");
            AddName(Keys.OemQuestion, "/");
            AddName(Keys.Oemtilde, "`");
            AddName(Keys.OemOpenBrackets, "[");
            AddName(Keys.OemPipe, "\\");
            AddName(Keys.OemCloseBrackets, "]");
            AddName(Keys.OemQuotes, "'");
            AddName(Keys.OemSemicolon, ";");
            AddName(Keys.OemBackslash, "Oem102");
            AddName(Keys.Oem8, "Oem8");

            // Friendly aliases accepted when parsing.
            namedKeys["Escape"] = Keys.Escape;
            namedKeys["Del"] = Keys.Delete;
            namedKeys["Ins"] = Keys.Insert;
            namedKeys["PageUp"] = Keys.PageUp;
            namedKeys["PgUp"] = Keys.PageUp;
            namedKeys["PageDown"] = Keys.PageDown;
            namedKeys["PgDn"] = Keys.PageDown;
            namedKeys["ScrollLock"] = Keys.Scroll;
            namedKeys["Return"] = Keys.Enter;
            namedKeys["Break"] = Keys.Pause;
        }

        private static void AddName(Keys k, string name)
        {
            keyNames[k] = name;
            namedKeys[name] = k;
        }

        public Hotkey(Keys key, HotkeyModifiers modifiers)
        {
            this.key = key & Keys.KeyCode;
            this.modifiers = this.key == Keys.None
                ? HotkeyModifiers.None
                : modifiers & (HotkeyModifiers.Alt | HotkeyModifiers.Control | HotkeyModifiers.Shift | HotkeyModifiers.Win);
        }

        public Keys Key
        {
            get { return key; }
        }

        public HotkeyModifiers Modifiers
        {
            get { return modifiers; }
        }

        public bool IsNone
        {
            get { return key == Keys.None; }
        }

        /// <summary>True when at least one of Ctrl, Alt or Win is part of the combination.</summary>
        public bool HasStrongModifier
        {
            get { return (modifiers & (HotkeyModifiers.Control | HotkeyModifiers.Alt | HotkeyModifiers.Win)) != 0; }
        }

        public static string GetKeyName(Keys k)
        {
            k &= Keys.KeyCode;
            if (k == Keys.None) return "None";
            string name;
            if (keyNames.TryGetValue(k, out name)) return name;
            if (Enum.IsDefined(typeof(Keys), k))
            {
                // Keys is a [Flags] enum: only a real single name (e.g. "VolumeMute") can be parsed back,
                // a value it does not define turns into a list such as "LButton, Oemtilde".
                string enumName = k.ToString();
                if (enumName.Length > 0 && enumName.IndexOf(',') < 0 && !char.IsDigit(enumName[0]))
                    return enumName;
            }
            // Keys the enum has no name for (ABNT2, Japanese and other OEM keys) keep a parseable form.
            return "VK " + ((int)k).ToString("X2", System.Globalization.CultureInfo.InvariantCulture);
        }

        public static bool IsModifierKey(Keys k)
        {
            switch (k & Keys.KeyCode)
            {
                case Keys.ShiftKey:
                case Keys.LShiftKey:
                case Keys.RShiftKey:
                case Keys.ControlKey:
                case Keys.LControlKey:
                case Keys.RControlKey:
                case Keys.Menu:
                case Keys.LMenu:
                case Keys.RMenu:
                case Keys.LWin:
                case Keys.RWin:
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>Keys that never produce text, so they may be used without Ctrl, Alt or Win.</summary>
        public static bool IsNonCharacterKey(Keys k)
        {
            k &= Keys.KeyCode;
            if (k >= Keys.F1 && k <= Keys.F24) return true;
            if (k >= Keys.BrowserBack && k <= Keys.LaunchApplication2) return true; // browser, volume, media, launch keys
            switch (k)
            {
                case Keys.Insert:
                case Keys.Delete:
                case Keys.Home:
                case Keys.End:
                case Keys.PageUp:
                case Keys.PageDown:
                case Keys.Pause:
                case Keys.Scroll:
                case Keys.PrintScreen:
                case Keys.Up:
                case Keys.Down:
                case Keys.Left:
                case Keys.Right:
                case Keys.Apps:
                case Keys.Help:
                case Keys.Sleep:
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>Returns null if the hotkey is acceptable, otherwise a short message for the user.</summary>
        public static string Validate(Hotkey hotkey)
        {
            if (hotkey == null || hotkey.IsNone) return null;
            if (IsModifierKey(hotkey.Key)) return "Add a normal key to the combination.";
            if (!hotkey.HasStrongModifier && !IsNonCharacterKey(hotkey.Key))
                return "Add Ctrl, Alt or Win - " + hotkey.ToString() + " is used when typing.";
            return null;
        }

        public override string ToString()
        {
            if (IsNone) return "None";
            List<string> parts = new List<string>(5);
            if ((modifiers & HotkeyModifiers.Control) != 0) parts.Add("Ctrl");
            if ((modifiers & HotkeyModifiers.Alt) != 0) parts.Add("Alt");
            if ((modifiers & HotkeyModifiers.Shift) != 0) parts.Add("Shift");
            if ((modifiers & HotkeyModifiers.Win) != 0) parts.Add("Win");
            parts.Add(GetKeyName(key));
            return string.Join(Separator, parts.ToArray());
        }

        public static Hotkey Parse(string text)
        {
            Hotkey hk;
            if (!TryParse(text, out hk)) throw new FormatException("Not a valid hotkey: " + text);
            return hk;
        }

        /// <summary>Parses "Ctrl + Alt + K", "F6", "None" (also the compact form "Ctrl+Alt+K").</summary>
        public static bool TryParse(string text, out Hotkey hotkey)
        {
            hotkey = None;
            if (text == null) return false;
            string s = text.Trim();
            if (s.Length == 0 || string.Equals(s, "None", StringComparison.OrdinalIgnoreCase)) return true;

            string[] parts = s.Split(new string[] { Separator }, StringSplitOptions.None);
            if (parts.Length == 1 && s.IndexOf('+') > 0 && !s.EndsWith("+", StringComparison.Ordinal))
                parts = s.Split('+');

            HotkeyModifiers mods = HotkeyModifiers.None;
            for (int i = 0; i < parts.Length - 1; i++)
            {
                string m = parts[i].Trim();
                if (m.Equals("Ctrl", StringComparison.OrdinalIgnoreCase) || m.Equals("Control", StringComparison.OrdinalIgnoreCase))
                    mods |= HotkeyModifiers.Control;
                else if (m.Equals("Alt", StringComparison.OrdinalIgnoreCase))
                    mods |= HotkeyModifiers.Alt;
                else if (m.Equals("Shift", StringComparison.OrdinalIgnoreCase))
                    mods |= HotkeyModifiers.Shift;
                else if (m.Equals("Win", StringComparison.OrdinalIgnoreCase) || m.Equals("Windows", StringComparison.OrdinalIgnoreCase))
                    mods |= HotkeyModifiers.Win;
                else
                    return false;
            }

            Keys k;
            if (!TryParseKeyName(parts[parts.Length - 1].Trim(), out k)) return false;
            hotkey = new Hotkey(k, mods);
            return true;
        }

        private static bool TryParseKeyName(string name, out Keys k)
        {
            k = Keys.None;
            if (string.IsNullOrEmpty(name)) return false;
            if (namedKeys.TryGetValue(name, out k)) return !IsModifierKey(k);

            // "VK C1": the form GetKeyName uses for keys the Keys enum does not name.
            if (name.Length > 2 && (name[0] == 'V' || name[0] == 'v') && (name[1] == 'K' || name[1] == 'k'))
            {
                k = Keys.None;
                int code;
                if (!int.TryParse(name.Substring(2).Trim(), System.Globalization.NumberStyles.HexNumber,
                        System.Globalization.CultureInfo.InvariantCulture, out code))
                    return false;
                if (code <= 0 || code > 0xFE) return false;
                Keys vk = (Keys)code;
                if (IsModifierKey(vk)) return false;
                k = vk;
                return true;
            }

            // Fall back to Keys enum names such as "VolumeMute"; reject numbers and flag lists.
            if (name.IndexOf(',') >= 0 || char.IsDigit(name[0]) || name[0] == '-') return false;
            Keys parsed;
            if (!Enum.TryParse<Keys>(name, true, out parsed)) return false;
            if (!Enum.IsDefined(typeof(Keys), parsed)) return false;
            if ((parsed & ~Keys.KeyCode) != 0 || parsed == Keys.None || IsModifierKey(parsed)) return false;
            k = parsed;
            return true;
        }

        public bool Equals(Hotkey other)
        {
            if (object.ReferenceEquals(other, null)) return false;
            return key == other.key && modifiers == other.modifiers;
        }

        public override bool Equals(object obj)
        {
            return Equals(obj as Hotkey);
        }

        public override int GetHashCode()
        {
            return ((int)key * 16) ^ (int)modifiers;
        }

        /// <summary>True when both are real (non-None) hotkeys with the same combination.</summary>
        public bool ConflictsWith(Hotkey other)
        {
            return !IsNone && other != null && !other.IsNone && Equals(other);
        }
    }
}
