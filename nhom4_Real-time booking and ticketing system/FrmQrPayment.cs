using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Threading.Tasks;
using System.Windows.Forms;
using Newtonsoft.Json.Linq;
using TicketBooking.Shared;
using nhom4_Real_time_booking_and_ticketing_system.Network;

namespace nhom4_Real_time_booking_and_ticketing_system
{
    public class FrmQrPayment : Form
    {
        private readonly PaymentQrInfoModel _initialInfo;
        private readonly DateTime _expiresAtUtc;
        private readonly Timer _pollTimer;
        private int _tickCount;
        private bool _isPolling;
        private bool _resolved;
        private bool _closedByUserButton;
        private Bitmap _qrBitmap;

        private PictureBox _picQr;
        private Label _lblStatus;
        private Label _lblCountdown;
        private TextBox _txtUrl;
        private Button _btnOpenBrowser;
        private Button _btnCancelWait;

        public PaymentQrInfoModel PaymentResult { get; private set; }
        public bool ClosedManually { get; private set; }

        public FrmQrPayment(PaymentQrInfoModel info)
        {
            if (info == null)
                throw new ArgumentNullException("info");

            _initialInfo = info;
            _expiresAtUtc = DateTime.UtcNow.AddSeconds(Math.Max(5, info.RemainingSeconds));

            BuildLayout();
            RenderQrImage(info.PaymentUrl);

            _pollTimer = new Timer();
            _pollTimer.Interval = 1000;
            _pollTimer.Tick += PollTimer_Tick;

            Load += FrmQrPayment_Load;
            FormClosed += FrmQrPayment_FormClosed;
        }

