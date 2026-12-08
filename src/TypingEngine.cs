using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;

namespace AutoTyper
{
    public enum EngineState
    {
        Idle = 0,
        Countdown,
        ReleaseModifiers,
        WaitingForTarget,
        Typing,
        Paused,
        Done,
        Stopped,
        Error
    }

    /// <summary>A consistent copy of the engine state for the UI to poll.</summary>
    public struct EngineSnapshot
    {
        public EngineState State;
        public long Typed;
        public long Total;
        public int CountdownRemaining;
        public bool PauseRequested;
        public string ErrorMessage;

        /// <summary>True while a run is in progress (including countdown, waiting and paused).</summary>
        public bool IsActive
        {
            get { return TypingEngine.IsActiveState(State); }
        }
    }

    /// <summary>
    /// Types text on a background thread. Every wait uses wait handles with timeouts so Stop is
    /// immediate. The UI polls Snapshot(); RunEnded is raised on the worker thread.
    /// </summary>
    public sealed class TypingEngine : IDisposable
    {
        /// <summary>At delays too small for a real wait, yield 1 ms after this many characters.</summary>
        public const int YieldEveryChars = 20;
        /// <summary>How far the schedule may fall behind before it is reset (prevents bursts).</summary>
        private const double MaxCatchUpMs = 50.0;
        private const int ModifierWaitMs = 3000;
        private const int ClickSettleMs = 150;
        private const int TargetSettleMs = 200;

        private readonly object sync = new object();
        private readonly ManualResetEvent stopEvent = new ManualResetEvent(false);
        private readonly AutoResetEvent wakeEvent = new AutoResetEvent(false);
        private readonly WaitHandle[] handles;

        private EngineState state = EngineState.Idle;
        private long typed;
        private long total;
        private int countdownRemaining;
        private string errorMessage;
        private Thread worker;
        private bool disposed;

        private volatile int delayMs = AppSettings.DelayDefault;
        private volatile int variationMs = AppSettings.VariationDefault;
        private volatile int countdownSeconds = AppSettings.CountdownDefault;
        private volatile TypingMode mode = TypingMode.Unicode;
        private volatile NewLineKey newLineKey = NewLineKey.Enter;
        private volatile bool clickAtPointer;
        private volatile bool pauseRequested;

        /// <summary>Raised on the worker thread when a run finishes (done, stopped or error).</summary>
        public event EventHandler RunEnded;

        public TypingEngine()
        {
            handles = new WaitHandle[] { stopEvent, wakeEvent };
        }

        // ---- live settings ------------------------------------------------------------

        public int DelayMs
        {
            get { return delayMs; }
            set { delayMs = AppSettings.Clamp(value, AppSettings.DelayMin, AppSettings.DelayMax); Wake(); }
        }

        public int VariationMs
        {
            get { return variationMs; }
            set { variationMs = AppSettings.Clamp(value, AppSettings.VariationMin, AppSettings.VariationMax); Wake(); }
        }

        public int CountdownSeconds
        {
            get { return countdownSeconds; }
            set { countdownSeconds = AppSettings.Clamp(value, AppSettings.CountdownMin, AppSettings.CountdownMax); }
        }

        public TypingMode Mode
        {
            get { return mode; }
            set { mode = value; }
        }

        public NewLineKey NewLine
        {
            get { return newLineKey; }
            set { newLineKey = value; }
        }

        public bool ClickAtPointer
        {
            get { return clickAtPointer; }
            set { clickAtPointer = value; }
        }

        // ---- pure helpers (unit tested) -----------------------------------------------

        public static bool IsActiveState(EngineState s)
        {
            return s == EngineState.Countdown || s == EngineState.ReleaseModifiers || s == EngineState.WaitingForTarget
                || s == EngineState.Typing || s == EngineState.Paused;
        }

        /// <summary>max(0, delay + uniform random integer in [-variation, +variation]).</summary>
        public static int ComputeDelay(int delay, int variation, Random random)
        {
            if (delay < 0) delay = 0;
            if (variation <= 0 || random == null) return delay;
            if (variation > int.MaxValue - 1) variation = int.MaxValue - 1;
            long d = (long)delay + random.Next(-variation, variation + 1);
            if (d < 0) return 0;
            return d > int.MaxValue ? int.MaxValue : (int)d;
        }

        /// <summary>Average of max(0, delay + U) with U uniform in [-variation, +variation].</summary>
        public static double ExpectedDelay(int delay, int variation)
        {
            if (delay < 0) delay = 0;
            if (variation <= 0 || variation <= delay) return delay;
            double s = (double)delay + variation;
            return s * s / (4.0 * variation);
        }

