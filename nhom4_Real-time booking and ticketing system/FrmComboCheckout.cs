using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using TicketBooking.Shared;

namespace nhom4_Real_time_booking_and_ticketing_system
{
    public class FrmComboCheckout : Form
    {
        private readonly ShowtimeModel _showtime;
        private readonly List<string> _seatIds;
        private readonly Dictionary<string, int> _quantities = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Label> _qtyLabels = new Dictionary<string, Label>(StringComparer.OrdinalIgnoreCase);

        private string _activeCategory = "Tất cả";
        private string _appliedVoucherCode;

        private FlowLayoutPanel _flpMenu;
        private Button _btnTabAll;
        private Button _btnTabCombo;
        private Button _btnTabSingle;

        private TextBox _txtVoucher;
        private Label _lblVoucherStatus;
        private Label _lblSeatSummary;
        private Label _lblComboSummary;
        private Label _lblTicketAmount;
        private Label _lblComboAmount;
        private Label _lblDiscountAmount;
        private Label _lblFinalTotal;

        public List<ComboOrderItem> SelectedCombos { get; private set; }
        public string AppliedVoucherCode { get { return _appliedVoucherCode; } }
        public OrderPricingBreakdown FinalPricing { get; private set; }

        public FrmComboCheckout(ShowtimeModel showtime, List<string> seatIds)
        {
            if (showtime == null) throw new ArgumentNullException("showtime");
            _showtime = showtime;
            _seatIds = seatIds != null ? seatIds.OrderBy(s => s).ToList() : new List<string>();
            SelectedCombos = new List<ComboOrderItem>();

            BuildLayout();
            RenderMenuCards();
            RecalculateSummary();
        }

        private void BuildLayout()
        {
            Text = "Menu Bắp Nước & Mã Giảm Giá — Xác Nhận Đơn Hàng";
            ClientSize = new Size(980, 650);
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            BackColor = Color.FromArgb(15, 23, 42);
            ForeColor = Color.FromArgb(241, 245, 249);
            Font = new Font("Segoe UI", 9.5F);

            // Header
            Panel pnlHeader = new Panel
            {
                Dock = DockStyle.Top,
                Height = 64,
                BackColor = Color.FromArgb(22, 33, 54),
                Padding = new Padding(20, 10, 20, 10)
            };

            Label lblTitle = new Label
            {
                Text = "CHỌN COMBO BẮP NƯỚC & ÁP DỤNG VOUCHER",
                Font = new Font("Segoe UI", 14F, FontStyle.Bold),
                ForeColor = Color.FromArgb(251, 191, 36),
                Location = new Point(20, 10),
                AutoSize = true
            };

            Label lblSub = new Label
            {
                Text = "Menu chuẩn rạp chiếu phim (CGV / Lotte / Galaxy Style) — Bạn có thể bỏ qua nếu chỉ mua vé",
                Font = new Font("Segoe UI", 8.8F),
                ForeColor = Color.FromArgb(148, 163, 184),
                Location = new Point(20, 38),
                AutoSize = true
            };

            pnlHeader.Controls.Add(lblTitle);
            pnlHeader.Controls.Add(lblSub);

            // Cột trái: Tabs + Danh sách Menu Bắp Nước
            Panel pnlLeft = new Panel
            {
                Location = new Point(16, 76),
                Size = new Size(590, 558),
                BackColor = Color.FromArgb(20, 30, 48)
            };

            Panel pnlTabs = new Panel
            {
                Dock = DockStyle.Top,
                Height = 46,
                BackColor = Color.FromArgb(24, 36, 56),
                Padding = new Padding(10, 8, 10, 8)
            };

            _btnTabAll = CreateTabButton("Tất cả (10)", 10);
            _btnTabCombo = CreateTabButton("Combo Tiết Kiệm", 122);
            _btnTabSingle = CreateTabButton("Bắp & Nước Lẻ", 268);

            _btnTabAll.Click += (s, e) => SwitchCategory("Tất cả");
            _btnTabCombo.Click += (s, e) => SwitchCategory("Combo Tiết Kiệm");
            _btnTabSingle.Click += (s, e) => SwitchCategory("Bắp & Nước Lẻ");

            pnlTabs.Controls.Add(_btnTabAll);
            pnlTabs.Controls.Add(_btnTabCombo);
            pnlTabs.Controls.Add(_btnTabSingle);

            _flpMenu = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoScroll = true,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                Padding = new Padding(12, 10, 12, 12),
                BackColor = Color.FromArgb(18, 28, 45)
            };

