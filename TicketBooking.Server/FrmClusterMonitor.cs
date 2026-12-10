using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace TicketBooking.Server
{
    public class FrmClusterMonitor : Form
    {
        private readonly TcpServer _server;
        private readonly Timer _animTimer;
        private readonly Timer _refreshTimer;
        private ClusterSnapshotModel _snapshot = new ClusterSnapshotModel();
        private float _pulsePhase;
        private bool _paused;

        private Panel _pnlTopology;
        private DataGridView _dgvPackets;
        private TextBox _txtJsonInspector;
        private Button _btnPause;
        private Label _lblStatsBar;

        public FrmClusterMonitor(TcpServer server)
        {
            _server = server;
            BuildLayout();

            _animTimer = new Timer { Interval = 75 };
            _animTimer.Tick += (s, e) =>
            {
                _pulsePhase += 0.045F;
                if (_pulsePhase >= 1F) _pulsePhase -= 1F;
                if (_pnlTopology != null && !_pnlTopology.IsDisposed)
                    _pnlTopology.Invalidate();
            };

            _refreshTimer = new Timer { Interval = 600 };
            _refreshTimer.Tick += (s, e) =>
            {
                if (!_paused) RefreshSnapshot();
            };

            Load += (s, e) =>
            {
                RefreshSnapshot();
                _animTimer.Start();
                _refreshTimer.Start();
            };
            FormClosed += (s, e) =>
            {
                _animTimer.Stop();
                _animTimer.Dispose();
                _refreshTimer.Stop();
                _refreshTimer.Dispose();
            };
        }

        private void BuildLayout()
        {
            Text = "Live Cluster Topology & Packet Inspector — Giám Sát Mạng Thời Gian Thực";
            ClientSize = new Size(1120, 720);
            MinimumSize = new Size(980, 640);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = ServerTheme.BgCanvas;
            ForeColor = ServerTheme.TextPrimary;
            Font = new Font("Segoe UI", 9.5F);
            DoubleBuffered = true;

            CyberHeaderBanner header = new CyberHeaderBanner
            {
                Size = new Size(1120, 68),
                Dock = DockStyle.Top
            };

            Label lblTitle = new Label
            {
                Text = "LIVE CLUSTER TOPOLOGY & TLS PACKET INSPECTOR",
                Font = new Font("Segoe UI", 14F, FontStyle.Bold),
                ForeColor = ServerTheme.TextPrimary,
                BackColor = Color.Transparent,
                Location = new Point(82, 11),
                AutoSize = true
            };

            Label lblSub = new Label
            {
                Text = "Sơ đồ cụm mạng sống động (Clients ↔ Server Node ↔ Peer Cluster & SQL Server) + Soi gói tin JSON (tự che mật khẩu)",
                Font = new Font("Segoe UI", 8.6F),
                ForeColor = ServerTheme.AccentCyan,
                BackColor = Color.Transparent,
                Location = new Point(84, 38),
                AutoSize = true
            };

            _btnPause = new Button
            {
                Text = "⏸ Tạm dừng bắt gói",
                Location = new Point(header.Width - 186, 17),
                Size = new Size(166, 34),
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                Font = new Font("Segoe UI", 9F, FontStyle.Bold)
            };
            ServerTheme.StyleCyberButton(_btnPause, ServerTheme.AccentIndigo, Color.FromArgb(67, 56, 202));
            _btnPause.Click += (s, e) =>
            {
                _paused = !_paused;
                _btnPause.Text = _paused ? "▶ Tiếp tục bắt gói" : "⏸ Tạm dừng bắt gói";
            };

            header.Controls.Add(lblTitle);
            header.Controls.Add(lblSub);
            header.Controls.Add(_btnPause);

            // Nửa trên: Canvas Sơ đồ cụm mạng GDI+
            Panel pnlTopHost = new Panel
            {
                Dock = DockStyle.Top,
                Height = 278,
                Padding = new Padding(16, 10, 16, 6),
                BackColor = ServerTheme.BgCanvas
            };

            RoundedCardPanel cardTopo = new RoundedCardPanel
            {
                Dock = DockStyle.Fill,
                CardBackColor = ServerTheme.BgSurface,
                BorderColor = ServerTheme.BorderSubtle,
                CornerRadius = 12,
                Padding = new Padding(10)
            };

            _pnlTopology = new Panel { Dock = DockStyle.Fill, BackColor = ServerTheme.BgSurface };
            typeof(Panel).GetProperty("DoubleBuffered", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                ?.SetValue(_pnlTopology, true, null);
            _pnlTopology.Paint += PnlTopology_Paint;

            cardTopo.Controls.Add(_pnlTopology);
            pnlTopHost.Controls.Add(cardTopo);

            // Nửa dưới: Bảng gói tin + JSON Inspector
            Panel pnlBottom = new Panel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(16, 4, 16, 14),
                BackColor = ServerTheme.BgCanvas
            };

            RoundedCardPanel cardPackets = new RoundedCardPanel
            {
                Dock = DockStyle.Fill,
                CardBackColor = ServerTheme.BgSurface,
                BorderColor = ServerTheme.BorderSubtle,
                CornerRadius = 12,
                Padding = new Padding(12)
            };

            _lblStatsBar = new Label
            {
                Text = "● LIVE PACKET INSPECTOR — Đang chờ gói tin TLS...",
                Font = new Font("Segoe UI", 9.2F, FontStyle.Bold),
                ForeColor = ServerTheme.AccentCyan,
                BackColor = Color.Transparent,
                Dock = DockStyle.Top,
                Height = 26
            };

            _txtJsonInspector = new TextBox
            {
                Dock = DockStyle.Bottom,
                Height = 76,
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                BackColor = Color.FromArgb(8, 12, 22),
                ForeColor = Color.FromArgb(134, 239, 172),
                BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("Consolas", 9F),
                Text = "Bấm vào một dòng gói tin phía trên để xem JSON payload chi tiết (mật khẩu & OTP đã tự động ẩn)."
            };

            _dgvPackets = new DataGridView
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                RowHeadersVisible = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                BackgroundColor = ServerTheme.BgTerminal,
                GridColor = ServerTheme.BorderSubtle,
                BorderStyle = BorderStyle.None,
                EnableHeadersVisualStyles = false
            };
            _dgvPackets.ColumnHeadersDefaultCellStyle.BackColor = ServerTheme.BgCard;
            _dgvPackets.ColumnHeadersDefaultCellStyle.ForeColor = ServerTheme.AccentCyan;
            _dgvPackets.ColumnHeadersDefaultCellStyle.Font = new Font("Segoe UI", 8.6F, FontStyle.Bold);
            _dgvPackets.ColumnHeadersHeight = 28;
            _dgvPackets.DefaultCellStyle.BackColor = ServerTheme.BgTerminal;
            _dgvPackets.DefaultCellStyle.ForeColor = ServerTheme.TextPrimary;
            _dgvPackets.DefaultCellStyle.SelectionBackColor = Color.FromArgb(30, 58, 138);
            _dgvPackets.DefaultCellStyle.Font = new Font("Consolas", 8.6F);
            _dgvPackets.RowTemplate.Height = 24;

            _dgvPackets.Columns.Add("Time", "Thời gian");
            _dgvPackets.Columns.Add("Dir", "Hướng");
            _dgvPackets.Columns.Add("Type", "Lệnh (MessageType)");
            _dgvPackets.Columns.Add("Ep", "Nguồn / Đích");
            _dgvPackets.Columns.Add("User", "User");
            _dgvPackets.Columns.Add("Size", "Bytes");
            _dgvPackets.Columns.Add("Preview", "Payload Preview (Đã mã hóa TLS trên dây)");
            _dgvPackets.Columns[0].FillWeight = 62;
            _dgvPackets.Columns[1].FillWeight = 46;
            _dgvPackets.Columns[2].FillWeight = 115;
            _dgvPackets.Columns[3].FillWeight = 95;
            _dgvPackets.Columns[4].FillWeight = 55;
            _dgvPackets.Columns[5].FillWeight = 48;
            _dgvPackets.Columns[6].FillWeight = 220;

            _dgvPackets.SelectionChanged += (s, e) =>
            {
                if (_dgvPackets.SelectedRows.Count > 0)
                {
                    string json = _dgvPackets.SelectedRows[0].Tag as string;
                    if (!string.IsNullOrWhiteSpace(json))
                        _txtJsonInspector.Text = json;
                }
            };

            cardPackets.Controls.Add(_dgvPackets);
            cardPackets.Controls.Add(_txtJsonInspector);
            cardPackets.Controls.Add(_lblStatsBar);
            pnlBottom.Controls.Add(cardPackets);

            Controls.Add(pnlBottom);
            Controls.Add(pnlTopHost);
            Controls.Add(header);
        }

        private void RefreshSnapshot()
        {
            if (_server == null) return;
            _snapshot = _server.GetClusterSnapshot() ?? new ClusterSnapshotModel();

            int peerOnline = _snapshot.Peers.Count(p => p.IsOnline);
            _lblStatsBar.Text = string.Format(
                "● LIVE PACKET INSPECTOR  |  Clients: {0}  |  Peers Online: {1}/{2}  |  Gói IN: {3}  •  Gói OUT/PUSH: {4}",
                _snapshot.Clients.Count,
                peerOnline,
                _snapshot.Peers.Count,
                _snapshot.TotalPacketsIn,
                _snapshot.TotalPacketsOut);

            int firstRow = _dgvPackets.FirstDisplayedScrollingRowIndex;
            string prevSelectedKey = null;
            if (_dgvPackets.SelectedRows.Count > 0)
            {
                DataGridViewRow sr = _dgvPackets.SelectedRows[0];
                prevSelectedKey = (sr.Cells[0].Value?.ToString() ?? "") + "|" + (sr.Cells[2].Value?.ToString() ?? "") + "|" + (sr.Tag as string ?? "");
            }

            _dgvPackets.SuspendLayout();
            _dgvPackets.Rows.Clear();
            int restoreIdx = -1;
            foreach (PacketTraceEntry p in _snapshot.RecentPackets.Take(60))
            {
                string tsText = p.Timestamp.ToString("HH:mm:ss.fff");
                int idx = _dgvPackets.Rows.Add(
                    tsText,
                    p.Direction,
                    p.MessageType,
                    p.EndPoint,
                    p.UserId,
                    p.ByteLength + " B",
                    p.PreviewJson);
                _dgvPackets.Rows[idx].Tag = p.PreviewJson;
                _dgvPackets.Rows[idx].Cells[1].Style.ForeColor =
                    p.Direction == "IN" ? ServerTheme.AccentCyan :
                    (p.Direction == "PUSH" ? ServerTheme.AccentAmber :
                    (p.Direction == "SYNC" ? Color.FromArgb(192, 132, 252) : ServerTheme.AccentEmerald));

                if (prevSelectedKey != null && restoreIdx < 0 &&
                    string.Equals(tsText + "|" + p.MessageType + "|" + (p.PreviewJson ?? ""), prevSelectedKey, StringComparison.Ordinal))
                {
                    restoreIdx = idx;
                }
            }
            if (restoreIdx >= 0 && restoreIdx < _dgvPackets.Rows.Count)
            {
                _dgvPackets.ClearSelection();
                _dgvPackets.Rows[restoreIdx].Selected = true;
            }
            if (firstRow >= 0 && firstRow < _dgvPackets.Rows.Count)
            {
                try { _dgvPackets.FirstDisplayedScrollingRowIndex = firstRow; } catch { }
            }
            _dgvPackets.ResumeLayout();
        }

        private void PnlTopology_Paint(object sender, PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            int w = _pnlTopology.Width;
            int h = _pnlTopology.Height;
            int cy = h / 2;

            // 4 Khối chính: Clients -> Current Server Node -> (Peers phía trên / DB phía dưới)
            Rectangle rectClients = new Rectangle(24, cy - 52, 210, 104);
            Rectangle rectServer = new Rectangle(w / 2 - 125, cy - 58, 250, 116);
            Rectangle rectPeers = new Rectangle(w - 266, 20, 242, 96);
            Rectangle rectDb = new Rectangle(w - 266, h - 116, 242, 96);

            bool active = _snapshot != null && _snapshot.IsRunning;

            // Vẽ dây nối + hạt sáng chạy dọc dây
            DrawAnimatedLink(g, new Point(rectClients.Right, cy), new Point(rectServer.Left, cy),
                active && _snapshot.Clients.Count > 0 ? ServerTheme.AccentCyan : Color.FromArgb(71, 85, 105),
                "TLS 1.2 + LB", active && _snapshot.Clients.Count > 0);

            bool anyPeerOnline = _snapshot != null && _snapshot.Peers.Any(p => p.IsOnline);
            DrawAnimatedLink(g, new Point(rectServer.Right, cy - 22), new Point(rectPeers.Left, rectPeers.Top + rectPeers.Height / 2),
                anyPeerOnline ? Color.FromArgb(192, 132, 252) : Color.FromArgb(100, 116, 139),
                "PeerSync TLS", anyPeerOnline);

            DrawAnimatedLink(g, new Point(rectServer.Right, cy + 22), new Point(rectDb.Left, rectDb.Top + rectDb.Height / 2),
                active ? ServerTheme.AccentEmerald : Color.FromArgb(71, 85, 105),
                _snapshot != null && _snapshot.IsSqlMode ? "UPDLOCK SQL" : "RAM Store", active);

            // Vẽ các Node
            int clientCount = _snapshot != null ? _snapshot.Clients.Count : 0;
            string clientDetail = clientCount == 0
                ? "Chưa có Client kết nối"
                : string.Join(", ", _snapshot.Clients.Take(3).Select(c => string.IsNullOrWhiteSpace(c.UserId) ? c.ConnectionId : c.UserId));
            DrawNodeCard(g, rectClients, "WINFORMS CLIENTS", clientCount + " phiên TLS hoạt động", clientDetail, ServerTheme.AccentCyan);

            string srvTitle = (_snapshot != null && !string.IsNullOrWhiteSpace(_snapshot.ServerId)) ? _snapshot.ServerId : "Server Node";
            string srvMid = active ? string.Format("ONLINE  •  TCP :{0}  •  QR :{1}", _snapshot.ListenPort, _snapshot.PaymentHttpPort) : "STANDBY (CHƯA CHẠY)";
            string srvBot = _snapshot != null ? string.Format("IN: {0} gói  |  OUT: {1} gói", _snapshot.TotalPacketsIn, _snapshot.TotalPacketsOut) : "";
            DrawNodeCard(g, rectServer, srvTitle.ToUpperInvariant(), srvMid, srvBot, active ? ServerTheme.AccentEmerald : ServerTheme.AccentAmber);

            string peerLine1 = _snapshot != null && _snapshot.Peers.Count > 0
                ? string.Format("{0}/{1} Peer ONLINE", _snapshot.Peers.Count(p => p.IsOnline), _snapshot.Peers.Count)
                : "Chế độ đơn Node (0 Peer)";
            string peerLine2 = _snapshot != null && _snapshot.Peers.Count > 0
                ? string.Join(" | ", _snapshot.Peers.Take(2).Select(p => p.ToString() + (p.IsOnline ? " (" + p.LastLatencyMs + "ms)" : " (OFF)")))
                : "Nhập IP Peer để đồng bộ cụm";
            DrawNodeCard(g, rectPeers, "CLUSTER PEER NODES", peerLine1, peerLine2, anyPeerOnline ? Color.FromArgb(192, 132, 252) : ServerTheme.TextMuted);

            bool isSql = _snapshot != null && _snapshot.IsSqlMode;
            DrawNodeCard(g, rectDb, isSql ? "SQL SERVER SHARED DB" : "IN-MEMORY RAM STORE",
                isSql ? "TicketBookingDB (ACID)" : "Lưu trữ RAM cục bộ",
                isSql ? "Khóa dòng UPDLOCK + ROWLOCK" : "Dùng để test nhanh không cần SQL",
                isSql ? ServerTheme.AccentEmerald : ServerTheme.AccentAmber);
        }

        private void DrawAnimatedLink(Graphics g, Point p1, Point p2, Color color, string label, bool animate)
        {
            using (Pen pen = new Pen(color, animate ? 2.4F : 1.5F))
            {
                if (!animate) pen.DashStyle = DashStyle.Dash;
                g.DrawLine(pen, p1, p2);
            }

            if (animate)
            {
                // 2 hạt sáng chạy luân phiên dọc dây nối
                for (int k = 0; k < 2; k++)
                {
                    float t = (_pulsePhase + k * 0.5F) % 1F;
                    float x = p1.X + (p2.X - p1.X) * t;
                    float y = p1.Y + (p2.Y - p1.Y) * t;
                    using (SolidBrush glow = new SolidBrush(Color.FromArgb(90, color)))
                    using (SolidBrush core = new SolidBrush(Color.White))
                    {
                        g.FillEllipse(glow, x - 7, y - 7, 14, 14);
                        g.FillEllipse(core, x - 3, y - 3, 6, 6);
                    }
                }
            }

            float mx = (p1.X + p2.X) / 2F;
            float my = (p1.Y + p2.Y) / 2F - 14F;
            using (Font f = new Font("Segoe UI", 8F, FontStyle.Bold))
            using (SolidBrush br = new SolidBrush(color))
            {
                SizeF sz = g.MeasureString(label, f);
                g.DrawString(label, f, br, mx - sz.Width / 2F, my);
            }
        }

        private static void DrawNodeCard(Graphics g, Rectangle rect, string title, string line1, string line2, Color accent)
        {
            using (GraphicsPath path = ServerTheme.CreateRoundedPath(rect, 10))
            using (SolidBrush bg = new SolidBrush(ServerTheme.BgCard))
            using (Pen border = new Pen(accent, 1.8F))
            {
                g.FillPath(bg, path);
                g.DrawPath(border, path);
            }

            using (Font fTitle = new Font("Segoe UI", 8.5F, FontStyle.Bold))
            using (Font fMain = new Font("Segoe UI", 9.5F, FontStyle.Bold))
            using (Font fSub = new Font("Segoe UI", 8F))
            using (SolidBrush bAccent = new SolidBrush(accent))
            using (SolidBrush bWhite = new SolidBrush(ServerTheme.TextPrimary))
            using (SolidBrush bMuted = new SolidBrush(ServerTheme.TextSecondary))
            {
                g.DrawString(title, fTitle, bAccent, new RectangleF(rect.X + 12, rect.Y + 10, rect.Width - 24, 18));
                g.DrawString(line1, fMain, bWhite, new RectangleF(rect.X + 12, rect.Y + 34, rect.Width - 24, 22));
                g.DrawString(line2, fSub, bMuted, new RectangleF(rect.X + 12, rect.Y + 62, rect.Width - 24, 28));
            }
        }
    }
}
