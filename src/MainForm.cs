using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace AutoTyper
{
    public sealed class MainForm : Form
    {
        private const int HotkeyIdStart = 1;
        private const int HotkeyIdPause = 2;
        private const int HotkeyIdStop = 3;
        private const int TrackBarMax = 1000;

        private static readonly string[] HotkeyNames = { "Start", "Pause / Resume", "Stop" };
        private static readonly float ScreenDpi = GetScreenDpi();

        private readonly IContainer components = new Container();
        private readonly string settingsPath;
        private readonly AppSettings settings;
        private readonly TypingEngine engine;

        private TableLayoutPanel root;
        private TableLayoutPanel middleRow;
        private GroupBox grpOptions;
        private FlowLayoutPanel buttonRow;

        private TextBox txtText;
        private Button btnPaste;
        private Button btnClear;
        private Label lblInfo;

        private TrackBar trkDelay;
        private NumericUpDown numDelay;
        private NumericUpDown numVariation;
        private NumericUpDown numCountdown;
        private Label lblSpeed;

        private HotkeyBox hkStart;
        private HotkeyBox hkPause;
        private HotkeyBox hkStop;
        private HotkeyBox[] hotkeyBoxes;
        private Label[] hotkeyMessages;

        private ComboBox cboMode;
        private ComboBox cboNewLine;
        private CheckBox chkClick;
        private CheckBox chkCountdownHotkey;
        private CheckBox chkTopMost;

        private Button btnStart;
        private Button btnPause;
        private Button btnStop;
        private ProgressBar progress;
        private Label lblProgress;
        private Label lblStatus;
        private Label lblHint;

        private Timer pollTimer;
        private Timer statsTimer;
        private Timer saveTimer;
        private ToolTip toolTip;

        private TextStats stats;
        private bool initializing = true;
        private bool loaded;
        private bool closing;
        private bool syncingDelay;
        private string transientMessage;
        private DateTime transientUntil;
        private int nextTabIndex;
        private int lastProgressMax = -1;
        private int lastProgressValue = -1;
        private readonly CloseRequestFilter closeFilter = new CloseRequestFilter();
        private bool userCloseCommand;
        private bool sawCloseGesture;
        private int closeGestureTick;
        private FormWindowState lastWindowState = FormWindowState.Normal;

        public MainForm()
        {
            settingsPath = AppSettings.DefaultPath;
            settings = AppSettings.Load(settingsPath);
            engine = new TypingEngine();
            engine.RunEnded += Engine_RunEnded;

            SuspendLayout();
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = new Font("Segoe UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
            Text = "Auto Typer";
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(700, 780);
            KeyPreview = false;
            try
            {
                Icon = CreateAppIcon();
            }
            catch (Exception)
            {
                // the default icon is fine
            }

            toolTip = new ToolTip(components);
            toolTip.AutoPopDelay = 15000;
            toolTip.InitialDelay = 500;

            pollTimer = new Timer(components);
            pollTimer.Interval = 100;
            pollTimer.Tick += delegate { UpdateUi(); };

            statsTimer = new Timer(components);
            statsTimer.Interval = 250;
            statsTimer.Tick += StatsTimer_Tick;

            saveTimer = new Timer(components);
            saveTimer.Interval = 700;
            saveTimer.Tick += delegate { SaveSettingsNow(); };

            BuildLayout();
            ApplySettingsToControls();
            WireEvents();

            ResumeLayout(false);
            PerformLayout();
            initializing = false;
        }

        // =====================================================================
        // Layout
        // =====================================================================

        private void BuildLayout()
        {
            root = NewTable(1);
            root.Dock = DockStyle.Fill;
            root.AutoSize = false;
            root.Padding = new Padding(10, 8, 10, 8);
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            for (int i = 0; i < 6; i++) root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            root.Controls.Add(BuildTextGroup(), 0, 0);
            middleRow = BuildMiddleRow();
            root.Controls.Add(middleRow, 0, 1);
            grpOptions = BuildOptionsGroup();
            root.Controls.Add(grpOptions, 0, 2);
            buttonRow = BuildButtonRow();
            root.Controls.Add(buttonRow, 0, 3);
            root.Controls.Add(BuildProgressRow(), 0, 4);

            lblStatus = NewLabel("Ready");
            lblStatus.Font = new Font(Font, FontStyle.Bold);
            lblStatus.Margin = new Padding(3, 6, 3, 0);
            root.Controls.Add(lblStatus, 0, 5);

            lblHint = NewLabel(string.Empty);
            lblHint.ForeColor = SystemColors.GrayText;
            lblHint.Margin = new Padding(3, 3, 3, 2);
            root.Controls.Add(lblHint, 0, 6);

            Controls.Add(root);
        }

        private GroupBox BuildTextGroup()
        {
            GroupBox g = NewGroup("Text to type");
            g.Dock = DockStyle.Fill;

            TableLayoutPanel t = NewTable(3);
            t.Dock = DockStyle.Fill;
            t.AutoSize = false;
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            t.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            t.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            txtText = new TextBox();
            txtText.Multiline = true;
            txtText.MaxLength = 0; // unlimited (the WinForms default is 32767)
            txtText.ScrollBars = ScrollBars.Vertical;
            txtText.AcceptsReturn = true;
            txtText.AcceptsTab = true;
            txtText.WordWrap = true;
            txtText.HideSelection = false;
            txtText.Font = new Font("Consolas", 10F, FontStyle.Regular, GraphicsUnit.Point);
            txtText.Dock = DockStyle.Fill;
            txtText.Margin = new Padding(3, 3, 3, 4);
            txtText.AccessibleName = "Text to type";
            Tab(txtText);
            t.Controls.Add(txtText, 0, 0);
            t.SetColumnSpan(txtText, 3);

            lblInfo = new Label();
            lblInfo.AutoSize = false;
            lblInfo.AutoEllipsis = true;
            lblInfo.Dock = DockStyle.Fill;
            lblInfo.TextAlign = ContentAlignment.MiddleLeft;
            lblInfo.Text = "0 characters | 0 lines | est. 0 s";
            t.Controls.Add(lblInfo, 0, 1);

            btnPaste = NewButton("Paste", 80);
            toolTip.SetToolTip(btnPaste, "Replace the text with what is on the clipboard.");
            t.Controls.Add(btnPaste, 1, 1);

            btnClear = NewButton("Clear", 80);
            toolTip.SetToolTip(btnClear, "Remove all text.");
            t.Controls.Add(btnClear, 2, 1);

            g.Controls.Add(t);
            return g;
        }

        private TableLayoutPanel BuildMiddleRow()
        {
            TableLayoutPanel row = NewTable(2);
            row.Dock = DockStyle.Fill;
            row.Margin = new Padding(0);
            row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            row.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            row.Controls.Add(BuildSpeedGroup(), 0, 0);
            row.Controls.Add(BuildHotkeyGroup(), 1, 0);
            return row;
        }

        private GroupBox BuildSpeedGroup()
        {
            GroupBox g = NewGroup("Typing speed");
            g.AutoSize = true;
            g.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            g.Dock = DockStyle.Fill;

            TableLayoutPanel t = NewTable(2);
            t.Dock = DockStyle.Fill;
            t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            string delayTip = "Pause after each character. 0 = as fast as possible.";
            Label l1 = NewLabel("Delay between characters (ms):");
            numDelay = NewNumeric(AppSettings.DelayMin, AppSettings.DelayMax, l1.Text);
            toolTip.SetToolTip(numDelay, delayTip);
            t.Controls.Add(l1, 0, 0);
            t.Controls.Add(numDelay, 1, 0);

            trkDelay = new TrackBar();
            trkDelay.Minimum = 0;
            trkDelay.Maximum = TrackBarMax;
            trkDelay.TickFrequency = 100;
            trkDelay.SmallChange = 10;
            trkDelay.LargeChange = 100;
            trkDelay.TickStyle = TickStyle.BottomRight;
            trkDelay.Dock = DockStyle.Fill;
            trkDelay.AccessibleName = "Delay between characters";
            toolTip.SetToolTip(trkDelay, delayTip + " Type larger values (up to 10000) in the box.");
            Tab(trkDelay);
            t.Controls.Add(trkDelay, 0, 1);
            t.SetColumnSpan(trkDelay, 2);

            Label l2 = NewLabel("Random variation (+/- ms):");
            numVariation = NewNumeric(AppSettings.VariationMin, AppSettings.VariationMax, l2.Text);
            toolTip.SetToolTip(numVariation, "Adds or subtracts a random amount (up to this many ms) to each delay so typing looks natural.");
            t.Controls.Add(l2, 0, 2);
            t.Controls.Add(numVariation, 1, 2);

            Label l3 = NewLabel("Countdown (seconds):");
            numCountdown = NewNumeric(AppSettings.CountdownMin, AppSettings.CountdownMax, l3.Text);
            toolTip.SetToolTip(numCountdown, "Time to click into the target window after clicking Start.");
            t.Controls.Add(l3, 0, 3);
            t.Controls.Add(numCountdown, 1, 3);

            lblSpeed = NewLabel("Speed: ~ 1,200 chars/min");
            lblSpeed.ForeColor = SystemColors.GrayText;
            lblSpeed.Margin = new Padding(3, 6, 3, 3);
            t.Controls.Add(lblSpeed, 0, 4);
            t.SetColumnSpan(lblSpeed, 2);

            g.Controls.Add(t);
            return g;
        }

        private GroupBox BuildHotkeyGroup()
        {
            GroupBox g = NewGroup("Hotkeys (work in any app)");
            g.AutoSize = true;
            g.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            g.Dock = DockStyle.Fill;

            TableLayoutPanel t = NewTable(2);
            t.Dock = DockStyle.Fill;
            t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

            int boxWidth = Math.Max(LogicalTextWidth(HotkeyBox.Prompt, Font), LogicalTextWidth("Ctrl + Alt + Shift + Win + Page Down", Font)) + 20;
            int messageWidth = Math.Max(boxWidth, 200);

            hkStart = NewHotkeyBox(boxWidth, "Start hotkey");
            hkPause = NewHotkeyBox(boxWidth, "Pause or resume hotkey");
            hkStop = NewHotkeyBox(boxWidth, "Stop hotkey");
            hotkeyBoxes = new HotkeyBox[] { hkStart, hkPause, hkStop };
            hotkeyMessages = new Label[3];

            string[] captions = { "Start:", "Pause / Resume:", "Stop:" };
            for (int i = 0; i < 3; i++)
            {
                t.Controls.Add(NewLabel(captions[i]), 0, i * 2);
                t.Controls.Add(hotkeyBoxes[i], 1, i * 2);

                Label msg = NewLabel(string.Empty);
                msg.ForeColor = Color.Firebrick;
                msg.MaximumSize = new Size(messageWidth, 0);
                msg.Margin = new Padding(3, 0, 3, 4);
                msg.Visible = false;
                hotkeyMessages[i] = msg;
                t.Controls.Add(msg, 1, i * 2 + 1);
            }

            Label help = NewLabel("Click a box, then press the new keys. Esc cancels, Backspace sets None.");
            help.ForeColor = SystemColors.GrayText;
            help.MaximumSize = new Size(messageWidth + 90, 0);
            help.Margin = new Padding(3, 6, 3, 3);
            t.Controls.Add(help, 0, 6);
            t.SetColumnSpan(help, 2);

            g.Controls.Add(t);
            return g;
        }

        private GroupBox BuildOptionsGroup()
        {
            GroupBox g = NewGroup("Options");
            g.AutoSize = true;
            g.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            g.Dock = DockStyle.Fill;

            TableLayoutPanel t = NewTable(4);
            t.Dock = DockStyle.Fill;
            t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

            string[] modes = { "Unicode (recommended)", "Key presses (games, emulators, remote desktop)" };
            Label lMode = NewLabel("Typing mode:");
            cboMode = NewCombo(modes, lMode.Text);
            toolTip.SetToolTip(cboMode,
                "Unicode types any character in almost every app, whatever the keyboard layout or Caps Lock.\r\n"
                + "Key presses simulate real keys - use this for games, emulators and remote desktop windows.");
            t.Controls.Add(lMode, 0, 0);
            t.Controls.Add(cboMode, 1, 0);

            string[] newLines = { "Enter", "Shift+Enter" };
            Label lNewLine = NewLabel("New line key:");
            lNewLine.Margin = new Padding(14, 3, 3, 3);
            cboNewLine = NewCombo(newLines, lNewLine.Text);
            toolTip.SetToolTip(cboNewLine, "Use Shift+Enter for chat apps (Discord, Slack, Telegram...) where Enter sends the message.");
            t.Controls.Add(lNewLine, 2, 0);
            t.Controls.Add(cboNewLine, 3, 0);

            chkClick = NewCheck("Click at mouse pointer before typing");
            toolTip.SetToolTip(chkClick, "Right before typing starts, click where the mouse pointer is to put the cursor in that field.\r\n"
                + "Auto Typer never clicks on its own window.");
            t.Controls.Add(chkClick, 0, 1);
            t.SetColumnSpan(chkClick, 2);

            chkTopMost = NewCheck("Always on top");
            chkTopMost.Margin = new Padding(14, 3, 3, 3);
            toolTip.SetToolTip(chkTopMost, "Keep Auto Typer above other windows.");
            t.Controls.Add(chkTopMost, 2, 1);
            t.SetColumnSpan(chkTopMost, 2);

            chkCountdownHotkey = NewCheck("Use countdown for hotkey start");
            toolTip.SetToolTip(chkCountdownHotkey, "Normally the Start hotkey types right away, because the cursor is already in place.");
            t.Controls.Add(chkCountdownHotkey, 0, 2);
            t.SetColumnSpan(chkCountdownHotkey, 2);

            // Tab order: mode, new line, click, countdown-for-hotkey, always on top.
            cboMode.TabIndex = 0;
            cboNewLine.TabIndex = 1;
            chkClick.TabIndex = 2;
            chkCountdownHotkey.TabIndex = 3;
            chkTopMost.TabIndex = 4;

            g.Controls.Add(t);
            return g;
        }

        private FlowLayoutPanel BuildButtonRow()
        {
            FlowLayoutPanel f = new FlowLayoutPanel();
            f.AutoSize = true;
            f.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            f.WrapContents = false;
            f.FlowDirection = FlowDirection.LeftToRight;
            f.Anchor = AnchorStyles.Left;
            f.Margin = new Padding(0, 6, 0, 0);
            Tab(f);

            btnStart = NewButton("Start (F6)", 130);
            btnStart.Font = new Font(Font, FontStyle.Bold);
            toolTip.SetToolTip(btnStart, "Start typing after the countdown. Click into the target field while it counts down.");
            btnPause = NewButton("Pause (F7)", 130);
            btnStop = NewButton("Stop (F8)", 130);
            foreach (Button b in new Button[] { btnStart, btnPause, btnStop })
            {
                b.MinimumSize = new Size(130, 34);
                f.Controls.Add(b);
            }
            return f;
        }

        private TableLayoutPanel BuildProgressRow()
        {
            TableLayoutPanel t = NewTable(2);
            t.Dock = DockStyle.Fill;
            t.Margin = new Padding(0, 4, 0, 0);
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            progress = new ProgressBar();
            progress.Minimum = 0;
            progress.Maximum = 1;
            progress.Height = 18;
            progress.Dock = DockStyle.Fill;
            progress.Margin = new Padding(3, 5, 8, 5);
            t.Controls.Add(progress, 0, 0);

            lblProgress = NewLabel("0 / 0");
            lblProgress.Anchor = AnchorStyles.Right;
            t.Controls.Add(lblProgress, 1, 0);
            return t;
        }

        // ---- control factories ----

        private void Tab(Control c)
        {
            c.TabIndex = nextTabIndex++;
        }

        private TableLayoutPanel NewTable(int columns)
        {
            TableLayoutPanel t = new TableLayoutPanel();
            t.ColumnCount = columns;
            t.AutoSize = true;
            t.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            t.Margin = new Padding(0);
            Tab(t);
            return t;
        }

        private GroupBox NewGroup(string text)
        {
            GroupBox g = new GroupBox();
            g.Text = text;
            g.Padding = new Padding(8, 6, 8, 6);
            g.Margin = new Padding(3, 3, 3, 5);
            Tab(g);
            return g;
        }

        private static Label NewLabel(string text)
        {
            Label l = new Label();
            l.Text = text;
            l.AutoSize = true;
            l.Anchor = AnchorStyles.Left;
            l.Margin = new Padding(3, 3, 3, 3);
            return l;
        }

        private Button NewButton(string text, int minWidth)
        {
            Button b = new Button();
            b.Text = text;
            b.AutoSize = true;
            b.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            b.MinimumSize = new Size(minWidth, 28);
            b.Padding = new Padding(8, 1, 8, 1);
            b.UseVisualStyleBackColor = true;
            b.Anchor = AnchorStyles.Left;
            Tab(b);
            return b;
        }

        private NumericUpDown NewNumeric(int min, int max, string accessibleName)
        {
            NumericUpDown n = new NumericUpDown();
            n.Minimum = min;
            n.Maximum = max;
            n.Value = min;
            n.Width = LogicalTextWidth("000000", Font) + 34;
            n.TextAlign = HorizontalAlignment.Right;
            n.Anchor = AnchorStyles.Left;
            n.AccessibleName = accessibleName.TrimEnd(':');
            Tab(n);
            return n;
        }

        private ComboBox NewCombo(string[] items, string accessibleName)
        {
            ComboBox c = new ComboBox();
            c.DropDownStyle = ComboBoxStyle.DropDownList;
            c.Items.AddRange(items);
            int w = 0;
            foreach (string s in items) w = Math.Max(w, LogicalTextWidth(s, Font));
            c.Width = w + 36;
            c.Anchor = AnchorStyles.Left;
            c.AccessibleName = accessibleName.TrimEnd(':');
            Tab(c);
            return c;
        }

        private CheckBox NewCheck(string text)
        {
            CheckBox c = new CheckBox();
            c.Text = text;
            c.AutoSize = true;
            c.Anchor = AnchorStyles.Left;
            c.UseVisualStyleBackColor = true;
            c.Margin = new Padding(3, 4, 3, 3);
            Tab(c);
            return c;
        }

        private HotkeyBox NewHotkeyBox(int width, string accessibleName)
        {
            HotkeyBox b = new HotkeyBox();
            b.Width = width;
            b.MinimumSize = new Size(width, 0);
            b.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            b.TabStop = false; // click to capture; Tab would otherwise be captured as a key
            b.AccessibleName = accessibleName;
            toolTip.SetToolTip(b, "Click here, then press the key combination. Esc cancels, Backspace or Delete sets None.");
            return b;
        }

        private static float GetScreenDpi()
        {
            try
            {
                using (Graphics g = Graphics.FromHwnd(IntPtr.Zero))
                {
                    return g.DpiX > 0 ? g.DpiX : 96F;
                }
            }
            catch (Exception)
            {
                return 96F;
            }
        }

        /// <summary>Text width in 96-DPI units (sizes set before auto-scaling are scaled later).</summary>
        private static int LogicalTextWidth(string text, Font font)
        {
            Size s = TextRenderer.MeasureText(text, font);
            return (int)Math.Ceiling(s.Width * 96F / ScreenDpi);
        }

        /// <summary>96-DPI units to device pixels (for sizes set after auto-scaling).</summary>
        private static int ToDevice(int logical)
        {
            return (int)Math.Round(logical * ScreenDpi / 96F);
        }

        /// <summary>
        /// Builds the window icon from real .ico data. It must not be made from a raw HICON:
        /// Icon.FromHandle does not own the handle, the copies Icon.Clone and WinForms' own small
        /// title bar icon make would share that one handle, and destroying it here would leave the
        /// form drawing a freed USER object for the rest of the session. Icon data keeps every copy
        /// independent and owning.
        /// </summary>
        public static Icon CreateAppIcon()
        {
            using (Bitmap bmp = new Bitmap(32, 32))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                    g.Clear(Color.Transparent);
                    using (GraphicsPath path = RoundedRect(new Rectangle(1, 3, 30, 26), 6))
                    using (SolidBrush fill = new SolidBrush(Color.FromArgb(0, 103, 192)))
                    {
                        g.FillPath(fill, path);
                    }
                    using (Font f = new Font("Segoe UI", 14F, FontStyle.Bold, GraphicsUnit.Pixel))
                    using (SolidBrush white = new SolidBrush(Color.White))
                    {
                        g.DrawString("Aa", f, white, new PointF(3F, 7F));
                    }
                    using (SolidBrush caret = new SolidBrush(Color.FromArgb(255, 210, 60)))
                    {
                        g.FillRectangle(caret, 26, 8, 2, 16);
                    }
                }
                using (MemoryStream ms = new MemoryStream())
                {
                    WriteIcon(bmp, ms);
                    ms.Position = 0;
                    return new Icon(ms);
                }
            }
        }

        /// <summary>Writes a bitmap as a one-entry, 32-bit .ico file.</summary>
        private static void WriteIcon(Bitmap bmp, Stream stream)
        {
            int w = bmp.Width;
            int h = bmp.Height;
            int colourSize = w * h * 4;
            int maskStride = ((w + 31) / 32) * 4;
            int maskSize = maskStride * h;
            BinaryWriter bw = new BinaryWriter(stream); // not disposed: that would close the stream

            bw.Write((ushort)0);                            // ICONDIR.idReserved
            bw.Write((ushort)1);                            // idType: 1 = icon
            bw.Write((ushort)1);                            // idCount
            bw.Write((byte)w);                              // ICONDIRENTRY.bWidth
            bw.Write((byte)h);                              // bHeight
            bw.Write((byte)0);                              // bColorCount: 0 = true colour
            bw.Write((byte)0);                              // bReserved
            bw.Write((ushort)1);                            // wPlanes
            bw.Write((ushort)32);                           // wBitCount
            bw.Write(40 + colourSize + maskSize);           // dwBytesInRes
            bw.Write(22);                                   // dwImageOffset: 6 + 16 bytes of headers

            bw.Write(40);                                   // BITMAPINFOHEADER.biSize
            bw.Write(w);                                    // biWidth
            bw.Write(h * 2);                                // biHeight: colour rows plus mask rows
            bw.Write((ushort)1);                            // biPlanes
            bw.Write((ushort)32);                           // biBitCount
            bw.Write(0);                                    // biCompression: BI_RGB
            bw.Write(colourSize + maskSize);                // biSizeImage
            bw.Write(0);                                    // biXPelsPerMeter
            bw.Write(0);                                    // biYPelsPerMeter
            bw.Write(0);                                    // biClrUsed
            bw.Write(0);                                    // biClrImportant

            for (int y = h - 1; y >= 0; y--)                // bottom-up rows of B, G, R, A
            {
                for (int x = 0; x < w; x++)
                {
                    Color c = bmp.GetPixel(x, y);
                    bw.Write(c.B);
                    bw.Write(c.G);
                    bw.Write(c.R);
                    bw.Write(c.A);
                }
            }
            bw.Write(new byte[maskSize]);                   // AND mask: the alpha channel does the masking
            bw.Flush();
        }

        private static GraphicsPath RoundedRect(Rectangle r, int radius)
        {
            int d = radius * 2;
            GraphicsPath p = new GraphicsPath();
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        // =====================================================================
        // Settings <-> controls
        // =====================================================================

        private void ApplySettingsToControls()
        {
            numDelay.Value = settings.DelayMs;
            trkDelay.Value = Math.Min(TrackBarMax, settings.DelayMs);
            numVariation.Value = settings.VariationMs;
            numCountdown.Value = settings.CountdownSeconds;
            hkStart.Hotkey = settings.StartHotkey;
            hkPause.Hotkey = settings.PauseHotkey;
            hkStop.Hotkey = settings.StopHotkey;
            cboMode.SelectedIndex = settings.Mode == TypingMode.KeyPress ? 1 : 0;
            cboNewLine.SelectedIndex = settings.NewLine == NewLineKey.ShiftEnter ? 1 : 0;
            chkClick.Checked = settings.ClickAtPointer;
            chkCountdownHotkey.Checked = settings.CountdownForHotkey;
            chkTopMost.Checked = settings.AlwaysOnTop;
            TopMost = settings.AlwaysOnTop;
            PushSettingsToEngine();
            UpdateSpeedLabel();
            UpdateInfoLine();
        }

        private void PushSettingsToEngine()
        {
            engine.DelayMs = (int)numDelay.Value;
            engine.VariationMs = (int)numVariation.Value;
            engine.CountdownSeconds = (int)numCountdown.Value;
            engine.Mode = cboMode.SelectedIndex == 1 ? TypingMode.KeyPress : TypingMode.Unicode;
            engine.NewLine = cboNewLine.SelectedIndex == 1 ? NewLineKey.ShiftEnter : NewLineKey.Enter;
            engine.ClickAtPointer = chkClick.Checked;
        }

        private void CollectSettings()
        {
            settings.DelayMs = (int)numDelay.Value;
            settings.VariationMs = (int)numVariation.Value;
            settings.CountdownSeconds = (int)numCountdown.Value;
            settings.StartHotkey = hkStart.Hotkey;
            settings.PauseHotkey = hkPause.Hotkey;
            settings.StopHotkey = hkStop.Hotkey;
            settings.Mode = cboMode.SelectedIndex == 1 ? TypingMode.KeyPress : TypingMode.Unicode;
            settings.NewLine = cboNewLine.SelectedIndex == 1 ? NewLineKey.ShiftEnter : NewLineKey.Enter;
            settings.ClickAtPointer = chkClick.Checked;
            settings.CountdownForHotkey = chkCountdownHotkey.Checked;
            settings.AlwaysOnTop = chkTopMost.Checked;
            if (loaded && IsHandleCreated)
            {
                Rectangle b = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
                if (b.Width > 0 && b.Height > 0) settings.WindowBounds = b;
                settings.WindowMaximized = WindowState == FormWindowState.Maximized;
            }
        }

        private void ScheduleSave()
        {
            if (initializing || closing) return;
            saveTimer.Stop();
            saveTimer.Start();
        }

        private void SaveSettingsNow()
        {
            SaveSettings(false);
        }

        private void SaveSettings(bool quiet)
        {
            saveTimer.Stop();
            CollectSettings();
            string error;
            if (!settings.TrySave(settingsPath, out error) && !quiet && !closing)
                ShowTransient("Could not save settings: " + error);
        }

        // =====================================================================
        // Events
        // =====================================================================

        private void WireEvents()
        {
            txtText.TextChanged += TxtText_TextChanged;
            txtText.KeyDown += TxtText_KeyDown;
            btnPaste.Click += delegate { PasteFromClipboard(); };
            btnClear.Click += delegate
            {
                txtText.Clear();
                txtText.Focus();
            };

            trkDelay.ValueChanged += TrkDelay_ValueChanged;
            numDelay.ValueChanged += NumDelay_ValueChanged;
            numVariation.ValueChanged += delegate { OnSpeedSettingChanged(); };
            numCountdown.ValueChanged += delegate
            {
                engine.CountdownSeconds = (int)numCountdown.Value;
                ScheduleSave();
            };

            for (int i = 0; i < hotkeyBoxes.Length; i++)
            {
                int index = i;
                HotkeyBox box = hotkeyBoxes[i];
                box.Validator = delegate(Hotkey candidate) { return FindDuplicate(index, candidate); };
                box.CaptureStarted += delegate
                {
                    UnregisterAllHotkeys();
                    SetHotkeyMessage(index, null);
                };
                box.CaptureEnded += delegate { RegisterAllHotkeys(); };
                box.Rejected += delegate(object sender, HotkeyMessageEventArgs e) { SetHotkeyMessage(index, e.Message); };
                box.HotkeyChanged += delegate
                {
                    SetHotkeyMessage(index, null);
                    UpdateButtonWidths();
                    RefreshLayoutLimits(); // the new labels can make the Start/Pause/Stop row wider
                    UpdateUi();
                    ScheduleSave();
                };
                box.CaptureCompleted += delegate { BeginInvoke(new MethodInvoker(delegate { EndHotkeyCapture(box); })); };
            }

            cboMode.SelectedIndexChanged += delegate
            {
                engine.Mode = cboMode.SelectedIndex == 1 ? TypingMode.KeyPress : TypingMode.Unicode;
                ScheduleSave();
            };
            cboNewLine.SelectedIndexChanged += delegate
            {
                engine.NewLine = cboNewLine.SelectedIndex == 1 ? NewLineKey.ShiftEnter : NewLineKey.Enter;
                ScheduleSave();
            };
            chkClick.CheckedChanged += delegate
            {
                engine.ClickAtPointer = chkClick.Checked;
                ScheduleSave();
            };
            chkCountdownHotkey.CheckedChanged += delegate { ScheduleSave(); };
            chkTopMost.CheckedChanged += delegate
            {
                TopMost = chkTopMost.Checked;
                ScheduleSave();
            };

            btnStart.Click += delegate { StartTyping(false); };
            btnPause.Click += delegate { TogglePause(); };
            btnStop.Click += delegate { engine.Stop(); UpdateUi(); };

            root.SizeChanged += delegate { UpdateLabelWrapping(); };
        }

        private void TxtText_TextChanged(object sender, EventArgs e)
        {
            statsTimer.Stop();
            statsTimer.Start();
        }

        private void TxtText_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Control && !e.Alt && e.KeyCode == Keys.A)
            {
                txtText.SelectAll();
                e.SuppressKeyPress = true;
            }
        }

        private void StatsTimer_Tick(object sender, EventArgs e)
        {
            statsTimer.Stop();
            stats = TextTranslator.GetStats(txtText.Text);
            UpdateInfoLine();
            UpdateUi();
        }

        private void TrkDelay_ValueChanged(object sender, EventArgs e)
        {
            if (syncingDelay) return;
            syncingDelay = true;
            try
            {
                numDelay.Value = trkDelay.Value;
            }
            finally
            {
                syncingDelay = false;
            }
            OnSpeedSettingChanged();
        }

        private void NumDelay_ValueChanged(object sender, EventArgs e)
        {
            if (syncingDelay) return;
            syncingDelay = true;
            try
            {
                trkDelay.Value = (int)Math.Min(TrackBarMax, numDelay.Value);
            }
            finally
            {
                syncingDelay = false;
            }
            OnSpeedSettingChanged();
        }

        private void OnSpeedSettingChanged()
        {
            engine.DelayMs = (int)numDelay.Value;
            engine.VariationMs = (int)numVariation.Value;
            UpdateSpeedLabel();
            UpdateInfoLine();
            ScheduleSave();
        }

        private void Engine_RunEnded(object sender, EventArgs e)
        {
            // Raised on the worker thread.
            if (IsDisposed || !IsHandleCreated) return;
            try
            {
                BeginInvoke(new MethodInvoker(delegate
                {
                    if (!IsDisposed) UpdateUi();
                }));
            }
            catch (InvalidOperationException)
            {
            }
        }

        // =====================================================================
        // Actions
        // =====================================================================

        private void StartTyping(bool fromHotkey)
        {
            EngineSnapshot s = engine.Snapshot();
            if (s.IsActive)
            {
                if (s.PauseRequested) engine.Resume();
                UpdateUi();
                return;
            }
            if (txtText.TextLength == 0)
            {
                ShowTransient("Nothing to type - paste or type some text first.");
                return;
            }
            string text = txtText.Text;
            if (TextTranslator.CountCharacters(text) == 0)
            {
                ShowTransient("The text has no characters that can be typed.");
                return;
            }
            transientMessage = null;
            PushSettingsToEngine();
            bool useCountdown = !fromHotkey || chkCountdownHotkey.Checked;
            engine.Start(text, useCountdown);
            UpdateUi();
        }

        private void TogglePause()
        {
            if (!engine.IsActive) return;
            engine.TogglePause();
            UpdateUi();
        }

        private void PasteFromClipboard()
        {
            string clip = null;
            try
            {
                if (Clipboard.ContainsText()) clip = Clipboard.GetText(TextDataFormat.UnicodeText);
            }
            catch (ExternalException)
            {
                ShowTransient("The clipboard is busy - please try again.");
                return;
            }
            catch (Exception ex)
            {
                ShowTransient("Could not read the clipboard: " + ex.Message);
                return;
            }
            if (string.IsNullOrEmpty(clip))
            {
                ShowTransient("The clipboard does not contain any text.");
                return;
            }
            txtText.Text = clip;
            txtText.Select(0, 0);
            txtText.ScrollToCaret();
            txtText.Focus();
        }

        private void ShowTransient(string message)
        {
            transientMessage = message;
            transientUntil = DateTime.UtcNow.AddSeconds(6);
            UpdateUi();
        }

        // =====================================================================
        // Hotkeys
        // =====================================================================

        private string FindDuplicate(int index, Hotkey candidate)
        {
            for (int i = 0; i < hotkeyBoxes.Length; i++)
            {
                if (i != index && candidate.ConflictsWith(hotkeyBoxes[i].Hotkey))
                    return "Already used for " + HotkeyNames[i] + ".";
            }
            return null;
        }

        private void EndHotkeyCapture(HotkeyBox box)
        {
            if (IsDisposed || !box.Focused) return;
            ActiveControl = null;
            if (box.Focused) NativeMethods.SetFocus(Handle);
        }

        private void SetHotkeyMessage(int index, string message)
        {
            Label l = hotkeyMessages[index];
            string text = message ?? string.Empty;
            bool visible = text.Length > 0;
            bool changed = false;
            if (l.Text != text)
            {
                l.Text = text;
                toolTip.SetToolTip(l, text);
                changed = true;
            }
            if (l.Visible != visible)
            {
                l.Visible = visible;
                changed = true;
            }
            // These labels appear and disappear while the app runs, and the row they grow takes its
            // extra height from the text box (the only Percent row), so re-measure the minimum size.
            if (changed) RefreshLayoutLimits();
        }

        private bool AnyHotkeyBoxCapturing()
        {
            foreach (HotkeyBox b in hotkeyBoxes)
            {
                if (b.IsCapturing) return true;
            }
            return false;
        }

        private void RegisterAllHotkeys()
        {
            if (!IsHandleCreated || closing) return;
            UnregisterAllHotkeys();
            if (AnyHotkeyBoxCapturing()) return;
            for (int i = 0; i < hotkeyBoxes.Length; i++)
            {
                Hotkey hk = hotkeyBoxes[i].Hotkey;
                if (hk.IsNone)
                {
                    SetHotkeyMessage(i, null);
                    continue;
                }
                bool ok = NativeMethods.RegisterHotKey(Handle, HotkeyIdStart + i,
                    (uint)hk.Modifiers | NativeMethods.MOD_NOREPEAT, (uint)hk.Key);
                SetHotkeyMessage(i, ok ? null
                    : hk.ToString() + " is in use by another app.");
            }
        }

        private void UnregisterAllHotkeys()
        {
            if (!IsHandleCreated) return;
            for (int i = 0; i < 3; i++) NativeMethods.UnregisterHotKey(Handle, HotkeyIdStart + i);
        }

        protected override void WndProc(ref Message m)
        {
            // Only this window's own hotkey notifications may skip the base implementation (nothing
            // else handles WM_HOTKEY). Everything else - above all the messages that can end the
            // app - has to reach it.
            if (m.Msg == NativeMethods.WM_HOTKEY && IsHandleCreated && m.HWnd == Handle)
            {
                OnGlobalHotkey(m.WParam.ToInt64());
                return;
            }
            switch (m.Msg)
            {
                case NativeMethods.WM_NCLBUTTONDOWN:
                case NativeMethods.WM_NCLBUTTONDBLCLK:
                    int hit = (int)m.WParam.ToInt64();
                    if (hit == NativeMethods.HTCLOSE || hit == NativeMethods.HTSYSMENU)
                        NoteCloseGesture("press on the title bar close button");
                    break;
                case NativeMethods.WM_INITMENU:
                    NoteCloseGesture("window menu opened");
                    break;
                case NativeMethods.WM_SYSCOMMAND:
                    OnSysCommand(m.WParam.ToInt64());
                    break;
                case NativeMethods.WM_CLOSE:
                    DiagLog.Write("WM_CLOSE (user close command: " + userCloseCommand + ")");
                    break;
                case NativeMethods.WM_QUERYENDSESSION:
                case NativeMethods.WM_ENDSESSION:
                    DiagLog.Write("session end message 0x" + m.Msg.ToString("X4", CultureInfo.InvariantCulture)
                        + " wParam=" + m.WParam.ToInt64().ToString(CultureInfo.InvariantCulture));
                    break;
            }
            base.WndProc(ref m);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            // Windows delivers Alt+F4 to the control with the focus, not to the form, so the form
            // would never see the key that is about to become SC_CLOSE. WinForms does route it
            // through here on its way up the control chain.
            if (keyData == (Keys.Alt | Keys.F4)) NoteCloseGesture("Alt+F4");
            return base.ProcessCmdKey(ref msg, keyData);
        }

        /// <summary>Remembers a user action of the kind that turns into a close command.</summary>
        private void NoteCloseGesture(string what)
        {
            sawCloseGesture = true;
            closeGestureTick = Environment.TickCount;
            DiagLog.Write("close gesture: " + what);
        }

        private void OnSysCommand(long wParam)
        {
            int command = (int)(wParam & 0xFFF0L);
            if (command == NativeMethods.SC_KEYMENU || command == NativeMethods.SC_MOUSEMENU)
            {
                NoteCloseGesture("window menu opening");
                return;
            }
            if (command != NativeMethods.SC_CLOSE) return;

            // SC_CLOSE on its own proves nothing - any program can post it, and one on this machine
            // does. It only counts as the user closing the window when this window has just seen the
            // gesture that produces it: a press on the X or the system menu icon, the window menu,
            // or Alt+F4 (still held down at this point, which is how it shows up here).
            bool altF4 = NativeMethods.IsKeyDown(NativeMethods.VK_MENU)
                && NativeMethods.IsKeyDown(NativeMethods.VK_F4);
            bool gesture = CloseRequestFilter.IsGestureRecent(sawCloseGesture, closeGestureTick, Environment.TickCount);
            userCloseCommand = gesture || altF4;
            DiagLog.Write("WM_SYSCOMMAND SC_CLOSE (gesture " + gesture + ", Alt+F4 " + altF4
                + ") -> user close command " + userCloseCommand);
        }

        private void OnGlobalHotkey(long id)
        {
            if (closing || AnyHotkeyBoxCapturing()) return;
            switch (id)
            {
                case HotkeyIdStart:
                    StartTyping(true);
                    break;
                case HotkeyIdPause:
                    TogglePause();
                    break;
                case HotkeyIdStop:
                    engine.Stop();
                    UpdateUi();
                    break;
            }
        }

        private static string WithHotkey(string caption, Hotkey hk)
        {
            return hk == null || hk.IsNone ? caption : caption + " (" + hk.ToString() + ")";
        }

        // =====================================================================
        // UI refresh
        // =====================================================================

        private void UpdateUi()
        {
            if (IsDisposed || hotkeyBoxes == null) return;
            EngineSnapshot s = engine.Snapshot();
            bool active = s.IsActive;
            bool paused = active && (s.State == EngineState.Paused || s.PauseRequested);
            string typed = FormatCount(s.Typed);
            string total = FormatCount(s.Total);

            string status;
            switch (s.State)
            {
                case EngineState.Countdown:
                    status = "Starting in " + s.CountdownRemaining.ToString(CultureInfo.CurrentCulture) + "...";
                    break;
                case EngineState.ReleaseModifiers:
                    status = "Release modifier keys...";
                    break;
                case EngineState.WaitingForTarget:
                    status = "Waiting - click into the target window";
                    break;
                case EngineState.Typing:
                    status = "Typing " + typed + " of " + total;
                    break;
                case EngineState.Paused:
                    status = "Paused at " + typed + " of " + total;
                    break;
                case EngineState.Done:
                    status = "Done - typed " + typed + (s.Typed == 1 ? " character" : " characters");
                    break;
                case EngineState.Stopped:
                    status = "Stopped at " + typed + " of " + total;
                    break;
                case EngineState.Error:
                    status = "Error: " + (s.ErrorMessage ?? "Unknown problem.");
                    break;
                default:
                    status = "Ready";
                    break;
            }

            bool showTransient = false;
            if (transientMessage != null)
            {
                if (active || DateTime.UtcNow > transientUntil) transientMessage = null;
                else showTransient = true;
            }
            SetText(lblStatus, showTransient ? transientMessage : status);
            Color statusColor = (!showTransient && s.State == EngineState.Error) ? Color.Firebrick : SystemColors.ControlText;
            if (lblStatus.ForeColor != statusColor) lblStatus.ForeColor = statusColor;

            SetText(btnStart, s.State == EngineState.Countdown
                ? "Starting in " + s.CountdownRemaining.ToString(CultureInfo.CurrentCulture) + "..."
                : WithHotkey("Start", hkStart.Hotkey));
            SetText(btnPause, WithHotkey(paused ? "Resume" : "Pause", hkPause.Hotkey));
            SetText(btnStop, WithHotkey("Stop", hkStop.Hotkey));

            // Start while paused resumes (StartTyping handles it), so the button stays enabled.
            SetEnabled(btnStart, paused || (!active && txtText.TextLength > 0));
            SetEnabled(btnPause, active);
            SetEnabled(btnStop, active);
            SetEnabled(btnPaste, !active);
            SetEnabled(btnClear, !active);
            if (txtText.ReadOnly != active) txtText.ReadOnly = active;

            long shownTotal = s.State == EngineState.Idle ? stats.Characters : s.Total;
            UpdateProgress(s.State == EngineState.Idle ? 0 : s.Typed, shownTotal);
            SetText(lblProgress, (s.State == EngineState.Idle ? "0" : typed) + " / " + FormatCount(shownTotal));
            SetText(lblHint, HintText(active));
        }

        private string HintText(bool active)
        {
            if (!active)
            {
                string h = "Paste your text, click Start, then click where it should be typed";
                Hotkey start = hkStart.Hotkey;
                return start.IsNone ? h + "." : h + " - or put the cursor there and press " + start.ToString() + ".";
            }
            Hotkey pause = hkPause.Hotkey;
            Hotkey stop = hkStop.Hotkey;
            if (!pause.IsNone && !stop.IsNone)
                return "While typing, press " + pause.ToString() + " to pause or " + stop.ToString() + " to stop.";
            if (!pause.IsNone) return "While typing, press " + pause.ToString() + " to pause or resume.";
            if (!stop.IsNone) return "While typing, press " + stop.ToString() + " to stop.";
            return "While typing, use the Pause and Stop buttons here.";
        }

        private void UpdateProgress(long typed, long total)
        {
            int max = (int)Math.Max(1, Math.Min(total, int.MaxValue - 1));
            int value = (int)Math.Max(0, Math.Min(typed, max));
            if (max != lastProgressMax)
            {
                if (progress.Value > max) progress.Value = 0;
                progress.Maximum = max;
                lastProgressMax = max;
                lastProgressValue = -1;
            }
            if (value == lastProgressValue) return;
            lastProgressValue = value;
            // Setting a value and stepping back skips the slow bar animation, so the bar is never behind.
            if (value >= max)
            {
                progress.Maximum = max + 1;
                progress.Value = max + 1;
                progress.Maximum = max;
            }
            else
            {
                progress.Value = value + 1;
                progress.Value = value;
            }
        }

        private void UpdateInfoLine()
        {
            if (lblInfo == null) return;
            long chars = stats.Characters;
            long lines = stats.Lines;
            double ms = TypingEngine.EstimateMilliseconds(chars, (int)numDelay.Value, (int)numVariation.Value);
            string text = FormatCount(chars) + (chars == 1 ? " character" : " characters") + " | "
                + FormatCount(lines) + (lines == 1 ? " line" : " lines") + " | est. " + FormatDuration(ms);
            SetText(lblInfo, text);
        }

        private void UpdateSpeedLabel()
        {
            if (lblSpeed == null) return;
            double cpm = TypingEngine.CharsPerMinute((int)numDelay.Value, (int)numVariation.Value);
            string text = cpm <= 0
                ? "Speed: max speed"
                : "Speed: ~ " + Math.Round(cpm).ToString("N0", CultureInfo.CurrentCulture) + " chars/min";
            SetText(lblSpeed, text);
        }

        /// <summary>"10 min 17 s", "45 s", "2 h 5 min", "3 d 4 h".</summary>
        public static string FormatDuration(double milliseconds)
        {
            if (double.IsNaN(milliseconds) || milliseconds <= 0) return "0 s";
            if (milliseconds > 1e15) milliseconds = 1e15;
            long sec = (long)Math.Ceiling(milliseconds / 1000.0);
            if (sec < 60) return sec.ToString(CultureInfo.InvariantCulture) + " s";
            if (sec < 3600)
                return (sec / 60).ToString(CultureInfo.InvariantCulture) + " min " + (sec % 60).ToString(CultureInfo.InvariantCulture) + " s";
            long hours = sec / 3600;
            if (hours < 24)
                return hours.ToString(CultureInfo.InvariantCulture) + " h " + ((sec % 3600) / 60).ToString(CultureInfo.InvariantCulture) + " min";
            return (hours / 24).ToString(CultureInfo.InvariantCulture) + " d " + (hours % 24).ToString(CultureInfo.InvariantCulture) + " h";
        }

        private static string FormatCount(long n)
        {
            return n.ToString("N0", CultureInfo.CurrentCulture);
        }

        private static void SetText(Control c, string text)
        {
            if (c.Text != text) c.Text = text;
        }

        private static void SetEnabled(Control c, bool enabled)
        {
            if (c.Enabled != enabled) c.Enabled = enabled;
        }

        private void UpdateLabelWrapping()
        {
            if (!loaded) return;
            int w = Math.Max(ToDevice(120), root.ClientSize.Width - root.Padding.Horizontal - ToDevice(8));
            Size max = new Size(w, 0);
            if (lblStatus.MaximumSize != max) lblStatus.MaximumSize = max;
            if (lblHint.MaximumSize != max) lblHint.MaximumSize = max;
        }

        /// <summary>Keeps the buttons wide enough for every label they can show (no jumping during a run).</summary>
        private void UpdateButtonWidths()
        {
            if (!loaded) return;
            FitButton(btnStart, WithHotkey("Start", hkStart.Hotkey), "Starting in 60...");
            FitButton(btnPause, WithHotkey("Pause", hkPause.Hotkey), WithHotkey("Resume", hkPause.Hotkey));
            FitButton(btnStop, WithHotkey("Stop", hkStop.Hotkey), "Stop");
        }

        private static void FitButton(Button b, string a, string c)
        {
            int w = Math.Max(TextRenderer.MeasureText(a, b.Font).Width, TextRenderer.MeasureText(c, b.Font).Width)
                + b.Padding.Horizontal + ToDevice(20);
            w = Math.Max(w, ToDevice(130));
            Size min = new Size(w, b.MinimumSize.Height);
            if (b.MinimumSize != min) b.MinimumSize = min;
        }

        // =====================================================================
        // Window lifetime
        // =====================================================================

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            RegisterAllHotkeys();
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            UnregisterAllHotkeys();
            base.OnHandleDestroyed(e);
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            loaded = true;
            UpdateButtonWidths();
            UpdateLabelWrapping();
            UpdateUi();
            PerformLayout();
            ApplyMinimumSize();
            RestoreWindowPlacement();
            pollTimer.Start();
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            txtText.Focus();
        }

        protected override void OnResizeEnd(EventArgs e)
        {
            base.OnResizeEnd(e);
            // Save the new window bounds now (debounced) instead of relying on the close path: the
            // process may well be ended without one.
            ScheduleSave();
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            if (WindowState == lastWindowState) return;
            lastWindowState = WindowState;
            ScheduleSave();
        }

        private void ApplyMinimumSize()
        {
            int width = 0;
            foreach (Control c in new Control[] { middleRow, grpOptions, buttonRow })
                width = Math.Max(width, c.GetPreferredSize(Size.Empty).Width + c.Margin.Horizontal);
            width += root.Padding.Horizontal;

            int nonText = root.ClientSize.Height - txtText.Height;
            int height = nonText + ToDevice(90);
            Size minClient = new Size(width, height);

            // On a small screen (e.g. 200% scaling on a 1080p display) the window may not fit:
            // cap the minimum size to the working area and let the form scroll instead of clipping.
            Rectangle area = Screen.FromControl(this).WorkingArea;
            Size minWindow = SizeFromClientSize(minClient);
            AutoScrollMinSize = minClient;
            AutoScroll = true;
            MinimumSize = new Size(Math.Min(minWindow.Width, area.Width), Math.Min(minWindow.Height, area.Height));
        }

        /// <summary>
        /// Re-measures the minimum window size after something outside the text box grew: a hotkey
        /// warning appearing or wider Start/Pause/Stop labels. Without this the text box would be
        /// squeezed to nothing or the button row would be clipped.
        /// </summary>
        private void RefreshLayoutLimits()
        {
            if (!loaded || closing || IsDisposed || !IsHandleCreated) return;
            PerformLayout();
            ApplyMinimumSize();
        }

        private void RestoreWindowPlacement()
        {
            Rectangle saved = settings.WindowBounds;
            if (!saved.IsEmpty && IsVisibleOnAnyScreen(saved))
            {
                Rectangle area = Screen.FromRectangle(saved).WorkingArea;
                int w = Math.Max(MinimumSize.Width, Math.Min(saved.Width, area.Width));
                int h = Math.Max(MinimumSize.Height, Math.Min(saved.Height, area.Height));
                Bounds = new Rectangle(saved.X, saved.Y, w, h);
                if (settings.WindowMaximized) WindowState = FormWindowState.Maximized;
                return;
            }

            Rectangle wa = Screen.FromControl(this).WorkingArea;
            int width = Math.Min(Width, wa.Width);
            int height = Math.Min(Height, wa.Height);
            width = Math.Max(width, Math.Min(MinimumSize.Width, wa.Width));
            height = Math.Max(height, Math.Min(MinimumSize.Height, wa.Height));
            Bounds = new Rectangle(wa.X + (wa.Width - width) / 2, wa.Y + (wa.Height - height) / 2, width, height);
        }

        private static bool IsVisibleOnAnyScreen(Rectangle bounds)
        {
            Rectangle titleStrip = new Rectangle(bounds.X, bounds.Y, bounds.Width, Math.Min(bounds.Height, 40));
            foreach (Screen screen in Screen.AllScreens)
            {
                Rectangle overlap = Rectangle.Intersect(screen.WorkingArea, titleStrip);
                if (overlap.Width >= 120 && overlap.Height >= 20) return true;
            }
            return false;
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            base.OnFormClosing(e);
            if (e.Cancel) return;

            // Use up the evidence for this one request: the next WM_CLOSE must bring its own.
            bool userCommand = userCloseCommand;
            userCloseCommand = false;
            sawCloseGesture = false;
            if (!closeFilter.Allow(e.CloseReason, userCommand, DateTime.UtcNow))
            {
                // A bare WM_CLOSE that no user action and no shutdown explains. Auto Typer is meant
                // to stay open while the user works in another app, so it does not vanish on one
                // stray message; a repeated request still closes it (see CloseRequestFilter).
                DiagLog.Write("ignored an unexplained close request (reason " + e.CloseReason + ")");
                e.Cancel = true;
                ShowTransient("Ignored a close request from another program - use the X button to close Auto Typer.");
                return;
            }
            DiagLog.Write("closing (reason " + e.CloseReason + ", user command " + userCommand + ")");
            // Windows raises this for WM_QUERYENDSESSION as well, and a shutdown the user then cancels
            // (WM_ENDSESSION with wParam = FALSE) leaves this window alive. So nothing here may disable
            // the app for good: stopping typing and saving is safe, the rest waits for OnFormClosed.
            engine.Shutdown(2000);
            SaveSettings(true);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            // Only reached when the window really closes.
            closing = true;
            pollTimer.Stop();
            statsTimer.Stop();
            saveTimer.Stop();
            engine.Shutdown(1000);
            UnregisterAllHotkeys();
            base.OnFormClosed(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (components != null) components.Dispose();
                engine.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