        /// <summary>Estimated total typing time in milliseconds.</summary>
        public static double EstimateMilliseconds(long characters, int delay, int variation)
        {
            if (characters <= 0) return 0;
            double avg = ExpectedDelay(delay, variation);
            double ms = (characters - 1) * avg;
            if (avg < 1.0) ms += (double)characters / YieldEveryChars; // the brief yields at max speed
            return ms;
        }

        /// <summary>Characters per minute at the given settings; 0 means "max speed".</summary>
        public static double CharsPerMinute(int delay, int variation)
        {
            double avg = ExpectedDelay(delay, variation);
            if (avg <= 0) return 0;
            return 60000.0 / avg;
        }

        // ---- control ---------------------------------------------------------------

        public EngineSnapshot Snapshot()
        {
            EngineSnapshot s = new EngineSnapshot();
            lock (sync)
            {
                s.State = state;
                s.Total = total;
                s.CountdownRemaining = countdownRemaining;
                s.ErrorMessage = errorMessage;
            }
            s.Typed = Interlocked.Read(ref typed);
            s.PauseRequested = pauseRequested;
            return s;
        }

        public bool IsActive
        {
            get { lock (sync) { return IsActiveState(state); } }
        }

        /// <summary>
        /// Starts typing a snapshot of the text. Ignored while a run is active; resumes when paused.
        /// Returns true if a new run started or a paused run resumed.
        /// </summary>
        public bool Start(string text, bool useCountdown)
        {
            if (disposed) return false;
            lock (sync)
            {
                if (IsActiveState(state))
                {
                    if (pauseRequested)
                    {
                        Resume();
                        return true;
                    }
                    return false;
                }
            }

            Thread old = worker;
            if (old != null && old.IsAlive && old != Thread.CurrentThread)
            {
                stopEvent.Set();
                old.Join(2000);
            }

            string snapshot = text ?? string.Empty; // strings are immutable: this is the snapshot
            bool countdown = useCountdown && countdownSeconds > 0;

            stopEvent.Reset();
            wakeEvent.Reset();
            pauseRequested = false;
            Interlocked.Exchange(ref typed, 0);
            lock (sync)
            {
                total = 0;
                errorMessage = null;
                countdownRemaining = countdown ? countdownSeconds : 0;
                state = countdown ? EngineState.Countdown : EngineState.ReleaseModifiers;
            }

            Thread t = new Thread(delegate() { Run(snapshot, countdown); });
            t.IsBackground = true;
            t.Name = "Auto Typer worker";
            worker = t;
            t.Start();
            return true;
        }

        public void Pause()
        {
            lock (sync)
            {
                if (!IsActiveState(state) || pauseRequested) return;
                pauseRequested = true;
            }
            Wake();
        }

        public void Resume()
        {
            lock (sync)
            {
                if (!pauseRequested) return;
                pauseRequested = false;
            }
            Wake();
        }

        public void TogglePause()
        {
            if (pauseRequested) Resume();
            else Pause();
        }

        public void Stop()
        {
            if (disposed) return;
            stopEvent.Set();
            Wake();
        }

        /// <summary>Stops and waits (bounded) for the worker thread to finish.</summary>
        public void Shutdown(int timeoutMs)
        {
            Stop();
            Thread t = worker;
            if (t != null && t.IsAlive && t != Thread.CurrentThread) t.Join(timeoutMs);
        }

        public void Dispose()
        {
            if (disposed) return;
            Shutdown(1500);
            disposed = true;
            Thread t = worker;
            if (t == null || !t.IsAlive)
            {
                stopEvent.Close();
                wakeEvent.Close();
            }
        }

        private void Wake()
        {
            try
            {
                if (!disposed) wakeEvent.Set();
            }
            catch (ObjectDisposedException)
            {
            }
        }

        // ---- worker ----------------------------------------------------------------

        private bool StopRequested
        {
            get { return stopEvent.WaitOne(0); }
        }

        /// <summary>Waits up to ms (stop and wake interrupt it). Returns true if stop was requested.</summary>
        private bool WaitInterruptible(int ms)
        {
            if (ms < 0) ms = 0;
            int idx = WaitHandle.WaitAny(handles, ms);
            return idx == 0 || StopRequested;
        }

        private void SetState(EngineState s)
        {
            lock (sync)
            {
                state = s;
            }
        }

