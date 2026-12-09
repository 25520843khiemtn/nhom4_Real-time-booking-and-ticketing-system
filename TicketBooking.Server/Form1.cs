using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using System.Xml.Linq;

namespace TicketBooking.Server
{
    public partial class Form1 : Form
    {
        private enum LogFilterMode
        {
            All,
            BookingAndQr,
            ClusterSync,
            OtpAndAi,
            WarningsAndErrors
        }

        private const int MaxBufferedLogs = 1500;

        private readonly TcpServer _server;
        private readonly List<string> _logHistory = new List<string>();

        private CyberHeaderBanner _headerBanner;
        private PulseStatusBadge _statusBadge;
        private Label _lblHeaderSubtitle;

        private Label _lblKpiClientsValue;
        private LiveActivitySparkline _sparkline;
        private Label _lblKpiDbValue;
        private Label _lblKpiDbSub;
        private Label _lblKpiNetValue;
        private LinkLabel _lnkKpiQrUrl;
        private Label _lblKpiStatsValue;
        private Label _lblKpiStatsSub;

        private Button _btnFilterAll;
        private Button _btnFilterBooking;
        private Button _btnFilterSync;
        private Button _btnFilterOtpAi;
        private Button _btnFilterErrors;
        private Button _btnClearLog;
        private Button _btnOpenLogFile;

        private Timer _pulseTimer;
        private Timer _sparklineTimer;
        private float _pulsePhase;
        private DateTime? _startedAtUtc;
        private bool _isRunning;
        private int _currentClients;
        private int _eventsSinceLastTick;
        private int _soldTicketsCount;
        private int _clusterSyncCount;
        private int _aiGuardBlockCount;
        private int _totalEventsCount;
        private LogFilterMode _activeFilter = LogFilterMode.All;

        public Form1()
        {
            InitializeComponent();
            _server = new TcpServer();
            _server.OnLog += AppendLog;
            _server.OnClientCountChanged += UpdateClientCount;
            btnStop.Enabled = false;

            LoadDefaultsFromConfig();
            BuildModernDashboardLayout();
            StartDashboardTimers();
            RefreshStaticIndicators();

            FormClosing += Form1_FormClosing;
        }

