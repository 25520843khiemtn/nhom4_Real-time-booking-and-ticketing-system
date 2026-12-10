using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using TicketBooking.Shared;

namespace TicketBooking.Server
{
    public class FrmTicketCheckin : Form
    {
        private readonly Func<BookingService> _serviceProvider;
        private readonly string _staffWebUrl;
        private TextBox _txtCode;
        private TextBox _txtStaffName;
        private Button _btnVerify;
        private RoundedCardPanel _cardResult;
        private Label _lblResultBadge;
        private Label _lblResultMessage;
        private Label _lblDetailMovie;
        private Label _lblDetailSeats;
        private Label _lblDetailCombo;
        private Label _lblDetailCustomer;
        private DataGridView _dgvRecent;
        private Bitmap _staffQrBitmap;

        public FrmTicketCheckin(Func<BookingService> serviceProvider, string paymentBaseUrl, string staffCheckInPin = null)
        {
            _serviceProvider = serviceProvider;
            if (!string.IsNullOrWhiteSpace(paymentBaseUrl))
            {
                string baseCheckin = paymentBaseUrl.TrimEnd('/') + "/checkin";
                _staffWebUrl = !string.IsNullOrWhiteSpace(staffCheckInPin)
                    ? baseCheckin + "?pin=" + Uri.EscapeDataString(staffCheckInPin.Trim())
                    : baseCheckin;
            }
            else
            {
                _staffWebUrl = null;
            }

            BuildLayout();
        }

        private void BuildLayout()
        {
            Text = "Soát Vé QR Check-In — Chống Dùng Lại 2 Lần";
            ClientSize = new Size(1040, 680);
            MinimumSize = new Size(960, 620);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = ServerTheme.BgCanvas;
            ForeColor = ServerTheme.TextPrimary;
            Font = new Font("Segoe UI", 9.5F);
            DoubleBuffered = true;

            // Header
            CyberHeaderBanner header = new CyberHeaderBanner
            {
                Size = new Size(1040, 68),
                Dock = DockStyle.Top
            };

            Label lblTitle = new Label
            {
                Text = "CỔNG SOÁT VÉ QR CHECK-IN (ANTI-REUSE)",
                Font = new Font("Segoe UI", 14.5F, FontStyle.Bold),
                ForeColor = ServerTheme.TextPrimary,
                BackColor = Color.Transparent,
                Location = new Point(82, 11),
                AutoSize = true
            };

            Label lblSub = new Label
            {
                Text = "Quét mã QR trên Email vé điện tử hoặc nhập mã giao dịch (#GD...) — Tự động cảnh báo đỏ nếu vé đã sử dụng",
                Font = new Font("Segoe UI", 8.8F),
                ForeColor = ServerTheme.AccentCyan,
                BackColor = Color.Transparent,
                Location = new Point(84, 38),
                AutoSize = true
            };

            header.Controls.Add(lblTitle);
            header.Controls.Add(lblSub);

            // Vùng trên: Trái = Nhập mã + Thẻ kết quả | Phải = QR mở Staff Web trên điện thoại
            Panel pnlTop = new Panel
            {
                Dock = DockStyle.Top,
                Height = 326,
                Padding = new Padding(18, 12, 18, 8),
                BackColor = ServerTheme.BgCanvas
            };

            // Card Trái: Nhập & Kết quả
            RoundedCardPanel cardLeft = new RoundedCardPanel
            {
                Location = new Point(18, 12),
                Size = new Size(718, 304),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                CardBackColor = ServerTheme.BgSurface,
                BorderColor = ServerTheme.BorderSubtle,
                CornerRadius = 12
            };

            Label lblInput = new Label
            {
                Text = "MÃ QR VÉ ĐIỆN TỬ HOẶC MÃ GIAO DỊCH (VD: TICKET|GD#12|... HOẶC #GD12)",
                Font = new Font("Segoe UI", 8F, FontStyle.Bold),
                ForeColor = ServerTheme.TextSecondary,
                BackColor = Color.Transparent,
                Location = new Point(16, 12),
                AutoSize = true
            };

            _txtCode = new TextBox
            {
                Location = new Point(16, 32),
                Size = new Size(430, 30),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            };
            ServerTheme.StyleDarkTextBox(_txtCode);
            _txtCode.Font = new Font("Consolas", 10.5F, FontStyle.Bold);
            _txtCode.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter)
                {
                    e.SuppressKeyPress = true;
                    ExecuteCheckIn();
                }
            };