        private void Run(string text, bool useCountdown)
        {
            EngineState endState = EngineState.Stopped;
            string error = null;
            bool timerRaised = false;
            try
            {
                timerRaised = NativeMethods.timeBeginPeriod(1) == 0;
                long count = TextTranslator.CountCharacters(text);
                lock (sync)
                {
                    total = count;
                }

                if (!useCountdown || RunCountdown())
                    endState = TypeAll(text, out error);
            }
            catch (Exception ex)
            {
                endState = EngineState.Error;
                error = "Something went wrong while typing (" + ex.Message + ")";
            }
            finally
            {
                if (timerRaised) NativeMethods.timeEndPeriod(1);
                pauseRequested = false;
                lock (sync)
                {
                    state = endState;
                    errorMessage = error;
                    countdownRemaining = 0;
                }
            }

            EventHandler handler = RunEnded;
            if (handler != null)
            {
                try
                {
                    handler(this, EventArgs.Empty);
                }
                catch (Exception)
                {
                    // the UI marshals this; never let it kill the worker
                }
            }
        }

        /// <summary>Counts down (pausable). Returns false if stopped.</summary>
        private bool RunCountdown()
        {
            long remainingMs = countdownSeconds * 1000L;
            Stopwatch sw = Stopwatch.StartNew();
            long last = 0;
            while (remainingMs > 0)
            {
                if (StopRequested) return false;
                if (pauseRequested)
                {
                    if (!WaitWhilePaused()) return false;
                    last = sw.ElapsedMilliseconds;
                    continue;
                }
                int secondsLeft = (int)((remainingMs + 999) / 1000);
                lock (sync)
                {
                    state = EngineState.Countdown;
                    countdownRemaining = secondsLeft;
                }
                long untilNextSecond = remainingMs - (secondsLeft - 1) * 1000L;
                if (WaitInterruptible((int)Math.Max(1, Math.Min(untilNextSecond, 250)))) return false;
                long now = sw.ElapsedMilliseconds;
                remainingMs -= now - last;
                last = now;
            }
            lock (sync)
            {
                countdownRemaining = 0;
            }
            return true;
        }

        /// <summary>Stays paused until resumed. Returns false if stopped.</summary>
        private bool WaitWhilePaused()
        {
            SetState(EngineState.Paused);
            while (pauseRequested)
            {
                if (WaitInterruptible(250)) return false;
            }
            return !StopRequested;
        }

        /// <summary>
        /// Waits until physical Ctrl/Alt/Shift/Win are released (up to ~3 s).
        /// Returns false if stopped; returns early (true) if a pause was requested.
        /// </summary>
        private bool WaitForModifierRelease()
        {
            if (!NativeMethods.AnyModifierDown()) return true;
            SetState(EngineState.ReleaseModifiers);
            Stopwatch sw = Stopwatch.StartNew();
            while (NativeMethods.AnyModifierDown() && sw.ElapsedMilliseconds < ModifierWaitMs)
            {
                if (WaitInterruptible(30)) return false;
                if (pauseRequested) return true;
            }
            // Give the key-up a moment to reach the target before typing.
            return !WaitInterruptible(50);
        }

        /// <summary>Clicks at the pointer unless it is over an Auto Typer window. Returns false if stopped.</summary>
        private bool ClickAtPointerIfSafe()
        {
            POINT pt;
            if (!NativeMethods.GetCursorPos(out pt)) return true;
            IntPtr under = NativeMethods.WindowFromPoint(pt);
            if (under == IntPtr.Zero || NativeMethods.IsOwnProcessWindow(under)) return true;
            KeySender.SendPrimaryClick();
            return !WaitInterruptible(ClickSettleMs);
        }