            pnlLeft.Controls.Add(_flpMenu);
            pnlLeft.Controls.Add(pnlTabs);

            // Cột phải: Tóm tắt đơn hàng + Voucher + Nút tiếp tục QR
            Panel pnlRight = new Panel
            {
                Location = new Point(620, 76),
                Size = new Size(344, 558),
                BackColor = Color.FromArgb(24, 36, 56),
                Padding = new Padding(16)
            };

            Label lblOrderHeading = new Label
            {
                Text = "TÓM TẮT ĐƠN HÀNG",
                Font = new Font("Segoe UI", 11.5F, FontStyle.Bold),
                ForeColor = Color.FromArgb(147, 197, 253),
                Location = new Point(16, 14),
                Size = new Size(312, 24)
            };

            Label lblShow = new Label
            {
                Text = (_showtime.RoomName ?? "Phòng chiếu") + " • " + _showtime.StartTime.ToString("HH:mm dd/MM/yyyy"),
                Font = new Font("Segoe UI", 9F),
                ForeColor = Color.FromArgb(148, 163, 184),
                Location = new Point(16, 40),
                Size = new Size(312, 20)
            };

            _lblSeatSummary = new Label
            {
                Text = "",
                Font = new Font("Segoe UI", 9F),
                ForeColor = Color.FromArgb(226, 232, 240),
                Location = new Point(16, 66),
                Size = new Size(312, 68)
            };

            _lblComboSummary = new Label
            {
                Text = "Bắp nước: Chưa chọn món nào",
                Font = new Font("Segoe UI", 9F),
                ForeColor = Color.FromArgb(125, 211, 252),
                Location = new Point(16, 138),
                Size = new Size(312, 54)
            };

            // Khối Voucher
            Panel pnlVoucher = new Panel
            {
                Location = new Point(16, 198),
                Size = new Size(312, 146),
                BackColor = Color.FromArgb(15, 23, 42),
                Padding = new Padding(10)
            };

            Label lblVoucherTitle = new Label
            {
                Text = "MÃ GIẢM GIÁ (VOUCHER)",
                Font = new Font("Segoe UI", 8.8F, FontStyle.Bold),
                ForeColor = Color.FromArgb(251, 191, 36),
                Location = new Point(10, 8),
                AutoSize = true
            };

            _txtVoucher = new TextBox
            {
                Location = new Point(10, 32),
                Size = new Size(192, 27),
                BackColor = Color.FromArgb(30, 41, 59),
                ForeColor = Color.White,
                BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("Consolas", 10.5F, FontStyle.Bold),
                CharacterCasing = CharacterCasing.Upper
            };

