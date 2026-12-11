#region Namespace Dependencies
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Resources;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security;
using System.Security.Permissions;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
#endregion /* Namespace Dependencies */

namespace YtDlpGuiMvp
{
#if __DARK_THEME_SUPPORTED__
    using SystemTheme     = DarkModeForms.DarkModeCS;
    using FlatProgressBar = DarkModeForms.FlatProgressBar;
    using Messenger       = DarkModeForms.Messenger;
#endif

    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Version windows = Environment.OSVersion.Version;
            if (IsWindows7OrOlder(Environment.OSVersion.Platform, windows))
            {
                 MessageBox.Show("本程式所依赖的公開版 yt-dlp 官方程式已不支援 Windows 7，" +
                                 "因此無法透過安裝或複製 python310.dll 來修復。\n\n" +
                                 "請在 Windows 10/11 x64 上使用。若必須繼續使用 Windows 7，" +
                                 "需要自行維護和測試專用的舊版元件組合；本程式不會在 Win7 上自動下載不相容的元件。",
                                 "Windows 7 不受支援", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            Application.Run(new MainForm());
        }

        internal static bool IsWindows7OrOlder(PlatformID platform, Version windows)
        {
            return platform == PlatformID.Win32NT &&
                   (windows.Major < 6 || (windows.Major == 6 && windows.Minor < 2));
        }
    }

    internal sealed class ReplaceOnPasteTextBox : TextBox
    {
        private const int WmPaste = 0x0302;

        internal void SelectExistingTextForPaste()
        {
            if (TextLength > 0) SelectAll();
        }

        protected override void WndProc(ref Message message)
        {
            if (message.Msg == WmPaste) SelectExistingTextForPaste();
            base.WndProc(ref message);
        }
    }