        private void BuildLayout()
        {
            Text = "Thanh toán qua mã QR";
            ClientSize = new Size(470, 680);
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            BackColor = Color.FromArgb(16, 24, 39);
            ForeColor = Color.FromArgb(243, 244, 246);
            Font = new Font("Segoe UI", 10F);

            Label lblTitle = new Label
            {
                Text = "QUÉT MÃ QR ĐỂ XÁC NHẬN THANH TOÁN",
                Font = new Font("Segoe UI", 13F, FontStyle.Bold),
                ForeColor = Color.FromArgb(147, 197, 253),
                TextAlign = ContentAlignment.MiddleCenter,
                Location = new Point(16, 14),
                Size = new Size(438, 30)
            };

            Label lblSub = new Label
            {
                Text = "Mở camera điện thoại (cùng Wi-Fi) để quét và chọn Xác nhận / Hủy",
                Font = new Font("Segoe UI", 9F),
                ForeColor = Color.FromArgb(156, 163, 175),
                TextAlign = ContentAlignment.MiddleCenter,
                Location = new Point(16, 44),
                Size = new Size(438, 22)
            };

            Panel pnlQrHost = new Panel
            {
                BackColor = Color.White,
                Location = new Point(95, 74),
                Size = new Size(280, 280),
                Padding = new Padding(8)
            };

            _picQr = new PictureBox
            {
                Dock = DockStyle.Fill,
                BackColor = Color.White,
                SizeMode = PictureBoxSizeMode.Zoom
            };
            pnlQrHost.Controls.Add(_picQr);

            Panel pnlInfo = new Panel
            {
                BackColor = Color.FromArgb(24, 36, 56),
                Location = new Point(24, 366),
                Size = new Size(422, 152),
                Padding = new Padding(12)
            };

            string seatText = _initialInfo.SeatIds != null
                ? string.Join(", ", _initialInfo.SeatIds.ConvertAll(CinemaPricingCatalog.FormatSeatWithTier))
                : "-";
            Label lblMovie = new Label
            {
                Text = "Phim: " + (_initialInfo.MovieTitle ?? ("Suất #" + _initialInfo.ShowtimeId)),
                Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
                ForeColor = Color.White,
                Location = new Point(12, 8),
                Size = new Size(398, 22)
            };
            Label lblShow = new Label
            {
                Text = "Suất chiếu: " + (_initialInfo.RoomName ?? "-") + " - " + _initialInfo.StartTime.ToString("HH:mm dd/MM/yyyy"),
                Font = new Font("Segoe UI", 8.8F),
                ForeColor = Color.FromArgb(209, 213, 219),
                Location = new Point(12, 31),
                Size = new Size(398, 20)
            };
            Label lblSeats = new Label
            {
                Text = "Ghế: " + seatText,
                Font = new Font("Segoe UI", 8.8F),
                ForeColor = Color.FromArgb(209, 213, 219),
                Location = new Point(12, 52),
                Size = new Size(398, 20)
            };
            string comboLine = string.IsNullOrWhiteSpace(_initialInfo.ComboSummary)
                ? "Bắp nước: Không đặt kèm"
                : "Bắp nước: " + _initialInfo.ComboSummary + " (+" + _initialInfo.ComboTotal.ToString("N0") + "đ)";
            Label lblCombo = new Label
            {
                Text = comboLine,
                Font = new Font("Segoe UI", 8.5F),
                ForeColor = Color.FromArgb(125, 211, 252),
                Location = new Point(12, 74),
                Size = new Size(398, 20),
                AutoEllipsis = true
            };
            string voucherLine = (!string.IsNullOrWhiteSpace(_initialInfo.VoucherCode) && _initialInfo.DiscountAmount > 0)
                ? "Voucher " + _initialInfo.VoucherCode + ": -" + _initialInfo.DiscountAmount.ToString("N0") + " VNĐ"
                : "Voucher: Không áp dụng";
            Label lblVoucher = new Label
            {
                Text = voucherLine,
                Font = new Font("Segoe UI", 8.5F),
                ForeColor = (!string.IsNullOrWhiteSpace(_initialInfo.VoucherCode) && _initialInfo.DiscountAmount > 0)
                    ? Color.FromArgb(74, 222, 128)
                    : Color.FromArgb(148, 163, 184),
                Location = new Point(12, 95),
                Size = new Size(398, 20)
            };
            Label lblTotal = new Label
            {
                Text = "Tổng thanh toán: " + _initialInfo.TotalPrice.ToString("N0") + " VNĐ",
                Font = new Font("Segoe UI", 11F, FontStyle.Bold),
                ForeColor = Color.FromArgb(251, 191, 36),
                Location = new Point(12, 118),
                Size = new Size(398, 26)
            };

            pnlInfo.Controls.Add(lblMovie);
            pnlInfo.Controls.Add(lblShow);
            pnlInfo.Controls.Add(lblSeats);
            pnlInfo.Controls.Add(lblCombo);
            pnlInfo.Controls.Add(lblVoucher);
            pnlInfo.Controls.Add(lblTotal);

            _lblStatus = new Label
            {
                Text = "Đang chờ xác nhận thanh toán từ điện thoại...",
                Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
                ForeColor = Color.FromArgb(147, 197, 253),
                TextAlign = ContentAlignment.MiddleCenter,
                Location = new Point(24, 526),
                Size = new Size(422, 22)
            };

            _lblCountdown = new Label
            {
                Text = "Thời gian còn lại: --:--",
                Font = new Font("Segoe UI", 9F),
                ForeColor = Color.FromArgb(252, 165, 165),
                TextAlign = ContentAlignment.MiddleCenter,
                Location = new Point(24, 550),
                Size = new Size(422, 20)
            };

            _txtUrl = new TextBox
            {
                Text = _initialInfo.PaymentUrl ?? string.Empty,
                ReadOnly = true,
                BackColor = Color.FromArgb(31, 41, 55),
                ForeColor = Color.FromArgb(209, 213, 219),
                BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("Segoe UI", 8.5F),
                Location = new Point(24, 576),
                Size = new Size(422, 24)
            };

            _btnOpenBrowser = new Button
            {
                Text = "Mở trên trình duyệt máy này",
                BackColor = Color.FromArgb(37, 99, 235),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Cursor = Cursors.Hand,
                Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
                Location = new Point(24, 612),
                Size = new Size(236, 42)
            };
            _btnOpenBrowser.FlatAppearance.BorderSize = 0;
            _btnOpenBrowser.Click += BtnOpenBrowser_Click;

            _btnCancelWait = new Button
            {
                Text = "Đóng / Hủy chờ",
                BackColor = Color.FromArgb(55, 65, 81),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Cursor = Cursors.Hand,
                Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
                Location = new Point(272, 612),
                Size = new Size(174, 42)
            };
            _btnCancelWait.FlatAppearance.BorderSize = 0;
            _btnCancelWait.Click += BtnCancelWait_Click;

            Controls.Add(lblTitle);
            Controls.Add(lblSub);
            Controls.Add(pnlQrHost);
            Controls.Add(pnlInfo);
            Controls.Add(_lblStatus);
            Controls.Add(_lblCountdown);
            Controls.Add(_txtUrl);
            Controls.Add(_btnOpenBrowser);
            Controls.Add(_btnCancelWait);
        }