            _txtStaffName = new TextBox
            {
                Text = "Quầy Soát Vé 01",
                Location = new Point(456, 32),
                Size = new Size(126, 30),
                Anchor = AnchorStyles.Top | AnchorStyles.Right
            };
            ServerTheme.StyleDarkTextBox(_txtStaffName);

            _btnVerify = new Button
            {
                Text = "✓ SOÁT VÉ",
                Location = new Point(590, 30),
                Size = new Size(112, 32),
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                Font = new Font("Segoe UI", 9.5F, FontStyle.Bold)
            };
            ServerTheme.StyleCyberButton(_btnVerify, ServerTheme.AccentCyan, Color.FromArgb(2, 132, 199));
            _btnVerify.Click += (s, e) => ExecuteCheckIn();

            _cardResult = new RoundedCardPanel
            {
                Location = new Point(16, 76),
                Size = new Size(686, 212),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                CardBackColor = ServerTheme.BgCard,
                BorderColor = ServerTheme.BorderSubtle,
                ShowLeftAccentBar = true,
                AccentBarColor = ServerTheme.AccentCyan,
                CornerRadius = 10
            };

            _lblResultBadge = new Label
            {
                Text = "SẴN SÀNG QUÉT VÉ",
                Font = new Font("Segoe UI", 14F, FontStyle.Bold),
                ForeColor = ServerTheme.AccentCyan,
                BackColor = Color.Transparent,
                Location = new Point(18, 16),
                Size = new Size(650, 30),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            };

            _lblResultMessage = new Label
            {
                Text = "Đặt con trỏ vào ô nhập ở trên, quét mã QR trên Gmail hoặc gõ mã #GD rồi nhấn Enter.",
                Font = new Font("Segoe UI", 9.5F),
                ForeColor = ServerTheme.TextSecondary,
                BackColor = Color.Transparent,
                Location = new Point(18, 48),
                Size = new Size(650, 36),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            };

            _lblDetailMovie = CreateDetailLabel(18, 92, "Phim & Suất: —");
            _lblDetailSeats = CreateDetailLabel(18, 118, "Ghế: —");
            _lblDetailCombo = CreateDetailLabel(18, 144, "Bắp nước kèm theo: —");
            _lblDetailCustomer = CreateDetailLabel(18, 170, "Khách hàng / Trạng thái: —");

            _cardResult.Controls.Add(_lblResultBadge);
            _cardResult.Controls.Add(_lblResultMessage);
            _cardResult.Controls.Add(_lblDetailMovie);
            _cardResult.Controls.Add(_lblDetailSeats);
            _cardResult.Controls.Add(_lblDetailCombo);
            _cardResult.Controls.Add(_lblDetailCustomer);

            cardLeft.Controls.Add(lblInput);
            cardLeft.Controls.Add(_txtCode);
            cardLeft.Controls.Add(_txtStaffName);
            cardLeft.Controls.Add(_btnVerify);
            cardLeft.Controls.Add(_cardResult);

            // Card Phải: QR Mobile Staff Scanner
            RoundedCardPanel cardMobile = new RoundedCardPanel
            {
                Location = new Point(748, 12),
                Size = new Size(274, 304),
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                CardBackColor = ServerTheme.BgSurface,
                BorderColor = ServerTheme.BorderSubtle,
                ShowLeftAccentBar = true,
                AccentBarColor = ServerTheme.AccentIndigo,
                CornerRadius = 12
            };

