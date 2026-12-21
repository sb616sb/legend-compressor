using System;
using System.Collections.Generic;
using System.Windows.Forms;

namespace Kbx
{
    internal static class ExtractorProgram
    {
        [STAThread]
        private static int Main(string[] args)
        {
            bool quiet = false;
            List<string> packages = new List<string>();

            if (args != null)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    string argument = args[i];
                    if (IsQuietFlag(argument))
                    {
                        quiet = true;
                    }
                    else
                    {
                        packages.Add(argument);
                    }
                }
            }

            // Headless mode used by automated tests and scripts.
            if (quiet)
            {
                if (packages.Count == 0)
                {
                    return 2;
                }

                int exitCode = 0;
                for (int i = 0; i < packages.Count; i++)
                {
                    try
                    {
                        KbxFormat.Extract(packages[i]);
                    }
                    catch
                    {
                        exitCode = 1;
                    }
                }
                return exitCode;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            // A package was dropped onto the EXE icon: process immediately, then exit.
            if (packages.Count > 0)
            {
                int exitCode = 0;
                for (int i = 0; i < packages.Count; i++)
                {
                    try
                    {
                        ExtractResult result = KbxFormat.Extract(packages[i]);
                        string message =
                            "解压成功！\r\n\r\n" +
                            result.OutputPath + "\r\n\r\n" +
                            "文件已还原。";
                        MessageBox.Show(
                            message, "专用解压器",
                            MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }
                    catch (Exception ex)
                    {
                        exitCode = 1;
                        MessageBox.Show(
                            ex.Message, "解压失败",
                            MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                }
                return exitCode;
            }

            // Double-clicked without a package: show the drag-and-drop window.
            Application.Run(new ExtractorForm());
            return 0;
        }

        private static bool IsQuietFlag(string argument)
        {
            return string.Equals(argument, "/quiet", StringComparison.OrdinalIgnoreCase)
                || string.Equals(argument, "--quiet", StringComparison.OrdinalIgnoreCase)
                || string.Equals(argument, "-q", StringComparison.OrdinalIgnoreCase)
                || string.Equals(argument, "/q", StringComparison.OrdinalIgnoreCase);
        }
    }
}