        private void RenderQrImage(string url)
        {
            try
            {
                bool[,] matrix = QrCodeEncoder.Encode(url ?? string.Empty);
                int modules = matrix.GetLength(0);
                int quietZone = 4;
                int scale = 8;
                int imgSize = (modules + quietZone * 2) * scale;

                Bitmap bmp = new Bitmap(imgSize, imgSize);
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.InterpolationMode = InterpolationMode.NearestNeighbor;
                    g.PixelOffsetMode = PixelOffsetMode.Half;
                    g.Clear(Color.White);

                    using (SolidBrush black = new SolidBrush(Color.Black))
                    {
                        for (int y = 0; y < modules; y++)
                        {
                            for (int x = 0; x < modules; x++)
                            {
                                if (matrix[y, x])
                                {
                                    g.FillRectangle(black, (x + quietZone) * scale, (y + quietZone) * scale, scale, scale);
                                }
                            }
                        }
                    }
                }

                _qrBitmap = bmp;
                _picQr.Image = _qrBitmap;
            }
            catch (Exception ex)
            {
                _lblStatus.Text = "Không vẽ được mã QR (" + ex.Message + "). Hãy dùng link bên dưới.";
            }
        }

        private ClientConnection _attachedConnection;

        private void FrmQrPayment_Load(object sender, EventArgs e)
        {
            AttachToCurrentConnection();
            AppSession.Reconnected -= AppSession_Reconnected;
            AppSession.Reconnected += AppSession_Reconnected;

            UpdateCountdownLabel();
            _pollTimer.Start();
        }

        private void AttachToCurrentConnection()
        {
            if (_attachedConnection != null)
            {
                _attachedConnection.MessageReceived -= Connection_MessageReceived;
                _attachedConnection = null;
            }
            if (AppSession.Connection != null)
            {
                _attachedConnection = AppSession.Connection;
                _attachedConnection.MessageReceived -= Connection_MessageReceived;
                _attachedConnection.MessageReceived += Connection_MessageReceived;
            }
        }

