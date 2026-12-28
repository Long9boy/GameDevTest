using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

[assembly: AssemblyTitle("Wuthering Impact Setup")]
[assembly: AssemblyDescription("Trinh cai dat chinh thuc Wuthering Impact (Client + DATA/FINAL .WAD)")]
[assembly: AssemblyProduct("Wuthering Impact")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

namespace WutheringImpactSetup
{
    static class Program
    {
        public static readonly string[] ServerCandidates = new string[]
        {
            "https://www.9tpmcr.id.vn",
            "https://long9boy.expsolution.io"
        };

        [STAThread]
        static void Main(string[] args)
        {
            ServicePointManager.SecurityProtocol =
                SecurityProtocolType.Tls12 | SecurityProtocolType.Tls11 | SecurityProtocolType.Tls;
            ServicePointManager.DefaultConnectionLimit = 8;

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new SetupForm(args));
        }
    }

    public sealed class ManifestFileItem
    {
        public string RelativePath;
        public string Category;
        public long Size;
        public string Sha256;
        public string Url;
    }

    public sealed class PatchManifestInfo
    {
        public string ServerBaseUrl;
        public string GameVersion;
        public string ReleaseNotes;
        public long TotalBytes;
        public long CoreBytes;
        public long WadBytes;
        public List<ManifestFileItem> Files = new List<ManifestFileItem>();
    }

    public sealed class GoldProgressBar : Control
    {
        private float progress;

        public float Progress
        {
            get { return progress; }
            set
            {
                float clamped = value < 0f ? 0f : (value > 1f ? 1f : value);
                if (Math.Abs(clamped - progress) > 0.0005f)
                {
                    progress = clamped;
                    Invalidate();
                }
            }
        }

        public GoldProgressBar()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            Height = 26;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle rect = new Rectangle(0, 0, Width - 1, Height - 1);

            using (SolidBrush bg = new SolidBrush(Color.FromArgb(10, 15, 28)))
            {
                g.FillRectangle(bg, rect);
            }

            int fillW = (int)Math.Round((Width - 4) * progress);
            if (fillW > 0)
            {
                Rectangle fillRect = new Rectangle(2, 2, fillW, Height - 4);
                using (LinearGradientBrush lgb = new LinearGradientBrush(
                    fillRect,
                    Color.FromArgb(76, 201, 255),
                    Color.FromArgb(232, 195, 106),
                    LinearGradientMode.Horizontal))
                {
                    g.FillRectangle(lgb, fillRect);
                }
            }

            using (Pen border = new Pen(Color.FromArgb(145, 118, 56), 1.5f))
            {
                g.DrawRectangle(border, rect);
            }
        }
    }

    public sealed class SetupForm : Form
    {
        private static readonly Color BgDark = Color.FromArgb(10, 15, 28);
        private static readonly Color CardBg = Color.FromArgb(17, 25, 44);
        private static readonly Color InputBg = Color.FromArgb(8, 12, 22);
        private static readonly Color GoldHighlight = Color.FromArgb(248, 224, 155);
        private static readonly Color GoldBorder = Color.FromArgb(207, 160, 66);
        private static readonly Color AzureAccent = Color.FromArgb(76, 201, 255);
        private static readonly Color EmeraldAccent = Color.FromArgb(59, 232, 146);
        private static readonly Color TextPrimary = Color.FromArgb(238, 244, 255);
        private static readonly Color TextMuted = Color.FromArgb(156, 174, 206);

        private readonly string[] launchArgs;
        private TextBox txtInstallDir;
        private Button btnBrowseInstall;
        private CheckBox chkSameWadDir;
        private TextBox txtWadDir;
        private Button btnBrowseWad;
        private CheckBox chkDownloadWads;
        private CheckBox chkCreateShortcuts;

        private Label lblServerStatus;
        private Label lblStage;
        private Label lblPercent;
        private Label lblDetail;
        private GoldProgressBar progressBar;
        private Button btnPrimary;
        private Button btnCancel;

        private PatchManifestInfo cachedManifest;
        private CancellationTokenSource installCts;
        private bool isInstalling;
        private bool installCompleted;
        private string installedExePath = string.Empty;
        private bool autoStartRequested;

        public SetupForm(string[] args)
        {
            launchArgs = args ?? new string[0];
            InitializeLayout();
            ApplyCommandLineOverrides();
            Shown += OnFormShown;
        }

        private void InitializeLayout()
        {
            Text = "Wuthering Impact — Trình Cài Đặt Chính Thức";
            Size = new Size(760, 585);
            MinimumSize = Size;
            MaximumSize = Size;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = BgDark;
            ForeColor = TextPrimary;
            Font = new Font("Segoe UI", 9.5f, FontStyle.Regular);

            try
            {
                Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            }
            catch { }

            // Header Banner
            Panel header = new Panel
            {
                Dock = DockStyle.Top,
                Height = 98,
                BackColor = Color.FromArgb(14, 21, 38)
            };
            header.Paint += delegate (object s, PaintEventArgs e)
            {
                using (LinearGradientBrush br = new LinearGradientBrush(
                    header.ClientRectangle,
                    Color.FromArgb(22, 33, 60),
                    Color.FromArgb(10, 15, 28),
                    LinearGradientMode.Vertical))
                {
                    e.Graphics.FillRectangle(br, header.ClientRectangle);
                }
                using (Pen p = new Pen(GoldBorder, 2f))
                {
                    e.Graphics.DrawLine(p, 0, header.Height - 1, header.Width, header.Height - 1);
                }
            };
            Controls.Add(header);

            Label lblTitle = new Label
            {
                Text = "WUTHERING IMPACT — CHIẾN TRƯỜNG CHIẾM CỜ 5v5",
                Font = new Font("Segoe UI", 16f, FontStyle.Bold),
                ForeColor = GoldHighlight,
                BackColor = Color.Transparent,
                Location = new Point(26, 16),
                Size = new Size(690, 34)
            };
            header.Controls.Add(lblTitle);

            Label lblSub = new Label
            {
                Text = "Trình cài đặt kiểu Liên Minh • Cài Client nhẹ & tùy chọn thư mục lưu gói dữ liệu .WAD",
                Font = new Font("Segoe UI", 9.5f, FontStyle.Regular),
                ForeColor = TextMuted,
                BackColor = Color.Transparent,
                Location = new Point(28, 52),
                Size = new Size(690, 22)
            };
            header.Controls.Add(lblSub);

            lblServerStatus = new Label
            {
                Text = "● Đang kết nối máy chủ cập nhật...",
                Font = new Font("Segoe UI", 8.8f, FontStyle.Bold),
                ForeColor = AzureAccent,
                BackColor = Color.Transparent,
                Location = new Point(28, 74),
                Size = new Size(690, 20)
            };
            header.Controls.Add(lblServerStatus);

            // Card 1: Paths
            Panel pathCard = CreateCardPanel(new Point(24, 114), new Size(696, 228));
            Controls.Add(pathCard);

            Label lblClientPath = new Label
            {
                Text = "1. Thư mục cài đặt Client (mặc định trong Program Files giống Liên Minh):",
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                ForeColor = GoldHighlight,
                Location = new Point(18, 14),
                Size = new Size(660, 22)
            };
            pathCard.Controls.Add(lblClientPath);

            string defaultProgramFiles = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                "WutheringImpact");

            txtInstallDir = new TextBox
            {
                Text = defaultProgramFiles,
                Location = new Point(18, 40),
                Size = new Size(540, 28),
                BackColor = InputBg,
                ForeColor = TextPrimary,
                BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("Consolas", 10f)
            };
            txtInstallDir.TextChanged += delegate { SyncWadPathPreview(); };
            pathCard.Controls.Add(txtInstallDir);

            btnBrowseInstall = CreateSecondaryButton("Chọn...", new Point(568, 39), new Size(108, 30));
            btnBrowseInstall.Click += OnBrowseInstallDir;
            pathCard.Controls.Add(btnBrowseInstall);

            Label lblWadSection = new Label
            {
                Text = "2. Đường dẫn cài đặt các gói dữ liệu .WAD (World.wad, Hsin.wad, Nakroth.wad...):",
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                ForeColor = GoldHighlight,
                Location = new Point(18, 82),
                Size = new Size(660, 22)
            };
            pathCard.Controls.Add(lblWadSection);

            chkSameWadDir = new CheckBox
            {
                Text = "Cài các gói .WAD ngay trong thư mục game (<Thư mục Client>\\DATA\\FINAL)",
                Checked = true,
                ForeColor = TextPrimary,
                Location = new Point(20, 108),
                Size = new Size(650, 24)
            };
            chkSameWadDir.CheckedChanged += delegate { UpdateWadInputsState(); };
            pathCard.Controls.Add(chkSameWadDir);

            txtWadDir = new TextBox
            {
                Text = Path.Combine(defaultProgramFiles, "DATA", "FINAL"),
                Location = new Point(18, 136),
                Size = new Size(540, 28),
                BackColor = InputBg,
                ForeColor = TextMuted,
                BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("Consolas", 10f),
                ReadOnly = true
            };
            pathCard.Controls.Add(txtWadDir);

            btnBrowseWad = CreateSecondaryButton("Chọn .WAD...", new Point(568, 135), new Size(108, 30));
            btnBrowseWad.Enabled = false;
            btnBrowseWad.Click += OnBrowseWadDir;
            pathCard.Controls.Add(btnBrowseWad);

            chkDownloadWads = new CheckBox
            {
                Text = "Tải luôn các gói .WAD trong trình cài đặt (bỏ tích nếu muốn cài Client nhẹ rồi vào game tự tải)",
                Checked = true,
                ForeColor = TextPrimary,
                Location = new Point(20, 174),
                Size = new Size(656, 22)
            };
            pathCard.Controls.Add(chkDownloadWads);

            chkCreateShortcuts = new CheckBox
            {
                Text = "Tạo biểu tượng Wuthering Impact ngoài Desktop và Start Menu",
                Checked = true,
                ForeColor = TextPrimary,
                Location = new Point(20, 198),
                Size = new Size(650, 22)
            };
            pathCard.Controls.Add(chkCreateShortcuts);

            // Card 2: Progress
            Panel progressCard = CreateCardPanel(new Point(24, 354), new Size(696, 118));
            Controls.Add(progressCard);

            lblStage = new Label
            {
                Text = "Sẵn sàng cài đặt Wuthering Impact",
                Font = new Font("Segoe UI", 10.5f, FontStyle.Bold),
                ForeColor = TextPrimary,
                Location = new Point(18, 14),
                Size = new Size(540, 24)
            };
            progressCard.Controls.Add(lblStage);

            lblPercent = new Label
            {
                Text = "0%",
                Font = new Font("Segoe UI", 13f, FontStyle.Bold),
                ForeColor = GoldHighlight,
                TextAlign = ContentAlignment.MiddleRight,
                Location = new Point(568, 10),
                Size = new Size(108, 28)
            };
            progressCard.Controls.Add(lblPercent);

            progressBar = new GoldProgressBar
            {
                Location = new Point(18, 46),
                Size = new Size(658, 26),
                Progress = 0f
            };
            progressCard.Controls.Add(progressBar);

            lblDetail = new Label
            {
                Text = "Chọn đường dẫn cài đặt ở trên rồi bấm 'CÀI ĐẶT NGAY'.",
                Font = new Font("Segoe UI", 9f),
                ForeColor = TextMuted,
                Location = new Point(18, 82),
                Size = new Size(658, 24)
            };
            progressCard.Controls.Add(lblDetail);

            // Footer Buttons
            btnPrimary = new Button
            {
                Text = "⬇  CÀI ĐẶT NGAY",
                Location = new Point(448, 488),
                Size = new Size(272, 46),
                FlatStyle = FlatStyle.Flat,
                BackColor = GoldBorder,
                ForeColor = Color.FromArgb(18, 13, 4),
                Font = new Font("Segoe UI", 11f, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            btnPrimary.FlatAppearance.BorderColor = GoldHighlight;
            btnPrimary.FlatAppearance.BorderSize = 1;
            btnPrimary.Click += OnPrimaryButtonClicked;
            Controls.Add(btnPrimary);

            btnCancel = CreateSecondaryButton("Thoát", new Point(304, 488), new Size(132, 46));
            btnCancel.Font = new Font("Segoe UI", 10f, FontStyle.Bold);
            btnCancel.Click += OnCancelClicked;
            Controls.Add(btnCancel);

            Label lblFootNote = new Label
            {
                Text = "Mọi cập nhật tương lai đều tự động tải Delta SHA-256 trong game.",
                ForeColor = TextMuted,
                Font = new Font("Segoe UI", 8.5f),
                Location = new Point(26, 496),
                Size = new Size(270, 34)
            };
            Controls.Add(lblFootNote);
        }

        private Panel CreateCardPanel(Point loc, Size sz)
        {
            Panel p = new Panel
            {
                Location = loc,
                Size = sz,
                BackColor = CardBg
            };
            p.Paint += delegate (object s, PaintEventArgs e)
            {
                using (Pen pen = new Pen(Color.FromArgb(95, 78, 42), 1f))
                {
                    e.Graphics.DrawRectangle(pen, 0, 0, p.Width - 1, p.Height - 1);
                }
            };
            return p;
        }

        private Button CreateSecondaryButton(string text, Point loc, Size sz)
        {
            Button b = new Button
            {
                Text = text,
                Location = loc,
                Size = sz,
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(26, 38, 64),
                ForeColor = GoldHighlight,
                Font = new Font("Segoe UI", 9f, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            b.FlatAppearance.BorderColor = Color.FromArgb(115, 95, 52);
            b.FlatAppearance.BorderSize = 1;
            return b;
        }

        private void ApplyCommandLineOverrides()
        {
            for (int i = 0; i < launchArgs.Length; i++)
            {
                string a = launchArgs[i];
                if (string.Equals(a, "--autostart", StringComparison.OrdinalIgnoreCase))
                {
                    autoStartRequested = true;
                }
                else if (string.Equals(a, "--installDir", StringComparison.OrdinalIgnoreCase) && i + 1 < launchArgs.Length)
                {
                    txtInstallDir.Text = launchArgs[++i];
                }
                else if (string.Equals(a, "--wadDir", StringComparison.OrdinalIgnoreCase) && i + 1 < launchArgs.Length)
                {
                    txtWadDir.Text = launchArgs[++i];
                }
                else if (string.Equals(a, "--customWad", StringComparison.OrdinalIgnoreCase) && i + 1 < launchArgs.Length)
                {
                    chkSameWadDir.Checked = launchArgs[++i] != "1";
                }
                else if (string.Equals(a, "--downloadWads", StringComparison.OrdinalIgnoreCase) && i + 1 < launchArgs.Length)
                {
                    chkDownloadWads.Checked = launchArgs[++i] != "0";
                }
                else if (string.Equals(a, "--shortcut", StringComparison.OrdinalIgnoreCase) && i + 1 < launchArgs.Length)
                {
                    chkCreateShortcuts.Checked = launchArgs[++i] != "0";
                }
            }
            UpdateWadInputsState();
        }

        private void SyncWadPathPreview()
        {
            if (chkSameWadDir.Checked)
            {
                string baseDir = (txtInstallDir.Text ?? string.Empty).Trim();
                txtWadDir.Text = string.IsNullOrEmpty(baseDir) ? string.Empty : Path.Combine(baseDir, "DATA", "FINAL");
            }
        }

        private void UpdateWadInputsState()
        {
            bool custom = !chkSameWadDir.Checked;
            txtWadDir.ReadOnly = !custom;
            txtWadDir.ForeColor = custom ? TextPrimary : TextMuted;
            btnBrowseWad.Enabled = custom && !isInstalling;
            if (!custom) SyncWadPathPreview();
        }

        private void OnBrowseInstallDir(object sender, EventArgs e)
        {
            using (FolderBrowserDialog dlg = new FolderBrowserDialog())
            {
                dlg.Description = "Chọn thư mục cài đặt Wuthering Impact";
                if (Directory.Exists(txtInstallDir.Text))
                    dlg.SelectedPath = txtInstallDir.Text;
                if (dlg.ShowDialog(this) == DialogResult.OK && !string.IsNullOrEmpty(dlg.SelectedPath))
                {
                    string picked = dlg.SelectedPath;
                    string leaf = Path.GetFileName(picked.TrimEnd('\\', '/'));
                    if (!string.Equals(leaf, "WutheringImpact", StringComparison.OrdinalIgnoreCase))
                        picked = Path.Combine(picked, "WutheringImpact");
                    txtInstallDir.Text = picked;
                }
            }
        }

        private void OnBrowseWadDir(object sender, EventArgs e)
        {
            using (FolderBrowserDialog dlg = new FolderBrowserDialog())
            {
                dlg.Description = "Chọn thư mục lưu các gói dữ liệu .WAD (DATA/FINAL)";
                if (Directory.Exists(txtWadDir.Text))
                    dlg.SelectedPath = txtWadDir.Text;
                if (dlg.ShowDialog(this) == DialogResult.OK && !string.IsNullOrEmpty(dlg.SelectedPath))
                {
                    txtWadDir.Text = dlg.SelectedPath;
                }
            }
        }

        private async void OnFormShown(object sender, EventArgs e)
        {
            await ProbeManifestAsync();
            if (autoStartRequested && !isInstalling && !installCompleted)
            {
                StartInstallation();
            }
        }

        private async Task ProbeManifestAsync()
        {
            try
            {
                PatchManifestInfo info = await Task.Run(delegate { return FetchManifestFromAnyServer(CancellationToken.None); });
                cachedManifest = info;
                lblServerStatus.ForeColor = EmeraldAccent;
                lblServerStatus.Text = string.Format(
                    "● Đã kết nối {0}  •  Phiên bản v{1}  •  Client: {2}  •  Dữ liệu .WAD: {3}",
                    new Uri(info.ServerBaseUrl).Host,
                    info.GameVersion,
                    FormatBytes(info.CoreBytes),
                    FormatBytes(info.WadBytes));
                lblDetail.Text = string.Format(
                    "Ghi chú v{0}: {1}",
                    info.GameVersion,
                    string.IsNullOrEmpty(info.ReleaseNotes) ? "Sẵn sàng tải và cài đặt." : info.ReleaseNotes);
            }
            catch (Exception ex)
            {
                lblServerStatus.ForeColor = Color.FromArgb(255, 105, 115);
                lblServerStatus.Text = "● Không kết nối được máy chủ: " + ex.Message;
            }
        }

        private void OnPrimaryButtonClicked(object sender, EventArgs e)
        {
            if (installCompleted)
            {
                LaunchInstalledGameAndExit();
                return;
            }
            if (isInstalling) return;
            StartInstallation();
        }

        private void OnCancelClicked(object sender, EventArgs e)
        {
            if (isInstalling && installCts != null)
            {
                installCts.Cancel();
                btnCancel.Enabled = false;
                lblDetail.Text = "Đang hủy quá trình cài đặt...";
                return;
            }
            Close();
        }

        private void SetInputsEnabled(bool enabled)
        {
            txtInstallDir.Enabled = enabled;
            btnBrowseInstall.Enabled = enabled;
            chkSameWadDir.Enabled = enabled;
            txtWadDir.Enabled = enabled;
            btnBrowseWad.Enabled = enabled && !chkSameWadDir.Checked;
            chkDownloadWads.Enabled = enabled;
            chkCreateShortcuts.Enabled = enabled;
        }

        private async void StartInstallation()
        {
            string installDir = (txtInstallDir.Text ?? string.Empty).Trim().TrimEnd('\\', '/');
            bool useCustomWadDir = !chkSameWadDir.Checked;
            string wadDir = useCustomWadDir
                ? (txtWadDir.Text ?? string.Empty).Trim().TrimEnd('\\', '/')
                : Path.Combine(installDir, "DATA", "FINAL");

            if (string.IsNullOrWhiteSpace(installDir) || !Path.IsPathRooted(installDir))
            {
                MessageBox.Show(this, "Vui lòng chọn đường dẫn cài đặt hợp lệ (ví dụ C:\\Program Files\\WutheringImpact).", "Đường dẫn chưa hợp lệ", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (string.IsNullOrWhiteSpace(wadDir) || !Path.IsPathRooted(wadDir))
            {
                MessageBox.Show(this, "Vui lòng chọn đường dẫn lưu tệp .WAD hợp lệ.", "Đường dẫn .WAD chưa hợp lệ", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            // Kiểm tra quyền ghi vào thư mục (VD: C:\Program Files\WutheringImpact cần quyền Administrator 1 lần lúc cài)
            if (!CanWriteToTargetPath(installDir) || !CanWriteToTargetPath(wadDir))
            {
                if (!IsProcessElevated())
                {
                    if (RelaunchElevated(installDir, wadDir, useCustomWadDir, chkDownloadWads.Checked, chkCreateShortcuts.Checked))
                    {
                        Close();
                        return;
                    }
                    MessageBox.Show(this,
                        "Cài đặt vào Program Files cần quyền Administrator (UAC).\nBạn có thể bấm 'Yes' khi Windows hỏi quyền hoặc chọn thư mục khác như D:\\WutheringImpact.",
                        "Cần quyền ghi thư mục", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
            }

            isInstalling = true;
            installCompleted = false;
            SetInputsEnabled(false);
            btnPrimary.Enabled = false;
            btnPrimary.Text = "ĐANG CÀI ĐẶT...";
            btnCancel.Text = "Hủy";
            btnCancel.Enabled = true;

            installCts = new CancellationTokenSource();
            CancellationToken ct = installCts.Token;
            bool downloadWads = chkDownloadWads.Checked;
            bool createShortcuts = chkCreateShortcuts.Checked;

            try
            {
                await Task.Run(delegate
                {
                    RunInstallPipeline(installDir, wadDir, useCustomWadDir, downloadWads, createShortcuts, ct);
                }, ct);

                installCompleted = true;
                installedExePath = ResolveClientExePath(installDir);
                ReportUi(1f, "CÀI ĐẶT HOÀN TẤT!", "Đã cài đặt xong tại " + installDir + " • Nhấn 'CHƠI NGAY' để mở game.");
                lblStage.ForeColor = EmeraldAccent;
                btnPrimary.BackColor = EmeraldAccent;
                btnPrimary.Text = "▶  CHƠI NGAY";
                btnPrimary.Enabled = true;
                btnCancel.Text = "Đóng";
                btnCancel.Enabled = true;
            }
            catch (OperationCanceledException)
            {
                ReportUi(0f, "Đã hủy cài đặt", "Bạn có thể chọn lại đường dẫn và bấm 'CÀI ĐẶT NGAY'.");
                ResetToReadyState();
            }
            catch (Exception ex)
            {
                ReportUi(0f, "Cài đặt thất bại", ex.Message);
                MessageBox.Show(this, "Lỗi cài đặt:\n" + ex.Message, "Wuthering Impact Setup", MessageBoxButtons.OK, MessageBoxIcon.Error);
                ResetToReadyState();
            }
            finally
            {
                isInstalling = false;
                if (installCts != null)
                {
                    installCts.Dispose();
                    installCts = null;
                }
            }
        }

        private void ResetToReadyState()
        {
            SetInputsEnabled(true);
            btnPrimary.BackColor = GoldBorder;
            btnPrimary.Text = "⬇  CÀI ĐẶT NGAY";
            btnPrimary.Enabled = true;
            btnCancel.Text = "Thoát";
            btnCancel.Enabled = true;
        }

        private void RunInstallPipeline(
            string installDir,
            string wadDir,
            bool useCustomWadDir,
            bool downloadWads,
            bool createShortcuts,
            CancellationToken ct)
        {
            ReportUi(0.02f, "Đang chuẩn bị thư mục cài đặt...", installDir);
            Directory.CreateDirectory(installDir);
            Directory.CreateDirectory(wadDir);

            // Nếu đang chạy dưới quyền Administrator (VD: Program Files), cấp quyền ghi cho Users
            // để sau này game tự Auto-Update (LoL-style) không bao giờ bị hỏi UAC nữa!
            if (IsProcessElevated())
            {
                GrantUsersModifyPermission(installDir);
                if (useCustomWadDir) GrantUsersModifyPermission(wadDir);
            }

            ReportUi(0.05f, "Đang tải danh sách tệp từ máy chủ...", "Kết nối /api/patch/manifest...");
            PatchManifestInfo manifest = cachedManifest ?? FetchManifestFromAnyServer(ct);
            cachedManifest = manifest;

            // Lọc danh sách tệp cần tải
            List<ManifestFileItem> targetFiles = new List<ManifestFileItem>();
            long totalBytes = 0;
            for (int i = 0; i < manifest.Files.Count; i++)
            {
                ManifestFileItem f = manifest.Files[i];
                bool isWad = string.Equals(f.Category, "wad", StringComparison.OrdinalIgnoreCase)
                    || f.RelativePath.StartsWith("DATA/FINAL/", StringComparison.OrdinalIgnoreCase);
                if (isWad && !downloadWads)
                    continue;
                targetFiles.Add(f);
                totalBytes += f.Size > 0 ? f.Size : 0;
            }

            if (targetFiles.Count == 0)
                throw new InvalidOperationException("Máy chủ chưa có tệp cài đặt nào trong patch_manifest.json.");

            List<Dictionary<string, object>> patchStamps = new List<Dictionary<string, object>>();
            long completedBytes = 0;
            double smoothedSpeed = 0;
            byte[] buffer = new byte[256 * 1024];

            for (int i = 0; i < targetFiles.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                ManifestFileItem item = targetFiles[i];
                string destPath = ResolveDestinationPath(installDir, wadDir, useCustomWadDir, item);
                string fileName = Path.GetFileName(destPath);
                string destDir = Path.GetDirectoryName(destPath);
                if (!string.IsNullOrEmpty(destDir))
                    Directory.CreateDirectory(destDir);

                // Nếu tệp đã tồn tại và SHA-256 khớp -> bỏ qua ngay (hỗ trợ cài tiếp / sửa lỗi)
                if (File.Exists(destPath))
                {
                    FileInfo existingFi = new FileInfo(destPath);
                    if (existingFi.Length == item.Size && !string.IsNullOrEmpty(item.Sha256))
                    {
                        ReportUi(
                            0.08f + 0.86f * (totalBytes > 0 ? (float)completedBytes / totalBytes : (float)i / targetFiles.Count),
                            string.Format("Đang kiểm tra tệp có sẵn ({0}/{1})...", i + 1, targetFiles.Count),
                            fileName);
                        string existingHash = ComputeFileSha256(destPath);
                        if (string.Equals(existingHash, item.Sha256, StringComparison.OrdinalIgnoreCase))
                        {
                            completedBytes += item.Size;
                            patchStamps.Add(BuildFileStamp(item.RelativePath, existingFi, existingHash));
                            continue;
                        }
                    }
                }

                string partPath = destPath + ".part";
                string downloadUrl = CombineUrl(manifest.ServerBaseUrl, item.Url);
                bool verified = false;
                string lastErr = string.Empty;

                for (int attempt = 1; attempt <= 3 && !verified; attempt++)
                {
                    ct.ThrowIfCancellationRequested();
                    TryDelete(partPath);

                    try
                    {
                        HttpWebRequest req = (HttpWebRequest)WebRequest.Create(downloadUrl);
                        req.Method = "GET";
                        req.Timeout = 20000;
                        req.ReadWriteTimeout = 30000;
                        req.UserAgent = "WutheringImpactSetup/1.0";

                        using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                        using (Stream netStream = resp.GetResponseStream())
                        using (FileStream fs = new FileStream(partPath, FileMode.Create, FileAccess.Write, FileShare.None, buffer.Length))
                        {
                            long fileWritten = 0;
                            long lastSampleBytes = 0;
                            Stopwatch sw = Stopwatch.StartNew();
                            long lastUiMs = 0;

                            int read;
                            while ((read = netStream.Read(buffer, 0, buffer.Length)) > 0)
                            {
                                ct.ThrowIfCancellationRequested();
                                fs.Write(buffer, 0, read);
                                fileWritten += read;

                                long elapsedMs = sw.ElapsedMilliseconds;
                                if (elapsedMs - lastUiMs >= 150)
                                {
                                    double dtSec = (elapsedMs - lastUiMs) / 1000.0;
                                    if (dtSec > 0.01)
                                    {
                                        double inst = (fileWritten - lastSampleBytes) / dtSec;
                                        smoothedSpeed = smoothedSpeed <= 1.0 ? inst : (smoothedSpeed * 0.65 + inst * 0.35);
                                    }
                                    lastSampleBytes = fileWritten;
                                    lastUiMs = elapsedMs;

                                    long curTotal = completedBytes + fileWritten;
                                    float frac = totalBytes > 0 ? Math.Min(1f, (float)curTotal / totalBytes) : (float)i / targetFiles.Count;
                                    ReportUi(
                                        0.08f + 0.86f * frac,
                                        string.Format("Đang tải v{0} ({1}/{2}): {3}", manifest.GameVersion, i + 1, targetFiles.Count, fileName),
                                        string.Format("{0} / {1}  •  Tốc độ: {2}/s", FormatBytes(curTotal), FormatBytes(totalBytes), FormatBytes((long)smoothedSpeed)));
                                }
                            }
                        }

                        // Xác minh SHA-256
                        ReportUi(
                            0.08f + 0.86f * (totalBytes > 0 ? Math.Min(1f, (float)(completedBytes + item.Size) / totalBytes) : 1f),
                            string.Format("Đang xác minh SHA-256 ({0}/{1})...", i + 1, targetFiles.Count),
                            fileName);

                        string actualSha = ComputeFileSha256(partPath);
                        if (string.IsNullOrEmpty(item.Sha256) || string.Equals(actualSha, item.Sha256, StringComparison.OrdinalIgnoreCase))
                        {
                            if (File.Exists(destPath)) File.Delete(destPath);
                            File.Move(partPath, destPath);
                            FileInfo finalFi = new FileInfo(destPath);
                            patchStamps.Add(BuildFileStamp(item.RelativePath, finalFi, actualSha));
                            verified = true;
                        }
                        else
                        {
                            lastErr = "SHA-256 không khớp cho " + fileName;
                            TryDelete(partPath);
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        TryDelete(partPath);
                        throw;
                    }
                    catch (Exception ex)
                    {
                        lastErr = ex.Message;
                        TryDelete(partPath);
                        if (attempt < 3) Thread.Sleep(1000);
                    }
                }

                if (!verified)
                    throw new IOException(string.Format("Không thể tải tệp '{0}': {1}", fileName, lastErr));

                completedBytes += item.Size;
            }

            // Ghi server_config.json & local_patch_state.json
            ReportUi(0.96f, "Đang ghi cấu hình máy chủ & đồng bộ WAD...", "server_config.json");
            WriteServerConfig(installDir, manifest.ServerBaseUrl, manifest.GameVersion, useCustomWadDir ? wadDir : string.Empty);
            WriteLocalPatchState(installDir, manifest.GameVersion, patchStamps);

            // Tạo shortcut Desktop & Start Menu
            if (createShortcuts)
            {
                ReportUi(0.98f, "Đang tạo lối tắt ngoài Desktop & Start Menu...", "Wuthering Impact");
                string exePath = ResolveClientExePath(installDir);
                if (!string.IsNullOrEmpty(exePath) && File.Exists(exePath))
                {
                    CreateShortcut(
                        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Wuthering Impact.lnk"),
                        exePath,
                        installDir,
                        "Wuthering Impact — Chiến Trường Chiếm Cờ 5v5");

                    string startPrograms = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.Programs),
                        "Wuthering Impact");
                    Directory.CreateDirectory(startPrograms);
                    CreateShortcut(
                        Path.Combine(startPrograms, "Wuthering Impact.lnk"),
                        exePath,
                        installDir,
                        "Wuthering Impact — Chiến Trường Chiếm Cờ 5v5");
                }
            }
        }

        private static string ResolveDestinationPath(string installDir, string wadDir, bool useCustomWadDir, ManifestFileItem item)
        {
            string rel = (item.RelativePath ?? string.Empty).Trim().Replace('\\', '/').TrimStart('/');
            if (rel.Contains(".."))
                throw new InvalidDataException("Đường dẫn tệp không an toàn: " + rel);

            bool isWad = string.Equals(item.Category, "wad", StringComparison.OrdinalIgnoreCase)
                || rel.StartsWith("DATA/FINAL/", StringComparison.OrdinalIgnoreCase);

            if (isWad && useCustomWadDir)
            {
                string sub = rel.StartsWith("DATA/FINAL/", StringComparison.OrdinalIgnoreCase)
                    ? rel.Substring("DATA/FINAL/".Length)
                    : rel;
                return Path.Combine(wadDir, sub.Replace('/', Path.DirectorySeparatorChar));
            }
            return Path.Combine(installDir, rel.Replace('/', Path.DirectorySeparatorChar));
        }

        private static string ResolveClientExePath(string installDir)
        {
            string preferred = Path.Combine(installDir, "WutheringImpact.exe");
            if (File.Exists(preferred)) return preferred;
            if (Directory.Exists(installDir))
            {
                string[] exes = Directory.GetFiles(installDir, "*.exe", SearchOption.TopDirectoryOnly);
                for (int i = 0; i < exes.Length; i++)
                {
                    if (exes[i].IndexOf("UnityCrashHandler", StringComparison.OrdinalIgnoreCase) < 0)
                        return exes[i];
                }
            }
            return preferred;
        }

        private static void WriteServerConfig(string installDir, string serverUrl, string gameVersion, string customWadDir)
        {
            JavaScriptSerializer js = new JavaScriptSerializer();
            Dictionary<string, object> obj = new Dictionary<string, object>();
            obj["serverUrl"] = serverUrl;
            obj["gameVersion"] = gameVersion;
            obj["autoUpdateEnabled"] = true;
            obj["wadDirectory"] = customWadDir ?? string.Empty;
            string json = js.Serialize(obj);
            File.WriteAllText(Path.Combine(installDir, "server_config.json"), json, new UTF8Encoding(false));
        }

        private static Dictionary<string, object> BuildFileStamp(string relPath, FileInfo fi, string sha256)
        {
            Dictionary<string, object> d = new Dictionary<string, object>();
            d["relativePath"] = relPath;
            d["size"] = fi.Length;
            d["lastWriteTicksUtc"] = fi.LastWriteTimeUtc.Ticks;
            d["sha256"] = sha256;
            return d;
        }

        private static void WriteLocalPatchState(string installDir, string gameVersion, List<Dictionary<string, object>> stamps)
        {
            JavaScriptSerializer js = new JavaScriptSerializer();
            Dictionary<string, object> state = new Dictionary<string, object>();
            state["gameVersion"] = gameVersion;
            state["updatedAtUtc"] = DateTime.UtcNow.ToString("O");
            state["files"] = stamps;
            File.WriteAllText(Path.Combine(installDir, "local_patch_state.json"), js.Serialize(state), new UTF8Encoding(false));
        }

        private static PatchManifestInfo FetchManifestFromAnyServer(CancellationToken ct)
        {
            Exception lastEx = null;
            for (int i = 0; i < Program.ServerCandidates.Length; i++)
            {
                ct.ThrowIfCancellationRequested();
                string baseUrl = Program.ServerCandidates[i].TrimEnd('/');
                try
                {
                    HttpWebRequest req = (HttpWebRequest)WebRequest.Create(baseUrl + "/api/patch/manifest");
                    req.Method = "GET";
                    req.Timeout = 8000;
                    req.Accept = "application/json";
                    req.UserAgent = "WutheringImpactSetup/1.0";

                    string json;
                    using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                    using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    {
                        json = sr.ReadToEnd();
                    }

                    JavaScriptSerializer js = new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024 };
                    Dictionary<string, object> root = js.Deserialize<Dictionary<string, object>>(json);
                    if (root == null) throw new InvalidDataException("Manifest rỗng.");

                    PatchManifestInfo info = new PatchManifestInfo
                    {
                        ServerBaseUrl = baseUrl,
                        GameVersion = ReadStr(root, "gameVersion", "1.0.0"),
                        ReleaseNotes = ReadStr(root, "releaseNotes", string.Empty),
                        TotalBytes = ReadLong(root, "totalBytes", 0)
                    };

                    ArrayList filesArr = root.ContainsKey("files") ? root["files"] as ArrayList : null;
                    if (filesArr != null)
                    {
                        foreach (object rawObj in filesArr)
                        {
                            Dictionary<string, object> f = rawObj as Dictionary<string, object>;
                            if (f == null) continue;
                            ManifestFileItem item = new ManifestFileItem
                            {
                                RelativePath = ReadStr(f, "relativePath", string.Empty),
                                Category = ReadStr(f, "category", "core"),
                                Size = ReadLong(f, "size", 0),
                                Sha256 = ReadStr(f, "sha256", string.Empty),
                                Url = ReadStr(f, "url", string.Empty)
                            };
                            if (string.IsNullOrEmpty(item.RelativePath)) continue;
                            info.Files.Add(item);
                            if (string.Equals(item.Category, "wad", StringComparison.OrdinalIgnoreCase))
                                info.WadBytes += item.Size;
                            else
                                info.CoreBytes += item.Size;
                        }
                    }
                    return info;
                }
                catch (Exception ex)
                {
                    lastEx = ex;
                }
            }
            throw lastEx ?? new Exception("Không thể kết nối máy chủ cập nhật.");
        }

        private static string ReadStr(Dictionary<string, object> dict, string key, string fallback)
        {
            object val;
            if (dict != null && dict.TryGetValue(key, out val) && val != null)
                return Convert.ToString(val);
            return fallback;
        }

        private static long ReadLong(Dictionary<string, object> dict, string key, long fallback)
        {
            object val;
            if (dict != null && dict.TryGetValue(key, out val) && val != null)
            {
                try { return Convert.ToInt64(val); } catch { }
            }
            return fallback;
        }

        private static string CombineUrl(string baseUrl, string relUrl)
        {
            if (string.IsNullOrEmpty(relUrl)) return baseUrl;
            if (relUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || relUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                return relUrl;
            return relUrl.StartsWith("/") ? baseUrl + relUrl : baseUrl + "/" + relUrl;
        }

        private static string ComputeFileSha256(string path)
        {
            using (SHA256 sha = SHA256.Create())
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 256 * 1024))
            {
                byte[] hash = sha.ComputeHash(fs);
                StringBuilder sb = new StringBuilder(hash.Length * 2);
                for (int i = 0; i < hash.Length; i++) sb.Append(hash[i].ToString("x2"));
                return sb.ToString();
            }
        }

        private static bool CanWriteToTargetPath(string dirPath)
        {
            try
            {
                string existing = dirPath;
                while (!string.IsNullOrEmpty(existing) && !Directory.Exists(existing))
                {
                    DirectoryInfo parent = Directory.GetParent(existing);
                    existing = parent != null ? parent.FullName : string.Empty;
                }
                if (string.IsNullOrEmpty(existing)) return false;

                string probe = Path.Combine(existing, ".wi_write_probe_" + Guid.NewGuid().ToString("N") + ".tmp");
                using (FileStream fs = File.Create(probe)) { }
                File.Delete(probe);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static bool IsProcessElevated()
        {
            try
            {
                using (WindowsIdentity id = WindowsIdentity.GetCurrent())
                {
                    WindowsPrincipal p = new WindowsPrincipal(id);
                    return p.IsInRole(WindowsBuiltInRole.Administrator);
                }
            }
            catch { return false; }
        }

        private static bool RelaunchElevated(string installDir, string wadDir, bool customWad, bool downloadWads, bool shortcut)
        {
            try
            {
                string args = string.Format(
                    "--autostart --installDir \"{0}\" --wadDir \"{1}\" --customWad {2} --downloadWads {3} --shortcut {4}",
                    installDir, wadDir, customWad ? "1" : "0", downloadWads ? "1" : "0", shortcut ? "1" : "0");
                ProcessStartInfo psi = new ProcessStartInfo
                {
                    FileName = Application.ExecutablePath,
                    Arguments = args,
                    UseShellExecute = true,
                    Verb = "runas"
                };
                Process.Start(psi);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static void GrantUsersModifyPermission(string folderPath)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo
                {
                    FileName = "icacls.exe",
                    Arguments = string.Format("\"{0}\" /grant *S-1-5-32-545:(OI)(CI)M /T /C /Q", folderPath),
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden
                };
                using (Process p = Process.Start(psi))
                {
                    if (p != null) p.WaitForExit(15000);
                }
            }
            catch { }
        }

        private static void CreateShortcut(string shortcutPath, string targetExe, string workDir, string description)
        {
            try
            {
                Type shellType = Type.GetTypeFromProgID("WScript.Shell");
                if (shellType == null) return;
                object shell = Activator.CreateInstance(shellType);
                object shortcut = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { shortcutPath });
                Type scType = shortcut.GetType();
                scType.InvokeMember("TargetPath", BindingFlags.SetProperty, null, shortcut, new object[] { targetExe });
                scType.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, shortcut, new object[] { workDir });
                scType.InvokeMember("Description", BindingFlags.SetProperty, null, shortcut, new object[] { description });
                scType.InvokeMember("IconLocation", BindingFlags.SetProperty, null, shortcut, new object[] { targetExe + ",0" });
                scType.InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, null);
            }
            catch { }
        }

        private void LaunchInstalledGameAndExit()
        {
            try
            {
                if (!string.IsNullOrEmpty(installedExePath) && File.Exists(installedExePath))
                {
                    ProcessStartInfo psi = new ProcessStartInfo
                    {
                        FileName = installedExePath,
                        WorkingDirectory = Path.GetDirectoryName(installedExePath),
                        UseShellExecute = true
                    };
                    Process.Start(psi);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Không thể mở game: " + ex.Message, "Wuthering Impact", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            Close();
        }

        private void ReportUi(float progress01, string stage, string detail)
        {
            if (IsDisposed) return;
            if (InvokeRequired)
            {
                try { BeginInvoke(new Action(delegate { ReportUi(progress01, stage, detail); })); } catch { }
                return;
            }
            progressBar.Progress = progress01;
            lblPercent.Text = string.Format("{0}%", (int)Math.Round(Math.Max(0f, Math.Min(1f, progress01)) * 100f));
            lblStage.Text = stage ?? string.Empty;
            lblDetail.Text = detail ?? string.Empty;
        }

        private static void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch { }
        }

        private static string FormatBytes(long bytes)
        {
            if (bytes < 1024L) return bytes + " B";
            if (bytes < 1024L * 1024L) return (bytes / 1024.0).ToString("F1") + " KB";
            if (bytes < 1024L * 1024L * 1024L) return (bytes / (1024.0 * 1024.0)).ToString("F2") + " MB";
            return (bytes / (1024.0 * 1024.0 * 1024.0)).ToString("F2") + " GB";
        }
    }
}