        private EngineState TypeAll(string text, out string error)
        {
            error = null;
            INPUT[] buffer = KeySender.CreateBuffer();
            SystemKeyboardLayout layout = null;
            Random random = new Random();
            Stopwatch clock = Stopwatch.StartNew();
            double scheduled = 0;
            int sinceWait = 0;
            bool needGate = true;
            bool clickDone = false;

            using (IEnumerator<KeyAction> e = TextTranslator.Translate(text).GetEnumerator())
            {
                bool hasCurrent = e.MoveNext();
                while (hasCurrent)
                {
                    KeyAction action = e.Current;

                    // Gate: stop, pause, modifier release, click, own-window guard.
                    bool waitedForTarget = false;
                    while (true)
                    {
                        if (StopRequested) return EngineState.Stopped;
                        if (pauseRequested)
                        {
                            if (!WaitWhilePaused()) return EngineState.Stopped;
                            needGate = true; // after every resume: wait for modifier release again
                            continue;
                        }
                        if (needGate)
                        {
                            if (!WaitForModifierRelease()) return EngineState.Stopped;
                            if (pauseRequested) continue;
                            needGate = false;
                            if (!clickDone)
                            {
                                clickDone = true;
                                if (clickAtPointer && !ClickAtPointerIfSafe()) return EngineState.Stopped;
                                if (pauseRequested) continue;
                            }
                            scheduled = clock.Elapsed.TotalMilliseconds;
                        }

                        IntPtr fg = NativeMethods.GetForegroundWindow();
                        if (fg == IntPtr.Zero || NativeMethods.IsOwnProcessWindow(fg))
                        {
                            SetState(EngineState.WaitingForTarget);
                            if (WaitInterruptible(100)) return EngineState.Stopped;
                            waitedForTarget = true;
                            continue;
                        }
                        if (waitedForTarget)
                        {
                            // Another window just became foreground: let that settle, then re-check
                            // everything. The modifier gate has to run again - Alt+Tab and Win+<number>
                            // hold a modifier down while the new window is already in the foreground.
                            waitedForTarget = false;
                            needGate = true;
                            if (WaitInterruptible(TargetSettleMs)) return EngineState.Stopped;
                            scheduled = clock.Elapsed.TotalMilliseconds;
                            continue;
                        }
                        break;
                    }

                    SetState(EngineState.Typing);

                    TypingMode m = mode;
                    IKeyboardLayoutInfo layoutInfo = null;
                    if (m == TypingMode.KeyPress && action.Kind == KeyActionKind.Text)
                    {
                        if (layout == null) layout = new SystemKeyboardLayout();
                        else layout.Refresh();
                        layoutInfo = layout;
                    }

                    int count = KeySender.Build(action, m, newLineKey, layoutInfo, buffer);
                    int sent = KeySender.Send(buffer, count);
                    if (sent != count)
                    {
                        ReleaseUnsentKeyUps(buffer, sent, count);
                        error = "Windows blocked the typing. If the target app runs as Administrator, "
                            + "run Auto Typer as Administrator too.";
                        return EngineState.Error;
                    }
                    Interlocked.Increment(ref typed);

                    hasCurrent = e.MoveNext();
                    if (hasCurrent && !DelayAfterCharacter(clock, ref scheduled, ref sinceWait, random))
                        return EngineState.Stopped;
                }
            }
            return EngineState.Done;
        }

        /// <summary>If only part of a batch was injected, try to send its remaining key-ups so nothing stays held.</summary>
        private static void ReleaseUnsentKeyUps(INPUT[] buffer, int sent, int count)
        {
            if (sent <= 0 || sent >= count) return;
            INPUT[] ups = new INPUT[count - sent];
            int n = 0;
            for (int i = sent; i < count; i++)
            {
                if ((buffer[i].U.ki.dwFlags & NativeMethods.KEYEVENTF_KEYUP) != 0) ups[n++] = buffer[i];
            }
            if (n > 0) KeySender.Send(ups, n);
        }

        /// <summary>Waits the per-character delay on a schedule; live setting changes apply immediately. False if stopped.</summary>
        private bool DelayAfterCharacter(Stopwatch clock, ref double scheduled, ref int sinceWait, Random random)
        {
            int baseDelay = delayMs;
            int variation = variationMs;
            int d = ComputeDelay(baseDelay, variation, random);
            double now = clock.Elapsed.TotalMilliseconds;
            double previous = scheduled;
            if (previous < now - MaxCatchUpMs) previous = now - MaxCatchUpMs;
            double target = previous + d;
            scheduled = target;

            if (target - now < 1.0)
            {
                // No real wait needed: still yield briefly now and then so the target's input queue keeps up.
                if (++sinceWait >= YieldEveryChars)
                {
                    sinceWait = 0;
                    if (WaitInterruptible(1)) return false;
                }
                return !StopRequested;
            }

            sinceWait = 0;
            while (true)
            {
                now = clock.Elapsed.TotalMilliseconds;
                double remaining = target - now;
                if (remaining < 0.5) return true;
                int ms = (int)Math.Min(Math.Ceiling(remaining), 1000.0);
                int idx = WaitHandle.WaitAny(handles, ms);
                if (idx == 0 || StopRequested) return false;
                if (idx == 1)
                {
                    if (pauseRequested) return true; // the gate handles the pause
                    if (delayMs != baseDelay || variationMs != variation)
                    {
                        baseDelay = delayMs;
                        variation = variationMs;
                        d = ComputeDelay(baseDelay, variation, random);
                        target = previous + d;
                        scheduled = target;
                    }
                }
            }
        }
    }
}
