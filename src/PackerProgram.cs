using System;
using System.IO;
using System.Windows.Forms;

namespace Kbx
{
    internal static class PackerProgram
    {
        [STAThread]
        private static int Main(string[] args)
        {
            // Headless mode:
            //   传奇无损压缩器.exe /pack <source-file> <output-directory>
            if (args != null
                && args.Length == 3
                && string.Equals(args[0], "/pack", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    KbxFormat.Build(args[1], args[2]);
                    return 0;
                }
                catch
                {
                    return 1;
                }
            }

            // Open the full compressor window with one file already queued:
            //   传奇无损压缩器.exe /gui <source-file>
            if (args != null
                && args.Length == 2
                && string.Equals(args[0], "/gui", StringComparison.OrdinalIgnoreCase))
            {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);

                string queuedPath = args[1];
                if (Directory.Exists(queuedPath))
                {
                    MessageBox.Show(
                        "当前版本只支持单个文件，不能直接压缩文件夹。",
                        KbxFormat.BrandName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return 1;
                }
                if (!File.Exists(queuedPath))
                {
                    MessageBox.Show(
                        "找不到要压缩的文件：\r\n" + queuedPath,
                        KbxFormat.BrandName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return 1;
                }

                Application.Run(new PackerForm(queuedPath));
                return 0;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            // A file was dropped onto the EXE icon: compress it using the default
            // writable output root (or LEGEND_COMPRESSOR_OUTPUT_BASE when set).
            if (args != null && args.Length > 0)
            {
                if (args.Length != 1)
                {
                    MessageBox.Show(
                        "当前版本一次只处理一个文件。\r\n请只拖入一个文件，或者打开程序后在窗口中操作。",
                        KbxFormat.BrandName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return 1;
                }

                string sourcePath = args[0];
                if (Directory.Exists(sourcePath))
                {
                    MessageBox.Show(
                        "当前版本只支持单个文件，不能直接压缩文件夹。\r\n请拖入一个文件。",
                        KbxFormat.BrandName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return 1;
                }
                if (!File.Exists(sourcePath))
                {
                    MessageBox.Show(
                        "找不到要压缩的文件：\r\n" + sourcePath,
                        KbxFormat.BrandName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return 1;
                }

                try
                {
                    string outputDirectory = KbxFormat.MakeDefaultOutputDirectory(sourcePath);
                    BuildResult result = KbxFormat.Build(sourcePath, outputDirectory);

                    string message =
                        "压缩完成！\r\n\r\n" +
                        "压缩包：\r\n" + result.PackagePath + "\r\n" +
                        "压缩包大小：1.00 KB（1024 字节）\r\n\r\n" +
                        "专用解压器已生成：\r\n" + result.ExtractorPath + "\r\n\r\n" +
                        "把压缩包拖到“专用解压器.exe”上即可 100% 无损还原原文件。\r\n\r\n" +
                        "点击“确定”后将打开输出文件夹。";

                    MessageBox.Show(
                        message, "压缩完成",
                        MessageBoxButtons.OK, MessageBoxIcon.Information);

                    if (!UiHelpers.OpenFolder(result.OutputDirectory))
                    {
                        MessageBox.Show(
                            "无法自动打开输出文件夹，请手动打开：\r\n" + result.OutputDirectory,
                            KbxFormat.BrandName, MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }
                    return 0;
                }
                catch (Exception ex)
                {
                    MessageBox.Show(
                        ex.Message, "压缩失败",
                        MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return 1;
                }
            }

            // Double-clicked without arguments: show the compact compressor window.
            Application.Run(new PackerForm());
            return 0;
        }
    }
}
