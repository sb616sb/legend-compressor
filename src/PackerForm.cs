using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Kbx
{
    /// <summary>
    /// The compact "传奇无损压缩器" window. It keeps the simple drop-window
    /// character of the first version and presents ordinary compressor-style
    /// information: file summary, target size, lossless mode, progress and an
    /// output location. Implementation details stay in the extractor and docs.
    /// </summary>
    internal sealed class PackerForm : Form
    {
        private static readonly Color BackgroundColor = Color.FromArgb(244, 247, 252);
        private static readonly Color InkColor = Color.FromArgb(15, 23, 42);
        private static readonly Color MutedColor = Color.FromArgb(100, 116, 139);
        private static readonly Color AccentColor = Color.FromArgb(37, 99, 235);
        private static readonly Color GoldColor = Color.FromArgb(232, 177, 58);
        private static readonly Color GreenColor = Color.FromArgb(5, 150, 105);

        private readonly Panel _promoPanel;
        private readonly Panel _fileCard;
        private readonly ProgressBar _progressBar;
        private readonly Label _statusLabel;
        private readonly Button _chooseButton;
        private readonly Button _startButton;
        private readonly TextBox _outputPathTextBox;
        private readonly Button _browseOutputButton;
        private readonly Button _resetOutputButton;
        private readonly ToolTip _toolTip;
        private const string DefaultOutputHint = "选择文件后自动使用原文件所在文件夹";

        private readonly Font _promoTitleFont = new Font("Microsoft YaHei UI", 14F, FontStyle.Bold, GraphicsUnit.Point);
        private readonly Font _promoSubFont = new Font("Microsoft YaHei UI", 9.5F, FontStyle.Regular, GraphicsUnit.Point);
        private readonly Font _promoBadgeFont = new Font("Microsoft YaHei UI", 21F, FontStyle.Bold, GraphicsUnit.Point);
        private readonly Font _emptyTitleFont = new Font("Microsoft YaHei UI", 15F, FontStyle.Bold, GraphicsUnit.Point);
        private readonly Font _emptySubFont = new Font("Microsoft YaHei UI", 10F, FontStyle.Regular, GraphicsUnit.Point);
        private readonly Font _smallFont = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Regular, GraphicsUnit.Point);
        private readonly Font _fileTagFont = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Bold, GraphicsUnit.Point);
        private readonly Font _fileNameFont = new Font("Microsoft YaHei UI", 15F, FontStyle.Bold, GraphicsUnit.Point);
        private readonly Font _statLabelFont = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Regular, GraphicsUnit.Point);
        private readonly Font _statValueFont = new Font("Microsoft YaHei UI", 12.5F, FontStyle.Bold, GraphicsUnit.Point);
        private readonly Font _fileIconFont = new Font("Microsoft YaHei UI", 7F, FontStyle.Bold, GraphicsUnit.Point);

        private string _outputBase;
        private string _currentFile;
        private long _currentFileSize;
        private string _pendingInitialFile;
        private bool _outputCustomized;
        private bool _settingOutputPath;
        private bool _busy;
        private bool _hoverCard;
        private bool _dragOver;

        public PackerForm() : this(null)
        {
        }

        public PackerForm(string initialFile)
        {
            _pendingInitialFile = initialFile;

            Text = KbxFormat.BrandName;
            ClientSize = new Size(720, 536);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = BackgroundColor;
            Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
            AutoScaleMode = AutoScaleMode.None;
            AllowDrop = true;
            DoubleBuffered = true;

            try
            {
                Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            }
            catch
            {
                // Keep the default icon.
            }

            _toolTip = new ToolTip();

            Label titleLabel = new Label();
            titleLabel.Text = KbxFormat.BrandName;
            titleLabel.UseMnemonic = false;
            titleLabel.Font = new Font("Microsoft YaHei UI", 22F, FontStyle.Bold, GraphicsUnit.Point);
            titleLabel.ForeColor = InkColor;
            titleLabel.Location = new Point(30, 10);
            titleLabel.Size = new Size(660, 40);
            titleLabel.AutoSize = false;

            Label subtitleLabel = new Label();
            subtitleLabel.Text = "任意大小的文件，一键压缩到 1.00 KB，0 损耗";
            subtitleLabel.UseMnemonic = false;
            subtitleLabel.ForeColor = Color.FromArgb(71, 85, 105);
            subtitleLabel.Location = new Point(32, 52);
            subtitleLabel.Size = new Size(656, 22);
            subtitleLabel.AutoSize = false;

            _promoPanel = new Panel();
            _promoPanel.Location = new Point(30, 86);
            _promoPanel.Size = new Size(660, 62);
            _promoPanel.BackColor = BackgroundColor;
            _promoPanel.Paint += PromoPanel_Paint;

            _fileCard = new Panel();
            _fileCard.Location = new Point(30, 160);
            _fileCard.Size = new Size(660, 206);
            _fileCard.BackColor = BackgroundColor;
            _fileCard.AllowDrop = true;
            _fileCard.Cursor = Cursors.Hand;
            _fileCard.Paint += FileCard_Paint;
            _fileCard.Click += FileCard_Click;
            _fileCard.MouseEnter += FileCard_MouseEnter;
            _fileCard.MouseLeave += FileCard_MouseLeave;
            _fileCard.DragEnter += FileDragEnter;
            _fileCard.DragLeave += FileDragLeave;
            _fileCard.DragDrop += FileDragDrop;

            _progressBar = new ProgressBar();
            _progressBar.Location = new Point(30, 382);
            _progressBar.Size = new Size(660, 16);
            _progressBar.Style = ProgressBarStyle.Continuous;
            _progressBar.Value = 0;

            _statusLabel = new Label();
            _statusLabel.UseMnemonic = false;
            _statusLabel.AutoEllipsis = true;
            _statusLabel.ForeColor = MutedColor;
            _statusLabel.Location = new Point(30, 402);
            _statusLabel.Size = new Size(660, 22);
            _statusLabel.AutoSize = false;
            _statusLabel.Text = "请选择要压缩的文件。";

            _chooseButton = new Button();
            _chooseButton.Text = "选择文件…";
            _chooseButton.Font = new Font("Microsoft YaHei UI", 10F, FontStyle.Bold, GraphicsUnit.Point);
            _chooseButton.ForeColor = AccentColor;
            _chooseButton.BackColor = Color.White;
            _chooseButton.FlatStyle = FlatStyle.Flat;
            _chooseButton.FlatAppearance.BorderSize = 1;
            _chooseButton.FlatAppearance.BorderColor = Color.FromArgb(147, 197, 253);
            _chooseButton.Location = new Point(30, 434);
            _chooseButton.Size = new Size(160, 44);
            _chooseButton.Cursor = Cursors.Hand;
            _chooseButton.UseVisualStyleBackColor = false;
            _chooseButton.Click += ChooseButton_Click;

            _startButton = new Button();
            _startButton.Text = "开始压缩";
            _startButton.Font = new Font("Microsoft YaHei UI", 12F, FontStyle.Bold, GraphicsUnit.Point);
            _startButton.ForeColor = Color.White;
            _startButton.BackColor = AccentColor;
            _startButton.FlatStyle = FlatStyle.Flat;
            _startButton.FlatAppearance.BorderSize = 0;
            _startButton.Location = new Point(530, 434);
            _startButton.Size = new Size(160, 44);
            _startButton.Cursor = Cursors.Hand;
            _startButton.UseVisualStyleBackColor = false;
            _startButton.Click += StartButton_Click;

            Label saveLabel = new Label();
            saveLabel.Text = "输出路径：";
            saveLabel.UseMnemonic = false;
            saveLabel.ForeColor = MutedColor;
            saveLabel.Location = new Point(30, 488);
            saveLabel.Size = new Size(72, 22);
            saveLabel.AutoSize = false;

            _outputPathTextBox = new TextBox();
            _outputPathTextBox.Location = new Point(100, 486);
            _outputPathTextBox.Size = new Size(390, 24);
            _outputPathTextBox.Font = new Font("Microsoft YaHei UI", 9.5F, FontStyle.Regular, GraphicsUnit.Point);
            _outputPathTextBox.ForeColor = InkColor;
            _outputPathTextBox.BackColor = Color.White;
            _outputPathTextBox.BorderStyle = BorderStyle.FixedSingle;
            _outputPathTextBox.Text = DefaultOutputHint;
            _outputPathTextBox.TextChanged += OutputPathTextBox_TextChanged;

            _browseOutputButton = new Button();
            _browseOutputButton.Text = "浏览...";
            _browseOutputButton.Location = new Point(496, 482);
            _browseOutputButton.Size = new Size(88, 30);
            _browseOutputButton.UseVisualStyleBackColor = true;
            _browseOutputButton.Click += BrowseOutputButton_Click;

            _resetOutputButton = new Button();
            _resetOutputButton.Text = "原路径";
            _resetOutputButton.Location = new Point(590, 482);
            _resetOutputButton.Size = new Size(100, 30);
            _resetOutputButton.UseVisualStyleBackColor = true;
            _resetOutputButton.Click += ResetOutputButton_Click;

            Controls.Add(titleLabel);
            Controls.Add(subtitleLabel);
            Controls.Add(_promoPanel);
            Controls.Add(_fileCard);
            Controls.Add(_progressBar);
            Controls.Add(_statusLabel);
            Controls.Add(_chooseButton);
            Controls.Add(_startButton);
            Controls.Add(saveLabel);
            Controls.Add(_outputPathTextBox);
            Controls.Add(_browseOutputButton);
            Controls.Add(_resetOutputButton);

            DragEnter += FileDragEnter;
            DragLeave += FileDragLeave;
            DragDrop += FileDragDrop;

            _toolTip.SetToolTip(_outputPathTextBox, "选择文件后会自动在原文件所在文件夹下创建同名文件夹。");
            _toolTip.SetToolTip(_browseOutputButton, "选择输出路径（会在其中创建以原文件名命名的新文件夹）");
            _toolTip.SetToolTip(_resetOutputButton, "恢复为原文件所在文件夹");
            AcceptButton = _startButton;

            UpdateButtonStates();
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);

            if (!string.IsNullOrEmpty(_pendingInitialFile))
            {
                string initialFile = _pendingInitialFile;
                _pendingInitialFile = null;
                AddFile(initialFile);
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (_busy && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                MessageBox.Show(
                    this, "正在压缩，请等待当前任务完成后再关闭窗口。",
                    KbxFormat.BrandName, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            base.OnFormClosing(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _promoTitleFont.Dispose();
                _promoSubFont.Dispose();
                _promoBadgeFont.Dispose();
                _emptyTitleFont.Dispose();
                _emptySubFont.Dispose();
                _smallFont.Dispose();
                _fileTagFont.Dispose();
                _fileNameFont.Dispose();
                _statLabelFont.Dispose();
                _statValueFont.Dispose();
                _fileIconFont.Dispose();
                if (_toolTip != null)
                {
                    _toolTip.Dispose();
                }
            }
            base.Dispose(disposing);
        }

        // ------------------------------------------------------------------
        // Actions
        // ------------------------------------------------------------------

        private void ChooseButton_Click(object sender, EventArgs e)
        {
            ShowFileDialog();
        }

        private void FileCard_Click(object sender, EventArgs e)
        {
            ShowFileDialog();
        }

        private void StartButton_Click(object sender, EventArgs e)
        {
            StartCompressionAsync();
        }

        private void BrowseOutputButton_Click(object sender, EventArgs e)
        {
            if (_busy || string.IsNullOrEmpty(_currentFile))
            {
                return;
            }

            using (FolderBrowserDialog dialog = new FolderBrowserDialog())
            {
                dialog.Description = "选择自定义输出路径";
                dialog.ShowNewFolderButton = true;
                if (!string.IsNullOrWhiteSpace(_outputPathTextBox.Text) &&
                    Directory.Exists(_outputPathTextBox.Text.Trim()))
                {
                    dialog.SelectedPath = _outputPathTextBox.Text.Trim();
                }
                else if (Directory.Exists(GetSourceDirectory()))
                {
                    dialog.SelectedPath = GetSourceDirectory();
                }

                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }

                string selected = dialog.SelectedPath;
                if (!KbxFormat.IsDirectoryWritable(selected))
                {
                    MessageBox.Show(
                        this,
                        "这个文件夹无法写入：\r\n" + selected +
                        "\r\n\r\n请选择其他有写入权限的文件夹。",
                        KbxFormat.BrandName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                SetOutputPath(selected, true);
                _statusLabel.Text = "输出路径已更改，将在该路径下新建同名文件夹。";
                if (_startButton.Enabled)
                {
                    _startButton.Focus();
                }
            }
        }

        private void ResetOutputButton_Click(object sender, EventArgs e)
        {
            if (_busy || string.IsNullOrEmpty(_currentFile))
            {
                return;
            }

            SetOutputPath(GetSourceDirectory(), false);
            _statusLabel.Text = "已恢复为原文件所在文件夹，点击“开始压缩”后会在该文件夹下新建同名文件夹。";
            if (_startButton.Enabled)
            {
                _startButton.Focus();
            }
        }

        private void OutputPathTextBox_TextChanged(object sender, EventArgs e)
        {
            if (_settingOutputPath || !_outputPathTextBox.Enabled)
            {
                return;
            }

            _outputBase = _outputPathTextBox.Text.Trim();
            _outputCustomized = true;
            _toolTip.SetToolTip(
                _outputPathTextBox,
                _outputBase.Length > 0
                    ? _outputBase + "\r\n压缩结果会保存在该路径下以原文件名命名的新文件夹中。"
                    : "请输入或选择输出路径");
            if (!_busy && !string.IsNullOrEmpty(_currentFile))
            {
                _statusLabel.Text = "已设置自定义输出路径，将在该路径下新建同名文件夹。";
            }
        }

        private void SetOutputPath(string path, bool customized)
        {
            _settingOutputPath = true;
            try
            {
                _outputPathTextBox.Text = path ?? string.Empty;
            }
            finally
            {
                _settingOutputPath = false;
            }

            _outputBase = path ?? string.Empty;
            _outputCustomized = customized;
            _toolTip.SetToolTip(
                _outputPathTextBox,
                _outputBase.Length > 0
                    ? _outputBase + "\r\n压缩结果会保存在该路径下以原文件名命名的新文件夹中。"
                    : "请输入或选择输出路径");
        }

        private string GetSourceDirectory()
        {
            if (string.IsNullOrEmpty(_currentFile))
            {
                return string.Empty;
            }
            return Path.GetDirectoryName(_currentFile) ?? string.Empty;
        }

        private static bool PathsEqual(string left, string right)
        {
            try
            {
                return string.Equals(
                    Path.GetFullPath(left).TrimEnd('\\'),
                    Path.GetFullPath(right).TrimEnd('\\'),
                    StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        private void FileCard_MouseEnter(object sender, EventArgs e)
        {
            if (!_busy)
            {
                _hoverCard = true;
                _fileCard.Invalidate();
            }
        }

        private void FileCard_MouseLeave(object sender, EventArgs e)
        {
            if (_hoverCard)
            {
                _hoverCard = false;
                _fileCard.Invalidate();
            }
        }

        private void ShowFileDialog()
        {
            if (_busy)
            {
                return;
            }

            using (OpenFileDialog dialog = new OpenFileDialog())
            {
                dialog.Title = "选择要压缩的文件";
                dialog.CheckFileExists = true;
                dialog.Multiselect = false;
                dialog.Filter = "所有文件 (*.*)|*.*";

                if (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    AddFile(dialog.FileName);
                }
            }
        }

        // ------------------------------------------------------------------
        // Drag-and-drop
        // ------------------------------------------------------------------

        private void FileDragEnter(object sender, DragEventArgs e)
        {
            if (!_busy && e.Data != null && e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                e.Effect = DragDropEffects.Copy;
                if (!_dragOver)
                {
                    _dragOver = true;
                    _fileCard.Invalidate();
                }
            }
            else
            {
                e.Effect = DragDropEffects.None;
            }
        }

        private void FileDragLeave(object sender, EventArgs e)
        {
            if (_dragOver)
            {
                _dragOver = false;
                _fileCard.Invalidate();
            }
        }

        private void FileDragDrop(object sender, DragEventArgs e)
        {
            if (_dragOver)
            {
                _dragOver = false;
                _fileCard.Invalidate();
            }

            if (_busy || e.Data == null || !e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                return;
            }

            string[] files = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (files == null || files.Length == 0)
            {
                return;
            }
            if (files.Length != 1)
            {
                MessageBox.Show(
                    this, "当前版本一次只处理一个文件。请一次只拖入一个文件。",
                    KbxFormat.BrandName, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            AddFile(files[0]);
        }

        private void AddFile(string path)
        {
            if (_busy)
            {
                return;
            }

            if (Directory.Exists(path))
            {
                MessageBox.Show(
                    this,
                    "当前版本只支持单个文件，不能直接压缩文件夹。\r\n请把文件拖进来，或先把文件夹打包成文件后再压缩。",
                    KbxFormat.BrandName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (!File.Exists(path))
            {
                MessageBox.Show(
                    this, "找不到要压缩的文件：\r\n" + path,
                    KbxFormat.BrandName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            long length;
            try
            {
                length = new FileInfo(path).Length;
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    this, "无法读取文件信息：" + ex.Message,
                    KbxFormat.BrandName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            _currentFile = Path.GetFullPath(path);
            _currentFileSize = length;
            _chooseButton.Text = "更换文件…";
            _progressBar.Style = ProgressBarStyle.Continuous;
            _progressBar.Value = 0;

            bool keepCustomPath = _outputCustomized &&
                                  !string.IsNullOrWhiteSpace(_outputPathTextBox.Text) &&
                                  _outputPathTextBox.Text != DefaultOutputHint;

            if (!keepCustomPath)
            {
                SetOutputPath(GetSourceDirectory(), false);
                _statusLabel.Text = "文件已就绪，将在原文件所在文件夹下新建同名文件夹，点击“开始压缩”即可压缩到 1.00 KB。";
            }
            else
            {
                _outputBase = _outputPathTextBox.Text.Trim();
                _statusLabel.Text = "文件已就绪，将在已设置的输出路径下新建同名文件夹，点击“开始压缩”即可压缩到 1.00 KB。";
            }

            UpdateButtonStates();
            _fileCard.Invalidate();
            if (!IsDisposed && _startButton.Enabled)
            {
                _startButton.Focus();
            }
        }

        // ------------------------------------------------------------------
        // Compression
        // ------------------------------------------------------------------

        private async void StartCompressionAsync()
        {
            if (_busy || string.IsNullOrEmpty(_currentFile))
            {
                return;
            }

            if (!File.Exists(_currentFile))
            {
                MessageBox.Show(
                    this, "要压缩的文件已经被移动或删除，请重新选择文件。",
                    KbxFormat.BrandName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            string sourcePath = _currentFile;
            string sourceDirectory = Path.GetDirectoryName(sourcePath) ?? string.Empty;
            bool usedAutomaticFallback = false;

            try
            {
                string typedPath = _outputPathTextBox.Text.Trim();
                if (typedPath.Length == 0 || typedPath == DefaultOutputHint)
                {
                    throw new KbxException(
                        "请填写输出路径，或点击“原路径”恢复为原文件所在文件夹。");
                }

                string outputBase;
                try
                {
                    outputBase = Path.GetFullPath(typedPath);
                }
                catch (Exception ex)
                {
                    throw new KbxException("输出路径无效：\r\n" + typedPath, ex);
                }

                bool customPath = _outputCustomized || !PathsEqual(outputBase, sourceDirectory);
                SetOutputPath(outputBase, customPath);

                if (!KbxFormat.IsDirectoryWritable(outputBase))
                {
                    if (customPath)
                    {
                        throw new KbxException(
                            "输出路径无效或无法写入：\r\n" + outputBase +
                            "\r\n请点击“浏览...”选择其他文件夹，或点击“原路径”恢复为原文件所在文件夹。");
                    }

                    string replacement = KbxFormat.GetDefaultOutputBase(sourcePath);
                    if (PathsEqual(replacement, outputBase))
                    {
                        throw new KbxException(
                            "原文件所在文件夹无法写入：\r\n" + outputBase +
                            "\r\n请点击“浏览...”选择一个自定义输出路径。");
                    }

                    outputBase = replacement;
                    SetOutputPath(outputBase, false);
                    usedAutomaticFallback = true;
                }

                string outputDirectory;
                try
                {
                    outputDirectory = KbxFormat.ResolveOutputDirectory(outputBase, sourcePath);
                }
                catch (UnauthorizedAccessException ex)
                {
                    throw new KbxException(
                        "无法在输出路径创建文件夹：\r\n" + outputBase, ex);
                }
                catch (IOException ex)
                {
                    throw new KbxException(
                        "无法在输出路径创建文件夹：\r\n" + outputBase + "\r\n" + ex.Message, ex);
                }

                SetBusy(true);
                _progressBar.Style = ProgressBarStyle.Marquee;
                _statusLabel.Text = "正在极限压缩，请稍候...";

                BuildResult result = await Task.Run(
                    () => KbxFormat.Build(sourcePath, outputDirectory));

                _progressBar.Style = ProgressBarStyle.Continuous;
                _progressBar.Value = 100;
                _statusLabel.Text = "压缩完成：1.00 KB · 100% 无损";

                string message =
                    "压缩完成！\r\n\r\n" +
                    "压缩包：\r\n" + result.PackagePath + "\r\n" +
                    "压缩包大小：1.00 KB（1024 字节）\r\n\r\n" +
                    "专用解压器已生成：\r\n" + result.ExtractorPath + "\r\n\r\n" +
                    "把压缩包拖到“专用解压器.exe”上即可 100% 无损还原原文件。\r\n\r\n";

                if (usedAutomaticFallback)
                {
                    message += "提示：原文件所在文件夹不可写，本次已自动改存到上面的文件夹。\r\n\r\n";
                }

                message += "点击“确定”后将打开输出文件夹。";

                MessageBox.Show(
                    this, message, "压缩完成",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);

                if (!UiHelpers.OpenFolder(result.OutputDirectory))
                {
                    MessageBox.Show(
                        this,
                        "无法自动打开输出文件夹，请手动打开：\r\n" + result.OutputDirectory,
                        KbxFormat.BrandName, MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            }
            catch (Exception ex)
            {
                _progressBar.Style = ProgressBarStyle.Continuous;
                _progressBar.Value = 0;
                _statusLabel.Text = "压缩失败，请查看提示。";

                MessageBox.Show(
                    this, ex.Message, "压缩失败",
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
            _startButton.Text = busy ? "压缩中..." : "开始压缩";
            UseWaitCursor = busy;
            UpdateButtonStates();
            _fileCard.Invalidate();
        }

        private void UpdateButtonStates()
        {
            bool hasFile = !string.IsNullOrEmpty(_currentFile);
            _chooseButton.Enabled = !_busy;
            _outputPathTextBox.Enabled = !_busy && hasFile;
            _browseOutputButton.Enabled = !_busy && hasFile;
            _resetOutputButton.Enabled = !_busy && hasFile;

            bool startEnabled = !_busy && hasFile;
            _startButton.Enabled = startEnabled;
            _startButton.BackColor = startEnabled ? AccentColor : Color.FromArgb(203, 213, 225);
            _startButton.ForeColor = Color.White;
        }

        private static string FormatSize(long bytes)
        {
            if (bytes < 0)
            {
                bytes = 0;
            }
            if (bytes < 1024)
            {
                return bytes.ToString(CultureInfo.InvariantCulture) + " B";
            }

            double value = bytes;
            string[] units = { "KB", "MB", "GB", "TB" };
            int unitIndex = 0;
            value /= 1024.0;
            while (value >= 1024.0 && unitIndex < units.Length - 1)
            {
                value /= 1024.0;
                unitIndex++;
            }
            return value.ToString("0.##", CultureInfo.InvariantCulture) + " " + units[unitIndex];
        }

        // ------------------------------------------------------------------
        // Painting
        // ------------------------------------------------------------------

        private static GraphicsPath CreateRoundPath(RectangleF bounds, float radius)
        {
            float diameter = radius * 2F;
            GraphicsPath path = new GraphicsPath();
            try
            {
                path.AddArc(bounds.X, bounds.Y, diameter, diameter, 180, 90);
                path.AddArc(bounds.Right - diameter, bounds.Y, diameter, diameter, 270, 90);
                path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
                path.AddArc(bounds.X, bounds.Bottom - diameter, diameter, diameter, 90, 90);
                path.CloseFigure();
                return path;
            }
            catch
            {
                path.Dispose();
                throw;
            }
        }

        private void PromoPanel_Paint(object sender, PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            int width = _promoPanel.ClientSize.Width;
            int height = _promoPanel.ClientSize.Height;
            RectangleF bounds = new RectangleF(0.5F, 0.5F, width - 1F, height - 1F);

            using (GraphicsPath path = CreateRoundPath(bounds, 10F))
            using (LinearGradientBrush brush = new LinearGradientBrush(
                bounds,
                Color.FromArgb(11, 42, 87),
                Color.FromArgb(31, 104, 208),
                0F))
            using (Pen border = new Pen(Color.FromArgb(110, 232, 177, 58), 1.5F))
            {
                g.FillPath(brush, path);
                g.DrawPath(border, path);
            }

            TextRenderer.DrawText(
                g,
                "无论多大的文件，一键压缩到 1.00 KB",
                _promoTitleFont,
                new Rectangle(22, 5, 440, 28),
                Color.White,
                TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter);

            TextRenderer.DrawText(
                g,
                "0 损耗 · 100% 无损还原",
                _promoSubFont,
                new Rectangle(22, 33, 440, 20),
                Color.FromArgb(255, 224, 160),
                TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter);

            using (Pen divider = new Pen(Color.FromArgb(90, 255, 236, 190), 1F))
            {
                g.DrawLine(divider, 462, 11, 462, 51);
            }

            TextRenderer.DrawText(
                g,
                "1KB",
                _promoBadgeFont,
                new Rectangle(474, 4, 162, 52),
                Color.FromArgb(250, 205, 100),
                TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine |
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
        }

        private void FileCard_Paint(object sender, PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            int width = _fileCard.ClientSize.Width;
            int height = _fileCard.ClientSize.Height;
            RectangleF bounds = new RectangleF(1.5F, 1.5F, width - 3F, height - 3F);

            Color fill = Color.White;
            if (_dragOver && !_busy)
            {
                fill = Color.FromArgb(239, 246, 255);
            }

            Color borderColor;
            DashStyle borderStyle;
            float borderWidth;

            if (_busy)
            {
                borderColor = Color.FromArgb(203, 213, 225);
                borderStyle = DashStyle.Dash;
                borderWidth = 1.7F;
            }
            else if (_dragOver)
            {
                borderColor = AccentColor;
                borderStyle = DashStyle.Solid;
                borderWidth = 2.4F;
            }
            else if (_hoverCard)
            {
                borderColor = Color.FromArgb(96, 165, 250);
                borderStyle = DashStyle.Dash;
                borderWidth = 2F;
            }
            else
            {
                borderColor = Color.FromArgb(147, 197, 253);
                borderStyle = DashStyle.Dash;
                borderWidth = 1.7F;
            }

            using (GraphicsPath path = CreateRoundPath(bounds, 12F))
            {
                using (SolidBrush fillBrush = new SolidBrush(fill))
                {
                    g.FillPath(fillBrush, path);
                }
                using (Pen border = new Pen(borderColor, borderWidth))
                {
                    border.DashStyle = borderStyle;
                    g.DrawPath(border, path);
                }
            }

            if (string.IsNullOrEmpty(_currentFile))
            {
                DrawEmptyCard(g, width);
            }
            else
            {
                DrawFileCard(g, width);
            }
        }

        private void DrawEmptyCard(Graphics g, int width)
        {
            int centerX = width / 2;

            using (SolidBrush circle = new SolidBrush(AccentColor))
            using (SolidBrush white = new SolidBrush(Color.White))
            {
                g.FillEllipse(circle, centerX - 27, 24, 54, 54);
                g.FillRectangle(white, centerX - 5, 36, 10, 15);
                g.FillPolygon(white, new PointF[]
                {
                    new PointF(centerX - 13, 50),
                    new PointF(centerX + 13, 50),
                    new PointF(centerX, 66)
                });
            }

            TextRenderer.DrawText(
                g, "把文件拖到这里",
                _emptyTitleFont,
                new Rectangle(0, 84, width, 32),
                AccentColor,
                TextFormatFlags.NoPrefix | TextFormatFlags.HorizontalCenter |
                TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);

            TextRenderer.DrawText(
                g, "或点击选择文件，立即开始 1KB 无损压缩",
                _emptySubFont,
                new Rectangle(0, 120, width, 24),
                MutedColor,
                TextFormatFlags.NoPrefix | TextFormatFlags.HorizontalCenter |
                TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);

            TextRenderer.DrawText(
                g, "支持任意大小的单个文件 · 0 损耗",
                _smallFont,
                new Rectangle(0, 152, width, 20),
                Color.FromArgb(148, 163, 184),
                TextFormatFlags.NoPrefix | TextFormatFlags.HorizontalCenter |
                TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
        }

        private void DrawFileCard(Graphics g, int width)
        {
            // "已选择文件" tag and format badge.
            TextRenderer.DrawText(
                g, "已选择文件",
                _fileTagFont,
                new Rectangle(106, 10, 200, 18),
                AccentColor,
                TextFormatFlags.NoPrefix | TextFormatFlags.Left |
                TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);

            TextRenderer.DrawText(
                g, "ZIP · 无损压缩",
                _fileTagFont,
                new Rectangle(width - 184, 10, 162, 18),
                Color.FromArgb(180, 120, 20),
                TextFormatFlags.NoPrefix | TextFormatFlags.Right |
                TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);

            // File icon.
            DrawFileIcon(g, 22, 40);

            // File name.
            TextRenderer.DrawText(
                g, Path.GetFileName(_currentFile),
                _fileNameFont,
                new Rectangle(106, 28, width - 130, 34),
                InkColor,
                TextFormatFlags.NoPrefix | TextFormatFlags.Left |
                TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
                TextFormatFlags.PathEllipsis);

            // Stat labels and values.
            DrawStat(g, "原始大小", FormatSize(_currentFileSize), 106, InkColor);
            DrawStat(g, "压缩后大小", "1.00 KB", 310, AccentColor);
            DrawStat(g, "压缩质量", "100% 无损", 504, GreenColor);

            using (Pen divider = new Pen(Color.FromArgb(226, 232, 240), 1F))
            {
                g.DrawLine(divider, 296, 75, 296, 127);
                g.DrawLine(divider, 490, 75, 490, 127);
            }

            TextRenderer.DrawText(
                g, "点击此区域或“更换文件…”可以重新选择文件",
                _smallFont,
                new Rectangle(106, 144, width - 140, 20),
                Color.FromArgb(148, 163, 184),
                TextFormatFlags.NoPrefix | TextFormatFlags.Left |
                TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
        }

        private void DrawStat(Graphics g, string label, string value, int x, Color valueColor)
        {
            TextRenderer.DrawText(
                g, label,
                _statLabelFont,
                new Rectangle(x, 72, 180, 18),
                MutedColor,
                TextFormatFlags.NoPrefix | TextFormatFlags.Left |
                TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);

            TextRenderer.DrawText(
                g, value,
                _statValueFont,
                new Rectangle(x, 91, 186, 30),
                valueColor,
                TextFormatFlags.NoPrefix | TextFormatFlags.Left |
                TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
                TextFormatFlags.EndEllipsis);
        }

        private void DrawFileIcon(Graphics g, int x, int y)
        {
            const float pageWidth = 62F;
            const float pageHeight = 84F;
            const float fold = 20F;

            PointF[] pagePoints =
            {
                new PointF(x, y),
                new PointF(x + pageWidth - fold, y),
                new PointF(x + pageWidth, y + fold),
                new PointF(x + pageWidth, y + pageHeight),
                new PointF(x, y + pageHeight)
            };

            using (SolidBrush white = new SolidBrush(Color.White))
            using (Pen outline = new Pen(Color.FromArgb(147, 197, 253), 1.8F))
            {
                g.FillPolygon(white, pagePoints);
                g.DrawPolygon(outline, pagePoints);
                g.DrawLines(outline, new PointF[]
                {
                    new PointF(x + pageWidth - fold, y),
                    new PointF(x + pageWidth - fold, y + fold),
                    new PointF(x + pageWidth, y + fold)
                });
            }

            RectangleF badge = new RectangleF(x + 11F, y + 44F, 40F, 19F);
            using (GraphicsPath badgePath = CreateRoundPath(badge, 4F))
            using (SolidBrush badgeBrush = new SolidBrush(AccentColor))
            {
                g.FillPath(badgeBrush, badgePath);
            }

            TextRenderer.DrawText(
                g, "ZIP",
                _fileIconFont,
                Rectangle.Round(badge),
                Color.White,
                TextFormatFlags.NoPrefix | TextFormatFlags.HorizontalCenter |
                TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
        }
    }
}
