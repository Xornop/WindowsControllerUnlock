using System;
using System.Windows.Forms;

namespace ControllerUnlock.Settings
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            // Used by the uninstaller: take our command out of Sunshine's config, without showing a window.
            if (args.Length == 1 && args[0] == "--remove-sunshine-command")
            {
                try
                {
                    if (Sunshine.SetCommand(null) && Sunshine.ServiceRunning()) Sunshine.RestartService();
                    return 0;
                }
                catch (Exception)
                {
                    return 1;
                }
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
            return 0;
        }
    }
}
