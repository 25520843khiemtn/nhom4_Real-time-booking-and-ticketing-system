using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using TicketBooking.Shared;

namespace TicketBooking.Server
{
    public class FrmRevenueDashboard : Form
    {
        private readonly Func<BookingService> _serviceProvider;
        private RevenueDashboardModel _currentReport;

        private Label _lblKpiTotal;
        private Label _lblKpiTotalSub;
        private Label _lblKpiBreakdown;
        private Label _lblKpiBreakdownSub;
        private Label _lblKpiTickets;
        private Label _lblKpiTicketsSub;
        private Label _lblKpiCheckin;
        private Label _lblKpiCheckinSub;

        private Panel _pnlChartMovies;
        private Panel _pnlChartDaily;
        private DataGridView _dgvTransactions;

        public FrmRevenueDashboard(Func<BookingService> serviceProvider)
        {
            _serviceProvider = serviceProvider;
            BuildLayout();
            Load += (s, e) => RefreshReport();
        }

        private void BuildLayout()
        {
            Text = "Dashboard Thống Kê Doanh Thu & Phân Tích Rạp Chiếu Phim";
            ClientSize = new Size(1180, 740);
            MinimumSize = new Size(1040, 660);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = ServerTheme.BgCanvas;
            ForeColor = ServerTheme.TextPrimary;
            Font = new Font("Segoe UI", 9.5F);
            DoubleBuffered = true;

            // Header
            CyberHeaderBanner header = new CyberHeaderBanner
            {
                Size = new Size(1180, 70),
                Dock = DockStyle.Top
            };

            Label lblTitle = new Label
            {
                Text = "REVENUE ANALYTICS & CINEMA TELEMETRY",
                Font = new Font("Segoe UI", 14.5F, FontStyle.Bold),
                ForeColor = ServerTheme.TextPrimary,
                BackColor = Color.Transparent,
                Location = new Point(82, 12),
                AutoSize = true
            };

            Label lblSub = new Label
            {
                Text = "Báo cáo thời gian thực: Doanh thu Vé & Combo • Top phim bán chạy • Tỷ lệ lấp đầy phòng chiếu • Xuất CSV",
                Font = new Font("Segoe UI", 8.8F),
                ForeColor = ServerTheme.AccentCyan,
                BackColor = Color.Transparent,
                Location = new Point(84, 40),
                AutoSize = true
            };

            Button btnRefresh = new Button
            {
                Text = "↻  Làm mới",
                Size = new Size(118, 34),
                Location = new Point(header.Width - 294, 18),
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                Font = new Font("Segoe UI", 9F, FontStyle.Bold)
            };
            ServerTheme.StyleCyberButton(btnRefresh, ServerTheme.AccentCyan, Color.FromArgb(2, 132, 199));
            btnRefresh.Click += (s, e) => RefreshReport();

            Button btnExportCsv = new Button
            {
                Text = "Xuất báo cáo CSV",
                Size = new Size(150, 34),
                Location = new Point(header.Width - 166, 18),
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                Font = new Font("Segoe UI", 9F, FontStyle.Bold)
            };
            ServerTheme.StyleCyberButton(btnExportCsv, ServerTheme.AccentEmerald, Color.FromArgb(5, 150, 105));
            btnExportCsv.Click += BtnExportCsv_Click;

            header.Controls.Add(lblTitle);
            header.Controls.Add(lblSub);
            header.Controls.Add(btnRefresh);
            header.Controls.Add(btnExportCsv);

            // Hàng 4 thẻ KPI
            Panel pnlKpiHost = new Panel
            {
                Dock = DockStyle.Top,
                Height = 108,
                Padding = new Padding(16, 12, 16, 6),
                BackColor = ServerTheme.BgCanvas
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

            tblKpi.Controls.Add(CreateKpiCard("TỔNG DOANH THU THỰC THU", ServerTheme.AccentAmber, out _lblKpiTotal, out _lblKpiTotalSub), 0, 0);
            tblKpi.Controls.Add(CreateKpiCard("DOANH THU VÉ & COMBO", ServerTheme.AccentCyan, out _lblKpiBreakdown, out _lblKpiBreakdownSub), 1, 0);
            tblKpi.Controls.Add(CreateKpiCard("VÉ ĐÃ BÁN & LẤP ĐẦY", ServerTheme.AccentEmerald, out _lblKpiTickets, out _lblKpiTicketsSub), 2, 0);
            tblKpi.Controls.Add(CreateKpiCard("TỶ LỆ CHECK-IN QR", ServerTheme.AccentIndigo, out _lblKpiCheckin, out _lblKpiCheckinSub), 3, 0);
            pnlKpiHost.Controls.Add(tblKpi);

            // Hàng 2 biểu đồ GDI+ Anti-Aliased
            Panel pnlChartsHost = new Panel
            {
                Dock = DockStyle.Top,
                Height = 276,
                Padding = new Padding(16, 4, 16, 8),
                BackColor = ServerTheme.BgCanvas
            };

            TableLayoutPanel tblCharts = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 1,
                BackColor = Color.Transparent
            };
            tblCharts.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            tblCharts.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            tblCharts.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            RoundedCardPanel cardMovies = new RoundedCardPanel
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(4, 0, 6, 0),
                CardBackColor = ServerTheme.BgSurface,
                BorderColor = ServerTheme.BorderSubtle,
                CornerRadius = 12,
                Padding = new Padding(12)
            };
            _pnlChartMovies = new Panel { Dock = DockStyle.Fill, BackColor = ServerTheme.BgSurface };
            typeof(Panel).GetProperty("DoubleBuffered", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                ?.SetValue(_pnlChartMovies, true, null);
            _pnlChartMovies.Paint += PnlChartMovies_Paint;
            cardMovies.Controls.Add(_pnlChartMovies);

            RoundedCardPanel cardDaily = new RoundedCardPanel
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(6, 0, 4, 0),
                CardBackColor = ServerTheme.BgSurface,
                BorderColor = ServerTheme.BorderSubtle,
                CornerRadius = 12,
                Padding = new Padding(12)
            };
            _pnlChartDaily = new Panel { Dock = DockStyle.Fill, BackColor = ServerTheme.BgSurface };
            typeof(Panel).GetProperty("DoubleBuffered", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                ?.SetValue(_pnlChartDaily, true, null);
            _pnlChartDaily.Paint += PnlChartDaily_Paint;
            cardDaily.Controls.Add(_pnlChartDaily);

            tblCharts.Controls.Add(cardMovies, 0, 0);
            tblCharts.Controls.Add(cardDaily, 1, 0);
            pnlChartsHost.Controls.Add(tblCharts);

            // Bảng giao dịch gần đây
            Panel pnlTableHost = new Panel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(16, 2, 16, 14),
                BackColor = ServerTheme.BgCanvas
            };

