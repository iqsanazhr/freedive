using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace SpacediveLauncher
{
    /// <summary>
    /// Windowless x64 native launcher (Spacedive.exe) with embedded Spacedive icon.
    /// Spawns the 120Hz GPU Electron runtime in D:\hermes\spacedive without flashing a console window,
    /// exiting immediately (0 idle launcher RAM) unless --wait / --capture-verify is explicitly requested.
    /// </summary>
    internal static class Launcher
    {
        private const uint MB_OK = 0x00000000;
        private const uint MB_ICONERROR = 0x00000010;

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int MessageBoxW(IntPtr hWnd, string lpText, string lpCaption, uint uType);

        private static int Main(string[] args)
        {
            string binDir = AppDomain.CurrentDomain.BaseDirectory;
            string rootDir = Path.GetFullPath(Path.Combine(binDir, "..")).TrimEnd('\\', '/');
            string electronExe = Path.Combine(rootDir, @"node_modules\electron\dist\electron.exe");

            if (!File.Exists(electronExe))
            {
                MessageBoxW(
                    IntPtr.Zero,
                    "Spacedive GPU runtime not found at:\n" + electronExe + "\nRun 'npm install' in " + rootDir,
                    "Spacedive",
                    MB_OK | MB_ICONERROR);
                return 1;
            }

            StringBuilder sb = new StringBuilder();
            sb.Append("\"").Append(rootDir).Append("\"");
            bool waitChild = false;
            bool waitBounded = false;
            if (args != null)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    string a = args[i];
                    if (string.IsNullOrEmpty(a)) continue;
                    if (a == "--capture-verify" || a == "--wait")
                        waitChild = true;
                    else if (a.StartsWith("--record-"))
                        waitBounded = true;
                    sb.Append(" ");
                    if (a.IndexOf(' ') >= 0 || a.IndexOf('"') >= 0)
                        sb.Append("\"").Append(a.Replace("\"", "\\\"")).Append("\"");
                    else
                        sb.Append(a);
                }
            }

            ProcessStartInfo psi = new ProcessStartInfo();
            psi.FileName = electronExe;
            psi.Arguments = sb.ToString();
            psi.WorkingDirectory = rootDir;
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;

            using (Process p = Process.Start(psi))
            {
                if (p == null) return 1;
                if (waitChild)
                {
                    p.WaitForExit();
                    return p.ExitCode;
                }
                if (waitBounded)
                {
                    p.WaitForExit(2500);
                    return 0;
                }
            }
            return 0;
        }
    }
}
