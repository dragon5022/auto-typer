using System;
using System.Windows.Forms;

namespace AutoTyper
{
    /// <summary>
    /// Tells a real close request from a stray one.
    ///
    /// Neither WM_CLOSE nor WM_SYSCOMMAND / SC_CLOSE proves anything on its own: any program can
    /// post either one into this window's queue, and Auto Typer is meant to sit open while the user
    /// works in another app, so a stray message must not make it vanish mid-session.
    ///
    /// A close the user really asked for always announces itself in this window's own messages
    /// first - a press on the title bar X or the system menu icon, the window menu opening, or
    /// Alt+F4 - and Windows' own shutdown reports itself through the close reason. Anything else is
    /// unexplained: it is ignored once and honoured when it is repeated within
    /// <see cref="RepeatSeconds"/>, so a deliberate close (the taskbar menu, taskkill, Task
    /// Manager's End task, a shutdown helper) still works and the app can never become impossible
    /// to close.
    /// </summary>
    public sealed class CloseRequestFilter
    {
        /// <summary>How long a repeated unexplained request still counts as "the caller means it".</summary>
        public const double RepeatSeconds = 20.0;

        /// <summary>
        /// How long a close gesture keeps explaining an SC_CLOSE. It is generous because the user
        /// may hold the mouse button down on the X for a while before letting go.
        /// </summary>
        public const int GestureWindowMs = 30000;

        private bool pending;
        private DateTime pendingUtc;

        /// <summary>True while one unexplained request has been ignored and a repeat would be honoured.</summary>
        public bool HasPendingRequest
        {
            get { return pending; }
        }

        /// <summary>
        /// True if a close gesture seen at <paramref name="gestureTick"/> still explains a close
        /// command arriving at <paramref name="nowTick"/>. Both are Environment.TickCount values,
        /// which wrap every 49.7 days; the unchecked difference stays correct across the wrap.
        /// </summary>
        public static bool IsGestureRecent(bool sawGesture, int gestureTick, int nowTick)
        {
            if (!sawGesture) return false;
            int elapsed = unchecked(nowTick - gestureTick);
            return elapsed >= 0 && elapsed <= GestureWindowMs;
        }

        /// <summary>
        /// True if the close reason shows the request came from the user or from Windows.
        /// <paramref name="sawUserCloseAction"/> is set by the window procedure when a close command
        /// arrived together with the user gesture that produces one.
        /// </summary>
        public static bool IsExplained(CloseReason reason, bool sawUserCloseAction)
        {
            switch (reason)
            {
                case CloseReason.ApplicationExitCall:
                case CloseReason.WindowsShutDown:
                case CloseReason.FormOwnerClosing:
                case CloseReason.MdiFormClosing:
                    return true;
                case CloseReason.UserClosing:
                    // Without the gesture this is only the default guess WinForms makes for a close
                    // command it cannot explain, not evidence that the user closed the window.
                    return sawUserCloseAction;
                default:
                    // CloseReason.None and TaskManagerClosing: a bare WM_CLOSE from another program.
                    return false;
            }
        }

        /// <summary>True if the close should go ahead; false if it should be ignored this once.</summary>
        public bool Allow(CloseReason reason, bool sawUserCloseAction, DateTime utcNow)
        {
            if (IsExplained(reason, sawUserCloseAction))
            {
                pending = false;
                return true;
            }
            double elapsed = (utcNow - pendingUtc).TotalSeconds;
            bool repeat = pending && elapsed >= 0 && elapsed <= RepeatSeconds;
            pending = !repeat;
            pendingUtc = utcNow;
            return repeat;
        }
    }
}