            RoundedCardPanel cardTable = new RoundedCardPanel
            {
                Dock = DockStyle.Fill,
                CardBackColor = ServerTheme.BgSurface,
                BorderColor = ServerTheme.BorderSubtle,
                CornerRadius = 12,
                Padding = new Padding(12)
            };

            Label lblTableTitle = new Label
            {
                Text = "●  DANH SÁCH GIAO DỊCH GẦN ĐÂY",
                Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
                ForeColor = ServerTheme.AccentCyan,
                BackColor = Color.Transparent,
                Dock = DockStyle.Top,
                Height = 26
            };

            _dgvTransactions = new DataGridView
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
            _dgvTransactions.ColumnHeadersDefaultCellStyle.BackColor = ServerTheme.BgCard;
            _dgvTransactions.ColumnHeadersDefaultCellStyle.ForeColor = ServerTheme.AccentCyan;
            _dgvTransactions.ColumnHeadersDefaultCellStyle.Font = new Font("Segoe UI", 8.8F, FontStyle.Bold);
            _dgvTransactions.ColumnHeadersHeight = 30;
            _dgvTransactions.DefaultCellStyle.BackColor = ServerTheme.BgTerminal;
            _dgvTransactions.DefaultCellStyle.ForeColor = ServerTheme.TextPrimary;
            _dgvTransactions.DefaultCellStyle.SelectionBackColor = Color.FromArgb(30, 58, 138);
            _dgvTransactions.DefaultCellStyle.Font = new Font("Segoe UI", 8.8F);
            _dgvTransactions.RowTemplate.Height = 26;

