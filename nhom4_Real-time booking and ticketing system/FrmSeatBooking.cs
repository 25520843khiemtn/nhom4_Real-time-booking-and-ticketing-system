using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using Newtonsoft.Json.Linq;
using TicketBooking.Shared;
using nhom4_Real_time_booking_and_ticketing_system.Network;

namespace nhom4_Real_time_booking_and_ticketing_system
{
    public partial class FrmSeatBooking : Form
    {
        private enum SeatState
        {
            Available,
            Mine,
            HeldByOther,
            Sold
        }

        private readonly Dictionary<string, SeatState> _seatStates =
            new Dictionary<string, SeatState>();

        private readonly Dictionary<string, DateTime> _heldSeatExpiry =
            new Dictionary<string, DateTime>();

        private readonly ShowtimeModel _selectedShowtime;

        private bool _loadingSeats = false;
        private bool _seatMapBuiltFromServer = false;
        private DateTime _lastExpiryReloadUtc = DateTime.MinValue;

        public FrmSeatBooking()
        {
            InitializeComponent();
            _selectedShowtime = null;
        }
        public FrmSeatBooking(ShowtimeModel selectedShowtime)
        {
            InitializeComponent();

            StatusBarHelper.Attach(this, tsslServer, tsslEndpoint);

            if (selectedShowtime == null)
                throw new ArgumentNullException(nameof(selectedShowtime));

            _selectedShowtime = selectedShowtime;

            BuildSeatMap();

            Load -= FrmSeatBooking_Load;
            Load += FrmSeatBooking_Load;

            FormClosed -= FrmSeatBooking_FormClosed;
            FormClosed += FrmSeatBooking_FormClosed;

            btnPayment.Click -= btnPayment_Click;
            btnPayment.Click += btnPayment_Click;

            btnCancelHold.Click -= btnCancelHold_Click;
            btnCancelHold.Click += btnCancelHold_Click;

            btnBack.Click -= btnBack_Click;
            btnBack.Click += btnBack_Click;

            timerHold.Stop();
            timerHold.Interval = 1000;
            timerHold.Tick -= timerHold_Tick;
            timerHold.Tick += timerHold_Tick;

            if (AppSession.Connection != null)
            {
                AppSession.Connection.MessageReceived -= Connection_MessageReceived;

                AppSession.Connection.MessageReceived += Connection_MessageReceived;
            }
            AppSession.Reconnected -= AppSession_Reconnected;
            AppSession.Reconnected += AppSession_Reconnected;

            lblShowInfo.Text =
                _selectedShowtime.RoomName + " - " +
                _selectedShowtime.StartTime.ToString("dd/MM/yyyy HH:mm");

            UpdateSummary();
        }

        private void ConfigureSeatGrid(int rowCount, int colCount)
        {
            int safeRows = Math.Max(1, rowCount);
            int safeCols = Math.Max(1, colCount);

            tlpSeatMap.Controls.Clear();
            tlpSeatMap.RowStyles.Clear();
            tlpSeatMap.ColumnStyles.Clear();
            _seatStates.Clear();

            tlpSeatMap.RowCount = safeRows;
            tlpSeatMap.ColumnCount = safeCols;

            float colPercent = 100F / safeCols;
            float rowPercent = 100F / safeRows;

            for (int c = 0; c < safeCols; c++)
                tlpSeatMap.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, colPercent));