            Label lblMobTitle = new Label
            {
                Text = "SOÁT VÉ TRÊN ĐIỆN THOẠI",
                Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
                ForeColor = ServerTheme.AccentCyan,
                BackColor = Color.Transparent,
                TextAlign = ContentAlignment.MiddleCenter,
                Location = new Point(10, 14),
                Size = new Size(254, 22)
            };

            Panel pnlQrBox = new Panel
            {
                BackColor = Color.White,
                Location = new Point(51, 42),
                Size = new Size(172, 172),
                Padding = new Padding(6)
            };

            PictureBox picStaffQr = new PictureBox
            {
                Dock = DockStyle.Fill,
                BackColor = Color.White,
                SizeMode = PictureBoxSizeMode.Zoom
            };
            pnlQrBox.Controls.Add(picStaffQr);

            Label lblMobUrl = new Label
            {
                Text = string.IsNullOrWhiteSpace(_staffWebUrl)
                    ? "Khởi động Server để bật link Staff Mobile (/checkin)"
                    : _staffWebUrl,
                Font = new Font("Consolas", 8F),
                ForeColor = ServerTheme.TextSecondary,
                BackColor = Color.Transparent,
                TextAlign = ContentAlignment.MiddleCenter,
                Location = new Point(10, 220),
                Size = new Size(254, 34)
            };

            Button btnOpenStaffWeb = new Button
            {
                Text = "Mở trang Staff Check-in",
                Location = new Point(22, 258),
                Size = new Size(230, 34),
                Font = new Font("Segoe UI", 9F, FontStyle.Bold),
                Enabled = !string.IsNullOrWhiteSpace(_staffWebUrl)
            };
            ServerTheme.StyleCyberButton(btnOpenStaffWeb, ServerTheme.AccentIndigo, Color.FromArgb(67, 56, 202));
            btnOpenStaffWeb.Click += (s, e) =>
            {
                if (!string.IsNullOrWhiteSpace(_staffWebUrl))
                {
                    try { Process.Start(_staffWebUrl); } catch { }
                }
            };

            if (!string.IsNullOrWhiteSpace(_staffWebUrl))
            {
                RenderQrToPictureBox(_staffWebUrl, picStaffQr);
            }

            cardMobile.Controls.Add(lblMobTitle);
            cardMobile.Controls.Add(pnlQrBox);
            cardMobile.Controls.Add(lblMobUrl);
            cardMobile.Controls.Add(btnOpenStaffWeb);

            pnlTop.Controls.Add(cardLeft);
            pnlTop.Controls.Add(cardMobile);

