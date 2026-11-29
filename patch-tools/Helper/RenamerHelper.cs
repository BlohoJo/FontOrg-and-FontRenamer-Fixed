using System;
using System.Diagnostics;
using System.IO;
using System.Windows.Forms;
using Microsoft.VisualBasic;

// This method body is copied (IL-level) into FontOrg3.Main by the patcher.
// It must only reference BCL / System.Windows.Forms / Microsoft.VisualBasic types.
public static class RenamerHelper
{
    public static void RunFontRenamer(bool enabled, string exePath, string sourceDir, ToolStripStatusLabel status, int logFileNumber)
    {
        if (!enabled)
        {
            return;
        }
        string path = (exePath == null) ? "" : exePath.Trim();
        if (path.Length == 0 || !File.Exists(path))
        {
            string msg = "'Use RedEar's Renamer' is checked, but FontRenamer.exe was not found at:\r\n" + path +
                         "\r\n\r\nFonts will be organized WITHOUT being renamed.\r\nUse Tools -> Options -> Browse... to locate FontRenamer.exe.";
            try { FileSystem.PrintLine(logFileNumber, new object[] { "FontRenamer not found at '" + path + "' - renaming skipped." }); } catch { }
            MessageBox.Show(msg, "FontOrg: FontRenamer not found", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        // Normalise the folder so that a trailing backslash does not escape the closing quote.
        string dir = sourceDir.TrimEnd('\\', '/');
        if (dir.EndsWith(":"))
        {
            dir += "\\.";
        }
        try
        {
            if (status != null)
            {
                status.Text = "Running FontRenamer on " + sourceDir + " ...";
                Application.DoEvents();
            }
            try { FileSystem.PrintLine(logFileNumber, new object[] { "Running FontRenamer: \"" + path + "\" /r \"" + dir + "\"" }); } catch { }
            ProcessStartInfo psi = new ProcessStartInfo(path, "/r \"" + dir + "\"");
            psi.UseShellExecute = false;
            psi.WorkingDirectory = Path.GetDirectoryName(path);
            using (Process p = Process.Start(psi))
            {
                while (!p.WaitForExit(250))
                {
                    Application.DoEvents();
                }
                try { FileSystem.PrintLine(logFileNumber, new object[] { "FontRenamer finished with exit code " + p.ExitCode.ToString() }); } catch { }
            }
        }
        catch (Exception ex)
        {
            try { FileSystem.PrintLine(logFileNumber, new object[] { "FontRenamer failed: " + ex.Message }); } catch { }
            MessageBox.Show("FontRenamer could not be run:\r\n" + ex.Message + "\r\n\r\nFonts will be organized WITHOUT being renamed.",
                "FontOrg: FontRenamer error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }
}
