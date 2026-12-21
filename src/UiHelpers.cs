using System;
using System.Diagnostics;
using System.Windows.Forms;

namespace Kbx
{
    internal static class UiHelpers
    {
        /// <summary>
        /// Opens a folder in the default file manager using ShellExecute on the
        /// folder itself (rather than spawning a new explorer.exe directly).
        /// Returns false when the shell could not open it so callers can show
        /// the path as a manual fallback.
        /// </summary>
        public static bool OpenFolder(string directory)
        {
            if (string.IsNullOrEmpty(directory))
            {
                return false;
            }

            // Test/automation hook: suppress launching Explorer windows while
            // still exercising the rest of the completion flow.
            if (string.Equals(
                Environment.GetEnvironmentVariable("LEGEND_COMPRESSOR_NO_OPEN_FOLDER"),
                "1",
                StringComparison.Ordinal))
            {
                return true;
            }

            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = directory,
                    Verb = "open",
                    UseShellExecute = true
                });
                return true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Copies text to the Windows clipboard. Returns false when the clipboard
        /// is unavailable so callers can show the path as a manual fallback.
        /// </summary>
        public static bool TryCopyToClipboard(string text)
        {
            try
            {
                if (string.IsNullOrEmpty(text))
                {
                    return false;
                }
                Clipboard.SetText(text);
                return true;
            }
            catch
            {
                return false;
            }
        }
    }
}
