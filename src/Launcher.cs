using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace FreedivePrismLauncher
{
    /// <summary>
    /// Windowless x64 native launcher (Freedive.exe) with embedded Pelagic Manta icon.
    /// Spawns the 120Hz GPU Electron runtime in D:\hermes\freedive without flashing a console window.
    /// </summary>
    internal static class Launcher
    {
        [STAThread]
        private static int Main(string[] args)
        {
            string binDir = AppDomain.CurrentDomain.BaseDirectory;
            string rootDir = Path.GetFullPath(Path.Combine(binDir, ".."));
            string electronExe = Path.Combine(rootDir, @"node_modules\electron\dist\electron.exe");

            if (!File.Exists(electronExe))
            {
                MessageBox.Show(
                    "Freedive GPU runtime not found at:\n" + electronExe + "\nRun 'npm install' in " + rootDir,
                    "Freedive PRISM",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
                return 1;
            }

            StringBuilder sb = new StringBuilder();
            sb.Append("\"").Append(rootDir).Append("\"");
            bool waitChild = false;
            foreach (string a in args)
            {
                if (a == "--capture-verify" || a == "--wait") waitChild = true;
                sb.Append(" ");
                if (a.IndexOf(' ') >= 0 || a.IndexOf('"') >= 0)
                    sb.Append("\"").Append(a.Replace("\"", "\\\"")).Append("\"");
                else
                    sb.Append(a);
            }

            ProcessStartInfo psi = new ProcessStartInfo();
            psi.FileName = electronExe;
            psi.Arguments = sb.ToString();
            psi.WorkingDirectory = rootDir;
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;

            Process p = Process.Start(psi);
            if (p == null) return 1;
            if (waitChild)
            {
                p.WaitForExit();
                return p.ExitCode;
            }
            return 0;
        }
    }
}