            Button btnApplyVoucher = new Button
            {
                Text = "Áp dụng",
                Location = new Point(210, 31),
                Size = new Size(92, 28),
                BackColor = Color.FromArgb(234, 88, 12),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 9F, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            btnApplyVoucher.FlatAppearance.BorderSize = 0;
            btnApplyVoucher.Click += BtnApplyVoucher_Click;

            _lblVoucherStatus = new Label
            {
                Text = "Chọn nhanh mã bên dưới hoặc nhập mã của bạn:",
                Font = new Font("Segoe UI", 8.2F),
                ForeColor = Color.FromArgb(148, 163, 184),
                Location = new Point(10, 64),
                Size = new Size(292, 34)
            };

            // Nút chọn nhanh Voucher
            FlowLayoutPanel flpVoucherChips = new FlowLayoutPanel
            {
                Location = new Point(8, 100),
                Size = new Size(296, 38),
                BackColor = Color.Transparent,
                WrapContents = true
            };

            foreach (VoucherDefinition v in CinemaPricingCatalog.GetAvailableVouchers())
            {
                string code = v.Code;
                Button chip = new Button
                {
                    Text = code,
                    Size = new Size(68, 24),
                    Margin = new Padding(2),
                    BackColor = Color.FromArgb(30, 41, 59),
                    ForeColor = Color.FromArgb(253, 224, 71),
                    FlatStyle = FlatStyle.Flat,
                    Font = new Font("Consolas", 8F, FontStyle.Bold),
                    Cursor = Cursors.Hand
                };
                chip.FlatAppearance.BorderColor = Color.FromArgb(71, 85, 105);
                chip.Click += (s, e) =>
                {
                    _txtVoucher.Text = code;
                    ApplyVoucherCode(code);
                };
                flpVoucherChips.Controls.Add(chip);
            }

            pnlVoucher.Controls.Add(lblVoucherTitle);
            pnlVoucher.Controls.Add(_txtVoucher);
            pnlVoucher.Controls.Add(btnApplyVoucher);
            pnlVoucher.Controls.Add(_lblVoucherStatus);
            pnlVoucher.Controls.Add(flpVoucherChips);

            // Bảng tổng kết tiền
            Panel pnlTotals = new Panel
            {
                Location = new Point(16, 354),
                Size = new Size(312, 126),
                BackColor = Color.FromArgb(15, 23, 42)
            };

            _lblTicketAmount = AddAmountRow(pnlTotals, 10, "Tiền vé xem phim:", "0 đ", Color.White);
            _lblComboAmount = AddAmountRow(pnlTotals, 36, "Tiền bắp nước:", "0 đ", Color.FromArgb(56, 189, 248));
            _lblDiscountAmount = AddAmountRow(pnlTotals, 62, "Giảm giá Voucher:", "-0 đ", Color.FromArgb(74, 222, 128));

            Panel divider = new Panel
            {
                Location = new Point(10, 88),
                Size = new Size(292, 1),
                BackColor = Color.FromArgb(51, 65, 85)
            };
            pnlTotals.Controls.Add(divider);

            Label lblFinalCaption = new Label
            {
                Text = "TỔNG CỘNG:",
                Font = new Font("Segoe UI", 10.5F, FontStyle.Bold),
                ForeColor = Color.White,
                Location = new Point(10, 96),
                AutoSize = true
            };
            _lblFinalTotal = new Label
            {
                Text = "0 VNĐ",
                Font = new Font("Segoe UI", 12.5F, FontStyle.Bold),
                ForeColor = Color.FromArgb(251, 191, 36),
                TextAlign = ContentAlignment.MiddleRight,
                Location = new Point(120, 93),
                Size = new Size(182, 26)
            };
            pnlTotals.Controls.Add(lblFinalCaption);
            pnlTotals.Controls.Add(_lblFinalTotal);

            // Nút hành động
            Button btnProceedQr = new Button
            {
                Text = "TIẾP TỤC TẠO MÃ QR →",
                Location = new Point(16, 492),
                Size = new Size(216, 48),
                BackColor = Color.FromArgb(22, 163, 74),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 10F, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            btnProceedQr.FlatAppearance.BorderSize = 0;
            btnProceedQr.Click += BtnProceedQr_Click;

            Button btnCancel = new Button
            {
                Text = "Quay lại",
                Location = new Point(240, 492),
                Size = new Size(88, 48),
                BackColor = Color.FromArgb(51, 65, 85),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            btnCancel.FlatAppearance.BorderSize = 0;
            btnCancel.Click += (s, e) =>
            {
                DialogResult = DialogResult.Cancel;
                Close();
            };

            pnlRight.Controls.Add(lblOrderHeading);
            pnlRight.Controls.Add(lblShow);
            pnlRight.Controls.Add(_lblSeatSummary);
            pnlRight.Controls.Add(_lblComboSummary);
            pnlRight.Controls.Add(pnlVoucher);
            pnlRight.Controls.Add(pnlTotals);
            pnlRight.Controls.Add(btnProceedQr);
            pnlRight.Controls.Add(btnCancel);

            Controls.Add(pnlRight);
            Controls.Add(pnlLeft);
            Controls.Add(pnlHeader);

            CancelButton = btnCancel;
            UpdateTabStyles();
        }

        private static Label AddAmountRow(Panel host, int top, string caption, string initialValue, Color valueColor)
        {
            Label lblCap = new Label
            {
                Text = caption,
                Font = new Font("Segoe UI", 9F),
                ForeColor = Color.FromArgb(148, 163, 184),
                Location = new Point(10, top),
                AutoSize = true
            };
            Label lblVal = new Label
            {
                Text = initialValue,
                Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
                ForeColor = valueColor,
                TextAlign = ContentAlignment.MiddleRight,
                Location = new Point(150, top),
                Size = new Size(152, 20)
            };
            host.Controls.Add(lblCap);
            host.Controls.Add(lblVal);
            return lblVal;
        }

        private static Button CreateTabButton(string text, int left)
        {
            Button btn = new Button
            {
                Text = text,
                Location = new Point(left, 8),
                Size = new Size(text.Length > 13 ? 138 : 106, 30),
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 9F, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            btn.FlatAppearance.BorderSize = 0;
            return btn;
        }

        private void SwitchCategory(string category)
        {
            _activeCategory = category;
            UpdateTabStyles();
            RenderMenuCards();
        }

        private void UpdateTabStyles()
        {
            StyleTab(_btnTabAll, _activeCategory == "Tất cả");
            StyleTab(_btnTabCombo, _activeCategory == "Combo Tiết Kiệm");
            StyleTab(_btnTabSingle, _activeCategory == "Bắp & Nước Lẻ");
        }

        private static void StyleTab(Button btn, bool active)
        {
            btn.BackColor = active ? Color.FromArgb(220, 38, 38) : Color.FromArgb(30, 41, 59);
            btn.ForeColor = active ? Color.White : Color.FromArgb(203, 213, 225);
        }

        private void RenderMenuCards()
        {
            _flpMenu.SuspendLayout();
            _flpMenu.Controls.Clear();
            _qtyLabels.Clear();

            IEnumerable<ConcessionItemModel> items = CinemaPricingCatalog.GetConcessionMenu();
            if (_activeCategory != "Tất cả")
            {
                items = items.Where(x => string.Equals(x.Category, _activeCategory, StringComparison.OrdinalIgnoreCase));
            }

            foreach (ConcessionItemModel item in items)
            {
                int currentQty;
                _quantities.TryGetValue(item.Code, out currentQty);

                Panel card = new Panel
                {
                    Width = 544,
                    Height = 82,
                    Margin = new Padding(0, 0, 0, 8),
                    BackColor = currentQty > 0 ? Color.FromArgb(30, 48, 74) : Color.FromArgb(26, 38, 59)
                };

                // Badge tag màu bên trái
                bool isCombo = string.Equals(item.Category, "Combo Tiết Kiệm", StringComparison.OrdinalIgnoreCase);
                Label lblTag = new Label
                {
                    Text = item.Tag,
                    BackColor = isCombo ? Color.FromArgb(185, 28, 28) : Color.FromArgb(2, 132, 199),
                    ForeColor = Color.White,
                    Font = new Font("Segoe UI", 7.5F, FontStyle.Bold),
                    TextAlign = ContentAlignment.MiddleCenter,
                    Location = new Point(10, 10),
                    Size = new Size(76, 20)
                };

                Label lblName = new Label
                {
                    Text = item.Name,
                    Font = new Font("Segoe UI", 10.5F, FontStyle.Bold),
                    ForeColor = Color.White,
                    Location = new Point(94, 8),
                    Size = new Size(320, 24)
                };

                Label lblDesc = new Label
                {
                    Text = item.Description,
                    Font = new Font("Segoe UI", 8.5F),
                    ForeColor = Color.FromArgb(148, 163, 184),
                    Location = new Point(10, 36),
                    Size = new Size(396, 38)
                };

                Label lblPrice = new Label
                {
                    Text = item.Price.ToString("N0") + " đ",
                    Font = new Font("Segoe UI", 10.5F, FontStyle.Bold),
                    ForeColor = Color.FromArgb(251, 191, 36),
                    TextAlign = ContentAlignment.MiddleRight,
                    Location = new Point(414, 10),
                    Size = new Size(118, 22)
                };

                string code = item.Code;
                Button btnMinus = new Button
                {
                    Text = "−",
                    Location = new Point(422, 42),
                    Size = new Size(32, 28),
                    BackColor = Color.FromArgb(51, 65, 85),
                    ForeColor = Color.White,
                    FlatStyle = FlatStyle.Flat,
                    Font = new Font("Segoe UI", 11F, FontStyle.Bold),
                    Cursor = Cursors.Hand
                };
                btnMinus.FlatAppearance.BorderSize = 0;

                Label lblQty = new Label
                {
                    Text = currentQty.ToString(),
                    Location = new Point(458, 42),
                    Size = new Size(36, 28),
                    TextAlign = ContentAlignment.MiddleCenter,
                    Font = new Font("Segoe UI", 10.5F, FontStyle.Bold),
                    ForeColor = currentQty > 0 ? Color.FromArgb(74, 222, 128) : Color.FromArgb(203, 213, 225)
                };
                _qtyLabels[code] = lblQty;

                Button btnPlus = new Button
                {
                    Text = "+",
                    Location = new Point(498, 42),
                    Size = new Size(32, 28),
                    BackColor = Color.FromArgb(22, 163, 74),
                    ForeColor = Color.White,
                    FlatStyle = FlatStyle.Flat,
                    Font = new Font("Segoe UI", 11F, FontStyle.Bold),
                    Cursor = Cursors.Hand
                };
                btnPlus.FlatAppearance.BorderSize = 0;

                btnMinus.Click += (s, e) => AdjustQuantity(code, -1, card);
                btnPlus.Click += (s, e) => AdjustQuantity(code, +1, card);

                card.Controls.Add(lblTag);
                card.Controls.Add(lblName);
                card.Controls.Add(lblDesc);
                card.Controls.Add(lblPrice);
                card.Controls.Add(btnMinus);
                card.Controls.Add(lblQty);
                card.Controls.Add(btnPlus);

                _flpMenu.Controls.Add(card);
            }

            _flpMenu.ResumeLayout(true);
        }

        private void AdjustQuantity(string itemCode, int delta, Panel card)
        {
            int cur;
            _quantities.TryGetValue(itemCode, out cur);
            int next = Math.Max(0, Math.Min(10, cur + delta));
            _quantities[itemCode] = next;

            Label lbl;
            if (_qtyLabels.TryGetValue(itemCode, out lbl))
            {
                lbl.Text = next.ToString();
                lbl.ForeColor = next > 0 ? Color.FromArgb(74, 222, 128) : Color.FromArgb(203, 213, 225);
            }
            if (card != null)
            {
                card.BackColor = next > 0 ? Color.FromArgb(30, 48, 74) : Color.FromArgb(26, 38, 59);
            }

            RecalculateSummary();
        }

        private void BtnApplyVoucher_Click(object sender, EventArgs e)
        {
            ApplyVoucherCode(_txtVoucher.Text);
        }

        private void ApplyVoucherCode(string rawCode)
        {
            string trimmed = string.IsNullOrWhiteSpace(rawCode) ? null : rawCode.Trim().ToUpperInvariant();
            _appliedVoucherCode = trimmed;
            RecalculateSummary();
        }

        private List<ComboOrderItem> BuildSelectedComboList()
        {
            return _quantities
                .Where(kv => kv.Value > 0)
                .Select(kv => new ComboOrderItem { ItemCode = kv.Key, Quantity = kv.Value })
                .ToList();
        }

        private void RecalculateSummary()
        {
            List<ComboOrderItem> combos = BuildSelectedComboList();
            OrderPricingBreakdown pricing = CinemaPricingCatalog.CalculateOrderPricing(
                _showtime.TicketPrice,
                _seatIds,
                combos,
                _appliedVoucherCode);

            FinalPricing = pricing;

            List<string> seatLines = _seatIds
                .Select(id =>
                {
                    decimal p;
                    pricing.SeatPrices.TryGetValue(id, out p);
                    return CinemaPricingCatalog.FormatSeatWithTier(id) + " (" + p.ToString("N0") + "đ)";
                })
                .ToList();

            _lblSeatSummary.Text = "Ghế (" + _seatIds.Count + "): " + string.Join(", ", seatLines);
            _lblComboSummary.Text = string.IsNullOrWhiteSpace(pricing.ComboSummary)
                ? "Bắp nước: Chưa chọn món nào (có thể đặt kèm ở bên trái)"
                : "Bắp nước: " + pricing.ComboSummary;

            if (!string.IsNullOrWhiteSpace(_appliedVoucherCode))
            {
                _lblVoucherStatus.Text = pricing.VoucherMessage ?? "";
                _lblVoucherStatus.ForeColor = pricing.VoucherValid
                    ? Color.FromArgb(74, 222, 128)
                    : Color.FromArgb(248, 113, 113);
            }
            else
            {
                _lblVoucherStatus.Text = "Chọn nhanh mã bên dưới hoặc nhập mã của bạn:";
                _lblVoucherStatus.ForeColor = Color.FromArgb(148, 163, 184);
            }

            _lblTicketAmount.Text = pricing.TicketSubtotal.ToString("N0") + " đ";
            _lblComboAmount.Text = pricing.ComboTotal.ToString("N0") + " đ";
            _lblDiscountAmount.Text = "-" + pricing.DiscountAmount.ToString("N0") + " đ";
            _lblFinalTotal.Text = pricing.FinalTotal.ToString("N0") + " VNĐ";
        }

        private void BtnProceedQr_Click(object sender, EventArgs e)
        {
            if (!string.IsNullOrWhiteSpace(_txtVoucher.Text) &&
                !string.Equals(_txtVoucher.Text.Trim(), _appliedVoucherCode, StringComparison.OrdinalIgnoreCase))
            {
                ApplyVoucherCode(_txtVoucher.Text);
            }

            if (!string.IsNullOrWhiteSpace(_appliedVoucherCode) && FinalPricing != null && !FinalPricing.VoucherValid)
            {
                DialogResult ask = MessageBox.Show(
                    (FinalPricing.VoucherMessage ?? "Mã giảm giá chưa hợp lệ.") + "\nBạn có muốn tiếp tục thanh toán KHÔNG áp mã giảm giá không?",
                    "Mã giảm giá chưa hợp lệ",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning);
                if (ask != DialogResult.Yes)
                    return;

                _appliedVoucherCode = null;
                _txtVoucher.Text = string.Empty;
                RecalculateSummary();
            }

            SelectedCombos = BuildSelectedComboList();
            DialogResult = DialogResult.OK;
            Close();
        }
    }
}
