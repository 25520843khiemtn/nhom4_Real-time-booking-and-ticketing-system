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
        private readonly ToolTip _seatToolTip = new ToolTip();
        private Label _lblLiveWatchers;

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

            AddSeatTierLegendBar();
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

            AddLiveWatchersBadge();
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

        private void AddLiveWatchersBadge()
        {
            if (lblShowInfo != null)
            {
                lblShowInfo.Size = new Size(344, 32);
                lblShowInfo.AutoEllipsis = true;
            }

            _lblLiveWatchers = new Label
            {
                Text = "● Đang có 1 người xem suất chiếu này",
                Font = new Font("Segoe UI", 8.8F, FontStyle.Bold),
                ForeColor = Color.FromArgb(253, 224, 71),
                BackColor = Color.FromArgb(30, 41, 59),
                TextAlign = ContentAlignment.MiddleCenter,
                Location = new Point(384, 18),
                Size = new Size(276, 28)
            };
            Controls.Add(_lblLiveWatchers);
            _lblLiveWatchers.BringToFront();
            if (btnBack != null)
                btnBack.BringToFront();
        }

        private void NotifyViewingShowtimeAsync(int showtimeId)
        {
            if (AppSession.Connection == null || !AppSession.Connection.IsConnected)
                return;

            _ = Task.Run(async () =>
            {
                try
                {
                    ProtocolMessage resp = await AppSession.Connection.SendRequestAsync(new ProtocolMessage
                    {
                        MessageType = MessageTypes.VIEW_SHOWTIME,
                        UserId = AppSession.UserId,
                        Data = JObject.FromObject(new ViewShowtimePayload { ShowtimeId = showtimeId })
                    });

                    if (showtimeId > 0 && resp != null && resp.Status == ResponseStatus.SUCCESS)
                    {
                        ShowtimeWatchersPayload payload = resp.GetData<ShowtimeWatchersPayload>();
                        if (payload != null && payload.ShowtimeId == _selectedShowtime.ShowtimeId &&
                            !IsDisposed && !Disposing && IsHandleCreated)
                        {
                            try { BeginInvoke(new Action<int>(UpdateLiveWatchersBadge), payload.ViewerCount); }
                            catch (ObjectDisposedException) { }
                            catch (InvalidOperationException) { }
                        }
                    }
                }
                catch { }
            });
        }

        private void UpdateLiveWatchersBadge(int viewerCount)
        {
            if (IsDisposed || Disposing || _lblLiveWatchers == null || _lblLiveWatchers.IsDisposed)
                return;

            int count = Math.Max(1, viewerCount);
            _lblLiveWatchers.Text = count > 1
                ? string.Format("● HOT: Đang có {0} người cùng xem suất này", count)
                : "● Đang có 1 người xem suất chiếu này";
            _lblLiveWatchers.ForeColor = count > 1
                ? Color.FromArgb(251, 113, 133)
                : Color.FromArgb(253, 224, 71);
        }

        private void AddSeatTierLegendBar()
        {
            Panel pnlTierLegend = new Panel
            {
                Location = new Point(32, 500),
                Size = new Size(760, 38),
                BackColor = Color.FromArgb(24, 36, 56)
            };

            FlowLayoutPanel flp = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                Padding = new Padding(12, 7, 12, 5),
                BackColor = Color.Transparent
            };

            AddTierLegendChip(flp, Color.White, Color.FromArgb(148, 163, 184),
                "A–B: Thường (" + _selectedShowtime.TicketPrice.ToString("N0") + "đ)");
            AddTierLegendChip(flp, Color.FromArgb(254, 243, 199), Color.FromArgb(245, 158, 11),
                "C–E: VIP (+" + CinemaPricingCatalog.VipSurcharge.ToString("N0") + "đ)");
            AddTierLegendChip(flp, Color.FromArgb(252, 231, 243), Color.FromArgb(236, 72, 153),
                "F: Couple (+" + CinemaPricingCatalog.CoupleSurchargePerSeat.ToString("N0") + "đ/ghế • theo cặp)");

            pnlTierLegend.Controls.Add(flp);
            Controls.Add(pnlTierLegend);
            pnlTierLegend.BringToFront();
        }

        private static void AddTierLegendChip(FlowLayoutPanel host, Color fill, Color border, string text)
        {
            Panel swatch = new Panel
            {
                Size = new Size(18, 18),
                BackColor = fill,
                Margin = new Padding(0, 2, 6, 0)
            };
            swatch.Paint += (s, e) =>
            {
                using (Pen pen = new Pen(border, 2f))
                {
                    e.Graphics.DrawRectangle(pen, 1, 1, swatch.Width - 2, swatch.Height - 2);
                }
            };

            Label lbl = new Label
            {
                Text = text,
                AutoSize = true,
                ForeColor = Color.FromArgb(226, 232, 240),
                Font = new Font("Segoe UI", 8.5F, FontStyle.Bold),
                Margin = new Padding(0, 2, 18, 0)
            };

            host.Controls.Add(swatch);
            host.Controls.Add(lbl);
        }

        private void AddSeatButton(string seatId, int col, int row)
        {
            SeatTier tier = CinemaPricingCatalog.GetSeatTier(seatId);
            Padding margin = new Padding(4);
            if (tier == SeatTier.Couple)
            {
                // Ghép trực quan theo từng cặp F1-F2, F3-F4, F5-F6, F7-F8
                bool isLeftOfPair = (col % 2 == 0);
                margin = isLeftOfPair ? new Padding(6, 4, 1, 4) : new Padding(1, 4, 6, 4);
            }

            Button btn = new Button
            {
                Name = "btnSeat_" + seatId,
                Text = tier == SeatTier.Couple ? seatId + "\n♥" : (tier == SeatTier.Vip ? seatId + "\nVIP" : seatId),
                Tag = seatId,
                Dock = DockStyle.Fill,
                Margin = margin,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", tier == SeatTier.Standard ? 9F : 8F, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            btn.Click += SeatButton_Click;

            decimal price = CinemaPricingCatalog.CalculateSeatPrice(_selectedShowtime.TicketPrice, seatId);
            string tip = tier == SeatTier.Couple
                ? string.Format("Ghế đôi {0} • Hạng Couple (+{1:N0}đ/ghế) • {2:N0} đ/ghế (tự chọn cả cặp)", seatId, CinemaPricingCatalog.CoupleSurchargePerSeat, price)
                : (tier == SeatTier.Vip
                    ? string.Format("Ghế {0} • Hạng VIP (+{1:N0}đ) • {2:N0} đ", seatId, CinemaPricingCatalog.VipSurcharge, price)
                    : string.Format("Ghế {0} • Hạng Thường • {1:N0} đ", seatId, price));
            _seatToolTip.SetToolTip(btn, tip);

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
            SeatTier tier = CinemaPricingCatalog.GetSeatTier(id);

            switch (state)
            {
                case SeatState.Mine:
                    btn.BackColor = Color.FromArgb(37, 99, 235);
                    btn.ForeColor = Color.White;
                    btn.FlatAppearance.BorderSize = 2;
                    btn.FlatAppearance.BorderColor = Color.FromArgb(147, 197, 253);
                    btn.Enabled = true;
                    break;

                case SeatState.HeldByOther:
                    btn.BackColor = Color.FromArgb(234, 179, 8);
                    btn.ForeColor = Color.Black;
                    btn.FlatAppearance.BorderSize = 0;
                    btn.Enabled = false;
                    break;

                case SeatState.Sold:
                    btn.BackColor = Color.FromArgb(249, 115, 22);
                    btn.ForeColor = Color.White;
                    btn.FlatAppearance.BorderSize = 0;
                    btn.Enabled = false;
                    break;

                default:
                    if (tier == SeatTier.Vip)
                    {
                        btn.BackColor = Color.FromArgb(254, 243, 199);
                        btn.ForeColor = Color.FromArgb(146, 64, 14);
                        btn.FlatAppearance.BorderSize = 2;
                        btn.FlatAppearance.BorderColor = Color.FromArgb(245, 158, 11);
                    }
                    else if (tier == SeatTier.Couple)
                    {
                        btn.BackColor = Color.FromArgb(252, 231, 243);
                        btn.ForeColor = Color.FromArgb(157, 23, 77);
                        btn.FlatAppearance.BorderSize = 2;
                        btn.FlatAppearance.BorderColor = Color.FromArgb(236, 72, 153);
                    }
                    else
                    {
                        btn.BackColor = Color.White;
                        btn.ForeColor = Color.Black;
                        btn.FlatAppearance.BorderSize = 1;
                        btn.FlatAppearance.BorderColor = Color.FromArgb(148, 163, 184);
                    }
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
            NotifyViewingShowtimeAsync(_selectedShowtime.ShowtimeId);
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
                string partnerId;
                if (CinemaPricingCatalog.TryGetCouplePartnerSeatId(seatId, out partnerId) &&
                    _seatStates.ContainsKey(partnerId) &&
                    _seatStates[partnerId] == SeatState.Mine)
                {
                    await CancelSeatAsync(seatId);
                    if (!IsDisposed && !Disposing && _seatStates.ContainsKey(partnerId) && _seatStates[partnerId] == SeatState.Mine)
                    {
                        await CancelSeatAsync(partnerId);
                    }
                    if (!IsDisposed && !Disposing)
                        SetMessage("Đã hủy giữ cặp ghế Couple " + seatId + " & " + partnerId + ".");
                    return;
                }

                await CancelSeatAsync(seatId);
                return;
            }

            // Phương án A (chuẩn CGV/Lotte): Ghế Couple hàng F tự động giữ theo cặp (F1-F2, F3-F4, F5-F6, F7-F8)
            string couplePartner;
            if (CinemaPricingCatalog.TryGetCouplePartnerSeatId(seatId, out couplePartner) &&
                _seatStates.ContainsKey(couplePartner))
            {
                SeatState partnerState = _seatStates[couplePartner];
                if (partnerState == SeatState.Sold || partnerState == SeatState.HeldByOther)
                {
                    SetMessage("Cặp ghế Couple " + seatId + "–" + couplePartner + " không còn đủ 2 ghế trống. Vui lòng chọn cặp khác.");
                    return;
                }

                bool firstOk = await HoldSeatAsync(seatId);
                if (!firstOk || IsDisposed || Disposing)
                    return;

                if (_seatStates.ContainsKey(couplePartner) && _seatStates[couplePartner] == SeatState.Available)
                {
                    bool secondOk = await HoldSeatAsync(couplePartner);
                    if (!secondOk && !IsDisposed && !Disposing)
                    {
                        // Hoàn tác ghế đầu tiên để không bị lẻ cặp ghế Couple
                        await CancelSeatAsync(seatId);
                        SetMessage("Ghế cặp " + couplePartner + " vừa được người khác giữ, hệ thống đã nhả lại ghế " + seatId + ".");
                        return;
                    }
                }

                if (!IsDisposed && !Disposing)
                    SetMessage("Đã giữ cặp ghế Couple " + seatId + " & " + couplePartner + "!");
                return;
            }

            await HoldSeatAsync(seatId);
        }

        private async Task<bool> HoldSeatAsync(string seatId)
        {
            if (AppSession.Connection == null ||
                !AppSession.Connection.IsConnected)
            {
                SetMessage("Mất kết nối đến Server.");
                return false;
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
                    return false;

                string message =
                    response.Data?["Message"]?.ToString();

                if (response.Status != ResponseStatus.SUCCESS)
                {
                    SetMessage(message ?? "Không thể giữ ghế.");

                    await LoadSeatsAsync();
                    return false;
                }

                SeatModel seat =
                    response.Data?["Seat"]?.ToObject<SeatModel>();

                if (seat != null)
                    ApplySeatModel(seat);

                SetMessage(message ?? "Giữ ghế thành công.");
                return true;
            }
            catch (Exception ex)
            {
                if (IsDisposed || Disposing)
                    return false;

                SetMessage("Lỗi giữ ghế: " + ex.Message);
                await LoadSeatsAsync();
                return false;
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
            if (message == null)
                return;

            if (message.MessageType != MessageTypes.SEAT_UPDATED &&
                message.MessageType != MessageTypes.WATCHERS_UPDATED)
                return;

            if (IsDisposed || Disposing || !IsHandleCreated)
                return;

            if (message.MessageType == MessageTypes.WATCHERS_UPDATED)
            {
                try { BeginInvoke(new Action<ProtocolMessage>(HandleWatchersUpdatedMessage), message); }
                catch (ObjectDisposedException) { }
                catch (InvalidOperationException) { }
                return;
            }

            if (InvokeRequired)
            {
                try
                {
                    BeginInvoke(new Action<ProtocolMessage>(
                        HandleSeatUpdatedMessage), message);
                }
                catch (ObjectDisposedException) { }
                catch (InvalidOperationException) { }
            }
            else
            {
                HandleSeatUpdatedMessage(message);
            }
        }

        private void HandleWatchersUpdatedMessage(ProtocolMessage message)
        {
            if (IsDisposed || Disposing || _lblLiveWatchers == null || _lblLiveWatchers.IsDisposed)
                return;

            try
            {
                ShowtimeWatchersPayload payload = message.GetData<ShowtimeWatchersPayload>();
                if (payload == null || payload.ShowtimeId != _selectedShowtime.ShowtimeId)
                    return;

                UpdateLiveWatchersBadge(payload.ViewerCount);
            }
            catch { }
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

            // Bước 1: Mở Menu Bắp Nước & Mã giảm giá Voucher trước khi tạo mã QR thanh toán
            List<ComboOrderItem> selectedCombos = null;
            string appliedVoucher = null;
            using (FrmComboCheckout comboForm = new FrmComboCheckout(_selectedShowtime, seatIds))
            {
                if (comboForm.ShowDialog(this) != DialogResult.OK)
                {
                    SetMessage("Đã quay lại sơ đồ ghế. Các ghế vẫn đang được giữ.");
                    return;
                }
                selectedCombos = comboForm.SelectedCombos;
                appliedVoucher = comboForm.AppliedVoucherCode;
            }

            if (IsDisposed || Disposing)
                return;

            // Kiểm tra lại danh sách ghế đang giữ & trạng thái kết nối sau khi đóng modal chọn combo
            seatIds = _heldSeatExpiry.Keys.OrderBy(s => s).ToList();
            if (seatIds.Count == 0)
            {
                SetMessage("Ghế giữ của bạn đã hết hạn trong lúc chọn bắp nước. Vui lòng chọn lại ghế.");
                return;
            }

            if (AppSession.Connection == null || !AppSession.Connection.IsConnected)
            {
                SetMessage("Kết nối Server đang bị gián đoạn. Vui lòng chờ tự kết nối lại rồi bấm Thanh toán.");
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
                            SeatIds = seatIds,
                            Combos = selectedCombos != null && selectedCombos.Count > 0 ? selectedCombos : null,
                            VoucherCode = appliedVoucher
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
                    string comboLine = !string.IsNullOrWhiteSpace(paymentResult.ComboSummary)
                        ? "\nBắp nước: " + paymentResult.ComboSummary + " (+" + paymentResult.ComboTotal.ToString("N0") + " VNĐ)"
                        : "";
                    string voucherLine = !string.IsNullOrWhiteSpace(paymentResult.VoucherCode) && paymentResult.DiscountAmount > 0
                        ? "\nVoucher (" + paymentResult.VoucherCode + "): -" + paymentResult.DiscountAmount.ToString("N0") + " VNĐ"
                        : "";
                    decimal finalPaid = paymentResult.Transaction != null
                        ? paymentResult.Transaction.TotalPrice
                        : paymentResult.TotalPrice;
                    MessageBox.Show(
                        "Thanh toán thành công! Đã đặt vé thành công!\n" +
                        "Suất chiếu: " + _selectedShowtime.RoomName + " - " + _selectedShowtime.StartTime.ToString("dd/MM/yyyy HH:mm") + "\n" +
                        "Ghế: " + string.Join(", ", seatIds.Select(CinemaPricingCatalog.FormatSeatWithTier)) +
                        comboLine +
                        voucherLine + "\n" +
                        "Tổng thanh toán: " + finalPaid.ToString("N0") + " VNĐ\n" +
                        "Vé điện tử kèm mã QR check-in đã được gửi về Gmail (nếu tài khoản đã xác thực email)." + receiptLine,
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
                sb.AppendLine("Ghế đã mua   : " + string.Join(", ", seatIds.Select(CinemaPricingCatalog.FormatSeatWithTier)));
                if (transaction != null && !string.IsNullOrWhiteSpace(transaction.ComboSummary))
                {
                    sb.AppendLine("Bắp nước     : " + transaction.ComboSummary + " (+" + transaction.ComboTotal.ToString("N0") + " VNĐ)");
                }
                if (transaction != null && !string.IsNullOrWhiteSpace(transaction.VoucherCode) && transaction.DiscountAmount > 0)
                {
                    sb.AppendLine("Voucher      : " + transaction.VoucherCode + " (-" + transaction.DiscountAmount.ToString("N0") + " VNĐ)");
                }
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
            List<string> heldSeats = _heldSeatExpiry.Keys.OrderBy(s => s).ToList();
            int count = heldSeats.Count;

            lblHeldSeats.Text = count == 0
                ? "Ghế đang giữ: chưa có"
                : "Ghế đang giữ (" + count + "): " + string.Join(", ", heldSeats.Select(CinemaPricingCatalog.FormatSeatWithTier));

            decimal seatsTotal = heldSeats.Sum(s => CinemaPricingCatalog.CalculateSeatPrice(_selectedShowtime.TicketPrice, s));
            lblTotalPrice.Text = "Tạm tính vé: " + seatsTotal.ToString("N0") + " VNĐ";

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
            if (IsDisposed || Disposing || !IsHandleCreated) return;

            try
            {
                BeginInvoke(new Action(async () =>
                {
                    if (IsDisposed || Disposing || !IsHandleCreated) return;
                    try
                    {
                        if (AppSession.Connection != null)
                        {
                            AppSession.Connection.MessageReceived -= Connection_MessageReceived;
                            AppSession.Connection.MessageReceived += Connection_MessageReceived;
                        }

                        SetMessage("Đã kết nối lại. Đang tải lại sơ đồ ghế...");
                        await LoadSeatsAsync();
                        if (IsDisposed || Disposing) return;
                        NotifyViewingShowtimeAsync(_selectedShowtime.ShowtimeId);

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
                        if (!IsDisposed && !Disposing)
                            SetMessage("Lỗi sau khi kết nối lại: " + ex.Message);
                    }
                }));
            }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        private void btnBack_Click(object sender, EventArgs e)
        {
            Close();
        }

        private void FrmSeatBooking_FormClosed(object sender, FormClosedEventArgs e)
        {
            NotifyViewingShowtimeAsync(0);
            AppSession.Reconnected -= AppSession_Reconnected;
            timerHold.Stop();

            if (AppSession.Connection != null)
            {
                AppSession.Connection.MessageReceived -= Connection_MessageReceived;
            }

            if (_seatToolTip != null)
            {
                try { _seatToolTip.Dispose(); } catch { }
            }
        }
    }
}