            _dgvTransactions.Columns.Add("TxId", "Mã GD");
            _dgvTransactions.Columns.Add("Time", "Thời gian mua");
            _dgvTransactions.Columns.Add("User", "Khách hàng");
            _dgvTransactions.Columns.Add("Movie", "Phim");
            _dgvTransactions.Columns.Add("Seats", "Ghế");
            _dgvTransactions.Columns.Add("Combo", "Combo bắp nước");
            _dgvTransactions.Columns.Add("Voucher", "Voucher");
            _dgvTransactions.Columns.Add("Total", "Thực thu");
            _dgvTransactions.Columns.Add("CheckIn", "Check-in");
            _dgvTransactions.Columns[0].FillWeight = 52;
            _dgvTransactions.Columns[1].FillWeight = 95;
            _dgvTransactions.Columns[2].FillWeight = 75;
            _dgvTransactions.Columns[3].FillWeight = 135;
            _dgvTransactions.Columns[4].FillWeight = 90;
            _dgvTransactions.Columns[5].FillWeight = 115;
            _dgvTransactions.Columns[6].FillWeight = 65;
            _dgvTransactions.Columns[7].FillWeight = 80;
            _dgvTransactions.Columns[8].FillWeight = 78;

            cardTable.Controls.Add(_dgvTransactions);
            cardTable.Controls.Add(lblTableTitle);
            pnlTableHost.Controls.Add(cardTable);

            Controls.Add(pnlTableHost);
            Controls.Add(pnlChartsHost);
            Controls.Add(pnlKpiHost);
            Controls.Add(header);
        }

        private static RoundedCardPanel CreateKpiCard(string title, Color accent, out Label lblVal, out Label lblSub)
        {
            RoundedCardPanel card = new RoundedCardPanel
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(4, 0, 4, 0),
                CardBackColor = ServerTheme.BgCard,
                BorderColor = ServerTheme.BorderSubtle,
                ShowLeftAccentBar = true,
                AccentBarColor = accent,
                CornerRadius = 12
            };

            Label lblCap = new Label
            {
                Text = title,
                Font = new Font("Segoe UI", 7.8F, FontStyle.Bold),
                ForeColor = ServerTheme.TextSecondary,
                BackColor = Color.Transparent,
                Location = new Point(14, 10),
                AutoSize = true
            };

            lblVal = new Label
            {
                Text = "0",
                Font = new Font("Segoe UI", 16.5F, FontStyle.Bold),
                ForeColor = accent,
                BackColor = Color.Transparent,
                Location = new Point(14, 30),
                Size = new Size(250, 30),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            };

            lblSub = new Label
            {
                Text = "Đang tải...",
                Font = new Font("Segoe UI", 8.2F),
                ForeColor = ServerTheme.TextSecondary,
                BackColor = Color.Transparent,
                Location = new Point(14, 62),
                Size = new Size(250, 18),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                AutoEllipsis = true
            };

