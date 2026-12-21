using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Kbx
{
    internal sealed class ExtractorForm : Form
    {
        private const string DropPrompt = "把压缩包拖到这里\r\n或点击选择压缩包";
        private const string BusyPrompt = "正在解压，请稍候…";

        private readonly Panel _dropPanel;
        private readonly Label _dropLabel;
        private readonly Label _hintLabel;
        private readonly Button _chooseButton;
        private bool _busy;

        public ExtractorForm()
        {
            Text = "专用解压器";
            ClientSize = new Size(640, 464);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(244, 247, 252);
            Font = new Font("Microsoft YaHei UI", 9.5F, FontStyle.Regular, GraphicsUnit.Point);
            AutoScaleMode = AutoScaleMode.None;
            AllowDrop = true;
            DoubleBuffered = true;

            try
            {
                Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            }
            catch
            {
                // Keep the default icon if extraction fails.
            }

            Color ink = Color.FromArgb(15, 23, 42);
            Color muted = Color.FromArgb(71, 85, 105);
            Color accent = Color.FromArgb(5, 150, 105);

            Label title = new Label();
            title.Text = "专用解压器";
            title.Font = new Font("Microsoft YaHei UI", 22F, FontStyle.Bold, GraphicsUnit.Point);
            title.ForeColor = ink;
            title.Location = new Point(28, 16);
            title.Size = new Size(580, 46);
            title.AutoSize = false;

            Label subtitle = new Label();
            subtitle.Text = "传奇无损压缩器配套解压器。拖入与当前解压器配对的压缩包即可还原原文件。";
            subtitle.ForeColor = muted;
            subtitle.Location = new Point(31, 66);
            subtitle.Size = new Size(580, 24);
            subtitle.AutoSize = false;

            _dropPanel = new Panel();
            _dropPanel.Location = new Point(30, 112);
            _dropPanel.Size = new Size(580, 180);
            _dropPanel.BackColor = Color.White;
            _dropPanel.Padding = new Padding(3);
            _dropPanel.AllowDrop = true;
            _dropPanel.Paint += DropPanel_Paint;

            _dropLabel = new Label();
            _dropLabel.Text = DropPrompt;
            _dropLabel.Font = new Font("Microsoft YaHei UI", 15F, FontStyle.Bold, GraphicsUnit.Point);
            _dropLabel.ForeColor = accent;
            _dropLabel.BackColor = Color.White;
            _dropLabel.TextAlign = ContentAlignment.MiddleCenter;
            _dropLabel.Dock = DockStyle.Fill;
            _dropLabel.AllowDrop = true;
            _dropLabel.Cursor = Cursors.Hand;
            _dropPanel.Controls.Add(_dropLabel);

            _chooseButton = new Button();
            _chooseButton.Text = "选择压缩包…";
            _chooseButton.Font = new Font("Microsoft YaHei UI", 10.5F, FontStyle.Bold, GraphicsUnit.Point);
            _chooseButton.ForeColor = Color.White;
            _chooseButton.BackColor = accent;
            _chooseButton.FlatStyle = FlatStyle.Flat;
            _chooseButton.FlatAppearance.BorderSize = 0;
            _chooseButton.Location = new Point(30, 312);
            _chooseButton.Size = new Size(150, 38);
            _chooseButton.Cursor = Cursors.Hand;

            _hintLabel = new Label();
            _hintLabel.Text = "原文件会还原到可访问的文件夹，成功后显示完整路径。";
            _hintLabel.ForeColor = muted;
            _hintLabel.Location = new Point(195, 316);
            _hintLabel.Size = new Size(415, 36);
            _hintLabel.AutoSize = false;
            _hintLabel.AutoEllipsis = true;
            _hintLabel.TextAlign = ContentAlignment.MiddleLeft;

            Label footer = new Label();
            footer.Text = "解密、校验和解压都在本机完成，不会联网。\r\n目标文件夹不可写时会自动改存到可写位置；同名文件自动改名，不覆盖原文件。";
            footer.ForeColor = muted;
            footer.Location = new Point(30, 372);
            footer.Size = new Size(580, 46);
            footer.AutoSize = false;

            Label version = new Label();
            version.Text = "每个专用解压器只对应一个原文件 · 压缩包与解压器缺一不可";
            version.ForeColor = Color.FromArgb(148, 163, 184);
            version.Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Regular, GraphicsUnit.Point);
            version.Location = new Point(30, 432);
            version.Size = new Size(580, 20);
            version.AutoSize = false;

            Controls.Add(title);
            Controls.Add(subtitle);
            Controls.Add(_dropPanel);
            Controls.Add(_chooseButton);
            Controls.Add(_hintLabel);
            Controls.Add(footer);
            Controls.Add(version);

            DragEnter += FileDragEnter;
            DragDrop += FileDragDrop;
            _dropPanel.DragEnter += FileDragEnter;
            _dropPanel.DragDrop += FileDragDrop;
            _dropLabel.DragEnter += FileDragEnter;
            _dropLabel.DragDrop += FileDragDrop;

            _chooseButton.Click += ChooseButton_Click;
            _dropLabel.Click += DropLabel_Click;
            _dropPanel.Click += DropLabel_Click;
        }

        private void DropPanel_Paint(object sender, PaintEventArgs e)
        {
            Color color = _busy
                ? Color.FromArgb(203, 213, 225)
                : Color.FromArgb(110, 231, 183);

            using (Pen pen = new Pen(color, 2F))
            {
                pen.DashStyle = DashStyle.Dash;
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                e.Graphics.DrawRectangle(pen, 1, 1, _dropPanel.Width - 3, _dropPanel.Height - 3);
            }
        }

        private void FileDragEnter(object sender, DragEventArgs e)
        {
            if (!_busy && e.Data != null && e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                e.Effect = DragDropEffects.Copy;
            }
            else
            {
                e.Effect = DragDropEffects.None;
            }
        }

        private void FileDragDrop(object sender, DragEventArgs e)
        {
            if (_busy || e.Data == null || !e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                return;
            }

            string[] files = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (files == null || files.Length != 1)
            {
                MessageBox.Show(
                    this, "一次只能解压一个压缩包。请只拖入一个 .zip 文件。",
                    "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            HandlePackageAsync(files[0]);
        }

        private void ChooseButton_Click(object sender, EventArgs e)
        {
            if (_busy)
            {
                return;
            }

            using (OpenFileDialog dialog = new OpenFileDialog())
            {
                dialog.Title = "选择传奇压缩包";
                dialog.CheckFileExists = true;
                dialog.Multiselect = false;
                dialog.Filter = "传奇压缩包 (*.zip;*.lcz;*.kbx)|*.zip;*.lcz;*.kbx|所有文件 (*.*)|*.*";

                if (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    HandlePackageAsync(dialog.FileName);
                }
            }
        }

        private void DropLabel_Click(object sender, EventArgs e)
        {
            if (!_busy)
            {
                ChooseButton_Click(sender, e);
            }
        }

        private async void HandlePackageAsync(string packagePath)
        {
            if (_busy)
            {
                return;
            }

            if (string.IsNullOrWhiteSpace(packagePath) || !File.Exists(packagePath))
            {
                MessageBox.Show(
                    this, "找不到压缩包文件。请拖入“传奇无损压缩器”生成的 .zip 文件。",
                    "无法解压", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            SetBusy(true);
            try
            {
                ExtractResult result = await Task.Run(() => KbxFormat.Extract(packagePath));

                _hintLabel.Text = "上次输出：" + result.OutputPath;

                string message =
                    "解压成功！\r\n\r\n" +
                    result.OutputPath + "\r\n\r\n" +
                    "文件已还原。\r\n\r\n" +
                    "是否将所在文件夹路径复制到剪贴板？";

                DialogResult answer = MessageBox.Show(
                    this, message, "解压成功",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Information);

                if (answer == DialogResult.Yes)
                {
                    string folder = Path.GetDirectoryName(result.OutputPath);
                    if (!UiHelpers.TryCopyToClipboard(folder))
                    {
                        MessageBox.Show(
                            this,
                            "剪贴板暂时不可用，请手动打开或复制以下路径：\r\n" + folder,
                            KbxFormat.BrandName, MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    this, ex.Message, "解压失败",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                SetBusy(false);
            }
        }

        private void SetBusy(bool busy)
        {
            _busy = busy;
            _dropLabel.Text = busy ? BusyPrompt : DropPrompt;
            _chooseButton.Enabled = !busy;
            UseWaitCursor = busy;
            _dropPanel.Invalidate();
        }
    }
}
