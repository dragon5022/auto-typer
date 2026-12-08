using System;
using System.Globalization;
using System.Threading;
using System.Windows.Forms;

namespace AutoTyper
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            DiagLog.Enable(args);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += OnThreadException;
            AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            try
            {
                MainForm form = new MainForm();
                Application.Run(form);
                DiagLog.Write("message loop ended (form disposed = "
                    + form.IsDisposed.ToString(CultureInfo.InvariantCulture) + ")");
            }
            catch (Exception ex)
            {
                DiagLog.Write("fatal: " + ex);
                ShowProblem("Auto Typer could not continue and will close.", ex);
            }
        }

        private static void OnThreadException(object sender, ThreadExceptionEventArgs e)
        {
            ShowProblem("Auto Typer ran into an unexpected problem, but it can keep running.", e.Exception);
        }

        private static void OnUnhandledException(object sender, UnhandledExceptionEventArgs e)
        {
            string intro = e.IsTerminating
                ? "Auto Typer ran into an unexpected problem and has to close."
                : "Auto Typer ran into an unexpected problem.";
            ShowProblem(intro, e.ExceptionObject as Exception);
        }

        private static void ShowProblem(string intro, Exception ex)
        {
            DiagLog.Write("problem shown: " + (ex == null ? intro : ex.ToString()));
            try
            {
                string details = ex == null ? "Unknown error." : ex.GetType().Name + ": " + ex.Message;
                MessageBox.Show(intro + Environment.NewLine + Environment.NewLine + details,
                    "Auto Typer", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            catch (Exception)
            {
                // nothing more we can do
            }
        }
    }
}