    internal sealed class MainForm : global::System.Windows.Forms.Form
    {
        private         volatile bool                   cancelling;
        private                  bool                   douyinCookieError;
        private                  bool                   isDouyinDownload;
        private         volatile bool                   noSubtitles;
        private         volatile Process                currentProcess;
        private                  int                    selectedMode;
        private                  string                 lastErrorMessage;
        private                  string                 lastFolder;
      //private         readonly Regex                  percentPattern          = new Regex(@"\[download\]\s+(\d+(?:\.\d+)?)%", RegexOptions.Compiled); // [download] X% of Size at Speed ETA Time
        private static  readonly Regex                  urlPattern              = new Regex("https?://[^\\s<>\\[\\]\\(\\)（）“”\\\"'，。；！？、]+",
                                                                                            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static  readonly Regex                  BilibiliUrlRegex        = new Regex(@"bilibili\.com/(?:[A-Za-z]{2}(?:-[A-Za-z]+)?/)?video/(?<bv>BV[0-9A-Za-z]+)",
                                                                                            RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private         readonly SynchronizationContext ui;
    #if __DARK_THEME_SUPPORTED__
        private                  SystemTheme            sysTheme                = null;
    #endif

        private         readonly Button                 btnBrowse               = new Button();
        private         readonly Button                 btnCancel               = new Button();
        private         readonly Button                 btnDownload             = new Button();
        private         readonly Button                 btnOpenDownloadFolder   = new Button();
        private         readonly Button                 btnUpdateComponents     = new Button();
        private         readonly Button[]               btnSelectMode           = { new Button(), new Button(), new Button() };
        private         readonly CheckBox               chkAria2c               = new CheckBox();
        private         readonly CheckBox               chkCookie               = new CheckBox();
        private         readonly CheckBox               chkPlaylist             = new CheckBox();
        private         readonly ComboBox               cmbBrowser              = new ComboBox();
        private         readonly ComboBox               cmbMaxConnections       = new ComboBox();
        private         readonly ComboBox               cmbSplitChunkSize       = new ComboBox();
        private         readonly ComboBox               cmbSubtitleLanguage     = new ComboBox();
        private         readonly ComboBox               cmbVideoResolution      = new ComboBox();
        private         readonly Label                  lblStatus               = new Label();
        private         readonly Label                  lblSavePreview          = new Label();
        private         readonly Label                  lblUrlPreview           = new Label();
    #if __DARK_THEME_SUPPORTED__
        private         readonly FlatProgressBar        pgbDownload             = new FlatProgressBar();
    #else
        private         readonly ProgressBar            pgbDownload             = new ProgressBar();
    #endif
        private         readonly ReplaceOnPasteTextBox  txtUrl                  = new ReplaceOnPasteTextBox();
        private         readonly TextBox                txtLog                  = new TextBox();
        private         readonly TextBox                txtSavePath             = new TextBox();
        private         readonly ToolTip                ttpTips                 = new ToolTip();

        private sealed class SubtitleSnapshot
        {
            public readonly HashSet<string> Vtt = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            public readonly HashSet<string> Srt = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }
    #if __DARK_THEME_SUPPORTED__
        public MainForm(bool checkComponentsOnShown = true, bool appDarkModeSupported = true)
    #else
        public MainForm(bool checkComponentsOnShown = true, bool appDarkModeSupported = false)
    #endif
        {
            var version     = Assembly.GetExecutingAssembly().GetName().Version;
            var metaData    = Assembly.GetExecutingAssembly().GetCustomAttributes<AssemblyMetadataAttribute>();
            var buildData   = string.Empty;

            if (metaData.Any())
            {
                var attr = metaData.FirstOrDefault(a => a.Key == "BuildDate");
                buildData = (null == attr) ? string.Empty : attr.Value;
            }

            AutoScaleMode   = System.Windows.Forms.AutoScaleMode.None/* System.Windows.Forms.AutoScaleMode.Font */;
            BackColor       = Color.FromArgb(237, 242, 248);
            Font            = new Font("Microsoft YaHei UI", 10F);
            Icon            = GetWinFormsIconFromResource()/* SystemIcons.Application */;
            MinimumSize     = new Size(760, 700);
            Padding         = new Padding(14);
            Size            = new Size(1080, 900);
            StartPosition   = FormStartPosition.CenterScreen;
            Text            = Process.GetCurrentProcess().ProcessName + " · MVP v" +
                              FileVersionInfo.GetVersionInfo(this.GetType().Assembly.Location).FileVersion +
                              "(" + "Release Revison: " + version.Revision + ", " +
                              " Build: " + Application.ProductVersion + "." + version.Build + ")";
            FormClosing    += OnFormClosing;
            ui              = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();

        #if __DARK_THEME_SUPPORTED__
            if (IsDarkModeSupported(appDarkModeSupported))
            {
                //https://github.com/BlueMystical/Dark-Mode-Forms/
                sysTheme = new SystemTheme(this, true, true)
                {
                    //[Optional] Choose your preferred color mode here:
                    ColorMode = SystemTheme.DisplayMode.DarkMode
                };

                BuildUi();

                if (checkComponentsOnShown) Shown += (s, e) =>
                                                     {
                                                     // Render Buttons of SelectMode since sysTheme is initialized
                                                        btnSelectMode_EventHandler_Click_SelectMode(0);
                                                        StyleButton(btnDownload, sysTheme.OScolors.Accent,
                                                                                 sysTheme.OScolors.TextActive);
                                                        StyleButton(btnUpdateComponents, ControlPaint.Dark(Color.FromArgb(221, 241, 238)),
                                                                                         ControlPaint.Light(Color.FromArgb(17, 105, 98)));
                                                        pgbDownload.ProgressBarColor = Color.FromArgb(203, 255, 190);
                                                        CheckComponentsOnStartup();
                                                     };
            }
            else
        #endif
            {
                BuildUi();

                if (checkComponentsOnShown) Shown += (s, e) => CheckComponentsOnStartup();
            }
        }

        private void OnFormClosing(object sender, FormClosingEventArgs e)
        {
            string runtimeTemp = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, ".runtime-temp");
            if (Directory.Exists(runtimeTemp)) SafeRemoveDirectory(runtimeTemp);

            string[] dirs = Directory.GetDirectories(AppDomain.CurrentDomain.BaseDirectory,
                                                     ".component-cache-*", SearchOption.TopDirectoryOnly);
            foreach (string dir in dirs)
            {
                try
                {
                    SafeRemoveDirectory(dir);
                }
                catch (Exception ex)
                {
                    MBOX_W("刪除失敗: " + dir + " => " + ex.Message);
                }
            }

            Environment.Exit(0);
        }

        private static void SafeRemoveDirectory(string path)
        {
            // 去除文檔只讀、隱藏等屬性，避免刪除失敗
            foreach (string file in Directory.GetFiles(path, "*", SearchOption.AllDirectories))
                File.SetAttributes(file, FileAttributes.Normal);

            // 去除資料夾只讀、隱藏等屬性，避免刪除失敗
            foreach (string sub in Directory.GetDirectories(path, "*", SearchOption.AllDirectories))
                File.SetAttributes(sub, FileAttributes.Normal);

            File.SetAttributes(path, FileAttributes.Normal);

            Directory.Delete(path, true);
        }

        private void BuildUi()
        {
            var root                                        = new TableLayoutPanel();
            root.Dock                                       = DockStyle.Fill;
            root.Padding                                    = new Padding(28, 20, 28, 20);
            root.BackColor                                  = Color.White;
            root.ColumnCount                                = 1;
            root.RowCount                                   = 16;
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 55));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 27));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 27));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 82));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 29));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 43));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 27));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 29));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 43));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 52));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 27));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 31));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 29));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            Controls.Add(root);

            var title                                       = new Label();
            title.Dock                                      = DockStyle.Fill;
            title.Font                                      = new Font("Microsoft YaHei UI", 20F, FontStyle.Bold);
            title.ForeColor                                 = Color.FromArgb(27, 43, 67);
            title.Text                                      = "影片/音訊/字幕下載";
            root.Controls.Add(title, 0, 0);

            var subtitle                                    = MakeLabel("複製分享文案或影片網址，選擇格式，然後點擊開始下載。");
            subtitle.ForeColor                              = Color.FromArgb(101, 116, 139);
            root.Controls.Add(subtitle, 0, 1);
            root.Controls.Add(MakeLabel("分享文字或影片網址（貼上新內容會自動取代舊內容）"), 0, 2);

            txtUrl.BackColor                                = Color.FromArgb(250, 252, 255);
            txtUrl.BorderStyle                              = BorderStyle.FixedSingle;
            txtUrl.Dock                                     = DockStyle.Fill;
            txtUrl.Font                                     = new Font("Microsoft YaHei UI", 10.5F);
            txtUrl.Multiline                                = true;
            txtUrl.ScrollBars                               = ScrollBars.Vertical;
            txtUrl.TextChanged                             += (s, e) => txtUrl_EventHandler_TextChanged_UpdatePreview();
            root.Controls.Add(txtUrl, 0, 3);

            lblUrlPreview.AutoEllipsis                      = true;
            lblUrlPreview.Dock                              = DockStyle.Fill;
            lblUrlPreview.ForeColor                         = Color.FromArgb(29, 111, 131);
            lblUrlPreview.TextAlign                         = ContentAlignment.MiddleLeft;
            root.Controls.Add(lblUrlPreview, 0, 4);

            var optionRow                                   = new FlowLayoutPanel();
            optionRow.Dock                                  = DockStyle.Fill;
            optionRow.FlowDirection                         = FlowDirection.LeftToRight;
            optionRow.WrapContents                          = false;
            var downloadTypeLabel                           = MakeLabel("下載類型");
            downloadTypeLabel.Dock                          = DockStyle.None;
            downloadTypeLabel.Margin                        = new Padding(0, 0, 0, 0);
            downloadTypeLabel.Size                          = new Size(98, 40);
            optionRow.Controls.Add(downloadTypeLabel);
            for (int i = 0; i < 3; i++)
            {
                int index = i;
                btnSelectMode[i].Click                     += (s, e) => btnSelectMode_EventHandler_Click_SelectMode(index);
                btnSelectMode[i].Cursor                     = Cursors.Hand;
                btnSelectMode[i].Dock                       = DockStyle.None;
                btnSelectMode[i].Font                       = new Font("Microsoft YaHei UI", 10F, FontStyle.Bold);
                btnSelectMode[i].FlatStyle                  = FlatStyle.Flat;
                btnSelectMode[i].FlatAppearance.BorderSize  = 1;
                btnSelectMode[i].Margin                     = new Padding(0, 2, 5, 0);
                btnSelectMode[i].Size                       = new Size(112, 36);
                btnSelectMode[i].Text                       = new[] { "影片 MP4", "音訊 MP3", "字幕 SRT" }[i];
                btnSelectMode[i].TextAlign                  = ContentAlignment.MiddleCenter;
                btnSelectMode[i].UseVisualStyleBackColor    = false;
                optionRow.Controls.Add(btnSelectMode[i]);
            }
            var languageLabel                               = MakeLabel("字幕語言");
            languageLabel.Dock                              = DockStyle.None;
            languageLabel.Margin                            = new Padding(9, 0, 0, 0);
            languageLabel.Size                              = new Size(77, 40);
            optionRow.Controls.Add(languageLabel);

            chkPlaylist.AutoSize                            = true;
            chkPlaylist.Text                                = "下載播放列表";
            chkPlaylist.Margin                              = new Padding(20, 7, 0, 7);

            cmbSubtitleLanguage.Dock                        = DockStyle.None;
            cmbSubtitleLanguage.DropDownStyle               = ComboBoxStyle.DropDownList;
            cmbSubtitleLanguage.FlatStyle                   = FlatStyle.Standard;
            cmbSubtitleLanguage.Items.AddRange(new object[] { "簡體中文", "正體中文", "英文" });
            cmbSubtitleLanguage.Margin                      = new Padding(0, 5, 0, 5);
            cmbSubtitleLanguage.SelectedIndex               = 1;
            cmbSubtitleLanguage.Width                       = 85;
            optionRow.Controls.Add(cmbSubtitleLanguage);
            optionRow.Controls.Add(chkPlaylist);
            root.Controls.Add(optionRow, 0, 5);

            var resolutionRow                               = new FlowLayoutPanel();
            resolutionRow.Dock                              = DockStyle.Fill;
            resolutionRow.WrapContents                      = false;
            var resolutionLabel                             = MakeLabel("影片目標解析度");
            resolutionLabel.Dock                            = DockStyle.None;
            resolutionLabel.Size                            = new Size(143, 38);
            resolutionRow.Controls.Add(resolutionLabel);
            cmbVideoResolution.DropDownStyle                = ComboBoxStyle.DropDownList;
            cmbVideoResolution.FlatStyle                    = FlatStyle.Standard;
            cmbVideoResolution.Items.AddRange(new object[] {"自動（原有選擇）",
                                                            " 360p 優先",
                                                            " 480p 優先",
                                                            " 720p 優先",
                                                            "1080p 優先",
                                                            "1440p 優先",
                                                            "2160p 優先"});
            cmbVideoResolution.Margin                       = new Padding(0, 5, 12, 0);
            cmbVideoResolution.SelectedIndex                = 0;
            cmbVideoResolution.Width                        = 190;
            resolutionRow.Controls.Add(cmbVideoResolution);
            var resolutionHint                              = MakeLabel("按片源實際畵質選擇，不會放大畵面");
            resolutionHint.Dock                             = DockStyle.None;
            resolutionHint.ForeColor                        = Color.FromArgb(101, 116, 139);
            resolutionHint.Size                             = new Size(310, 38);
            resolutionRow.Controls.Add(resolutionHint);
            root.Controls.Add(resolutionRow, 0, 6);
            ttpTips.SetToolTip(cmbVideoResolution, "優先選不高於目標的最佳畵質；如果片源只提供更高畵質，會選它提供的最低畵質。直屏影片也按較短邊判斷。");
            btnSelectMode_EventHandler_Click_SelectMode(0);
            root.Controls.Add(MakeLabel("保存根目録（自動按類型分類）"), 0, 7);

            var folderRow                                   = new TableLayoutPanel();
            folderRow.Dock                                  = DockStyle.Fill;
            folderRow.ColumnCount                           = 2;
            folderRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent , 150));
            folderRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,  40));
            txtSavePath.BackColor                           = Color.FromArgb(250, 252, 255);
            txtSavePath.BorderStyle                         = BorderStyle.FixedSingle;
            txtSavePath.Dock                                = DockStyle.Fill;
            txtSavePath.Font                                = new Font("Microsoft YaHei UI", 10.5F);
            txtSavePath.Text                                = Path.Combine(GetDownloadsPath() ?? Environment.GetFolderPath(Environment.SpecialFolder.Desktop), "yt-dlp");
            txtSavePath.TextChanged                        += (s, e) => txtSavePath_EventHandler_TextChanged_UpdateFolderPreview();
            folderRow.Controls.Add(txtSavePath, 0, 0);
            btnBrowse.Dock                                  = DockStyle.Fill;
            btnBrowse.Text                                  = "···";
          //btnBrowse.TextAlign                             = ContentAlignment.MiddleCenter;
            StyleButton(btnBrowse, Color.FromArgb(231, 237, 245), Color.FromArgb(36, 53, 77));
            btnBrowse.Click                                += btnBrowse_EventHandler_Click;
            folderRow.Controls.Add(btnBrowse, 1, 0);
            root.Controls.Add(folderRow, 0, 8);
            lblSavePreview.AutoEllipsis                     = true;
            lblSavePreview.Dock                             = DockStyle.Fill;
            lblSavePreview.ForeColor                        = Color.FromArgb(88, 101, 119);
            lblSavePreview.TextAlign                        = ContentAlignment.MiddleLeft;
            root.Controls.Add(lblSavePreview, 0, 9);

            var checkRow                                    = new FlowLayoutPanel();
            checkRow.Dock                                   = DockStyle.Fill;
            checkRow.FlowDirection                          = FlowDirection.LeftToRight;

            chkAria2c.AutoSize                              = true;
            chkAria2c.Dock                                  = DockStyle.Fill;
            chkAria2c.Text                                  = "使用aria2c下載：";
            chkAria2c.Margin                                = new Padding(20, 7, 0, 7);
            chkAria2c.CheckedChanged                       += (s, e) => chkAria2c_EventHandler_CheckedChanged();

            chkCookie.AutoSize                              = true;
            chkCookie.Margin                                = new Padding(0, 7, 0, 7);
          //chkCookie.Text                                  = "讀取 Firefox Cookies（需要驗證時）";
            chkCookie.Text                                  = "讀取 Cookies（需要驗證時）：";
            chkCookie.CheckedChanged                       += (s, e) => chkCookie_EventHandler_CheckedChanged();

            cmbBrowser.Dock                                 = DockStyle.Fill;
            cmbBrowser.DropDownStyle                        = ComboBoxStyle.DropDownList;
            cmbBrowser.FlatStyle                            = FlatStyle.Standard;
            cmbBrowser.Items.AddRange(new object[] { "Brave", "Chrome", "Edge", "Firefox" });
            cmbBrowser.Margin                               = new Padding(0, 5, 20, 5);
            cmbBrowser.SelectedIndex                        = 3;
            cmbBrowser.Width                                = 80;

            cmbMaxConnections.Dock                          = DockStyle.Fill;
            cmbMaxConnections.DropDownStyle                 = ComboBoxStyle.DropDownList;
            cmbMaxConnections.FlatStyle                     = FlatStyle.Standard;
            cmbMaxConnections.Items.AddRange(new object[] { " 1", " 2", " 3", " 4", " 5", " 6", " 7", " 8",
                                                            " 9", "10", "11", "12", "13", "14", "15", "16" });
            cmbMaxConnections.Margin                        = new Padding(0, 5, 0, 5);
            cmbMaxConnections.SelectedIndex                 = 15;
            cmbMaxConnections.Width                         = 40;

            cmbSplitChunkSize.Dock                          = DockStyle.Fill;
            cmbSplitChunkSize.DropDownStyle                 = ComboBoxStyle.DropDownList;
            cmbSplitChunkSize.FlatStyle                     = FlatStyle.Standard;
            cmbSplitChunkSize.Items.AddRange(new object[] { "   1M", "   2M", "   4M", "   8M", "  16M", "  32M",
                                                            "  64M", " 128M", " 256M", " 512M", "1024M" });
            cmbSplitChunkSize.Margin                        = new Padding(0, 5, 12, 5);
            cmbSplitChunkSize.SelectedIndex                 = 0;
            cmbSplitChunkSize.Width                         = 70;

            var maxConnectionsLabel                         = MakeLabel("最大連接數");
            maxConnectionsLabel.AutoEllipsis                = true;
            maxConnectionsLabel.Dock                        = DockStyle.Fill;
            maxConnectionsLabel.Margin                      = new Padding(0, 5, 4, 5);
            maxConnectionsLabel.Size                        = new Size(80, 38);

            var chunkSizeLabel                              = MakeLabel("/ 分塊字節");
            chunkSizeLabel.AutoEllipsis                     = true;
            chunkSizeLabel.Dock                             = DockStyle.Fill;
            chunkSizeLabel.Margin                           = new Padding(0, 5, 0, 5);
            chunkSizeLabel.Size                             = new Size(75, 38);

          //checkRow.Controls.Add(chkPlaylist);
            checkRow.Controls.Add(chkCookie);
            checkRow.Controls.Add(cmbBrowser);
            checkRow.Controls.Add(chkAria2c);
            checkRow.Controls.Add(maxConnectionsLabel);
            checkRow.Controls.Add(cmbMaxConnections);
            checkRow.Controls.Add(chunkSizeLabel);
            checkRow.Controls.Add(cmbSplitChunkSize);
            chkAria2c_EventHandler_CheckedChanged();
            chkCookie_EventHandler_CheckedChanged();
            root.Controls.Add(checkRow, 0, 10);
            ttpTips.SetToolTip(chkCookie, "先用 " + cmbBrowser.Text + " 打開影片目標網址並刷新頁面，再勾選。Cookies 可能包含登録狀態。");

            var buttonRow                                   = new FlowLayoutPanel();
            buttonRow.Dock                                  = DockStyle.Fill;
            buttonRow.Controls.Add(btnDownload);
            buttonRow.Controls.Add(btnCancel);
            buttonRow.Controls.Add(btnOpenDownloadFolder);
            buttonRow.Controls.Add(btnUpdateComponents);
            btnDownload.Text                                = "開始下載";
            btnCancel.TextAlign                             = ContentAlignment.MiddleCenter;
            btnDownload.Width                               = 145;
            StyleButton(btnDownload, Color.FromArgb(32, 103, 201), Color.White);
            btnDownload.Click                              += btnDownload_EventHandler_Click;
            btnCancel.Text                                  = "取消";
            btnCancel.TextAlign                             = ContentAlignment.MiddleCenter;
            btnCancel.Width                                 = 92;
            StyleButton(btnCancel, Color.FromArgb(231, 237, 245), Color.FromArgb(36, 53, 77));
            btnCancel.Click                                += btnCancel_EventHandler_Click;
            btnCancel.Enabled                               = false;
            btnOpenDownloadFolder.Text                      = "打開保存目録";
            btnOpenDownloadFolder.TextAlign                 = ContentAlignment.MiddleCenter;
            btnOpenDownloadFolder.Width                     = 140;
            StyleButton(btnOpenDownloadFolder, Color.FromArgb(231, 237, 245), Color.FromArgb(36, 53, 77));
            btnOpenDownloadFolder.Click                    += btnOpenDownloadFolder_EventHandler_Click;
            btnUpdateComponents.Text                        = "檢查運行組件";
            btnUpdateComponents.TextAlign                   = ContentAlignment.MiddleCenter;
            btnUpdateComponents.Width                       = 155;
            StyleButton(btnUpdateComponents, Color.FromArgb(221, 241, 238), Color.FromArgb(17, 105, 98));
            btnUpdateComponents.Click                      += btnUpdateComponents_EventHandler_Click;
            ttpTips.SetToolTip(btnUpdateComponents, "檢查四箇運行組件；缺少時從官方 GitHub 下載並校驗，完整時可更新 yt-dlp。");
            root.Controls.Add(buttonRow, 0, 11);

            pgbDownload.Dock                                = DockStyle.Fill;
            pgbDownload.Minimum                             = 0;
            pgbDownload.Maximum                             = 100;
            root.Controls.Add(pgbDownload, 0, 12);

            lblStatus.AutoEllipsis                          = true;
            lblStatus.Dock                                  = DockStyle.Fill;
            lblStatus.ForeColor                             = Color.FromArgb(70, 82, 96);
            lblStatus.Text                                  = "就緒";
            root.Controls.Add(lblStatus, 0, 13);
            root.Controls.Add(MakeLabel("運行日誌（不顯示 Cookies 内容）"), 0, 14);

            txtLog.BackColor                                = Color.FromArgb(250, 252, 255);
            txtLog.BorderStyle                              = BorderStyle.FixedSingle;
            txtLog.Dock                                     = DockStyle.Fill;
            txtLog.Font                                     = new Font("Consolas", 9F);
            txtLog.Multiline                                = true;
            txtLog.ReadOnly                                 = true;
            txtLog.ScrollBars                               = ScrollBars.Vertical;
            root.Controls.Add(txtLog, 0, 15);
            txtUrl_EventHandler_TextChanged_UpdatePreview();
            txtSavePath_EventHandler_TextChanged_UpdateFolderPreview();
        }

        private static void StyleButton(Button btn, Color background, Color foreground)
        {
            btn.BackColor                   = background;
            btn.Cursor                      = Cursors.Hand;
            btn.FlatStyle                   = FlatStyle.Flat;
            btn.FlatAppearance.BorderSize   = 0;
            btn.ForeColor                   = foreground;
            btn.Height                      = 38;
            btn.Margin                      = new Padding(0, 4, 10, 0);
        }

        private Label MakeLabel(string value)
        {
            var label                       = new Label();
            label.Dock                      = DockStyle.Fill;
            label.ForeColor                 = Color.FromArgb(76, 92, 112);
            label.Text                      = value;
            label.TextAlign                 = ContentAlignment.MiddleLeft;

            return label;
        }

        private Icon GetWinFormsIconFromResource()
        {
            Assembly asm   = Assembly.GetExecutingAssembly();
        #if DEBUG
            string[] names = asm.GetManifestResourceNames();
            string   text  = string.Empty;
            foreach(var name in names) text += name + "\r\n";
            MBOX_I(text);
        #endif
            using (var stream = asm.GetManifestResourceStream("yt-dlp.ico"))
            {
                if (null == stream)                 return SystemIcons.Application;
                using (var icon = new Icon(stream)) return (Icon) icon.Clone();
            }
        }

        private static string ExtractPreferredUrl(string input)
        {
            if (String.IsNullOrWhiteSpace(input)) return null;

            MatchCollection matches = urlPattern.Matches(input);
            if (0 == matches.Count) return null;
            Match match             = matches[matches.Count - 1];
            var res                 = match.Value.TrimEnd('.', ',', ';', '!', '。', '，', '；', '！', '？', '、');
            Match m                 = BilibiliUrlRegex.Match(res);
            return (m.Success) ? "https://www.bilibili.com/video/" + m.Groups["bv"].Value + "/" : res;
        }

        private static string ModeSubfolder(int mode)
        {
            return (1 == mode) ? "mp3" : ((2 == mode) ? "subtitles" :  "mp4");
        }

        private string SelectedSubtitleLanguage()
        {
            return (1 == cmbSubtitleLanguage.SelectedIndex)
                   ? "^zh-Hant$"
                   : ((2 == cmbSubtitleLanguage.SelectedIndex) ? "^en$" :  "^zh-Hans$");
        }

        private int SelectedPreferredResolution()
        {
            switch (cmbVideoResolution.SelectedIndex)
            {
                case 1 : return  360;
                case 2 : return  480;
                case 3 : return  720;
                case 4 : return 1080;
                case 5 : return 1440;
                case 6 : return 2160;
                default: return    0;
            }
        }

        private static SubtitleSnapshot CaptureSubtitles(string folder)
        {
            var result = new SubtitleSnapshot();
            foreach (var path in Directory.GetFiles(folder, "*.vtt", SearchOption.TopDirectoryOnly)) result.Vtt.Add(path);
            foreach (var path in Directory.GetFiles(folder, "*.srt", SearchOption.TopDirectoryOnly)) result.Srt.Add(path);
            return result;
        }

        private string BuildArguments(string url, string folder, string appDir)
        {
            var args = new StringBuilder();

            args.Append("--ignore-config --newline --no-overwrites --no-post-overwrites ");
            args.Append(chkPlaylist.Checked ? "--yes-playlist ":"--no-playlist ");

            if (chkAria2c.Checked &&
                cmbMaxConnections.SelectedIndex < cmbMaxConnections.Items.Count &&
                cmbSplitChunkSize.SelectedIndex < cmbSplitChunkSize.Items.Count)
            {
                string conns = cmbMaxConnections.Items[cmbMaxConnections.SelectedIndex].ToString();
                string chunk = cmbSplitChunkSize.Items[cmbSplitChunkSize.SelectedIndex].ToString();
              // https://aria2.github.io/manual/en/html/aria2c.html#options
                args.Append("--downloader aria2c --downloader-args ")
                    .Append(Quote("aria2c:-x "+ conns + " -k " + chunk)).Append(' ');
            }
            else
            {
                args.Append("--concurrent-fragment 32 ");
            }

            args.Append("--ffmpeg-location ").Append(Quote(appDir)).Append(" -P ").Append(Quote(folder)).Append(' ');

            if (chkCookie.Checked) args.Append("--cookies-from-browser ").Append(cmbBrowser.Text.ToLower()).Append(' ');

            switch (selectedMode)
            {
                case 0:
                {
                    int preferredResolution = SelectedPreferredResolution();
                    if (preferredResolution > 0)
                    {
                        string resolution = preferredResolution.ToString(CultureInfo.InvariantCulture);

                        args.Append("-t mp4 -S ").Append(Quote("res:" + resolution))
                            .Append("-o ").Append(Quote("%(uploader)s_%(title)s [%(id)s] [%(resolution)s].%(ext)s"))
                            .Append(' ').Append(Quote(url));
                    }
                    // DEFAULT OUTPUT TEMPLATE: %(title)s [%(id)s].%(ext)s
                    else args.Append("-t mp4 -o ").Append(Quote("%(uploader)s_%(title)s_%(resolution)s.%(ext)s"))
                             .Append(' ').Append(Quote(url));

                    break;
                }
                case 1: { args.Append("-t mp3 ").Append(Quote(url)); break; }
                default:
                {
                    args.Append("--write-subs --write-auto-subs --sub-langs ")
                        .Append(Quote(SelectedSubtitleLanguage()))
                        .Append(" --convert-subs srt --skip-download ")
                        .Append(Quote(url));
                    break;
                }
            }

            return args.ToString();
        }

        private static bool IsDouyinUrl(string url)
        {
            Uri uri;
            if (!Uri.TryCreate(url, UriKind.Absolute, out uri)) return false;
            string host = uri.DnsSafeHost;
            return host.Equals("douyin.com", StringComparison.OrdinalIgnoreCase) ||
                   host.EndsWith(".douyin.com", StringComparison.OrdinalIgnoreCase);
        }
    #if __DARK_THEME_SUPPORTED__
        private bool IsDarkModeSupported(bool appDarkModeSupported = true)
        {
            return (appDarkModeSupported && (SystemTheme.GetWindowsColorMode() <= 0));
        }
    #endif
        private static string Quote(string value)
        {
            var result = new StringBuilder("\"");
            int slashCount = 0;
            foreach (char ch in value)
            {
                if (ch == '\\') { slashCount++; continue; }
                if (ch == '"')
                {
                    result.Append('\\', slashCount * 2 + 1);
                    result.Append('"');
                    slashCount = 0;
                    continue;
                }
                result.Append('\\', slashCount);
                slashCount = 0;
                result.Append(ch);
            }
            result.Append('\\', slashCount * 2);
            result.Append('"');
            return result.ToString();
        }

        private static void ConfigureProcessEnvironment(ProcessStartInfo info, string appDir)
        {
            string runtimeTemp = Path.Combine(appDir, ".runtime-temp");
            Directory.CreateDirectory(runtimeTemp);
            info.EnvironmentVariables["PATH"] = appDir + ";" + info.EnvironmentVariables["PATH"];
            info.EnvironmentVariables["TEMP"] = runtimeTemp;
            info.EnvironmentVariables["TMP" ] = runtimeTemp;
        }

        private void RunDownload(string ytDlp, string args, string appDir, string folder, bool subtitleMode,
                                 SubtitleSnapshot subtitleBefore, bool usedCookies)
        {
            try
            {
                var info                    = new ProcessStartInfo(ytDlp, args);
                info.WorkingDirectory       = appDir;
                info.UseShellExecute        = false;
                info.CreateNoWindow         = true;
                info.RedirectStandardOutput = true;
                info.RedirectStandardError  = true;
                // The Windows yt-dlp executable uses the active ANSI code page for redirected pipes.
                // On Chinese Windows this is GBK, not UTF-8.
                info.StandardOutputEncoding = Encoding.Default;
                info.StandardErrorEncoding  = Encoding.Default;
                ConfigureProcessEnvironment(info, appDir);

                using (var process = new Process())
                {
                    process.StartInfo           = info;
                    process.OutputDataReceived += (s, e) => HandleLine(e.Data);
                    process.ErrorDataReceived  += (s, e) => HandleLine(e.Data);
                    if (cancelling) throw new OperationCanceledException("已取消。");
                    if (!process.Start()) throw new InvalidOperationException("yt-dlp 無法啓動。");
                    currentProcess              = process;
                    if (cancelling) KillProcessTree(process);
                    process.BeginOutputReadLine();
                    process.BeginErrorReadLine();
                    process.WaitForExit();
                    int code                    = process.ExitCode;
                    currentProcess              = null;
                    int converted               = 0;
                    int conversionFailed        = 0;
                    if (subtitleMode && !cancelling)
                    {
                        PostUi(() => lblStatus.Text = "正在檢查與轉換字幕…");
                        try { ConvertNewVttFiles(folder, subtitleBefore, Path.Combine(appDir, "ffmpeg.exe"), out converted, out conversionFailed); }
                        catch (Exception ex)
                        {
                            conversionFailed++;
                            HandleLine("字幕轉換檢查失敗：" + ex.Message);
                        }
                    }
                    int convertedCount          = converted;
                    int failedCount             = conversionFailed;
                    PostUi(() =>
                    {
                        SetBusy(false);
                        if (cancelling) lblStatus.Text = "已取消；可能留下未完成的 .part 文件。";
                        else if (code == 0 && subtitleMode && noSubtitles && convertedCount == 0)
                            lblStatus.Text = "命令已完成，但影片沒有所選語言的字幕。";
                        else if (code != 0 && convertedCount > 0)
                            lblStatus.Text = "部分字幕請求失敗，但已生成 " + convertedCount + " 箇 SRT；請查看運行記録。";
                        else if (code == 0 && failedCount > 0)
                            lblStatus.Text = "下載完成，但有 " + failedCount + " 箇 VTT 未能转换为 SRT；請查看運行記録。";
                        else if (code == 0)
                        {
                            pgbDownload.Value = 100;
                            lblStatus.Text = subtitleMode && convertedCount > 0
                                ? "完成！已生成 " + convertedCount + " 箇 SRT 字幕。"
                                : "完成！可點擊「打開保存目録」。";
                        }
                        else
                        {
                            lblStatus.Text = lastErrorMessage ?? "下載失敗；請查看下方運行記録。";
                            if (douyinCookieError)
                                AppendLog(usedCookies
                                    ? "[ WARN ] 提示：已經使用 " + cmbBrowser.Text + " Cookies 但抖音仍返回空數據。这可能是站點接口限制；請確認 " + cmbBrowser.Text + " 中能播放該影片，並關注 yt-dlp 抖音站點問題。"
                                    : "[ WARN ] 提示：先在 " + cmbBrowser.Text + " 中打開並刷新該抖音影片，再勾選「讀取 Cookies」重試。此方法也不保證站點接口一定可用。");
                        }
                        chkCookie.Checked = false;
                    });
                }
            }
            catch (OperationCanceledException)
            {
                PostUi(() => { SetBusy(false); lblStatus.Text = "已取消。"; chkCookie.Checked = false; });
            }
            catch (Exception ex)
            {
                PostUi(() => { SetBusy(false); lblStatus.Text = "啓動失敗：" + ex.Message; AppendLog("[ EXCP ] " + ex.ToString()); chkCookie.Checked = false; });
            }
            finally { currentProcess = null; }
        }

        private void ConvertNewVttFiles(string folder, SubtitleSnapshot before, string ffmpeg, out int converted, out int failed)
        {
            converted = 0;
            failed    = 0;
            foreach (string vtt in Directory.GetFiles(folder, "*.vtt", SearchOption.TopDirectoryOnly))
            {
                if (cancelling) break;
                bool newVtt = !before.Vtt.Contains(vtt);
                string srt  = Path.ChangeExtension(vtt, ".srt");
                if (File.Exists(srt))
                {
                    if (newVtt && !before.Srt.Contains(srt) && new FileInfo(srt).Length > 0)
                    {
                        File.Delete(vtt);
                        converted++;
                        HandleLine("字幕：SRT 已生成，淸理本次下載的 VTT：" + Path.GetFileName(vtt));
                    }
                    else if (newVtt)
                    {
                        failed++;
                        HandleLine("字幕：已有同名 SRT，未覆盖，也保留本次 VTT：" + Path.GetFileName(vtt));
                    }
                    continue;
                }

                var info                    = new ProcessStartInfo(ffmpeg, "-hide_banner -loglevel error -nostdin -n -i " + Quote(vtt) + " -f srt " + Quote(srt));
                info.WorkingDirectory       = folder;
                info.UseShellExecute        = false;
                info.CreateNoWindow         = true;
                info.RedirectStandardOutput = true;
                info.RedirectStandardError  = true;
                info.StandardOutputEncoding = Encoding.Default;
                info.StandardErrorEncoding  = Encoding.Default;
                using (var process = new Process())
                {
                    process.StartInfo           = info;
                    process.OutputDataReceived += (s, e) => HandleLine(e.Data);
                    process.ErrorDataReceived  += (s, e) => HandleLine(e.Data);
                    if (!process.Start()) { failed++; continue; }
                    currentProcess              = process;
                    process.BeginOutputReadLine();
                    process.BeginErrorReadLine();
                    process.WaitForExit();
                    currentProcess              = null;
                    if (cancelling) break;
                    if (process.ExitCode == 0 && File.Exists(srt) && new FileInfo(srt).Length > 0)
                    {
                        if (newVtt) File.Delete(vtt);
                        converted++;
                        HandleLine("字幕：已转换为 SRT：" + Path.GetFileName(srt) + (newVtt ? "" : "（原有 VTT 已保留）"));
                    }
                    else
                    {
                        if (File.Exists(srt) && new FileInfo(srt).Length == 0) File.Delete(srt);
                        failed++;
                        HandleLine("字幕：VTT 转 SRT 失敗，原 VTT 已保留：" + Path.GetFileName(vtt));
                    }
                }
            }
        }

        private void HandleLine(string line)
        {
            if (String.IsNullOrEmpty(line) || string.IsNullOrWhiteSpace(line)) return;
            PostUi(() =>
            {
                if (line.IndexOf("no subtitles", StringComparison.OrdinalIgnoreCase) >= 0) noSubtitles = true;

                DownloadProgressInfo progress = null;
                if (chkAria2c.Checked ? DownloadProgressParser.TryParseAria2c(line, out progress)
                                      : DownloadProgressParser.TryParseYtDlp (line, out progress))
                {
                  //AppendLog(line);
                    pgbDownload.Value = Math.Max(0, Math.Min(100, (int)Math.Round(progress.Percent)));
                    lblStatus.Text = "[ 下載中 ] " + progress.Percent.ToString("F1", CultureInfo.InvariantCulture).PadLeft(5, ' ') +
                                     "%，" + progress.SpeedValue.ToString().PadLeft(8, ' ') + progress.SpeedUnit + "（已下載："
                                     + progress.DownloadedSize + "，文件大小："  + progress.TotalSize + "），剩餘時間："  + progress.ETA;
                }
                else
                {
                    AppendLog("[ INFO ] " + line);

                    if (line.IndexOf("[Merger]"      , StringComparison.OrdinalIgnoreCase) >= 0 ||
                         line.IndexOf("[ExtractAudio]", StringComparison.OrdinalIgnoreCase) >= 0)
                        lblStatus.Text = "[ 下載完成 ] 正在處理文件…";
                    else if (line.StartsWith("ERROR:", StringComparison.OrdinalIgnoreCase))
                        lblStatus.Text = lastErrorMessage = FriendlyError(line);
                }

            });
        }

        private string FriendlyError(string line)
        {
            if (isDouyinDownload && line.IndexOf("Fresh cookies", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                douyinCookieError = true;
                return chkCookie.Checked
                    ? "抖音仍未返回影片數據；即使有新鮮 Cookies，站點接口也可能限制提取。"
                    : "抖音要求新鮮 Cookies；請先在 " + cmbBrowser.Text + " 打開影片，再勾選讀取。";
            }
            if (line.IndexOf("not a bot", StringComparison.OrdinalIgnoreCase) >= 0) return "YouTube 要求登録確認：可勾選讀取 " + cmbBrowser.Text + " Cookies。\r\n若選用Brave，請先關閉瀏覽器再重試。";
            if (line.IndexOf("HTTP Error 429", StringComparison.OrdinalIgnoreCase) >= 0) return "字幕請求被限流（429）；請稍後重試，避免短時間連續下載。";
            if (line.IndexOf("DPAPI", StringComparison.OrdinalIgnoreCase) >= 0) return "Chrome Cookies 解密失敗；請使用 Firefox。";
            if (line.IndexOf("private video", StringComparison.OrdinalIgnoreCase) >= 0) return "此影片需要訪問權限；可勾選 「讀取 Cookies」。";
            if (line.IndexOf("Could not copy" + cmbBrowser.Text + " cookie database", StringComparison.OrdinalIgnoreCase) >= 0) return "無法讀取 " + cmbBrowser.Text + " 登録状态；請完全關閉 " + cmbBrowser.Text + " 後重試。";
            return "下載遇到錯誤；請查看運行記録。";
        }

        private void AppendLog(string line)
        {
            if (txtLog.IsDisposed) return;
            txtLog.AppendText(line + Environment.NewLine);
            if (txtLog.TextLength > 90000) txtLog.Text = txtLog.Text.Substring(txtLog.TextLength - 60000);
        }

        private void PostUi(Action action)
        {
            try
            {
                ui.Post(_ =>
                {
                    if (IsDisposed || Disposing || txtLog.IsDisposed) return;
                    action();
                }, null);
            }
            catch (ObjectDisposedException) { }
            catch (InvalidAsynchronousStateException) { }
        }

        private void SetBusy(bool busy)
        {
            SetBusy(busy, true);
        }

        private void SetBusy(bool busy, bool allowCancel)
        {
            foreach (Button btn in btnSelectMode)
            {
                btn.Enabled             = !busy;
            }
            btnDownload.Enabled         = !busy;
            btnCancel.Enabled           =  busy && allowCancel;
            btnUpdateComponents.Enabled = !busy;
            btnBrowse.Enabled           = !busy;

            chkAria2c.Enabled           = !busy;
            chkCookie.Enabled          = !busy;
            chkPlaylist.Enabled         = !busy;

            cmbMaxConnections.Enabled   = !busy && chkAria2c.Checked;
            cmbSplitChunkSize.Enabled   = !busy && chkAria2c.Checked;
            cmbSubtitleLanguage.Enabled = !busy && selectedMode == 2;
            cmbVideoResolution.Enabled  = !busy && selectedMode == 0;

            txtSavePath.Enabled         = !busy;
            txtUrl.Enabled              = !busy;
        }

        private void CheckComponentsOnStartup()
        {
            string[] missing    = ComponentInstaller.MissingComponents(AppDomain.CurrentDomain.BaseDirectory, true);
            if (0 == missing.Length)
            {
                chkAria2c.Checked = true;
                chkAria2c.Enabled = true;
                lblStatus.Text    = "運行組件完整";

                StartBackgroundThread( new Thread(() => ExecuteCommand("deno"  , "upgrade")) );
                StartBackgroundThread( new Thread(() => ExecuteCommand("yt-dlp", "-U"     )) );

                return;
            }

            lblStatus.Text        = "首次使用需要安裝 " + missing.Length + " 箇運行組件。";
            if (DialogResult.Yes == MBOX_I("這是輕量公開版。首次使用需要從各項目的官方伺服器下載運行組件。\n\n缺少：\n" +
                                         String.Join("\n", missing) + "\n\n完整下載约 250 MB。" +
                                         "程式會自動重試可信備用綫路，並使用官方 SHA-256 校驗文件。現在安裝吗？",
                                         "首次運行設置")) StartComponentInstall();
            else
            {
                chkAria2c.Checked = false;
                chkAria2c.Enabled = false;
                lblStatus.Text    = "尚未安裝完整組件；可點击「檢查運行組件」繼續。";
            }
        }

        private void StartComponentInstall()
        {
            string appDir       = AppDomain.CurrentDomain.BaseDirectory;
            string[] missing    = ComponentInstaller.MissingComponents(appDir, true);
            if (0 == missing.Length)
            {
                chkAria2c.Checked = true;
                chkAria2c.Enabled = true;
                lblStatus.Text    = "運行組件完整。";
                return;
            }

            txtLog.Clear();
            pgbDownload.Value   = 0;
            cancelling          = false;
            AppendLog("[ INFO ] 將安裝：" + String.Join("、", missing));
            AppendLog("[ INFO ] 只使用項目官方或官方上游綫路；每箇文件安裝前都會校核官方 SHA-256。");
            lblStatus.Text      = "正在准備安裝運行組件…";
            SetBusy(true, false);

            StartBackgroundThread(new Thread(() => RunComponentInstall(appDir)));
        }

        private void RunComponentInstall(string appDir)
        {
            try
            {
                ComponentInstaller.InstallMissing(appDir,
                                                  (value, message) => PostUi(() =>
                                                  {
                                                      pgbDownload.Value = Math.Max(0, Math.Min(100, value));
                                                      lblStatus.Text    = message;
                                                  }),
                                                  message => PostUi(() => AppendLog("[ INFO ] " + message)));
                string[] remaining = ComponentInstaller.MissingComponents(appDir, true);
                PostUi(() =>
                {
                    SetBusy(false);
                    if (remaining.Length == 0)
                    {
                        chkAria2c.Checked = true;
                        chkAria2c.Enabled = true;
                        pgbDownload.Value = 100;
                        lblStatus.Text    = "運行組件安裝完成，可以開始下載。";
                        AppendLog("[ INFO ] 組件安裝完成：aria2c、deno、yt-dlp、ffmpeg、ffprobe均已就緒。");
                    }
                    else
                    {
                        chkAria2c.Checked = false;
                        chkAria2c.Enabled = false;
                        lblStatus.Text = "仍缺少組件：" + String.Join("、", remaining);
                    }
                });
            }
            catch (Exception ex)
            {
                PostUi(() =>
                {
                    chkAria2c.Checked = false;
                    chkAria2c.Enabled = false;
                    lblStatus.Text    = "組件安裝失敗；已保留成功安裝的組件，請查看運行記録後重試。";
                    SetBusy(false);
                    AppendLog("[ ERRO ] 安裝失敗：" + ComponentInstaller.FriendlyNetworkMessage(ex));
                });
            }
        }

        private void btnUpdateComponents_EventHandler_Click(object sender, EventArgs e)
        {
            string appDir    = AppDomain.CurrentDomain.BaseDirectory;
            string[] missing = ComponentInstaller.MissingComponents(appDir, true);
            if ((missing.Length > 0) &&
                (DialogResult.Yes == MBOX_I("當前缺少：\n\n" + String.Join("\n", missing) +
                                            "\n\n是否從官方綫路下載並安裝？", "運行組件不完整")))
            {
                StartComponentInstall();
                return;
            }
            string ytDlp = Path.Combine(appDir, "yt-dlp.exe");
            if (DialogResult.Yes != MBOX_I("檢查完成：aria2、deno、FFmpeg、FFprobe 和 yt-dlp 均已安裝。\n\n" +
                                           "是否繼續使用 yt-dlp 官方自更新功能檢查下載核心的新版本？\n\n\n\n" +
                                           "（本界面、FFmpeg、Deno不會因此更新。）", "運行組件完整"))
            {
                lblStatus.Text = "運行組件完整。";
                return;
            }

            txtLog.Clear();
            pgbDownload.Value   = 0;
            lblStatus.Text      = "正在檢查 yt-dlp 更新…";
            SetBusy(true, false);

            StartBackgroundThread(new Thread(() => RunCoreUpdate(ytDlp, appDir)));
        }

        private void RunCoreUpdate(string ytDlp, string appDir)
        {
            try
            {
                var info                        = new ProcessStartInfo(ytDlp, "--ignore-config -U");
                info.CreateNoWindow             = true;
                info.RedirectStandardOutput     = true;
                info.RedirectStandardError      = true;
                info.StandardOutputEncoding     = Encoding.Default;
                info.StandardErrorEncoding      = Encoding.Default;
                info.WorkingDirectory           = appDir;
                info.UseShellExecute            = false;
                ConfigureProcessEnvironment(info, appDir);
                using (var process = new Process())
                {
                    process.StartInfo           = info;
                    process.OutputDataReceived += (s, e) => HandleUpdateLine(e.Data);
                    process.ErrorDataReceived  += (s, e) => HandleUpdateLine(e.Data);
                    if (!process.Start()) throw new InvalidOperationException("yt-dlp 更新程序無法啓動。");
                    process.BeginOutputReadLine();
                    process.BeginErrorReadLine();
                    process.WaitForExit();
                    int code                    = process.ExitCode;
                    PostUi(() =>
                    {
                        SetBusy(false);
                        lblStatus.Text          = code == 0
                            ? "更新檢查完成；下次下載會使用當前目録中的 yt-dlp 核心。"
                            : "更新失敗；請查看運行記録，確認网络和目録写入權限。";
                    });
                }
            }
            catch (Exception ex)
            {
                PostUi(() => { SetBusy(false); lblStatus.Text = "更新失敗：" + ex.Message; AppendLog("[ EXCP ] " + ex.ToString()); });
            }
        }

        private void HandleUpdateLine(string line)
        {
            if (String.IsNullOrEmpty(line)) return;
            PostUi(() => { AppendLog("[ INFO ] " + line); lblStatus.Text = "正在檢查或下載 yt-dlp 更新…"; });
        }

        private static void KillProcessTree(Process process)
        {
            if (process == null || process.HasExited) return;
            var info                = new ProcessStartInfo("taskkill.exe", "/PID " + process.Id + " /T /F");
            info.UseShellExecute    = false;
            info.CreateNoWindow     = true;
            using (var killer = Process.Start(info))
            {
                if (killer == null) throw new InvalidOperationException("無法啓動 taskkill。");
                killer.WaitForExit(5000);
            }
        }

    #region Worker Thread
        private void StartBackgroundThread(Thread worker)
        {
            if (null == worker) return;
            worker.IsBackground = true;
            worker.Start();
        }
    #endregion /* Worker Thread */

    #region Execute Command
        private void ExecuteCommand(string binary, string arguments)
        {
            if (string.IsNullOrEmpty(binary))    throw new ArgumentNullException($"binary 無效！");
            if (string.IsNullOrEmpty(arguments)) throw new ArgumentNullException($"arguments 無效！");

            var psi = new ProcessStartInfo
            {
                FileName               = binary,
                Arguments              = arguments,
                CreateNoWindow         = true,
                RedirectStandardOutput = true,
                RedirectStandardError  = true,
                StandardOutputEncoding = Encoding.Default,
                StandardErrorEncoding  = Encoding.Default,
                UseShellExecute        = false
            };

            try
            {
                using (var p = new Process())
                {
                    p.StartInfo           = psi;
                    p.EnableRaisingEvents = true;
                    p.ErrorDataReceived  += (s, e) =>
                    {
                        if (string.IsNullOrEmpty(e.Data) || string.IsNullOrWhiteSpace(e.Data)) return;
                        PostUi(() => { SetBusy(true); AppendLog($"[ ERRO ]  {e.Data}"); });
                    };
                    p.Exited             += (s, e) => PostUi(() => {SetBusy(false);});
                    p.OutputDataReceived += (s, e) =>
                    {
                        if (string.IsNullOrEmpty(e.Data) || string.IsNullOrWhiteSpace(e.Data)) return;
                        PostUi(() => { SetBusy(true); AppendLog($"[ INFO ] {e.Data}"); });
                    };

                    if (!p.Start()) throw new InvalidOperationException(binary + " 啓動失敗。");
                    p.BeginOutputReadLine();
                    p.BeginErrorReadLine();
                    p.WaitForExit();

                    if (p.ExitCode != 0)
                    {
                        AppendLog($"[ WARN ] \"{psi.FileName} {psi.Arguments}\" exits with {p.ExitCode}");
                    }
                }
            }
            catch (OperationCanceledException)
            {
                PostUi(() => { SetBusy(false); AppendLog($"[ EXCP ] \"{psi.FileName} {psi.Arguments}\" => 操作取消"); chkCookie.Checked = false; });
            }
            catch (Exception ex)
            {
                PostUi(() => { SetBusy(false); AppendLog($"[ EXCP ] \"{psi.FileName} {psi.Arguments}\" => {ex.Message}"); chkCookie.Checked = false; });
            }
        }
    #endregion /* Execute Command */

    #region Event Handler
        private void btnBrowse_EventHandler_Click(object sender, EventArgs e)
        {
            using (var dialog = new FolderBrowserDialog())
            {
                dialog.Description = "選擇下載文件保存目録";
                if (Directory.Exists(txtSavePath.Text)) dialog.SelectedPath = txtSavePath.Text;
                if (DialogResult.OK == dialog.ShowDialog(this)) txtSavePath.Text = dialog.SelectedPath;
            }
        }

        private void btnCancel_EventHandler_Click(object sender, EventArgs e)
        {
            cancelling           = true;
            btnCancel.Enabled    = false;
            lblStatus.Text       = "正在取消…";
            try { KillProcessTree(currentProcess); }
            catch (Exception ex) { AppendLog("[ WARN ] 取消失敗：" + ex.Message); }
        }

        private void btnDownload_EventHandler_Click(object sender, EventArgs e)
        {
            string url = ExtractPreferredUrl(txtUrl.Text);
            if (!Uri.IsWellFormedUriString(url, UriKind.Absolute) ||
                !(url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)))
            {
                MBOX_W("沒有識別到有效的視頻網址。可以直接貼上抖音等平臺的整段分享文字。", "鏈接無效");
                return;
            }

            string rootFolder = txtSavePath.Text.Trim();
            if (0 == rootFolder.Length || !Path.IsPathRooted(rootFolder))
            {
                MBOX_W("請選擇完整的保存根目録。", "缺少目録");
                return;
            }
            string folder;
            try { folder = Path.Combine(rootFolder, ModeSubfolder(selectedMode)); }
            catch (ArgumentException)
            {
                MBOX_W("保存目録名無效。", "目録錯誤");
                return;
            }

            string appDir       = AppDomain.CurrentDomain.BaseDirectory;
            string ytDlp        = Path.Combine(appDir, "yt-dlp.exe");
            string[] missing    = ComponentInstaller.MissingComponents(appDir, true);

            if ((1 == missing.Length) && ("aria2c.exe" == missing[0]))
            {
                MBOX_I("程式目録缺少以下組件：\n\n" + String.Join("\n", missing) +
                        "\n\n下載任務將由yt-dlp内置下載器接管。",
                        "啓用yt-dlp内置下載器", MessageBoxButtons.OK);
            }
            else if ((missing.Length > 0) &&
                      (DialogResult.Yes ==  MBOX_E("程式目録缺少以下組件：\n\n" + String.Join("\n", missing) +
                                                   "\n\n是否現在從各項目的官方 GitHub 下載並校驗？也可以取消後手動放入程式目録。",
                                                   "需要安裝運行組件", MessageBoxButtons.YesNo)))
            {
                StartComponentInstall();
                return;
            }

            isDouyinDownload = IsDouyinUrl(url);
            bool cookiesConfirmed = false;
            if (isDouyinDownload && !chkCookie.Checked)
            {
                var choice = MBOX_I("抖音經常要求新鮮 Cookies（不一定需要登録）。請先在 " + cmbBrowser.Text + " 中打開該抖音鏈接並刷新頁面。\n\n" +
                                    "現在從 " + cmbBrowser.Text + " 讀取 Cookies 嗎？\n選擇「否」會繼續嘗試無 Cookies 下載，但可能失敗。",
                                    "抖音訪問提示", MessageBoxButtons.YesNoCancel);
                if (choice == DialogResult.Cancel) return;
                if (choice == DialogResult.Yes) { chkCookie.Checked = true; cookiesConfirmed = true; }
            }
            if (chkPlaylist.Checked && DialogResult.OK != MBOX_Q("你選擇了下載整箇播放列表。請確認鏈接中的播放列表數量不會過大。", "確認批量下載")) return;
            if (chkCookie.Checked  && !cookiesConfirmed &&
                DialogResult.OK != MBOX_I("將從 " + cmbBrowser.Text + " 讀取 Cookies，可能包含登録状态。" +
                                          "請僅下載你有權訪問和使用的内容；\n 如果讀取失敗，可先完全關閉 " + cmbBrowser.Text + " 後重試。",
                                          "使用 " + cmbBrowser.Text + " Cookies", MessageBoxButtons.OKCancel)) return;

            try { Directory.CreateDirectory(folder); }
            catch (Exception ex)
            {
                 MBOX_E("無法創建保存目録：" + ex.Message, "目録錯誤");
                return;
            }

            bool             subtitleMode   = (selectedMode == 2);
            SubtitleSnapshot subtitleBefore = null;
            try { if (subtitleMode) subtitleBefore = CaptureSubtitles(folder); }
            catch (Exception ex)
            {
                 MBOX_E("無法檢查字幕目録：" + ex.Message, "目録錯誤");
                return;
            }

            lastFolder              = folder;
            pgbDownload.Value       = 0;
            txtLog.Clear();
            cancelling              = false;
            noSubtitles             = false;
            lastErrorMessage        = null;
            douyinCookieError       = false;
            bool usedCookies = chkCookie.Checked;
            SetBusy(true);
            lblStatus.Text          = "正在分析鏈接……";
            var args                = BuildArguments(url, folder, appDir);
            AppendLog("[ CMMD ] yt-dlp "+args+"\n\n");

            StartBackgroundThread(new Thread(() => RunDownload(ytDlp, args, appDir, folder, subtitleMode, subtitleBefore, usedCookies)));
        }

        private void btnOpenDownloadFolder_EventHandler_Click(object sender, EventArgs e)
        {
            try
            {
                string folder = lastFolder ?? Path.Combine(txtSavePath.Text.Trim(), ModeSubfolder(selectedMode));
                if (Directory.Exists(folder)) Process.Start("explorer.exe", Quote(folder));
                else  MBOX_E("保存目録尚不存在。", "無法打開");
            }
            catch (Exception ex)
            {
                 MBOX_E("無法打開目録：" + ex.Message, "目録錯誤");
            }
        }

        private void btnSelectMode_EventHandler_Click_SelectMode(int mode)
        {
            selectedMode = mode;
            for (int i = 0; i < btnSelectMode.Length; i++)
            {
            #if __DARK_THEME_SUPPORTED__
                if ((null != sysTheme) && (sysTheme.IsDarkMode))
                {
                    if (i == mode)
                    {
                        btnSelectMode[i].BackColor                  = sysTheme.OScolors.Accent;
                        btnSelectMode[i].ForeColor                  = sysTheme.OScolors.TextActive;
                        btnSelectMode[i].FlatAppearance.BorderColor = sysTheme.OScolors.Accent;
                    }
                    else
                    {
                        btnSelectMode[i].BackColor                  = sysTheme.OScolors.Control;
                        btnSelectMode[i].ForeColor                  = sysTheme.OScolors.TextInactive;
                        btnSelectMode[i].FlatAppearance.BorderColor = sysTheme.OScolors.Control;
                    }
                }
                else
            #endif
                {
                    if (i == mode)
                    {
                        btnSelectMode[i].BackColor                  = Color.FromArgb(32, 103, 201);
                        btnSelectMode[i].ForeColor                  = Color.White;
                        btnSelectMode[i].FlatAppearance.BorderColor = Color.FromArgb(21, 82, 173) ;
                    }
                    else
                    {
                        btnSelectMode[i].BackColor                  = Color.FromArgb(239, 244, 251);
                        btnSelectMode[i].ForeColor                  = Color.FromArgb(36, 53, 77);
                        btnSelectMode[i].FlatAppearance.BorderColor = Color.FromArgb(195, 208, 225);
                    }
                }
            }
            cmbSubtitleLanguage.Enabled                         = (mode == 2) && btnDownload.Enabled;
            cmbVideoResolution.Enabled                          = (mode == 0) && btnDownload.Enabled;
            txtSavePath_EventHandler_TextChanged_UpdateFolderPreview();
        }

        private void chkAria2c_EventHandler_CheckedChanged()
        {
            cmbMaxConnections.Enabled = chkAria2c.Checked;
            cmbSplitChunkSize.Enabled = chkAria2c.Checked;
        }

        private void chkCookie_EventHandler_CheckedChanged()
        {
            cmbBrowser.Enabled = chkCookie.Checked;
        }

        private void txtSavePath_EventHandler_TextChanged_UpdateFolderPreview()
        {
            string rootFolder = txtSavePath.Text.Trim();
            if (0 == rootFolder.Length) { lblSavePreview.Text = "本次保存到：請選擇根目録"; return; }
            try { lblSavePreview.Text = "本次保存到：" + Path.Combine(rootFolder, ModeSubfolder(selectedMode)); }
            catch (ArgumentException) { lblSavePreview.Text = "本次保存到：目録名無效"; }
        }

        private void txtUrl_EventHandler_TextChanged_UpdatePreview()
        {
            string extracted        = ExtractPreferredUrl(txtUrl.Text);
            lblUrlPreview.Text      = "識別到的網址：" + (extracted == null ? "尚未找到" : extracted);
            lblUrlPreview.ForeColor = extracted == null ? Color.FromArgb(129, 139, 154) : Color.FromArgb(29, 111, 131);
        }
    #endregion /* Event Handler */

    #region Get Downloads Path
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern int SHGetKnownFolderPath(Guid rfid, uint dwFlags, IntPtr hToken, out IntPtr pszPath);

        private static string GetDownloadsPath()
        {
            IntPtr pathPtr;
            int    result = SHGetKnownFolderPath(new Guid("374DE290-123F-4565-9164-39C4925E467B"), 0, IntPtr.Zero, out pathPtr);
            if (0 == result)
            {
                string path = Marshal.PtrToStringUni(pathPtr);
                Marshal.FreeCoTaskMem(pathPtr);
                return path;
            }
            throw new System.ComponentModel.Win32Exception(result);
        }
    #endregion /* Get Downloads Path */

    #region MESSAGE BOX
        private DialogResult MBOX_Q(string __MESSAGE__, string __CAPTION__ = null, MessageBoxButtons __BUTTON__ = MessageBoxButtons.OKCancel)
        {
            return MBOX(__MESSAGE__, __CAPTION__, __BUTTON__, MessageBoxIcon.Question);
        }
        private DialogResult MBOX_E(string __MESSAGE__, string __CAPTION__ = null, MessageBoxButtons __BUTTON__ = MessageBoxButtons.OK)
        {
            return MBOX(__MESSAGE__, __CAPTION__, __BUTTON__, MessageBoxIcon.Error);
        }
        private DialogResult MBOX_I(string __MESSAGE__, string __CAPTION__ = null, MessageBoxButtons __BUTTON__ = MessageBoxButtons.YesNo)
        {
            return MBOX(__MESSAGE__, __CAPTION__, __BUTTON__,MessageBoxIcon.Information);
        }
        private DialogResult MBOX_W(string __MESSAGE__, string __CAPTION__ = null, MessageBoxButtons __BUTTON__ = MessageBoxButtons.OK)
        {
            return MBOX(__MESSAGE__, __CAPTION__, __BUTTON__, MessageBoxIcon.Warning);
        }
        private DialogResult MBOX  (string __MESSAGE__, string __CAPTION__       , MessageBoxButtons __BUTTON__, MessageBoxIcon __ICON__)
        {
        #if __DARK_THEME_SUPPORTED__
            if ( null != sysTheme)
                return Messenger.MessageBox(__MESSAGE__, __CAPTION__ ?? Process.GetCurrentProcess().ProcessName, __BUTTON__, __ICON__);
        #endif
            return MessageBox.Show(this, __MESSAGE__, __CAPTION__ ?? Process.GetCurrentProcess().ProcessName, __BUTTON__, __ICON__);
        }
    #endregion /* MESSAGE BOX */
    }
}