            // Vùng dưới: Bảng lịch sử lượt soát vé trong ca
            Panel pnlBottom = new Panel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(18, 4, 18, 16),
                BackColor = ServerTheme.BgCanvas
            };

            RoundedCardPanel cardLog = new RoundedCardPanel
            {
                Dock = DockStyle.Fill,
                CardBackColor = ServerTheme.BgSurface,
                BorderColor = ServerTheme.BorderSubtle,
                CornerRadius = 12,
                Padding = new Padding(12)
            };

            Label lblLogHeading = new Label
            {
                Text = "●  LỊCH SỬ SOÁT VÉ TRONG CA LÀM VIỆC",
                Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
                ForeColor = ServerTheme.AccentCyan,
                BackColor = Color.Transparent,
                Dock = DockStyle.Top,
                Height = 26
            };

            _dgvRecent = new DataGridView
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
            _dgvRecent.ColumnHeadersDefaultCellStyle.BackColor = ServerTheme.BgCard;
            _dgvRecent.ColumnHeadersDefaultCellStyle.ForeColor = ServerTheme.AccentCyan;
            _dgvRecent.ColumnHeadersDefaultCellStyle.Font = new Font("Segoe UI", 9F, FontStyle.Bold);
            _dgvRecent.ColumnHeadersHeight = 32;
            _dgvRecent.DefaultCellStyle.BackColor = ServerTheme.BgTerminal;
            _dgvRecent.DefaultCellStyle.ForeColor = ServerTheme.TextPrimary;
            _dgvRecent.DefaultCellStyle.SelectionBackColor = Color.FromArgb(30, 58, 138);
            _dgvRecent.DefaultCellStyle.Font = new Font("Segoe UI", 9F);
            _dgvRecent.RowTemplate.Height = 28;

            _dgvRecent.Columns.Add("Time", "Giờ soát");
            _dgvRecent.Columns.Add("TxId", "Mã GD");
            _dgvRecent.Columns.Add("Status", "Kết quả");
            _dgvRecent.Columns.Add("Movie", "Phim");
            _dgvRecent.Columns.Add("Seats", "Ghế");
            _dgvRecent.Columns.Add("Combo", "Bắp nước");
            _dgvRecent.Columns.Add("Customer", "Khách hàng");
            _dgvRecent.Columns[0].FillWeight = 65;
            _dgvRecent.Columns[1].FillWeight = 55;
            _dgvRecent.Columns[2].FillWeight = 90;
            _dgvRecent.Columns[3].FillWeight = 135;
            _dgvRecent.Columns[4].FillWeight = 90;
            _dgvRecent.Columns[5].FillWeight = 115;
            _dgvRecent.Columns[6].FillWeight = 85;

            cardLog.Controls.Add(_dgvRecent);
            cardLog.Controls.Add(lblLogHeading);
            pnlBottom.Controls.Add(cardLog);

            Controls.Add(pnlBottom);
            Controls.Add(pnlTop);
            Controls.Add(header);

            Shown += (s, e) => _txtCode.Focus();
        }

        private static Label CreateDetailLabel(int x, int y, string text)
        {
            return new Label
            {
                Text = text,
                Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
                ForeColor = ServerTheme.TextPrimary,
                BackColor = Color.Transparent,
                Location = new Point(x, y),
                Size = new Size(650, 22),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                AutoEllipsis = true
            };
        }

        private void RenderQrToPictureBox(string url, PictureBox pic)
        {
            try
            {
                bool[,] matrix = QrCodeEncoder.Encode(url);
                int modules = matrix.GetLength(0);
                int quiet = 3;
                int scale = 5;
                int size = (modules + quiet * 2) * scale;
                Bitmap bmp = new Bitmap(size, size);
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.InterpolationMode = InterpolationMode.NearestNeighbor;
                    g.Clear(Color.White);
                    using (SolidBrush br = new SolidBrush(Color.Black))
                    {
                        for (int y = 0; y < modules; y++)
                            for (int x = 0; x < modules; x++)
                                if (matrix[y, x])
                                    g.FillRectangle(br, (x + quiet) * scale, (y + quiet) * scale, scale, scale);
                    }
                }
                _staffQrBitmap = bmp;
                pic.Image = bmp;
            }
            catch { }
        }

        private void ExecuteCheckIn()
        {
            string rawCode = _txtCode.Text != null ? _txtCode.Text.Trim() : string.Empty;
            if (string.IsNullOrWhiteSpace(rawCode))
            {
                _txtCode.Focus();
                return;
            }

            BookingService service = _serviceProvider != null ? _serviceProvider() : null;
            if (service == null)
            {
                MessageBox.Show("Chưa kết nối được dịch vụ dữ liệu (hãy khởi động Server hoặc điền SQL Connection String).", "Thông báo", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            try
            {
                string staff = string.IsNullOrWhiteSpace(_txtStaffName.Text) ? "Server Console" : _txtStaffName.Text.Trim();
                TicketCheckInResultModel result = service.CheckInTicket(rawCode, staff);
                DisplayResult(result);
            }
            catch (Exception ex)
            {
                MessageBox.Show("Lỗi khi soát vé: " + ex.Message, "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                _txtCode.SelectAll();
                _txtCode.Focus();
            }
        }

        private void DisplayResult(TicketCheckInResultModel result)
        {
            if (result == null) return;

            bool isValid = result.Status == TicketCheckInStatus.VALID_CHECKED_IN;
            bool isUsed = result.Status == TicketCheckInStatus.ALREADY_USED;

            if (isValid)
            {
                _cardResult.CardBackColor = Color.FromArgb(14, 46, 36);
                _cardResult.BorderColor = ServerTheme.AccentEmerald;
                _cardResult.AccentBarColor = ServerTheme.AccentEmerald;
                _lblResultBadge.Text = "✓  VÉ HỢP LỆ — CHO PHÉP VÀO RẠP";
                _lblResultBadge.ForeColor = ServerTheme.AccentEmerald;
            }
            else if (isUsed)
            {
                _cardResult.CardBackColor = Color.FromArgb(62, 18, 24);
                _cardResult.BorderColor = ServerTheme.AccentRed;
                _cardResult.AccentBarColor = ServerTheme.AccentRed;
                _lblResultBadge.Text = "✕  CẢNH BÁO — VÉ ĐÃ ĐƯỢC SỬ DỤNG!";
                _lblResultBadge.ForeColor = Color.FromArgb(248, 113, 113);
            }
            else
            {
                _cardResult.CardBackColor = Color.FromArgb(56, 42, 16);
                _cardResult.BorderColor = ServerTheme.AccentAmber;
                _cardResult.AccentBarColor = ServerTheme.AccentAmber;
                _lblResultBadge.Text = "!  VÉ KHÔNG HỢP LỆ / KHÔNG TÌM THẤY";
                _lblResultBadge.ForeColor = ServerTheme.AccentAmber;
            }

            _lblResultMessage.Text = result.Message ?? "";
            _lblResultMessage.ForeColor = Color.White;

            string showText = result.StartTime.HasValue ? result.StartTime.Value.ToString("HH:mm dd/MM/yyyy") : "-";
            _lblDetailMovie.Text = "Phim & Suất: " + (result.MovieTitle ?? "-") + "  |  " + (result.RoomName ?? "-") + " (" + showText + ")";
            _lblDetailSeats.Text = "Ghế: " + (result.SeatsDisplay ?? "-");
            _lblDetailSeats.ForeColor = Color.FromArgb(253, 224, 71);
            _lblDetailCombo.Text = "Bắp nước phát kèm: " + (string.IsNullOrWhiteSpace(result.ComboSummary) ? "Không đặt combo" : result.ComboSummary);
            _lblDetailCombo.ForeColor = string.IsNullOrWhiteSpace(result.ComboSummary) ? ServerTheme.TextSecondary : ServerTheme.AccentCyan;
            _lblDetailCustomer.Text = "Khách hàng: " + (result.CustomerName ?? "-") +
                                      (result.CheckedInAt.HasValue ? ("  •  Check-in lúc " + result.CheckedInAt.Value.ToString("HH:mm:ss dd/MM/yyyy") + " (" + (result.CheckedInBy ?? "-") + ")") : "");

            _cardResult.Invalidate();

            // Thêm vào đầu bảng lịch sử ca làm việc
            string statusLabel = isValid ? "✓ HỢP LỆ" : (isUsed ? "✕ ĐÃ DÙNG" : "! LỖI");
            _dgvRecent.Rows.Insert(0,
                DateTime.Now.ToString("HH:mm:ss"),
                result.TransactionId > 0 ? "#GD" + result.TransactionId : "-",
                statusLabel,
                result.MovieTitle ?? "-",
                result.SeatsDisplay ?? "-",
                string.IsNullOrWhiteSpace(result.ComboSummary) ? "-" : result.ComboSummary,
                result.CustomerName ?? "-");
            Color rowFore = isValid ? ServerTheme.AccentEmerald : (isUsed ? Color.FromArgb(248, 113, 113) : ServerTheme.AccentAmber);
            _dgvRecent.Rows[0].Cells[2].Style.ForeColor = rowFore;
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            if (_staffQrBitmap != null)
            {
                _staffQrBitmap.Dispose();
                _staffQrBitmap = null;
            }
            base.OnFormClosed(e);
        }
    }
}