            for (int r = 0; r < safeRows; r++)
                tlpSeatMap.RowStyles.Add(new RowStyle(SizeType.Percent, rowPercent));
        }

        private void AddSeatButton(string seatId, int col, int row)
        {
            Button btn = new Button
            {
                Name = "btnSeat_" + seatId,
                Text = seatId,
                Tag = seatId,
                Dock = DockStyle.Fill,
                Margin = new Padding(4),
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 9F, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            btn.FlatAppearance.BorderSize = 0;
            btn.Click += SeatButton_Click;

            tlpSeatMap.Controls.Add(btn, col, row);
            SetSeatState(seatId, SeatState.Available);
        }

        private static void ParseSeatCoordinate(string seatId, int fallbackIndex, out string rowKey, out int colNum)
        {
            string normalized = (seatId ?? string.Empty).Trim().ToUpperInvariant();
            int splitIndex = 0;
            while (splitIndex < normalized.Length && !char.IsDigit(normalized[splitIndex]))
            {
                splitIndex++;
            }

            if (splitIndex < normalized.Length && int.TryParse(normalized.Substring(splitIndex), out colNum))
            {
                rowKey = splitIndex > 0 ? normalized.Substring(0, splitIndex) : string.Empty;
                return;
            }

            rowKey = normalized;
            colNum = fallbackIndex + 1;
        }

        private bool HasSameSeatLayout(List<SeatModel> seats)
        {
            HashSet<string> serverSeatIds = new HashSet<string>(
                seats.Where(s => s != null && !string.IsNullOrWhiteSpace(s.SeatId))
                     .Select(s => s.SeatId.Trim().ToUpperInvariant()),
                StringComparer.OrdinalIgnoreCase);

            return serverSeatIds.Count > 0 && serverSeatIds.SetEquals(_seatStates.Keys);
        }

        private void BuildSeatMapFromSeats(List<SeatModel> seats)
        {
            if (seats == null || seats.Count == 0)
                return;

            var parsed = new List<KeyValuePair<string, KeyValuePair<string, int>>>();
            for (int i = 0; i < seats.Count; i++)
            {
                SeatModel seat = seats[i];
                if (seat == null || string.IsNullOrWhiteSpace(seat.SeatId))
                    continue;

                string seatId = seat.SeatId.Trim().ToUpperInvariant();
                string rowKey;
                int colNum;
                ParseSeatCoordinate(seatId, i, out rowKey, out colNum);
                parsed.Add(new KeyValuePair<string, KeyValuePair<string, int>>(
                    seatId,
                    new KeyValuePair<string, int>(rowKey, colNum)));
            }

            if (parsed.Count == 0)
                return;

            List<string> rows = parsed.Select(x => x.Value.Key).Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal).ToList();
            List<int> cols = parsed.Select(x => x.Value.Value).Distinct().OrderBy(x => x).ToList();

            tlpSeatMap.SuspendLayout();
            try
            {
                ConfigureSeatGrid(rows.Count, cols.Count);

                foreach (var entry in parsed)
                {
                    int rowIdx = rows.IndexOf(entry.Value.Key);
                    int colIdx = cols.IndexOf(entry.Value.Value);
                    if (tlpSeatMap.GetControlFromPosition(colIdx, rowIdx) == null)
                    {
                        AddSeatButton(entry.Key, colIdx, rowIdx);
                    }
                }
            }
            finally
            {
                tlpSeatMap.ResumeLayout(true);
            }
        }

        private void BuildSeatMap()
        {
            tlpSeatMap.SuspendLayout();
            try
            {
                ConfigureSeatGrid(6, 8);

                for (int row = 0; row < 6; row++)
                {
                    for (int col = 0; col < 8; col++)
                    {
                        string id = ((char)('A' + row)).ToString() + (col + 1);
                        AddSeatButton(id, col, row);
                    }
                }
            }
            finally
            {
                tlpSeatMap.ResumeLayout(true);
            }
        }

        private Button FindSeat(string id)
        {
            return tlpSeatMap.Controls
                .OfType<Button>()
                .FirstOrDefault(b => (string)b.Tag == id);
        }

        private void SetSeatState(string id, SeatState state)
        {
            Button btn = FindSeat(id);

            if (btn == null)
                return;

            _seatStates[id] = state;

            switch (state)
            {
                case SeatState.Mine:
                    btn.BackColor = Color.FromArgb(37, 99, 235);
                    btn.ForeColor = Color.White;
                    btn.Enabled = true;
                    break;

                case SeatState.HeldByOther:
                    btn.BackColor = Color.FromArgb(234, 179, 8);
                    btn.ForeColor = Color.Black;
                    btn.Enabled = false;
                    break;

                case SeatState.Sold:
                    btn.BackColor = Color.FromArgb(249, 115, 22);
                    btn.ForeColor = Color.White;
                    btn.Enabled = false;
                    break;

                default:
                    btn.BackColor = Color.White;
                    btn.ForeColor = Color.Black;
                    btn.Enabled = true;
                    break;
            }
        }

        // Chuyển SeatModel từ Server thành trạng thái giao diện.
        private void ApplySeatModel(SeatModel seat)
        {
            if (seat == null)
                return;

            if (seat.ShowtimeId != _selectedShowtime.ShowtimeId)
                return;

            string seatId = seat.SeatId.ToUpperInvariant();

            if (!_seatStates.ContainsKey(seatId))
                return;

            if (seat.Status == SeatStatus.Available)
            {
                _heldSeatExpiry.Remove(seatId);
                SetSeatState(seatId, SeatState.Available);
            }
            else if (seat.Status == SeatStatus.Sold)
            {
                _heldSeatExpiry.Remove(seatId);
                SetSeatState(seatId, SeatState.Sold);
            }
            else if (seat.Status == SeatStatus.Held)
            {
                if (seat.LockedBy == AppSession.UserId)
                {
                    SetSeatState(seatId, SeatState.Mine);

                    if (seat.RemainingSeconds.HasValue)
                    {
                        _heldSeatExpiry[seatId] =
                            DateTime.UtcNow.AddSeconds(Math.Max(0, seat.RemainingSeconds.Value));
                    }
                    else if (seat.UnlockTime.HasValue)
                    {
                        _heldSeatExpiry[seatId] =
                            seat.UnlockTime.Value.ToUniversalTime();
                    }
                }
                else
                {
                    _heldSeatExpiry.Remove(seatId);
                    SetSeatState(seatId, SeatState.HeldByOther);
                }
            }

            UpdateSummary();
        }

        private async void FrmSeatBooking_Load(object sender, EventArgs e)
        {
            await LoadSeatsAsync();
        }

        private async Task LoadSeatsAsync()
        {
            if (_loadingSeats)
                return;

            if (AppSession.Connection == null ||
                !AppSession.Connection.IsConnected)
            {
                SetMessage("Chưa kết nối đến Server.");
                return;
            }

            _loadingSeats = true;

            try
            {
                ProtocolMessage request = new ProtocolMessage
                {
                    MessageType = MessageTypes.GET_SEATS,
                    UserId = AppSession.UserId,
                    Data = JObject.FromObject(
                        new GetSeatsPayload
                        {
                            ShowtimeId = _selectedShowtime.ShowtimeId
                        })
                };

                ProtocolMessage response =
                    await AppSession.Connection.SendRequestAsync(request);
                if (IsDisposed || Disposing)
                    return;

                if (response.Status != ResponseStatus.SUCCESS)
                {
                    SetMessage("Không thể tải danh sách ghế.");
                    return;
                }

                List<SeatModel> seats =
                    response.GetData<List<SeatModel>>();

                if (seats == null)
                {
                    SetMessage("Dữ liệu ghế từ Server không hợp lệ.");
                    return;
                }

                if (!_seatMapBuiltFromServer || !HasSameSeatLayout(seats))
                {
                    BuildSeatMapFromSeats(seats);
                    _seatMapBuiltFromServer = true;
                }

                _heldSeatExpiry.Clear();

                foreach (SeatModel seat in seats)
                {
                    ApplySeatModel(seat);
                }

                UpdateSummary();
                SetMessage("Đã tải trạng thái ghế.");
            }
            catch (Exception ex)
            {
                SetMessage("Lỗi tải ghế: " + ex.Message);
            }
            finally
            {
                _loadingSeats = false;
            }
        }

        private async void SeatButton_Click(object sender, EventArgs e)
        {
            Button btn = sender as Button;

            if (btn == null)
                return;

            string seatId = btn.Tag.ToString();

            if (!_seatStates.ContainsKey(seatId))
                return;

            SeatState state = _seatStates[seatId];

            if (state == SeatState.Sold)
            {
                SetMessage("Ghế " + seatId + " đã được bán, vui lòng chọn ghế khác.");
                return;
            }

            if (state == SeatState.HeldByOther)
            {
                SetMessage("Ghế " + seatId + " đang được người khác giữ. Hãy thử lại sau hoặc chọn ghế khác.");
                return;
            }

            if (state == SeatState.Mine)
            {
                await CancelSeatAsync(seatId);
                return;
            }

            await HoldSeatAsync(seatId);
        }

        private async Task HoldSeatAsync(string seatId)
        {
            if (AppSession.Connection == null ||
                !AppSession.Connection.IsConnected)
            {
                SetMessage("Mất kết nối đến Server.");
                return;
            }

            Button btn = FindSeat(seatId);

            if (btn != null)
                btn.Enabled = false;

            try
            {
                ProtocolMessage request = new ProtocolMessage
                {
                    MessageType = MessageTypes.HOLD_SEAT,
                    UserId = AppSession.UserId,
                    Data = JObject.FromObject(
                        new SeatActionPayload
                        {
                            ShowtimeId = _selectedShowtime.ShowtimeId,
                            SeatId = seatId
                        })
                };

                ProtocolMessage response = await AppSession.Connection.SendRequestAsync(request);
                if (IsDisposed || Disposing)
                    return;

                string message =
                    response.Data?["Message"]?.ToString();

                if (response.Status != ResponseStatus.SUCCESS)
                {
                    SetMessage(message ?? "Không thể giữ ghế.");

                    await LoadSeatsAsync();
                    return;
                }

                SeatModel seat =
                    response.Data?["Seat"]?.ToObject<SeatModel>();

                if (seat != null)
                    ApplySeatModel(seat);

                SetMessage(message ?? "Giữ ghế thành công.");
            }
            catch (Exception ex)
            {
                if (IsDisposed || Disposing)
                    return;

                SetMessage("Lỗi giữ ghế: " + ex.Message);
                await LoadSeatsAsync();
            }
            finally
            {
                if (!IsDisposed && !Disposing)
                    UpdateSummary();
            }
        }

        private async Task CancelSeatAsync(string seatId)
        {
            if (AppSession.Connection == null ||
                !AppSession.Connection.IsConnected)
            {
                SetMessage("Mất kết nối đến Server.");
                return;
            }

            Button btn = FindSeat(seatId);

            if (btn != null)
                btn.Enabled = false;

            try
            {
                ProtocolMessage request = new ProtocolMessage
                {
                    MessageType = MessageTypes.CANCEL_HOLD,
                    UserId = AppSession.UserId,
                    Data = JObject.FromObject(
                        new SeatActionPayload
                        {
                            ShowtimeId = _selectedShowtime.ShowtimeId,
                            SeatId = seatId
                        })
                };

                ProtocolMessage response =
                    await AppSession.Connection.SendRequestAsync(request);
                if (IsDisposed || Disposing)
                    return;

                string message =
                    response.Data?["Message"]?.ToString();

                if (response.Status != ResponseStatus.SUCCESS)
                {
                    SetMessage(message ?? "Không thể hủy giữ ghế.");
                    await LoadSeatsAsync();
                    return;
                }

                SeatModel seat =
                    response.Data?["Seat"]?.ToObject<SeatModel>();

                if (seat != null)
                    ApplySeatModel(seat);
                else
                    SetSeatState(seatId, SeatState.Available);

                _heldSeatExpiry.Remove(seatId);

                SetMessage(message ?? "Đã hủy giữ ghế.");
            }
            catch (Exception ex)
            {
                if (IsDisposed || Disposing)
                    return;

                SetMessage("Lỗi hủy giữ ghế: " + ex.Message);
                await LoadSeatsAsync();
            }
            finally
            {
                if (!IsDisposed && !Disposing)
                    UpdateSummary();
            }
        }

        private async void btnCancelHold_Click(object sender, EventArgs e)
        {
            List<string> seatIds = _heldSeatExpiry.Keys.ToList();

            if (seatIds.Count == 0)
            {
                SetMessage("Bạn chưa giữ ghế nào.");
                return;
            }

            foreach (string seatId in seatIds)
            {
                if (IsDisposed || Disposing)
                    return;

                await CancelSeatAsync(seatId);
            }

            if (!IsDisposed && !Disposing)
                SetMessage("Đã xử lý yêu cầu hủy giữ ghế.");
        }

        private void Connection_MessageReceived(ProtocolMessage message)
        {
            if (message == null ||
                message.MessageType != MessageTypes.SEAT_UPDATED)
                return;

            if (IsDisposed || !IsHandleCreated)
                return;

            if (InvokeRequired)
            {
                BeginInvoke(new Action<ProtocolMessage>(
                    HandleSeatUpdatedMessage), message);
            }
            else
            {
                HandleSeatUpdatedMessage(message);
            }
        }

        private void HandleSeatUpdatedMessage(ProtocolMessage message)
        {
            if (IsDisposed || Disposing)
                return;

            try
            {
                SeatUpdatedPayload payload =
                    message.Data?.ToObject<SeatUpdatedPayload>();

                if (payload == null ||
                    payload.Seat == null ||
                    payload.ShowtimeId != _selectedShowtime.ShowtimeId)
                    return;

                ApplySeatModel(payload.Seat);

                SetMessage(
                    "Ghế " + payload.Seat.SeatId +
                    " vừa được cập nhật: " + payload.Reason);
            }
            catch (Exception ex)
            {
                SetMessage("Lỗi cập nhật trạng thái ghế: " + ex.Message);
            }
        }

        private async void timerHold_Tick(object sender, EventArgs e)
        {
            if (IsDisposed || Disposing)
                return;

            if (_heldSeatExpiry.Count == 0)
            {
                lblCountdown.Text = "Thời gian giữ: --:--";
                return;
            }

            DateTime earliestExpiry = _heldSeatExpiry.Values.Min();
            TimeSpan remaining = earliestExpiry - DateTime.UtcNow;

            if (remaining.TotalSeconds <= 0)
            {
                lblCountdown.Text = "Đang xác nhận trạng thái ghế...";

                if (!_loadingSeats && (DateTime.UtcNow - _lastExpiryReloadUtc).TotalSeconds >= 2)
                {
                    _lastExpiryReloadUtc = DateTime.UtcNow;
                    await LoadSeatsAsync();
                }
                return;
            }

            int totalMinutes = (int)Math.Floor(remaining.TotalMinutes);
            lblCountdown.Text =
                "Thời gian giữ: " +
                totalMinutes.ToString("00") + ":" +
                remaining.Seconds.ToString("00");
        }

        private async void btnPayment_Click(object sender, EventArgs e)
        {
            List<string> seatIds = _heldSeatExpiry.Keys.OrderBy(s => s).ToList();

            if (seatIds.Count == 0)
            {
                SetMessage("Bạn chưa giữ ghế để thanh toán.");
                return;
            }

            if (AppSession.Connection == null || !AppSession.Connection.IsConnected)
            {
                SetMessage("Mất kết nối đến Server.");
                return;
            }

            btnPayment.Enabled = false;

            try
            {
                SetMessage("Đang tạo mã QR thanh toán...");

                ProtocolMessage createQrRequest = new ProtocolMessage
                {
                    MessageType = MessageTypes.CREATE_PAYMENT_QR,
                    UserId = AppSession.UserId,
                    Data = JObject.FromObject(
                        new CreatePaymentQrPayload
                        {
                            ShowtimeId = _selectedShowtime.ShowtimeId,
                            SeatIds = seatIds
                        })
                };

                ProtocolMessage qrResponse = await AppSession.Connection.SendRequestAsync(createQrRequest);
                if (IsDisposed || Disposing)
                    return;

                if (qrResponse.Status != ResponseStatus.SUCCESS)
                {
                    string errMsg = qrResponse.Data?["Message"]?.ToString();
                    SetMessage(errMsg ?? "Không thể tạo mã QR thanh toán.");
                    MessageBox.Show(errMsg ?? "Không thể tạo mã QR thanh toán.", "Thanh toán thất bại", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    await LoadSeatsAsync();
                    return;
                }

                PaymentQrInfoModel qrInfo = qrResponse.GetData<PaymentQrInfoModel>();
                if (qrInfo == null || string.IsNullOrWhiteSpace(qrInfo.PaymentToken))
                {
                    SetMessage("Dữ liệu mã QR từ Server không hợp lệ.");
                    return;
                }

                SetMessage("Đang chờ xác nhận thanh toán qua mã QR...");

                PaymentQrInfoModel paymentResult = null;
                bool closedManually = false;
                using (FrmQrPayment qrForm = new FrmQrPayment(qrInfo))
                {
                    qrForm.ShowDialog(this);
                    paymentResult = qrForm.PaymentResult;
                    closedManually = qrForm.ClosedManually;
                }

                if (IsDisposed || Disposing)
                    return;

                if (paymentResult != null && paymentResult.Status == PaymentQrStatus.PAID)
                {
                    if (paymentResult.Seats != null)
                    {
                        foreach (SeatModel seat in paymentResult.Seats)
                        {
                            ApplySeatModel(seat);
                        }
                    }

                    string receiptPath = TrySaveTicketReceipt(paymentResult.Transaction, seatIds);
                    _heldSeatExpiry.Clear();
                    UpdateSummary();

                    SetMessage(paymentResult.Message ?? "Thanh toán thành công! Đã đặt vé thành công.");
                    string receiptLine = !string.IsNullOrEmpty(receiptPath)
                        ? "\nĐã lưu biên nhận: " + receiptPath
                        : "";
                    MessageBox.Show(
                        "Thanh toán thành công! Đã đặt vé thành công!\n" +
                        "Suất chiếu: " + _selectedShowtime.RoomName + " - " + _selectedShowtime.StartTime.ToString("dd/MM/yyyy HH:mm") + "\n" +
                        "Ghế: " + string.Join(", ", seatIds) + "\n" +
                        "Tổng tiền: " + (seatIds.Count * _selectedShowtime.TicketPrice).ToString("N0") + " VNĐ\n" +
                        "Bạn có thể xem lại trong mục Lịch sử." + receiptLine,
                        "Thanh toán thành công", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }

                if (paymentResult != null && paymentResult.Status == PaymentQrStatus.CANCELLED)
                {
                    // Phương án A: Báo thanh toán thất bại/đã hủy nhưng vẫn giữ nguyên các ghế đang chọn.
                    SetMessage("Thanh toán thất bại: Bạn đã hủy thanh toán. Các ghế vẫn đang được giữ.");
                    MessageBox.Show(
                        "Thanh toán thất bại!\n" +
                        "Bạn đã chọn hủy thanh toán trên điện thoại.\n" +
                        "Các ghế vẫn đang được giữ trong thời gian còn lại để bạn có thể thanh toán lại.",
                        "Thanh toán thất bại", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                if (paymentResult != null)
                {
                    string failMsg = paymentResult.Message ?? "Thanh toán thất bại.";
                    SetMessage(failMsg);
                    MessageBox.Show(failMsg, "Thanh toán thất bại", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    await LoadSeatsAsync();
                    return;
                }

                if (closedManually)
                {
                    SetMessage("Đã đóng cửa sổ mã QR. Các ghế vẫn đang được giữ.");
                }
            }
            catch (Exception ex)
            {
                if (IsDisposed || Disposing)
                    return;

                SetMessage("Mất kết nối khi thanh toán (" + ex.Message + "). Hệ thống đang kết nối lại.");
                MessageBox.Show(
                    "Kết nối bị gián đoạn trong lúc thanh toán nên chưa biết vé đã được mua hay chưa.\n" +
                    "Sau khi kết nối lại, hãy mở mục Lịch sử để kiểm tra trước khi mua lại.",
                    "Cần kiểm tra", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            finally
            {
                if (!IsDisposed && !Disposing)
                    UpdateSummary();
            }
        }

        private string TrySaveTicketReceipt(TransactionModel transaction, List<string> seatIds)
        {
            try
            {
                string ticketsDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Tickets");
                Directory.CreateDirectory(ticketsDir);

                string txLabel = transaction != null && transaction.TransactionId > 0
                    ? transaction.TransactionId.ToString()
                    : DateTime.Now.ToString("yyyyMMdd_HHmmss");
                string fileName = "Ve_" + txLabel + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".txt";
                string fullPath = Path.Combine(ticketsDir, fileName);

                string movieTitle = transaction != null && !string.IsNullOrWhiteSpace(transaction.MovieTitle)
                    ? transaction.MovieTitle
                    : "Suất #" + _selectedShowtime.ShowtimeId;
                decimal totalPrice = transaction != null && transaction.TotalPrice > 0
                    ? transaction.TotalPrice
                    : seatIds.Count * _selectedShowtime.TicketPrice;

                StringBuilder sb = new StringBuilder();
                sb.AppendLine("========================================");
                sb.AppendLine("           VÉ XEM PHIM ĐIỆN TỬ          ");
                sb.AppendLine("========================================");
                sb.AppendLine("Mã giao dịch : " + (transaction != null && transaction.TransactionId > 0 ? "#" + transaction.TransactionId : "N/A"));
                sb.AppendLine("Tài khoản    : " + (AppSession.Username ?? AppSession.UserId ?? "N/A"));
                sb.AppendLine("Phim         : " + movieTitle);
                sb.AppendLine("Phòng chiếu  : " + (_selectedShowtime.RoomName ?? "N/A"));
                sb.AppendLine("Suất chiếu   : " + _selectedShowtime.StartTime.ToString("dd/MM/yyyy HH:mm"));
                sb.AppendLine("Ghế đã mua   : " + string.Join(", ", seatIds));
                sb.AppendLine("Tổng tiền    : " + totalPrice.ToString("N0") + " VNĐ");
                sb.AppendLine("Thời gian in : " + DateTime.Now.ToString("dd/MM/yyyy HH:mm:ss"));
                sb.AppendLine("Server xử lý : " + (AppSession.ServerId ?? "N/A"));
                sb.AppendLine("========================================");

                File.WriteAllText(fullPath, sb.ToString(), new UTF8Encoding(true));
                return fullPath;
            }
            catch
            {
                return null;
            }
        }

        private void UpdateSummary()
        {
            int count = _heldSeatExpiry.Count;

            lblHeldSeats.Text = count == 0 ? "Ghế đang giữ: chưa có" : "Ghế đang giữ (" + count + "): " + string.Join(", ", _heldSeatExpiry.Keys.OrderBy(s => s));

            lblTotalPrice.Text =
                "Tổng tiền: " +
                (count * _selectedShowtime.TicketPrice).ToString("N0") +
                " VNĐ";

            btnPayment.Enabled = count > 0;
            btnCancelHold.Enabled = count > 0;

            if (count == 0)
            {
                lblCountdown.Text = "Thời gian giữ: --:--";
                timerHold.Stop();
            }
            else if (!timerHold.Enabled)
            {
                timerHold.Start();
            }
        }

        private void SetMessage(string message)
        {
            if (IsDisposed || Disposing || lblMessage == null || lblMessage.IsDisposed)
                return;

            if (InvokeRequired)
            {
                if (IsHandleCreated)
                {
                    try
                    {
                        BeginInvoke(new Action<string>(SetMessage), message);
                    }
                    catch (ObjectDisposedException)
                    {
                    }
                    catch (InvalidOperationException)
                    {
                    }
                }
                return;
            }

            lblMessage.Text = message;
        }
        private void AppSession_Reconnected()
        {
            if (IsDisposed || !IsHandleCreated) return;

            BeginInvoke(new Action(async () =>
            {
                if (IsDisposed || !IsHandleCreated) return;
                try
                {
                    if (AppSession.Connection != null)
                    {
                        AppSession.Connection.MessageReceived -= Connection_MessageReceived;
                        AppSession.Connection.MessageReceived += Connection_MessageReceived;
                    }

                    SetMessage("Đã kết nối lại. Đang tải lại sơ đồ ghế...");
                    await LoadSeatsAsync();
                    if (IsDisposed) return;

                    if (_heldSeatExpiry.Count > 0)
                    {
                        SetMessage("Đã kết nối lại tới " + (AppSession.ServerId ?? "Server") + " và khôi phục " + _heldSeatExpiry.Count + " ghế đang giữ.");
                    }
                    else
                    {
                        SetMessage("Đã kết nối lại tới " + (AppSession.ServerId ?? "Server") + ". Trạng thái ghế đã được cập nhật.");
                    }
                }
                catch (Exception ex)
                {
                    if (!IsDisposed)
                        SetMessage("Lỗi sau khi kết nối lại: " + ex.Message);
                }
            }));
        }

        private void btnBack_Click(object sender, EventArgs e)
        {
            Close();
        }

        private void FrmSeatBooking_FormClosed(object sender, FormClosedEventArgs e)
        {
            AppSession.Reconnected -= AppSession_Reconnected;
            timerHold.Stop();

            if (AppSession.Connection != null)
            {
                AppSession.Connection.MessageReceived -= Connection_MessageReceived;
            }
        }
    }
}