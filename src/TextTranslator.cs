using System;
using System.Collections.Generic;

namespace AutoTyper
{
    public enum TypingMode
    {
        Unicode = 0,
        KeyPress = 1
    }

    public enum NewLineKey
    {
        Enter = 0,
        ShiftEnter = 1
    }

    public enum KeyActionKind
    {
        /// <summary>A visible character (one UTF-16 unit or one surrogate pair).</summary>
        Text = 0,
        /// <summary>One press of the configured new-line key.</summary>
        NewLine = 1,
        /// <summary>One press of the Tab key.</summary>
        Tab = 2
    }

    /// <summary>One "character to type": everything in it is sent in a single SendInput call.</summary>
    public struct KeyAction
    {
        public KeyActionKind Kind;
        /// <summary>The UTF-16 unit (the high surrogate for a pair).</summary>
        public char Unit;
        /// <summary>The low surrogate of a valid pair, otherwise '\0'.</summary>
        public char LowSurrogate;

        public bool IsSurrogatePair
        {
            get { return LowSurrogate != '\0'; }
        }

        public static KeyAction ForChar(char c)
        {
            KeyAction a = new KeyAction();
            a.Kind = KeyActionKind.Text;
            a.Unit = c;
            return a;
        }

        public static KeyAction ForPair(char high, char low)
        {
            KeyAction a = new KeyAction();
            a.Kind = KeyActionKind.Text;
            a.Unit = high;
            a.LowSurrogate = low;
            return a;
        }

        public static KeyAction NewLine()
        {
            KeyAction a = new KeyAction();
            a.Kind = KeyActionKind.NewLine;
            return a;
        }

        public static KeyAction Tab()
        {
            KeyAction a = new KeyAction();
            a.Kind = KeyActionKind.Tab;
            a.Unit = '\t';
            return a;
        }
    }

    public struct TextStats
    {
        public long Characters;
        public long Lines;
    }

    /// <summary>Pure text to key-action translation. Never sends input.</summary>
    public static class TextTranslator
    {
        /// <summary>
        /// Lazily yields the actions for the text. CRLF, lone CR and lone LF each yield exactly one
        /// NewLine; tab yields Tab; other control characters are skipped; a valid surrogate pair
        /// yields a single action carrying both units.
        /// </summary>
        public static IEnumerable<KeyAction> Translate(string text)
        {
            if (string.IsNullOrEmpty(text)) yield break;
            int n = text.Length;
            for (int i = 0; i < n; i++)
            {
                char c = text[i];
                if (c == '\r')
                {
                    if (i + 1 < n && text[i + 1] == '\n') i++;
                    yield return KeyAction.NewLine();
                }
                else if (c == '\n')
                {
                    yield return KeyAction.NewLine();
                }
                else if (c == '\t')
                {
                    yield return KeyAction.Tab();
                }
                else if (IsSkippedControl(c))
                {
                    // skipped
                }
                else if (char.IsHighSurrogate(c) && i + 1 < n && char.IsLowSurrogate(text[i + 1]))
                {
                    yield return KeyAction.ForPair(c, text[i + 1]);
                    i++;
                }
                else
                {
                    yield return KeyAction.ForChar(c);
                }
            }
        }

        /// <summary>Control characters other than tab, CR and LF are not typed.</summary>
        public static bool IsSkippedControl(char c)
        {
            return char.IsControl(c) && c != '\t' && c != '\r' && c != '\n';
        }

        /// <summary>Number of actions Translate() yields (the "characters to type").</summary>
        public static long CountCharacters(string text)
        {
            return GetStats(text).Characters;
        }

        /// <summary>Characters to type and line count, computed in one pass without allocation.</summary>
        public static TextStats GetStats(string text)
        {
            TextStats s = new TextStats();
            if (string.IsNullOrEmpty(text)) return s;
            long chars = 0;
            long newLines = 0;
            int n = text.Length;
            for (int i = 0; i < n; i++)
            {
                char c = text[i];
                if (c == '\r')
                {
                    if (i + 1 < n && text[i + 1] == '\n') i++;
                    newLines++;
                    chars++;
                }
                else if (c == '\n')
                {
                    newLines++;
                    chars++;
                }
                else if (c == '\t')
                {
                    chars++;
                }
                else if (IsSkippedControl(c))
                {
                    // skipped
                }
                else
                {
                    if (char.IsHighSurrogate(c) && i + 1 < n && char.IsLowSurrogate(text[i + 1])) i++;
                    chars++;
                }
            }
            s.Characters = chars;
            s.Lines = newLines + 1;
            return s;
        }
    }
}