        private void AppSession_Reconnected()
        {
            if (IsDisposed || Disposing || _resolved || !IsHandleCreated)
                return;

            try
            {
                BeginInvoke(new Action(async () =>
                {
                    if (IsDisposed || Disposing || _resolved) return;
                    AttachToCurrentConnection();
                    await CheckStatusOnceAsync(expireIfPending: false);
                }));
            }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        private void Connection_MessageReceived(ProtocolMessage message)
        {
            if (message == null || message.MessageType != MessageTypes.PAYMENT_UPDATED)
                return;

            PaymentQrInfoModel info = message.GetData<PaymentQrInfoModel>();
            if (info == null || !string.Equals(info.PaymentToken, _initialInfo.PaymentToken, StringComparison.OrdinalIgnoreCase))
                return;

            if (IsDisposed || Disposing || !IsHandleCreated)
                return;

            try
            {
                BeginInvoke(new Action<PaymentQrInfoModel>(CompleteWithResult), info);
            }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        private async void PollTimer_Tick(object sender, EventArgs e)
        {
            if (_resolved || IsDisposed || Disposing)
                return;

            TimeSpan remaining = UpdateCountdownLabel();
            _tickCount++;

            if (remaining.TotalSeconds <= 0)
            {
                await CheckStatusOnceAsync(expireIfPending: true);
                return;
            }

            // Polling dự phòng mỗi 2 giây phòng trường hợp gói push bị trễ lúc mạng chập chờn.
            if (_tickCount % 2 == 0)
            {
                await CheckStatusOnceAsync(expireIfPending: false);
            }
        }

        private TimeSpan UpdateCountdownLabel()
        {
            TimeSpan remaining = _expiresAtUtc - DateTime.UtcNow;
            if (remaining.TotalSeconds <= 0)
            {
                _lblCountdown.Text = "Thời gian còn lại: 00:00 (Hết hạn)";
                return TimeSpan.Zero;
            }

            int mins = (int)Math.Floor(remaining.TotalMinutes);
            _lblCountdown.Text = "Thời gian còn lại: " + mins.ToString("00") + ":" + remaining.Seconds.ToString("00");
            return remaining;
        }

        private async Task CheckStatusOnceAsync(bool expireIfPending)
        {
            if (_isPolling || _resolved)
                return;

            _isPolling = true;
            try
            {
                if (AppSession.Connection != null && AppSession.Connection.IsConnected)
                {
                    ProtocolMessage req = new ProtocolMessage
                    {
                        MessageType = MessageTypes.GET_PAYMENT_STATUS,
                        UserId = AppSession.UserId,
                        Data = JObject.FromObject(new PaymentQrActionPayload { PaymentToken = _initialInfo.PaymentToken })
                    };

                    ProtocolMessage resp = await AppSession.Connection.SendRequestAsync(req, 5);
                    if (IsDisposed || Disposing || _resolved)
                        return;

                    if (resp.Status == ResponseStatus.SUCCESS)
                    {
                        PaymentQrInfoModel info = resp.GetData<PaymentQrInfoModel>();
                        if (info != null && info.Status != PaymentQrStatus.PENDING)
                        {
                            CompleteWithResult(info);
                            return;
                        }
                    }
                    else if (resp.Status == ResponseStatus.ERROR)
                    {
                        // Server mới sau Failover không có phiên QR của Server cũ đã tắt -> đóng sạch để người dùng tạo lại mã QR mới ngay
                        string errMsg = resp.Data != null && resp.Data["Message"] != null
                            ? resp.Data["Message"].ToString()
                            : "Phiên QR cũ không còn trên máy chủ hiện tại (do vừa chuyển đổi dự phòng Failover). Các ghế vẫn đang được giữ, vui lòng bấm Thanh toán lại để tạo mã QR mới.";
                        CompleteWithResult(new PaymentQrInfoModel
                        {
                            PaymentToken = _initialInfo.PaymentToken,
                            Status = PaymentQrStatus.CANCELLED,
                            Message = errMsg
                        });
                        return;
                    }
                }

                if (expireIfPending && !_resolved && !IsDisposed && !Disposing)
                {
                    CompleteWithResult(new PaymentQrInfoModel
                    {
                        PaymentToken = _initialInfo.PaymentToken,
                        Status = PaymentQrStatus.EXPIRED,
                        Message = "Phiên thanh toán QR đã hết thời gian giữ ghế."
                    });
                }
            }
            catch
            {
                if (expireIfPending && !_resolved && !IsDisposed && !Disposing)
                {
                    CompleteWithResult(new PaymentQrInfoModel
                    {
                        PaymentToken = _initialInfo.PaymentToken,
                        Status = PaymentQrStatus.EXPIRED,
                        Message = "Phiên thanh toán QR đã hết thời gian giữ ghế."
                    });
                }
            }
            finally
            {
                _isPolling = false;
            }
        }

        private void CompleteWithResult(PaymentQrInfoModel info)
        {
            if (_resolved || IsDisposed || Disposing)
                return;

            _resolved = true;
            _pollTimer.Stop();
            PaymentResult = info;
            DialogResult = info != null && info.Status == PaymentQrStatus.PAID
                ? DialogResult.OK
                : DialogResult.Cancel;
            Close();
        }

        private void BtnOpenBrowser_Click(object sender, EventArgs e)
        {
            if (string.IsNullOrWhiteSpace(_initialInfo.PaymentUrl))
                return;

            try
            {
                Process.Start(new ProcessStartInfo(_initialInfo.PaymentUrl) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                MessageBox.Show("Không thể mở trình duyệt tự động: " + ex.Message + "\nBạn hãy copy link phía trên dán vào trình duyệt.", "Thông báo", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void BtnCancelWait_Click(object sender, EventArgs e)
        {
            _closedByUserButton = true;
            ClosedManually = true;
            DialogResult = DialogResult.Cancel;
            Close();
        }

        private void FrmQrPayment_FormClosed(object sender, FormClosedEventArgs e)
        {
            _pollTimer.Stop();
            _pollTimer.Dispose();

            AppSession.Reconnected -= AppSession_Reconnected;
            if (_attachedConnection != null)
            {
                _attachedConnection.MessageReceived -= Connection_MessageReceived;
                _attachedConnection = null;
            }
            if (AppSession.Connection != null)
            {
                AppSession.Connection.MessageReceived -= Connection_MessageReceived;
            }

            if (_qrBitmap != null)
            {
                _picQr.Image = null;
                _qrBitmap.Dispose();
                _qrBitmap = null;
            }

            if (!_resolved)
            {
                ClosedManually = _closedByUserButton || PaymentResult == null;
                CancelPendingSessionOnServerAsync();
            }
        }

        private void CancelPendingSessionOnServerAsync()
        {
            string token = _initialInfo.PaymentToken;
            string userId = AppSession.UserId;
            ClientConnection conn = AppSession.Connection;
            if (conn == null || !conn.IsConnected || string.IsNullOrWhiteSpace(token))
                return;

            _ = Task.Run(async () =>
            {
                try
                {
                    ProtocolMessage cancelReq = new ProtocolMessage
                    {
                        MessageType = MessageTypes.CANCEL_PAYMENT_QR,
                        UserId = userId,
                        Data = JObject.FromObject(new PaymentQrActionPayload { PaymentToken = token })
                    };
                    await conn.SendRequestAsync(cancelReq, 5);
                }
                catch
                {
                }
            });
        }
    }
}