            card.Controls.Add(lblCap);
            card.Controls.Add(lblVal);
            card.Controls.Add(lblSub);
            return card;
        }

        private void RefreshReport()
        {
            try
            {
                BookingService service = _serviceProvider != null ? _serviceProvider() : null;
                if (service == null)
                {
                    MessageBox.Show("Chưa kết nối được dịch vụ dữ liệu (hãy khởi động Server hoặc điền SQL Connection String).", "Thông báo", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                _currentReport = service.GetRevenueReport() ?? new RevenueDashboardModel();
                BindReport();
            }
            catch (Exception ex)
            {
                MessageBox.Show("Không thể tải báo cáo doanh thu: " + ex.Message, "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void BindReport()
        {
            if (_currentReport == null) return;

            _lblKpiTotal.Text = _currentReport.TotalRevenue.ToString("N0") + " đ";
            _lblKpiTotalSub.Text = string.Format("{0} hóa đơn  •  Giảm Voucher: -{1:N0}đ", _currentReport.TotalTransactions, _currentReport.TotalDiscount);

            _lblKpiBreakdown.Text = string.Format("Vé {0:N0}đ", _currentReport.TicketRevenue);
            _lblKpiBreakdownSub.Text = string.Format("Combo Bắp Nước: +{0:N0} đ", _currentReport.ComboRevenue);

            _lblKpiTickets.Text = string.Format("{0} vé  ({1:0.0}%)", _currentReport.TotalTicketsSold, _currentReport.OverallOccupancyPercent);
            _lblKpiTicketsSub.Text = _currentReport.RoomStats.Count > 0
                ? string.Join(" • ", _currentReport.RoomStats.Take(3).Select(r => r.RoomName + ": " + r.OccupancyPercent.ToString("0.#") + "%"))
                : "Chưa có dữ liệu phòng chiếu";

            double checkInRate = _currentReport.TotalTransactions > 0
                ? Math.Round(_currentReport.CheckedInTransactions * 100.0 / _currentReport.TotalTransactions, 1)
                : 0.0;
            _lblKpiCheckin.Text = string.Format("{0}/{1}  ({2:0.0}%)", _currentReport.CheckedInTransactions, _currentReport.TotalTransactions, checkInRate);
            _lblKpiCheckinSub.Text = "Số hóa đơn đã quét QR vào rạp";

            _dgvTransactions.Rows.Clear();
            foreach (TransactionModel tx in _currentReport.RecentTransactions)
            {
                string seats = tx.Details != null && tx.Details.Count > 0
                    ? string.Join(", ", tx.Details.Select(d => d.SeatId))
                    : "-";
                string voucher = !string.IsNullOrWhiteSpace(tx.VoucherCode) && tx.DiscountAmount > 0
                    ? tx.VoucherCode + " (-" + (tx.DiscountAmount / 1000m).ToString("0") + "k)"
                    : "-";
                string checkIn = tx.IsCheckedIn
                    ? "✓ " + (tx.CheckedInAt.HasValue ? tx.CheckedInAt.Value.ToString("HH:mm dd/MM") : "Đã soát")
                    : "Chưa soát";

                int rIdx = _dgvTransactions.Rows.Add(
                    "#GD" + tx.TransactionId,
                    tx.BuyTime.ToString("dd/MM/yyyy HH:mm"),
                    tx.UserId ?? "-",
                    tx.MovieTitle ?? ("Suất #" + tx.ShowtimeId),
                    seats,
                    string.IsNullOrWhiteSpace(tx.ComboSummary) ? "-" : tx.ComboSummary,
                    voucher,
                    tx.TotalPrice.ToString("N0") + " đ",
                    checkIn);

                if (tx.IsCheckedIn)
                    _dgvTransactions.Rows[rIdx].Cells[8].Style.ForeColor = ServerTheme.AccentEmerald;
            }

            _pnlChartMovies.Invalidate();
            _pnlChartDaily.Invalidate();
        }

        private void PnlChartMovies_Paint(object sender, PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            using (Font titleFont = new Font("Segoe UI", 9.5F, FontStyle.Bold))
            using (SolidBrush titleBrush = new SolidBrush(ServerTheme.AccentCyan))
            {
                g.DrawString("TOP PHIM DOANH THU CAO NHẤT", titleFont, titleBrush, 4, 2);
            }

            List<MovieRevenueStat> items = _currentReport != null && _currentReport.TopMovies != null
                ? _currentReport.TopMovies
                : new List<MovieRevenueStat>();

            if (items.Count == 0)
            {
                using (Font emptyFont = new Font("Segoe UI", 9.5F, FontStyle.Italic))
                using (SolidBrush br = new SolidBrush(ServerTheme.TextMuted))
                {
                    g.DrawString("Chưa có giao dịch bán vé nào để vẽ biểu đồ.", emptyFont, br, 16, 100);
                }
                return;
            }

            decimal maxRev = Math.Max(1m, items.Max(x => x.Revenue));
            int topOffset = 32;
            int rowHeight = Math.Max(28, (_pnlChartMovies.Height - topOffset - 8) / Math.Max(1, items.Count));
            int labelWidth = 175;
            int valueWidth = 105;
            int maxBarWidth = Math.Max(40, _pnlChartMovies.Width - labelWidth - valueWidth - 16);

            using (Font nameFont = new Font("Segoe UI", 8.5F, FontStyle.Bold))
            using (Font valFont = new Font("Consolas", 8.5F, FontStyle.Bold))
            using (SolidBrush textBrush = new SolidBrush(ServerTheme.TextPrimary))
            using (SolidBrush valBrush = new SolidBrush(ServerTheme.AccentAmber))
            using (SolidBrush trackBrush = new SolidBrush(Color.FromArgb(24, 36, 56)))
            {
                for (int i = 0; i < items.Count; i++)
                {
                    MovieRevenueStat st = items[i];
                    int y = topOffset + i * rowHeight;
                    int barH = Math.Min(20, rowHeight - 8);

                    string shortName = st.MovieTitle != null && st.MovieTitle.Length > 24
                        ? st.MovieTitle.Substring(0, 23) + "…"
                        : (st.MovieTitle ?? "-");
                    g.DrawString(shortName, nameFont, textBrush, 4, y + 2);

                    Rectangle trackRect = new Rectangle(labelWidth, y + 2, maxBarWidth, barH);
                    g.FillRectangle(trackBrush, trackRect);

                    int barW = Math.Max(6, (int)(maxBarWidth * (double)(st.Revenue / maxRev)));
                    Rectangle barRect = new Rectangle(labelWidth, y + 2, barW, barH);
                    using (LinearGradientBrush barBrush = new LinearGradientBrush(barRect, Color.FromArgb(56, 189, 248), Color.FromArgb(99, 102, 241), LinearGradientMode.Horizontal))
                    {
                        g.FillRectangle(barBrush, barRect);
                    }

                    string valText = string.Format("{0:N0}đ ({1}v)", st.Revenue, st.TicketsSold);
                    g.DrawString(valText, valFont, valBrush, labelWidth + maxBarWidth + 8, y + 3);
                }
            }
        }

        private void PnlChartDaily_Paint(object sender, PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            using (Font titleFont = new Font("Segoe UI", 9.5F, FontStyle.Bold))
            using (SolidBrush titleBrush = new SolidBrush(ServerTheme.AccentAmber))
            {
                g.DrawString("DOANH THU 7 NGÀY GẦN NHẤT (VÉ + COMBO)", titleFont, titleBrush, 4, 2);
            }

            List<DailyRevenueStat> days = _currentReport != null && _currentReport.DailyRevenues != null
                ? _currentReport.DailyRevenues
                : new List<DailyRevenueStat>();

            if (days.Count == 0) return;

            decimal maxVal = Math.Max(1m, days.Max(d => Math.Max(d.TotalRevenue, d.TicketRevenue + d.ComboRevenue)));
            int chartTop = 34;
            int chartBottom = _pnlChartDaily.Height - 36;
            int chartHeight = Math.Max(40, chartBottom - chartTop);
            int leftPad = 14;
            int colStep = Math.Max(40, (_pnlChartDaily.Width - leftPad * 2) / days.Count);
            int barW = Math.Min(38, colStep - 16);

            using (Pen gridPen = new Pen(Color.FromArgb(30, 41, 59), 1f))
            using (SolidBrush ticketBrush = new SolidBrush(ServerTheme.AccentCyan))
            using (SolidBrush comboBrush = new SolidBrush(ServerTheme.AccentAmber))
            using (SolidBrush lblBrush = new SolidBrush(ServerTheme.TextSecondary))
            using (SolidBrush valBrush = new SolidBrush(ServerTheme.TextPrimary))
            using (Font lblFont = new Font("Segoe UI", 8F, FontStyle.Bold))
            using (Font valFont = new Font("Consolas", 7.8F, FontStyle.Bold))
            {
                for (int line = 0; line <= 3; line++)
                {
                    int gy = chartBottom - (chartHeight * line / 3);
                    g.DrawLine(gridPen, leftPad, gy, _pnlChartDaily.Width - leftPad, gy);
                }

                for (int i = 0; i < days.Count; i++)
                {
                    DailyRevenueStat d = days[i];
                    int x = leftPad + i * colStep + (colStep - barW) / 2;

                    int totalH = d.TotalRevenue > 0 ? Math.Max(6, (int)(chartHeight * (double)(d.TotalRevenue / maxVal))) : 0;
                    int comboH = (d.ComboRevenue > 0 && d.TotalRevenue > 0)
                        ? Math.Min(totalH, Math.Max(3, (int)(totalH * (double)(d.ComboRevenue / Math.Max(1m, d.TicketRevenue + d.ComboRevenue)))))
                        : 0;
                    int ticketH = Math.Max(0, totalH - comboH);

                    if (ticketH > 0)
                        g.FillRectangle(ticketBrush, x, chartBottom - ticketH, barW, ticketH);
                    if (comboH > 0)
                        g.FillRectangle(comboBrush, x, chartBottom - ticketH - comboH, barW, comboH);

                    if (d.TotalRevenue > 0)
                    {
                        string kLabel = d.TotalRevenue >= 1000m
                            ? (d.TotalRevenue / 1000m).ToString("0.#") + "k"
                            : d.TotalRevenue.ToString("0");
                        g.DrawString(kLabel, valFont, valBrush, x - 2, chartBottom - totalH - 15);
                    }

                    g.DrawString(d.Date.ToString("dd/MM"), lblFont, lblBrush, x - 2, chartBottom + 6);
                }

                // Chú thích màu ở góc phải trên
                g.FillRectangle(ticketBrush, _pnlChartDaily.Width - 156, 5, 10, 10);
                g.DrawString("Vé", lblFont, lblBrush, _pnlChartDaily.Width - 142, 2);
                g.FillRectangle(comboBrush, _pnlChartDaily.Width - 102, 5, 10, 10);
                g.DrawString("Combo", lblFont, lblBrush, _pnlChartDaily.Width - 88, 2);
            }
        }

        private void BtnExportCsv_Click(object sender, EventArgs e)
        {
            if (_currentReport == null)
            {
                MessageBox.Show("Chưa có dữ liệu báo cáo để xuất.", "Thông báo", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            using (SaveFileDialog dlg = new SaveFileDialog())
            {
                dlg.Title = "Xuất báo cáo doanh thu CSV";
                dlg.Filter = "CSV (Excel tiếng Việt) (*.csv)|*.csv";
                dlg.DefaultExt = "csv";
                dlg.FileName = "BaoCaoDoanhThu_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".csv";

                if (dlg.ShowDialog(this) != DialogResult.OK)
                    return;

                try
                {
                    StringBuilder sb = new StringBuilder();
                    sb.AppendLine("MaGD,ThoiGianMua,KhachHang,Phim,PhongChieu,Ghe,SoVe,ComboBapNuoc,TienCombo,Voucher,GiamGia,ThucThu,TrangThaiCheckIn,GioCheckIn");

                    foreach (TransactionModel tx in _currentReport.RecentTransactions)
                    {
                        string seats = tx.Details != null ? string.Join(" ", tx.Details.Select(d => d.SeatId)) : "";
                        int ticketCount = tx.Details != null ? tx.Details.Count : 0;
                        sb.AppendLine(string.Join(",",
                            CsvCell("#GD" + tx.TransactionId),
                            CsvCell(tx.BuyTime.ToString("yyyy-MM-dd HH:mm:ss")),
                            CsvCell(tx.UserId),
                            CsvCell(tx.MovieTitle),
                            CsvCell(tx.RoomName),
                            CsvCell(seats),
                            ticketCount.ToString(),
                            CsvCell(tx.ComboSummary),
                            tx.ComboTotal.ToString("0", System.Globalization.CultureInfo.InvariantCulture),
                            CsvCell(tx.VoucherCode),
                            tx.DiscountAmount.ToString("0", System.Globalization.CultureInfo.InvariantCulture),
                            tx.TotalPrice.ToString("0", System.Globalization.CultureInfo.InvariantCulture),
                            CsvCell(tx.IsCheckedIn ? "Da vao rap" : "Chua soat"),
                            CsvCell(tx.CheckedInAt.HasValue ? tx.CheckedInAt.Value.ToString("yyyy-MM-dd HH:mm:ss") : "")));
                    }

                    File.WriteAllText(dlg.FileName, sb.ToString(), new UTF8Encoding(true));
                    MessageBox.Show("Đã xuất báo cáo doanh thu CSV thành công:\n" + dlg.FileName, "Xuất CSV thành công", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch (Exception ex)
                {
                    MessageBox.Show("Không thể ghi file CSV: " + ex.Message, "Lỗi xuất file", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        private static string CsvCell(string raw)
        {
            return CinemaPricingCatalog.SanitizeCsvCell(raw);
        }
    }
}