        private void BuildModernDashboardLayout()
        {
            SuspendLayout();

            Text = "TicketBooking Server — Control Center";
            BackColor = ServerTheme.BgCanvas;
            ForeColor = ServerTheme.TextPrimary;
            Font = new Font("Segoe UI", 9.75F, FontStyle.Regular);
            ClientSize = new Size(1220, 760);
            MinimumSize = new Size(1060, 660);
            StartPosition = FormStartPosition.CenterScreen;
            DoubleBuffered = true;

            // Tách các control Designer khỏi Form gốc trước khi xếp lại vào layout hiện đại
            Controls.Clear();

            // 1. HEADER BANNER GRADIENT + LOGO VECTOR + LED PULSE
            _headerBanner = new CyberHeaderBanner
            {
                Size = new Size(1220, 76),
                Dock = DockStyle.Top
            };

            Label lblMainTitle = new Label
            {
                Text = "TICKET BOOKING SERVER NODE",
                Font = new Font("Segoe UI", 15F, FontStyle.Bold),
                ForeColor = ServerTheme.TextPrimary,
                BackColor = Color.Transparent,
                AutoSize = true,
                Location = new Point(82, 13)
            };

            _lblHeaderSubtitle = new Label
            {
                Text = "Real-Time Distributed Cinema Cluster  •  TLS 1.2  •  QR Payment  •  Gmail OTP  •  AI Guard",
                Font = new Font("Segoe UI", 9F, FontStyle.Regular),
                ForeColor = ServerTheme.AccentCyan,
                BackColor = Color.Transparent,
                AutoSize = true,
                Location = new Point(84, 42)
            };

            _statusBadge = new PulseStatusBadge
            {
                Location = new Point(_headerBanner.Width - 258, 18),
                Anchor = AnchorStyles.Top | AnchorStyles.Right
            };

            _headerBanner.Controls.Add(lblMainTitle);
            _headerBanner.Controls.Add(_lblHeaderSubtitle);
            _headerBanner.Controls.Add(_statusBadge);

            // 2. HÀNG 4 THẺ KPI BO GÓC + BIỂU ĐỒ SÓNG HOẠT ĐỘNG LIVE
            Panel pnlKpiHost = new Panel
            {
                Dock = DockStyle.Top,
                Height = 114,
                BackColor = ServerTheme.BgCanvas,
                Padding = new Padding(18, 12, 18, 6)
            };

            TableLayoutPanel tblKpi = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 4,
                RowCount = 1,
                BackColor = Color.Transparent
            };
            for (int i = 0; i < 4; i++)
                tblKpi.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25F));
            tblKpi.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            // KPI 1: Clients + Sparkline
            RoundedCardPanel cardClients = CreateKpiCard("CLIENT ĐANG KẾT NỐI", ServerTheme.AccentCyan);
            _lblKpiClientsValue = new Label
            {
                Text = "0",
                Font = new Font("Segoe UI", 24F, FontStyle.Bold),
                ForeColor = ServerTheme.AccentCyan,
                BackColor = Color.Transparent,
                Location = new Point(16, 30),
                AutoSize = true
            };
            lblClients.Visible = false; // Giữ reference control Designer nhưng hiển thị qua KPI lớn
            _sparkline = new LiveActivitySparkline
            {
                LineColor = ServerTheme.AccentCyan,
                Location = new Point(100, 32),
                Size = new Size(165, 48),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom
            };
            cardClients.Controls.Add(_lblKpiClientsValue);
            cardClients.Controls.Add(_sparkline);

            // KPI 2: Storage & Security
            RoundedCardPanel cardDb = CreateKpiCard("LƯU TRỮ & BẢO MẬT", ServerTheme.AccentEmerald);
            _lblKpiDbValue = new Label
            {
                Text = "SQL SERVER",
                Font = new Font("Segoe UI", 14.5F, FontStyle.Bold),
                ForeColor = ServerTheme.AccentEmerald,
                BackColor = Color.Transparent,
                Location = new Point(16, 32),
                Size = new Size(250, 28),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            };
            _lblKpiDbSub = new Label
            {
                Text = "TLS 1.2  •  BCrypt  •  Auto-Refresh",
                Font = new Font("Segoe UI", 8.5F, FontStyle.Regular),
                ForeColor = ServerTheme.TextSecondary,
                BackColor = Color.Transparent,
                Location = new Point(16, 62),
                Size = new Size(250, 20),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            };
            cardDb.Controls.Add(_lblKpiDbValue);
            cardDb.Controls.Add(_lblKpiDbSub);

            // KPI 3: Network & QR Payment
            RoundedCardPanel cardNet = CreateKpiCard("CỔNG MẠNG & QR HTTP", ServerTheme.AccentIndigo);
            _lblKpiNetValue = new Label
            {
                Text = "TCP :8001  |  QR :9001",
                Font = new Font("Consolas", 12.5F, FontStyle.Bold),
                ForeColor = ServerTheme.TextPrimary,
                BackColor = Color.Transparent,
                Location = new Point(16, 34),
                Size = new Size(250, 24),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            };
            _lnkKpiQrUrl = new LinkLabel
            {
                Text = "Đang chờ khởi động cổng QR...",
                Font = new Font("Segoe UI", 8.5F, FontStyle.Regular),
                LinkColor = ServerTheme.AccentCyan,
                ActiveLinkColor = Color.White,
                VisitedLinkColor = ServerTheme.AccentCyan,
                LinkBehavior = LinkBehavior.HoverUnderline,
                BackColor = Color.Transparent,
                Location = new Point(16, 61),
                Size = new Size(255, 22),
                AutoEllipsis = true,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            };
            _lnkKpiQrUrl.LinkClicked += LnkKpiQrUrl_LinkClicked;
            cardNet.Controls.Add(_lblKpiNetValue);
            cardNet.Controls.Add(_lnkKpiQrUrl);

            // KPI 4: Session Telemetry
            RoundedCardPanel cardStats = CreateKpiCard("THỐNG KÊ PHIÊN CHẠY", ServerTheme.AccentAmber);
            _lblKpiStatsValue = new Label
            {
                Text = "0 vé  •  0 sync",
                Font = new Font("Segoe UI", 14.5F, FontStyle.Bold),
                ForeColor = ServerTheme.AccentAmber,
                BackColor = Color.Transparent,
                Location = new Point(16, 32),
                Size = new Size(250, 28),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            };
            _lblKpiStatsSub = new Label
            {
                Text = "AI Guard chặn: 0  |  Tổng log: 0",
                Font = new Font("Segoe UI", 8.5F, FontStyle.Regular),
                ForeColor = ServerTheme.TextSecondary,
                BackColor = Color.Transparent,
                Location = new Point(16, 62),
                Size = new Size(250, 20),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            };
            cardStats.Controls.Add(_lblKpiStatsValue);
            cardStats.Controls.Add(_lblKpiStatsSub);

            tblKpi.Controls.Add(cardClients, 0, 0);
            tblKpi.Controls.Add(cardDb, 1, 0);
            tblKpi.Controls.Add(cardNet, 2, 0);
            tblKpi.Controls.Add(cardStats, 3, 0);
            pnlKpiHost.Controls.Add(tblKpi);

            // 3. THẺ CẤU HÌNH & ĐIỀU KHIỂN SERVER NODE
            Panel pnlConfigHost = new Panel
            {
                Dock = DockStyle.Top,
                Height = 136,
                BackColor = ServerTheme.BgCanvas,
                Padding = new Padding(18, 6, 18, 8)
            };

            RoundedCardPanel cardConfig = new RoundedCardPanel
            {
                Size = new Size(1184, 122),
                Dock = DockStyle.Fill,
                CardBackColor = ServerTheme.BgSurface,
                BorderColor = ServerTheme.BorderSubtle,
                CornerRadius = 12
            };

            // Styling các nhãn & textbox gốc của Designer
            label1.Text = "SERVER ID";
            label2.Text = "PORT TCP";
            label3.Text = "CLUSTER PEERS (CSV)";
            label4.Text = "SQL CONNECTION STRING (ĐỂ TRỐNG = RAM MODE)";

            StyleFieldLabel(label1, new Point(18, 12));
            StyleFieldLabel(label2, new Point(186, 12));
            StyleFieldLabel(label3, new Point(304, 12));
            StyleFieldLabel(label4, new Point(18, 66));

            ServerTheme.StyleDarkTextBox(txtServerId);
            txtServerId.Location = new Point(18, 30);
            txtServerId.Size = new Size(154, 26);

            ServerTheme.StyleDarkTextBox(txtPort);
            txtPort.Location = new Point(186, 30);
            txtPort.Size = new Size(104, 26);

            ServerTheme.StyleDarkTextBox(txtPeers);
            txtPeers.Location = new Point(304, 30);
            txtPeers.Size = new Size(290, 26);

            ServerTheme.StyleDarkTextBox(txtSqlConn);
            txtSqlConn.Location = new Point(18, 84);
            txtSqlConn.Size = new Size(cardConfig.Width - 36, 26);
            txtSqlConn.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;

            txtPort.TextChanged += (s, e) => RefreshStaticIndicators();
            txtServerId.TextChanged += (s, e) => RefreshStaticIndicators();
            txtSqlConn.TextChanged += (s, e) => RefreshStaticIndicators();

            // 3 Nút hành động chính (tái sử dụng btnStart, btnStop, btnShowtimeAdmin của Designer)
            btnStart.Text = "▶  Khởi động Server";
            btnStart.Font = new Font("Segoe UI", 9.5F, FontStyle.Bold);
            btnStart.Size = new Size(168, 36);
            btnStart.Location = new Point(cardConfig.Width - 538, 22);
            btnStart.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            ServerTheme.StyleCyberButton(btnStart, ServerTheme.AccentEmerald, Color.FromArgb(5, 150, 105));

            btnStop.Text = "■  Dừng Server";
            btnStop.Font = new Font("Segoe UI", 9.5F, FontStyle.Bold);
            btnStop.Size = new Size(146, 36);
            btnStop.Location = new Point(cardConfig.Width - 360, 22);
            btnStop.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            ServerTheme.StyleCyberButton(btnStop, ServerTheme.AccentRed, Color.FromArgb(220, 38, 38));

            btnShowtimeAdmin.Text = "Quản lý suất chiếu";
            btnShowtimeAdmin.Font = new Font("Segoe UI", 9.5F, FontStyle.Bold);
            btnShowtimeAdmin.Size = new Size(186, 36);
            btnShowtimeAdmin.Location = new Point(cardConfig.Width - 204, 22);
            btnShowtimeAdmin.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            ServerTheme.StyleCyberButton(btnShowtimeAdmin, Color.FromArgb(79, 70, 229), Color.FromArgb(67, 56, 202));

            cardConfig.Controls.Add(label1);
            cardConfig.Controls.Add(label2);
            cardConfig.Controls.Add(label3);
            cardConfig.Controls.Add(label4);
            cardConfig.Controls.Add(txtServerId);
            cardConfig.Controls.Add(txtPort);
            cardConfig.Controls.Add(txtPeers);
            cardConfig.Controls.Add(txtSqlConn);
            cardConfig.Controls.Add(btnStart);
            cardConfig.Controls.Add(btnStop);
            cardConfig.Controls.Add(btnShowtimeAdmin);
            pnlConfigHost.Controls.Add(cardConfig);

            // 4. CONSOLE LOG THỜI GIAN THỰC CÓ TÔ MÀU + BỘ LỌC NHANH
            Panel pnlLogHost = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = ServerTheme.BgCanvas,
                Padding = new Padding(18, 4, 18, 16)
            };

            RoundedCardPanel cardLog = new RoundedCardPanel
            {
                Dock = DockStyle.Fill,
                CardBackColor = ServerTheme.BgSurface,
                BorderColor = ServerTheme.BorderSubtle,
                CornerRadius = 12,
                Padding = new Padding(12, 10, 12, 12)
            };

            Panel pnlLogToolbar = new Panel
            {
                Size = new Size(1160, 38),
                Dock = DockStyle.Top,
                BackColor = Color.Transparent
            };

            Label lblConsoleTitle = new Label
            {
                Text = "●  LIVE EVENT CONSOLE",
                Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
                ForeColor = ServerTheme.AccentCyan,
                BackColor = Color.Transparent,
                AutoSize = true,
                Location = new Point(2, 9)
            };

            FlowLayoutPanel flpFilters = new FlowLayoutPanel
            {
                Location = new Point(178, 3),
                Size = new Size(730, 32),
                BackColor = Color.Transparent,
                WrapContents = false,
                FlowDirection = FlowDirection.LeftToRight,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            };

            _btnFilterAll = CreateFilterPill("Tất cả", LogFilterMode.All);
            _btnFilterBooking = CreateFilterPill("Đặt vé & QR", LogFilterMode.BookingAndQr);
            _btnFilterSync = CreateFilterPill("Cluster Sync", LogFilterMode.ClusterSync);
            _btnFilterOtpAi = CreateFilterPill("OTP & AI", LogFilterMode.OtpAndAi);
            _btnFilterErrors = CreateFilterPill("Cảnh báo / Lỗi", LogFilterMode.WarningsAndErrors);

            flpFilters.Controls.Add(_btnFilterAll);
            flpFilters.Controls.Add(_btnFilterBooking);
            flpFilters.Controls.Add(_btnFilterSync);
            flpFilters.Controls.Add(_btnFilterOtpAi);
            flpFilters.Controls.Add(_btnFilterErrors);

            _btnClearLog = new Button
            {
                Text = "Xóa hiển thị",
                Font = new Font("Segoe UI", 8.5F, FontStyle.Bold),
                Size = new Size(102, 28),
                Location = new Point(pnlLogToolbar.Width - 220, 4),
                Anchor = AnchorStyles.Top | AnchorStyles.Right
            };
            ServerTheme.StyleCyberButton(_btnClearLog, Color.FromArgb(30, 41, 59), Color.FromArgb(51, 65, 85), ServerTheme.BorderSubtle);
            _btnClearLog.Click += (s, e) =>
            {
                _logHistory.Clear();
                rtbLog.Clear();
            };

            _btnOpenLogFile = new Button
            {
                Text = "Mở file log",
                Font = new Font("Segoe UI", 8.5F, FontStyle.Bold),
                Size = new Size(106, 28),
                Location = new Point(pnlLogToolbar.Width - 110, 4),
                Anchor = AnchorStyles.Top | AnchorStyles.Right
            };
            ServerTheme.StyleCyberButton(_btnOpenLogFile, Color.FromArgb(30, 41, 59), Color.FromArgb(51, 65, 85), ServerTheme.BorderSubtle);
            _btnOpenLogFile.Click += BtnOpenLogFile_Click;

            pnlLogToolbar.Controls.Add(lblConsoleTitle);
            pnlLogToolbar.Controls.Add(flpFilters);
            pnlLogToolbar.Controls.Add(_btnClearLog);
            pnlLogToolbar.Controls.Add(_btnOpenLogFile);

            Panel pnlTerminalFrame = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = ServerTheme.BgTerminal,
                Padding = new Padding(8, 6, 8, 6)
            };

            rtbLog.Dock = DockStyle.Fill;
            rtbLog.BackColor = ServerTheme.BgTerminal;
            rtbLog.ForeColor = ServerTheme.TextPrimary;
            rtbLog.BorderStyle = BorderStyle.None;
            rtbLog.ReadOnly = true;
            rtbLog.WordWrap = false;
            rtbLog.ScrollBars = RichTextBoxScrollBars.Both;
            rtbLog.Font = new Font("Consolas", 9.5F, FontStyle.Regular);
            pnlTerminalFrame.Controls.Add(rtbLog);

            cardLog.Controls.Add(pnlTerminalFrame);
            cardLog.Controls.Add(pnlLogToolbar);
            pnlLogHost.Controls.Add(cardLog);

            // Thứ tự Add ngược cho WinForms Dock (Fill add trước, Top add sau)
            Controls.Add(pnlLogHost);
            Controls.Add(pnlConfigHost);
            Controls.Add(pnlKpiHost);
            Controls.Add(_headerBanner);
            Controls.Add(lblClients);

            UpdateFilterPillStyles();
            ResumeLayout(true);
        }

        private RoundedCardPanel CreateKpiCard(string title, Color accentColor)
        {
            RoundedCardPanel card = new RoundedCardPanel
            {
                Size = new Size(284, 96),
                Dock = DockStyle.Fill,
                Margin = new Padding(6, 0, 6, 0),
                CardBackColor = ServerTheme.BgCard,
                BorderColor = ServerTheme.BorderSubtle,
                AccentBarColor = accentColor,
                ShowLeftAccentBar = true,
                CornerRadius = 11
            };

            Label lblTitle = new Label
            {
                Text = title,
                Font = new Font("Segoe UI", 8F, FontStyle.Bold),
                ForeColor = ServerTheme.TextSecondary,
                BackColor = Color.Transparent,
                Location = new Point(16, 11),
                AutoSize = true
            };
            card.Controls.Add(lblTitle);
            return card;
        }

        private static void StyleFieldLabel(Label lbl, Point location)
        {
            lbl.Location = location;
            lbl.AutoSize = true;
            lbl.Font = new Font("Segoe UI", 7.8F, FontStyle.Bold);
            lbl.ForeColor = ServerTheme.TextSecondary;
            lbl.BackColor = Color.Transparent;
        }

        private Button CreateFilterPill(string text, LogFilterMode mode)
        {
            Button btn = new Button
            {
                Text = text,
                Tag = mode,
                Font = new Font("Segoe UI", 8.5F, FontStyle.Bold),
                Margin = new Padding(0, 1, 6, 0),
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = new Padding(8, 2, 8, 2),
                Height = 28,
                FlatStyle = FlatStyle.Flat,
                Cursor = Cursors.Hand,
                UseVisualStyleBackColor = false
            };
            btn.Click += (s, e) =>
            {
                _activeFilter = mode;
                UpdateFilterPillStyles();
                RebuildFilteredConsole();
            };
            return btn;
        }

        private void UpdateFilterPillStyles()
        {
            Button[] pills = { _btnFilterAll, _btnFilterBooking, _btnFilterSync, _btnFilterOtpAi, _btnFilterErrors };
            foreach (Button pill in pills)
            {
                if (pill == null) continue;
                bool active = pill.Tag is LogFilterMode && (LogFilterMode)pill.Tag == _activeFilter;
                pill.BackColor = active ? Color.FromArgb(14, 116, 144) : Color.FromArgb(24, 36, 56);
                pill.ForeColor = active ? Color.White : ServerTheme.TextSecondary;
                pill.FlatAppearance.BorderSize = 1;
                pill.FlatAppearance.BorderColor = active ? ServerTheme.AccentCyan : ServerTheme.BorderSubtle;
                pill.FlatAppearance.MouseOverBackColor = active ? Color.FromArgb(8, 145, 178) : Color.FromArgb(36, 52, 79);
            }
        }

        private void StartDashboardTimers()
        {
            _pulseTimer = new Timer { Interval = 120 };
            _pulseTimer.Tick += (s, e) =>
            {
                _pulsePhase += 0.22F;
                if (_pulsePhase > (float)(Math.PI * 200)) _pulsePhase = 0F;

                if (_headerBanner != null) _headerBanner.PulsePhase = _pulsePhase;
                if (_statusBadge != null)
                {
                    if (_isRunning && _startedAtUtc.HasValue)
                    {
                        TimeSpan elapsed = DateTime.UtcNow - _startedAtUtc.Value;
                        _statusBadge.UptimeText = string.Format("{0:D2}:{1:D2}:{2:D2}", (int)elapsed.TotalHours, elapsed.Minutes, elapsed.Seconds);
                    }
                    _statusBadge.StepPulse(_pulsePhase);
                }
            };
            _pulseTimer.Start();

            _sparklineTimer = new Timer { Interval = 1500 };
            _sparklineTimer.Tick += (s, e) =>
            {
                int sample = _isRunning ? (_currentClients + _eventsSinceLastTick) : 0;
                _eventsSinceLastTick = 0;
                if (_sparkline != null) _sparkline.PushSample(sample);
            };
            _sparklineTimer.Start();
        }

        private void RefreshStaticIndicators()
        {
            string sid = string.IsNullOrWhiteSpace(txtServerId.Text) ? "Server-1" : txtServerId.Text.Trim();
            int port;
            bool validPort = int.TryParse(txtPort.Text.Trim(), out port) && port >= 1 && port <= 65535;
            int qrPort = _isRunning && _server.PaymentHttpPort > 0
                ? _server.PaymentHttpPort
                : (validPort && port + 1000 <= 65535 ? port + 1000 : 9001);

            Text = string.Format("TicketBooking Server — {0} ({1})", sid, _isRunning ? "ONLINE" : "STANDBY");

            bool useSql = !string.IsNullOrWhiteSpace(txtSqlConn.Text);
            if (_lblKpiDbValue != null)
            {
                _lblKpiDbValue.Text = useSql ? "SQL SERVER" : "IN-MEMORY RAM";
                _lblKpiDbValue.ForeColor = useSql ? ServerTheme.AccentEmerald : ServerTheme.AccentAmber;
            }
            if (_lblKpiDbSub != null)
            {
                _lblKpiDbSub.Text = useSql
                    ? "Shared DB  •  TLS 1.2  •  Auto-Refresh"
                    : "Chế độ RAM tạm  •  TLS 1.2";
            }

            if (_lblKpiNetValue != null)
            {
                _lblKpiNetValue.Text = string.Format("TCP :{0}  |  QR :{1}", validPort ? port.ToString() : "----", qrPort);
            }

            if (_lnkKpiQrUrl != null)
            {
                if (_isRunning && !string.IsNullOrWhiteSpace(_server.PaymentBaseUrl))
                {
                    _lnkKpiQrUrl.Text = _server.PaymentBaseUrl + "/pay/<token>  (Copy)";
                }
                else
                {
                    _lnkKpiQrUrl.Text = "Chờ khởi động cổng thanh toán QR...";
                }
            }
        }

        private void LnkKpiQrUrl_LinkClicked(object sender, LinkLabelLinkClickedEventArgs e)
        {
            if (_isRunning && !string.IsNullOrWhiteSpace(_server.PaymentBaseUrl))
            {
                try
                {
                    Clipboard.SetText(_server.PaymentBaseUrl);
                    AppendLog("[UI] Đã copy địa chỉ gốc QR Payment: " + _server.PaymentBaseUrl);
                }
                catch
                {
                }
            }
        }

        private void BtnOpenLogFile_Click(object sender, EventArgs e)
        {
            string sid = string.IsNullOrWhiteSpace(txtServerId.Text) ? "Server-1" : txtServerId.Text.Trim();
            string logPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "log_" + sid + ".txt");
            if (!File.Exists(logPath))
            {
                MessageBox.Show("Chưa có file log tại: " + logPath, "Thông báo", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            try
            {
                Process.Start(new ProcessStartInfo { FileName = logPath, UseShellExecute = true });
            }
            catch (Exception ex)
            {
                MessageBox.Show("Không mở được file log: " + ex.Message, "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void LoadDefaultsFromConfig()
        {
            try
            {
                string baseDir = AppDomain.CurrentDomain.BaseDirectory;
                string[] candidates =
                {
                    Path.Combine(baseDir, "TicketBooking.Server.exe.config"),
                    Path.Combine(baseDir, AppDomain.CurrentDomain.FriendlyName + ".config")
                };

                string configPath = candidates.FirstOrDefault(File.Exists);
                if (string.IsNullOrWhiteSpace(configPath)) return;

                XDocument doc = XDocument.Load(configPath);
                Dictionary<string, string> settings = doc
                    .Descendants("appSettings")
                    .Elements("add")
                    .Where(e => !string.IsNullOrWhiteSpace((string)e.Attribute("key")))
                    .ToDictionary(
                        e => ((string)e.Attribute("key")).Trim(),
                        e => (string)e.Attribute("value") ?? string.Empty,
                        StringComparer.OrdinalIgnoreCase);

                string val;
                if (settings.TryGetValue("DefaultServerId", out val) && !string.IsNullOrWhiteSpace(val))
                    txtServerId.Text = val.Trim();
                if (settings.TryGetValue("DefaultPort", out val) && !string.IsNullOrWhiteSpace(val))
                    txtPort.Text = val.Trim();
                if (settings.TryGetValue("DefaultPeers", out val) && !string.IsNullOrWhiteSpace(val))
                    txtPeers.Text = val.Trim();
                if (settings.TryGetValue("DefaultSqlConnectionString", out val) && !string.IsNullOrWhiteSpace(val))
                    txtSqlConn.Text = val.Trim();
            }
            catch
            {
            }
        }

        private void SetConfigInputsEnabled(bool enabled)
        {
            txtServerId.ReadOnly = !enabled;
            txtPort.ReadOnly = !enabled;
            txtPeers.ReadOnly = !enabled;
            txtSqlConn.ReadOnly = !enabled;

            Color bg = enabled ? ServerTheme.BgInput : Color.FromArgb(17, 24, 39);
            Color fg = enabled ? ServerTheme.TextPrimary : ServerTheme.TextSecondary;
            txtServerId.BackColor = bg; txtServerId.ForeColor = fg;
            txtPort.BackColor = bg; txtPort.ForeColor = fg;
            txtPeers.BackColor = bg; txtPeers.ForeColor = fg;
            txtSqlConn.BackColor = bg; txtSqlConn.ForeColor = fg;
        }

        private void btnStart_Click(object sender, EventArgs e)
        {
            int port;
            if (!int.TryParse(txtPort.Text.Trim(), out port) || port < 1 || port > 65535)
            {
                MessageBox.Show("Port không hợp lệ! Vui lòng nhập số từ 1 đến 65535.", "Cảnh báo", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            try
            {
                string serverId = txtServerId.Text.Trim();
                string peers = txtPeers.Text.Trim();
                string sqlConn = txtSqlConn.Text.Trim();

                _server.Start(serverId, "0.0.0.0", port, peers, sqlConn);

                _isRunning = true;
                _startedAtUtc = DateTime.UtcNow;
                btnStart.Enabled = false;
                btnStop.Enabled = true;
                SetConfigInputsEnabled(false);

                if (_headerBanner != null) _headerBanner.IsOnline = true;
                if (_statusBadge != null) _statusBadge.IsOnline = true;
                RefreshStaticIndicators();
            }
            catch (Exception ex)
            {
                MessageBox.Show("Không thể khởi động Server: " + ex.Message, "Lỗi khởi động", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void btnStop_Click(object sender, EventArgs e)
        {
            _server.Stop();
            _isRunning = false;
            _startedAtUtc = null;
            btnStart.Enabled = true;
            btnStop.Enabled = false;
            SetConfigInputsEnabled(true);

            if (_headerBanner != null) _headerBanner.IsOnline = false;
            if (_statusBadge != null)
            {
                _statusBadge.IsOnline = false;
                _statusBadge.UptimeText = "00:00:00";
            }
            RefreshStaticIndicators();
        }

        private void Form1_FormClosing(object sender, FormClosingEventArgs e)
        {
            try
            {
                if (_pulseTimer != null) { _pulseTimer.Stop(); _pulseTimer.Dispose(); }
                if (_sparklineTimer != null) { _sparklineTimer.Stop(); _sparklineTimer.Dispose(); }
                _server.Stop();
            }
            catch
            {
            }
        }

        private void AppendLog(string text)
        {
            if (IsDisposed || Disposing || !IsHandleCreated) return;
            try
            {
                if (rtbLog.InvokeRequired)
                {
                    rtbLog.BeginInvoke(new Action<string>(AppendLog), text);
                    return;
                }
                if (rtbLog.IsDisposed) return;

                string line = text ?? string.Empty;
                _logHistory.Add(line);
                if (_logHistory.Count > MaxBufferedLogs)
                {
                    _logHistory.RemoveAt(0);
                }

                UpdateTelemetryFromLog(line);

                if (MatchesFilter(line, _activeFilter))
                {
                    AppendColoredLogLine(line);
                }
            }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        private void UpdateTelemetryFromLog(string line)
        {
            _totalEventsCount++;
            _eventsSinceLastTick++;

            if (line.IndexOf("[BUY_SUCCESS]", StringComparison.OrdinalIgnoreCase) >= 0)
                _soldTicketsCount++;
            else if (line.IndexOf("[CLUSTER_SYNC]", StringComparison.OrdinalIgnoreCase) >= 0)
                _clusterSyncCount++;
            else if (line.IndexOf("[AI_GUARD]", StringComparison.OrdinalIgnoreCase) >= 0)
                _aiGuardBlockCount++;

            if (_lblKpiStatsValue != null)
                _lblKpiStatsValue.Text = string.Format("{0} vé  •  {1} sync", _soldTicketsCount, _clusterSyncCount);
            if (_lblKpiStatsSub != null)
                _lblKpiStatsSub.Text = string.Format("AI Guard chặn: {0}  |  Tổng log: {1}", _aiGuardBlockCount, _totalEventsCount);
        }

        private static bool MatchesFilter(string line, LogFilterMode filter)
        {
            if (filter == LogFilterMode.All) return true;

            switch (filter)
            {
                case LogFilterMode.BookingAndQr:
                    return ContainsAny(line, "[HOLD]", "[CANCEL]", "[BUY_", "[PAYMENT_QR]", "[PAYMENT_HTTP]", "[TIMEOUT]", "[SHOWTIME_AUTO_REFRESH]");
                case LogFilterMode.ClusterSync:
                    return ContainsAny(line, "[CLUSTER_SYNC]", "[PEER_SYNC]", "Peer");
                case LogFilterMode.OtpAndAi:
                    return ContainsAny(line, "[OTP_", "[AI_", "Hỏi AI:", "Đăng ký", "Đăng nhập");
                case LogFilterMode.WarningsAndErrors:
                    return ContainsAny(line, "Lỗi", "ERR", "WARN", "thất bại", "Từ chối", "[AI_GUARD]", "ROLLBACK", "HỦY");
                default:
                    return true;
            }
        }

        private static bool ContainsAny(string text, params string[] keywords)
        {
            if (string.IsNullOrEmpty(text)) return false;
            for (int i = 0; i < keywords.Length; i++)
            {
                if (text.IndexOf(keywords[i], StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }
            return false;
        }

        private static Color ClassifyLogColor(string line)
        {
            if (ContainsAny(line, "Lỗi", "[OTP_ERR]", "[AI_ERR]", "thất bại", "Từ chối", "[BUY_ROLLBACK]"))
                return ServerTheme.AccentRed;
            if (ContainsAny(line, "[AI_GUARD]", "[TIMEOUT]", "[CANCEL]", "WARN", "HỦY"))
                return ServerTheme.AccentOrange;
            if (ContainsAny(line, "[BUY_SUCCESS]", "THÀNH CÔNG", "khởi động thành công", "Đăng nhập thành công"))
                return ServerTheme.AccentEmerald;
            if (ContainsAny(line, "[CLUSTER_SYNC]", "[PEER_SYNC]"))
                return ServerTheme.AccentPurple;
            if (ContainsAny(line, "[OTP_MAIL]", "[OTP_REGISTER]", "[OTP_DEV]", "[SHOWTIME_AUTO_REFRESH]"))
                return ServerTheme.AccentAmber;
            if (ContainsAny(line, "[HOLD]", "[PAYMENT_QR]", "[PAYMENT_HTTP]", "Hỏi AI:"))
                return ServerTheme.AccentCyan;

            return ServerTheme.TextPrimary;
        }

        private void AppendColoredLogLine(string line)
        {
            int start = rtbLog.TextLength;
            rtbLog.SelectionStart = start;
            rtbLog.SelectionLength = 0;

            // Tách dấu thời gian [HH:mm:ss] ở đầu dòng để tô màu xám dịu
            if (line.Length >= 10 && line[0] == '[' && line[9] == ']')
            {
                string timestamp = line.Substring(0, 10);
                string rest = line.Substring(10);

                rtbLog.SelectionColor = ServerTheme.TextMuted;
                rtbLog.AppendText(timestamp);

                rtbLog.SelectionColor = ClassifyLogColor(rest);
                rtbLog.AppendText(rest + Environment.NewLine);
            }
            else
            {
                rtbLog.SelectionColor = ClassifyLogColor(line);
                rtbLog.AppendText(line + Environment.NewLine);
            }

            // Giữ UI nhẹ khi chạy lâu
            if (rtbLog.Lines.Length > MaxBufferedLogs + 150)
            {
                RebuildFilteredConsole();
                return;
            }

            rtbLog.SelectionStart = rtbLog.TextLength;
            rtbLog.ScrollToCaret();
        }

        private void RebuildFilteredConsole()
        {
            rtbLog.SuspendLayout();
            rtbLog.Clear();
            foreach (string line in _logHistory)
            {
                if (MatchesFilter(line, _activeFilter))
                {
                    AppendColoredLogLine(line);
                }
            }
            rtbLog.ResumeLayout();
        }

        private void UpdateClientCount(int count)
        {
            if (IsDisposed || Disposing || !IsHandleCreated) return;
            try
            {
                if (lblClients.InvokeRequired)
                {
                    lblClients.BeginInvoke(new Action<int>(UpdateClientCount), count);
                    return;
                }

                _currentClients = Math.Max(0, count);
                if (!lblClients.IsDisposed)
                {
                    lblClients.Text = $"Client đang kết nối: {_currentClients}";
                }
                if (_lblKpiClientsValue != null && !_lblKpiClientsValue.IsDisposed)
                {
                    _lblKpiClientsValue.Text = _currentClients.ToString();
                }
            }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        private void textBox3_TextChanged(object sender, EventArgs e)
        {
        }

        private void btnShowtimeAdmin_Click(object sender, EventArgs e)
        {
            FrmShowtimeAdmin form = new FrmShowtimeAdmin(txtSqlConn.Text.Trim(), txtServerId.Text.Trim(), txtPort.Text.Trim());
            form.Show();
        }
    }
}
