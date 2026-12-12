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
        private Button _btnTicketCheckin;
        private Button _btnRevenueDashboard;
        private Button _btnStressTest;
        private Button _btnClusterMonitor;
        private Button _btnLobbyBoard;
        private Button _btnBroadcastAnnounce;
        private ComboBox _cboBindIp;
        private string _configuredBindIp = "0.0.0.0";

        private Timer _pulseTimer;
        private Timer _sparklineTimer;
        private float _pulsePhase;
        private DateTime? _startedAtUtc;
        private bool _isRunning;
        private bool _autoStartOnShown;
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

            Shown += (s, e) =>
            {
                if (_autoStartOnShown && !_isRunning && btnStart.Enabled)
                {
                    _autoStartOnShown = false;
                    btnStart.PerformClick();
                }
            };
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
                Height = 178,
                BackColor = ServerTheme.BgCanvas,
                Padding = new Padding(18, 6, 18, 8)
            };

            RoundedCardPanel cardConfig = new RoundedCardPanel
            {
                Size = new Size(1184, 164),
                Dock = DockStyle.Fill,
                CardBackColor = ServerTheme.BgSurface,
                BorderColor = ServerTheme.BorderSubtle,
                CornerRadius = 12
            };

            // Styling các nhãn & textbox gốc của Designer + ô chọn IPv4 lắng nghe (Bind / LAN)
            label1.Text = "SERVER ID";
            label2.Text = "PORT TCP";
            label3.Text = "CLUSTER PEERS (CSV)";
            label4.Text = "SQL CONNECTION STRING (ĐỂ TRỐNG = RAM MODE)";

            Label lblBindIp = new Label { Text = "ĐỊA CHỈ IPv4 (BIND / LAN)" };

            StyleFieldLabel(label1, new Point(18, 12));
            StyleFieldLabel(lblBindIp, new Point(132, 12));
            StyleFieldLabel(label2, new Point(338, 12));
            StyleFieldLabel(label3, new Point(430, 12));
            StyleFieldLabel(label4, new Point(18, 66));

            ServerTheme.StyleDarkTextBox(txtServerId);
            txtServerId.Location = new Point(18, 30);
            txtServerId.Size = new Size(104, 26);

            _cboBindIp = new ComboBox
            {
                Location = new Point(132, 29),
                Size = new Size(196, 26),
                DropDownStyle = ComboBoxStyle.DropDown,
                FlatStyle = FlatStyle.Flat,
                BackColor = ServerTheme.BgInput,
                ForeColor = ServerTheme.TextPrimary,
                Font = new Font("Consolas", 9.5F, FontStyle.Regular)
            };
            PopulateBindIpComboBox();
            _cboBindIp.TextChanged += (s, e) => RefreshStaticIndicators();
            _cboBindIp.SelectedIndexChanged += (s, e) => RefreshStaticIndicators();

            ServerTheme.StyleDarkTextBox(txtPort);
            txtPort.Location = new Point(338, 30);
            txtPort.Size = new Size(82, 26);

            ServerTheme.StyleDarkTextBox(txtPeers);
            txtPeers.Location = new Point(430, 30);
            txtPeers.Size = new Size(204, 26);

            ServerTheme.StyleDarkTextBox(txtSqlConn);
            txtSqlConn.Location = new Point(18, 84);
            txtSqlConn.Size = new Size(cardConfig.Width - 36, 26);
            txtSqlConn.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;

            // Thanh Action Ribbon gọn đẹp phía dưới SQL Connection String
            FlowLayoutPanel flpTools = new FlowLayoutPanel
            {
                Location = new Point(18, 120),
                Size = new Size(cardConfig.Width - 36, 36),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                BackColor = Color.Transparent
            };

            _btnTicketCheckin = CreateRibbonButton("Soát vé QR", 132, ServerTheme.AccentCyan, Color.FromArgb(2, 132, 199));
            _btnTicketCheckin.Click += BtnTicketCheckin_Click;

            _btnRevenueDashboard = CreateRibbonButton("Thống kê doanh thu", 168, Color.FromArgb(217, 119, 6), Color.FromArgb(180, 83, 9));
            _btnRevenueDashboard.Click += BtnRevenueDashboard_Click;

            _btnStressTest = CreateRibbonButton("⚡ Stress Test 50 Bot", 174, Color.FromArgb(220, 38, 38), Color.FromArgb(185, 28, 28));
            _btnStressTest.Click += BtnStressTest_Click;

            _btnClusterMonitor = CreateRibbonButton("Cụm Mạng & Gói Tin", 168, Color.FromArgb(124, 58, 237), Color.FromArgb(109, 40, 217));
            _btnClusterMonitor.Click += BtnClusterMonitor_Click;

            _btnLobbyBoard = CreateRibbonButton("TV Sảnh (/board)", 148, Color.FromArgb(13, 148, 136), Color.FromArgb(15, 118, 110));
            _btnLobbyBoard.Click += BtnLobbyBoard_Click;

            _btnBroadcastAnnounce = CreateRibbonButton("Gửi thông báo đẩy", 156, Color.FromArgb(37, 99, 235), Color.FromArgb(29, 78, 216));
            _btnBroadcastAnnounce.Click += BtnBroadcastAnnounce_Click;

            flpTools.Controls.Add(_btnTicketCheckin);
            flpTools.Controls.Add(_btnRevenueDashboard);
            flpTools.Controls.Add(_btnStressTest);
            flpTools.Controls.Add(_btnClusterMonitor);
            flpTools.Controls.Add(_btnLobbyBoard);
            flpTools.Controls.Add(_btnBroadcastAnnounce);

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
            cardConfig.Controls.Add(lblBindIp);
            cardConfig.Controls.Add(label2);
            cardConfig.Controls.Add(label3);
            cardConfig.Controls.Add(label4);
            cardConfig.Controls.Add(txtServerId);
            cardConfig.Controls.Add(_cboBindIp);
            cardConfig.Controls.Add(txtPort);
            cardConfig.Controls.Add(txtPeers);
            cardConfig.Controls.Add(txtSqlConn);
            cardConfig.Controls.Add(btnStart);
            cardConfig.Controls.Add(btnStop);
            cardConfig.Controls.Add(btnShowtimeAdmin);
            cardConfig.Controls.Add(flpTools);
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
                string selectedIp = ExtractSelectedBindIp();
                string displayIp = string.IsNullOrWhiteSpace(selectedIp) || selectedIp == "0.0.0.0"
                    ? PaymentHttpServer.DetectBestLanIPv4()
                    : selectedIp;
                _lblKpiNetValue.Text = string.Format("{0}:{1} | QR:{2}", displayIp, validPort ? port.ToString() : "----", qrPort);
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
                if (settings.TryGetValue("DefaultBindIp", out val) && !string.IsNullOrWhiteSpace(val))
                    _configuredBindIp = val.Trim();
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

            ApplyCommandLineOverrides();
        }

        private void ApplyCommandLineOverrides()
        {
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                if (args == null || args.Length <= 1) return;

                for (int i = 1; i < args.Length; i++)
                {
                    string arg = args[i];
                    if (string.Equals(arg, "--autostart", StringComparison.OrdinalIgnoreCase))
                    {
                        _autoStartOnShown = true;
                        continue;
                    }
                    if (string.Equals(arg, "--ram", StringComparison.OrdinalIgnoreCase))
                    {
                        txtSqlConn.Text = string.Empty;
                        continue;
                    }
                    if (i + 1 >= args.Length) continue;

                    string nextVal = args[i + 1];
                    if (string.Equals(arg, "--id", StringComparison.OrdinalIgnoreCase))
                    {
                        txtServerId.Text = nextVal.Trim();
                        i++;
                    }
                    else if (string.Equals(arg, "--ip", StringComparison.OrdinalIgnoreCase))
                    {
                        _configuredBindIp = nextVal.Trim();
                        i++;
                    }
                    else if (string.Equals(arg, "--port", StringComparison.OrdinalIgnoreCase))
                    {
                        txtPort.Text = nextVal.Trim();
                        i++;
                    }
                    else if (string.Equals(arg, "--peers", StringComparison.OrdinalIgnoreCase))
                    {
                        txtPeers.Text = nextVal.Trim();
                        i++;
                    }
                    else if (string.Equals(arg, "--sql", StringComparison.OrdinalIgnoreCase))
                    {
                        txtSqlConn.Text = nextVal.Trim();
                        i++;
                    }
                }
            }
            catch
            {
            }
        }

        private void PopulateBindIpComboBox()
        {
            if (_cboBindIp == null) return;
            _cboBindIp.Items.Clear();

            List<string> entries = PaymentHttpServer.GetAvailableLocalIPv4Entries();
            foreach (string item in entries)
                _cboBindIp.Items.Add(item);

            string target = string.IsNullOrWhiteSpace(_configuredBindIp) ? "0.0.0.0" : _configuredBindIp.Trim();
            int matchIdx = -1;
            for (int i = 0; i < _cboBindIp.Items.Count; i++)
            {
                string itemText = _cboBindIp.Items[i].ToString();
                if (itemText.StartsWith(target + " ", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(itemText, target, StringComparison.OrdinalIgnoreCase))
                {
                    matchIdx = i;
                    break;
                }
            }

            if (matchIdx >= 0)
                _cboBindIp.SelectedIndex = matchIdx;
            else
                _cboBindIp.Text = target;
        }

        private string ExtractSelectedBindIp()
        {
            if (_cboBindIp == null || string.IsNullOrWhiteSpace(_cboBindIp.Text))
                return "0.0.0.0";

            string raw = _cboBindIp.Text.Trim();
            int spaceIdx = raw.IndexOf(' ');
            return spaceIdx > 0 ? raw.Substring(0, spaceIdx).Trim() : raw;
        }

        private void SetConfigInputsEnabled(bool enabled)
        {
            txtServerId.ReadOnly = !enabled;
            if (_cboBindIp != null) _cboBindIp.Enabled = enabled;
            txtPort.ReadOnly = !enabled;
            txtPeers.ReadOnly = !enabled;
            txtSqlConn.ReadOnly = !enabled;

            Color bg = enabled ? ServerTheme.BgInput : Color.FromArgb(17, 24, 39);
            Color fg = enabled ? ServerTheme.TextPrimary : ServerTheme.TextSecondary;
            txtServerId.BackColor = bg; txtServerId.ForeColor = fg;
            if (_cboBindIp != null) { _cboBindIp.BackColor = bg; _cboBindIp.ForeColor = fg; }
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

            string bindIp = ExtractSelectedBindIp();
            System.Net.IPAddress parsedIp;
            if (bindIp != "0.0.0.0" && !System.Net.IPAddress.TryParse(bindIp, out parsedIp))
            {
                MessageBox.Show("Địa chỉ IPv4 lắng nghe không hợp lệ! Hãy chọn một IPv4 trong danh sách hoặc 0.0.0.0.", "Cảnh báo", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            try
            {
                string serverId = txtServerId.Text.Trim();
                string peers = txtPeers.Text.Trim();
                string sqlConn = txtSqlConn.Text.Trim();

                _server.Start(serverId, bindIp, port, peers, sqlConn);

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
                    return ContainsAny(line, "[HOLD]", "[CANCEL]", "[BUY_", "[PAYMENT_QR]", "[PAYMENT_HTTP]", "[TICKET_MAIL]", "[TIMEOUT]", "[SHOWTIME_AUTO_REFRESH]");
                case LogFilterMode.ClusterSync:
                    return ContainsAny(line, "[CLUSTER_SYNC]", "[PEER_SYNC]", "Peer");
                case LogFilterMode.OtpAndAi:
                    return ContainsAny(line, "[OTP_", "[RESET_PWD]", "[TICKET_MAIL]", "[AI_", "Hỏi AI:", "Đăng ký", "Đăng nhập");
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
            if (ContainsAny(line, "[OTP_MAIL]", "[OTP_REGISTER]", "[OTP_DEV]", "[RESET_PWD]", "[TICKET_MAIL]", "[SHOWTIME_AUTO_REFRESH]"))
                return ServerTheme.AccentAmber;
            if (ContainsAny(line, "[HOLD]", "[PAYMENT_QR]", "[PAYMENT_HTTP]", "Hỏi AI:"))
                return ServerTheme.AccentCyan;

            return ServerTheme.TextPrimary;
        }

        private bool _isRebuildingConsole;

        private void AppendColoredLogLine(string line)
        {
            if (rtbLog == null || rtbLog.IsDisposed) return;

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

            // Giữ UI nhẹ khi chạy lâu (chặn đệ quy chéo khi đang rebuild)
            if (!_isRebuildingConsole && rtbLog.Lines.Length > MaxBufferedLogs + 150)
            {
                RebuildFilteredConsole();
                return;
            }

            if (!_isRebuildingConsole)
            {
                rtbLog.SelectionStart = rtbLog.TextLength;
                rtbLog.ScrollToCaret();
            }
        }

        private void RebuildFilteredConsole()
        {
            if (_isRebuildingConsole || rtbLog == null || rtbLog.IsDisposed) return;
            _isRebuildingConsole = true;
            try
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
                rtbLog.SelectionStart = rtbLog.TextLength;
                rtbLog.ScrollToCaret();
            }
            finally
            {
                rtbLog.ResumeLayout();
                _isRebuildingConsole = false;
            }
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
            FrmShowtimeAdmin form = new FrmShowtimeAdmin(
                txtSqlConn.Text.Trim(),
                txtServerId.Text.Trim(),
                txtPort.Text.Trim(),
                ResolveActiveBookingService());
            form.Show();
        }

        private BookingService ResolveActiveBookingService()
        {
            if (_server != null && _server.IsRunning && _server.BookingService != null)
                return _server.BookingService;

            string sqlConn = txtSqlConn.Text != null ? txtSqlConn.Text.Trim() : string.Empty;
            if (!string.IsNullOrWhiteSpace(sqlConn))
            {
                return new BookingService(new SqlBookingRepository(sqlConn), AppendLog);
            }

            if (_server != null && _server.BookingService != null)
                return _server.BookingService;

            return null;
        }

        private static Button CreateRibbonButton(string text, int width, Color primary, Color hover)
        {
            Button btn = new Button
            {
                Text = text,
                Font = new Font("Segoe UI", 8.8F, FontStyle.Bold),
                Size = new Size(width, 30),
                Margin = new Padding(0, 2, 8, 2)
            };
            ServerTheme.StyleCyberButton(btn, primary, hover);
            return btn;
        }

        private void BtnTicketCheckin_Click(object sender, EventArgs e)
        {
            FrmTicketCheckin form = new FrmTicketCheckin(
                ResolveActiveBookingService,
                _server != null ? _server.PaymentBaseUrl : null,
                _server != null ? _server.StaffCheckInPin : null);
            form.Show();
        }

        private void BtnRevenueDashboard_Click(object sender, EventArgs e)
        {
            FrmRevenueDashboard form = new FrmRevenueDashboard(ResolveActiveBookingService);
            form.Show();
        }

        private void BtnStressTest_Click(object sender, EventArgs e)
        {
            FrmStressTestSimulator form = new FrmStressTestSimulator(ResolveActiveBookingService);
            form.Show();
        }

        private void BtnClusterMonitor_Click(object sender, EventArgs e)
        {
            FrmClusterMonitor form = new FrmClusterMonitor(_server);
            form.Show();
        }

        private void BtnLobbyBoard_Click(object sender, EventArgs e)
        {
            string baseUrl = _server != null ? _server.PaymentBaseUrl : null;
            if (string.IsNullOrWhiteSpace(baseUrl))
            {
                MessageBox.Show("Hãy bấm Khởi động Server trước để bật Màn hình TV Sảnh Rạp (/board).", "Thông báo", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            string boardUrl = baseUrl.TrimEnd('/') + "/board";
            try
            {
                Process.Start(new ProcessStartInfo { FileName = boardUrl, UseShellExecute = true });
            }
            catch (Exception ex)
            {
                MessageBox.Show("Không mở được trình duyệt: " + ex.Message + "\nĐường dẫn: " + boardUrl, "Thông báo", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }

        private void BtnBroadcastAnnounce_Click(object sender, EventArgs e)
        {
            if (!_isRunning || _server == null)
            {
                MessageBox.Show("Hãy bấm Khởi động Server trước khi gửi thông báo đẩy tới Client.", "Thông báo", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            using (Form dlg = new Form())
            {
                dlg.Text = "Phát Thông Báo Đẩy Tới Toàn Bộ Client (Broadcast + PeerSync)";
                dlg.ClientSize = new Size(520, 285);
                dlg.StartPosition = FormStartPosition.CenterParent;
                dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
                dlg.MaximizeBox = false;
                dlg.MinimizeBox = false;
                dlg.BackColor = ServerTheme.BgCanvas;
                dlg.ForeColor = ServerTheme.TextPrimary;
                dlg.Font = new Font("Segoe UI", 9.5F);

                Label lblT = new Label { Text = "Tiêu đề thông báo:", Location = new Point(18, 16), AutoSize = true, ForeColor = ServerTheme.TextSecondary };
                TextBox txtTitle = new TextBox { Text = "FLASH SALE VOUCHER NHOM4", Location = new Point(18, 38), Size = new Size(340, 26) };
                ServerTheme.StyleDarkTextBox(txtTitle);

                ComboBox cboSev = new ComboBox
                {
                    Location = new Point(368, 38),
                    Size = new Size(134, 26),
                    DropDownStyle = ComboBoxStyle.DropDownList,
                    BackColor = ServerTheme.BgInput,
                    ForeColor = ServerTheme.TextPrimary,
                    FlatStyle = FlatStyle.Flat
                };
                cboSev.Items.AddRange(new object[] { "PROMO", "INFO", "ALERT" });
                cboSev.SelectedIndex = 0;

                Label lblM = new Label { Text = "Nội dung thông báo:", Location = new Point(18, 74), AutoSize = true, ForeColor = ServerTheme.TextSecondary };
                TextBox txtBody = new TextBox
                {
                    Text = "Nhập mã NHOM4 giảm ngay 15% (tối đa 50.000đ) khi đặt vé & combo bắp nước ngay bây giờ!",
                    Location = new Point(18, 96),
                    Size = new Size(484, 72),
                    Multiline = true
                };
                ServerTheme.StyleDarkTextBox(txtBody);

                // 3 Nút mẫu nhanh bấm 1 phát
                Button btnTpl1 = CreateRibbonButton("Mẫu Flash Sale", 124, Color.FromArgb(180, 83, 9), Color.FromArgb(217, 119, 6));
                btnTpl1.Location = new Point(18, 178);
                btnTpl1.Click += (s2, e2) =>
                {
                    txtTitle.Text = "FLASH SALE VOUCHER NHOM4";
                    cboSev.SelectedItem = "PROMO";
                    txtBody.Text = "Nhập mã NHOM4 giảm ngay 15% (tối đa 50.000đ) khi đặt vé & combo bắp nước ngay bây giờ!";
                };

                Button btnTpl2 = CreateRibbonButton("Mẫu Giờ Chiếu", 124, Color.FromArgb(14, 116, 144), Color.FromArgb(2, 132, 199));
                btnTpl2.Location = new Point(150, 178);
                btnTpl2.Click += (s2, e2) =>
                {
                    txtTitle.Text = "NHẮC LỊCH SUẤT CHIẾU";
                    cboSev.SelectedItem = "INFO";
                    txtBody.Text = "Các suất chiếu khung giờ vàng sắp bắt đầu — Quý khách vui lòng xuất trình mã QR tại quầy soát vé!";
                };

                Button btnTpl3 = CreateRibbonButton("Mẫu Khẩn Cấp", 124, Color.FromArgb(185, 28, 28), Color.FromArgb(220, 38, 38));
                btnTpl3.Location = new Point(282, 178);
                btnTpl3.Click += (s2, e2) =>
                {
                    txtTitle.Text = "CẢNH BÁO HỆ THỐNG";
                    cboSev.SelectedItem = "ALERT";
                    txtBody.Text = "Phòng chiếu sắp kín ghế VIP & Couple — Hãy hoàn tất thanh toán QR trong thời gian giữ ghế 5 phút!";
                };

                Button btnSend = CreateRibbonButton("PHÁT THÔNG BÁO NGAY", 220, ServerTheme.AccentEmerald, Color.FromArgb(5, 150, 105));
                btnSend.Location = new Point(282, 232);
                btnSend.Size = new Size(220, 36);
                btnSend.Click += (s2, e2) =>
                {
                    if (string.IsNullOrWhiteSpace(txtBody.Text))
                    {
                        MessageBox.Show("Vui lòng nhập nội dung thông báo.", "Cảnh báo", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        return;
                    }
                    int count = _server.BroadcastAnnouncement(txtTitle.Text, txtBody.Text, cboSev.SelectedItem != null ? cboSev.SelectedItem.ToString() : "INFO");
                    MessageBox.Show("Đã phát thông báo tới " + count + " Client trên Node này (và đồng bộ sang Peer Node)!", "Phát thành công", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    dlg.Close();
                };

                dlg.Controls.AddRange(new Control[] { lblT, txtTitle, cboSev, lblM, txtBody, btnTpl1, btnTpl2, btnTpl3, btnSend });
                dlg.ShowDialog(this);
            }
        }
    }
}
