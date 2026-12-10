using Newtonsoft.Json.Linq;
using nhom4_Real_time_booking_and_ticketing_system.Network;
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
using TicketBooking.Shared;


namespace nhom4_Real_time_booking_and_ticketing_system
{
    public partial class FrmHistory : Form
    {
        private sealed class HistoryExportItem
        {
            public int TransactionId { get; set; }
            public DateTime BuyTime { get; set; }
            public string MovieTitle { get; set; }
            public string RoomName { get; set; }
            public string ShowtimeText { get; set; }
            public string SeatId { get; set; }
            public decimal UnitPrice { get; set; }
            public string ComboSummary { get; set; }
            public decimal ComboTotal { get; set; }
            public string VoucherCode { get; set; }
            public decimal DiscountAmount { get; set; }
            public decimal TransactionTotal { get; set; }
            public bool IsCheckedIn { get; set; }
            public DateTime? CheckedInAt { get; set; }
        }

        public FrmHistory()
        {
            InitializeComponent();
            StatusBarHelper.Attach(this, tsslServer, tsslEndpoint);

            Load += async (s, e) => await LoadHistoryAsync();
            btnRefresh.Click += async (s, e) => await LoadHistoryAsync();
            btnExportTicket.Click += btnExportTicket_Click;
            btnBack.Click += (s, e) => Close();
        }

        private static async Task<ProtocolMessage> SendAsync(string type, object payload = null)
        {
            ProtocolMessage req = new ProtocolMessage { MessageType = type };
            if (payload != null) req.Data = JObject.FromObject(payload);

            ProtocolMessage resp = await AppSession.Connection.SendRequestAsync(req);
            if (resp.Status != ResponseStatus.SUCCESS)
            {
                JObject obj = resp.Data as JObject;
                string msg = obj != null ? obj["Message"]?.ToString() : null;
                throw new Exception(msg ?? "Server trả về lỗi.");
            }
            return resp;
        }

        private async Task LoadHistoryAsync()
        {
            btnRefresh.Enabled = false;
            lblMessage.Text = "Đang tải lịch sử...";
            lblUserInfo.Text = "Tài khoản: " + (AppSession.Username ?? AppSession.UserId);
            dgvHistory.Rows.Clear();

            try
            {
                if (AppSession.Connection == null || !AppSession.Connection.IsConnected)
                    throw new Exception("Kết nối Server không còn hoạt động.");

                ProtocolMessage h = await SendAsync(MessageTypes.GET_HISTORY);
                if (IsDisposed || Disposing) return;

                List<TransactionModel> list = h.Data != null
                    ? h.Data.ToObject<List<TransactionModel>>()
                    : new List<TransactionModel>();

                Dictionary<int, string> movieName = new Dictionary<int, string>();
                Dictionary<int, ShowtimeModel> shows = new Dictionary<int, ShowtimeModel>();

                bool needsCatalogFallback = list.Any(t => string.IsNullOrWhiteSpace(t.MovieTitle) || !t.StartTime.HasValue);
                if (needsCatalogFallback)
                {
                    ProtocolMessage mv = await SendAsync(MessageTypes.GET_MOVIES);
                    if (IsDisposed || Disposing) return;

                    foreach (MovieModel movie in mv.Data.ToObject<List<MovieModel>>())
                    {
                        ProtocolMessage st = await SendAsync(
                            MessageTypes.GET_SHOWTIMES,
                            new GetShowtimesPayload { MovieId = movie.MovieId });
                        if (IsDisposed || Disposing) return;

                        foreach (ShowtimeModel show in st.Data.ToObject<List<ShowtimeModel>>())
                        {
                            shows[show.ShowtimeId] = show;
                            movieName[show.ShowtimeId] = movie.Title;
                        }
                    }
                }

                decimal totalPaid = 0;
                foreach (TransactionModel t in list.OrderByDescending(x => x.BuyTime))
                {
                    totalPaid += t.TotalPrice;
                    string title = !string.IsNullOrWhiteSpace(t.MovieTitle)
                        ? t.MovieTitle
                        : (movieName.ContainsKey(t.ShowtimeId) ? movieName[t.ShowtimeId] : "Suất #" + t.ShowtimeId);
                    string room = !string.IsNullOrWhiteSpace(t.RoomName)
                        ? t.RoomName
                        : (shows.ContainsKey(t.ShowtimeId) ? shows[t.ShowtimeId].RoomName : "-");
                    string start = t.StartTime.HasValue
                        ? t.StartTime.Value.ToString("dd/MM/yyyy HH:mm")
                        : (shows.ContainsKey(t.ShowtimeId) ? shows[t.ShowtimeId].StartTime.ToString("dd/MM/yyyy HH:mm") : "-");

                    string titleDisplay = title;
                    if (!string.IsNullOrWhiteSpace(t.ComboSummary))
                        titleDisplay += " [+Combo]";
                    if (t.IsCheckedIn)
                        titleDisplay += " [✓ Đã vào rạp]";

                    foreach (TransactionDetailModel d in t.Details ?? new List<TransactionDetailModel>())
                    {
                        int rowIndex = dgvHistory.Rows.Add(
                            t.BuyTime.ToString("dd/MM/yyyy HH:mm"),
                            titleDisplay,
                            start,
                            CinemaPricingCatalog.FormatSeatWithTier(d.SeatId),
                            d.UnitPrice.ToString("N0") + " đ");
                        dgvHistory.Rows[rowIndex].Tag = new HistoryExportItem
                        {
                            TransactionId = t.TransactionId,
                            BuyTime = t.BuyTime,
                            MovieTitle = title,
                            RoomName = room,
                            ShowtimeText = start,
                            SeatId = CinemaPricingCatalog.FormatSeatWithTier(d.SeatId),
                            UnitPrice = d.UnitPrice,
                            ComboSummary = t.ComboSummary,
                            ComboTotal = t.ComboTotal,
                            VoucherCode = t.VoucherCode,
                            DiscountAmount = t.DiscountAmount,
                            TransactionTotal = t.TotalPrice,
                            IsCheckedIn = t.IsCheckedIn,
                            CheckedInAt = t.CheckedInAt
                        };
                    }
                }

                lblMessage.Text = dgvHistory.Rows.Count == 0
                    ? "Bạn chưa mua vé nào."
                    : dgvHistory.Rows.Count + " vé (" + list.Count + " hóa đơn), tổng đã thanh toán " + totalPaid.ToString("N0") + " đ";
            }
            catch (Exception ex)
            {
                if (!IsDisposed && !Disposing)
                    lblMessage.Text = "Lỗi: " + ex.Message;
            }
            finally
            {
                if (!IsDisposed && !Disposing)
                    btnRefresh.Enabled = true;
            }
        }

        private void btnExportTicket_Click(object sender, EventArgs e)
        {
            if (dgvHistory.Rows.Count == 0)
            {
                MessageBox.Show("Bạn chưa có vé nào để xuất.", "Thông báo", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            List<DataGridViewRow> targetRows = dgvHistory.SelectedRows.Count > 0
                ? dgvHistory.SelectedRows.Cast<DataGridViewRow>().OrderBy(r => r.Index).ToList()
                : dgvHistory.Rows.Cast<DataGridViewRow>().ToList();

            List<HistoryExportItem> items = targetRows
                .Select(r => r.Tag as HistoryExportItem)
                .Where(item => item != null)
                .ToList();

            if (items.Count == 0)
            {
                MessageBox.Show("Không tìm thấy dữ liệu vé hợp lệ để xuất.", "Thông báo", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            using (SaveFileDialog dialog = new SaveFileDialog())
            {
                dialog.Title = "Xuất thông tin vé xem phim";
                dialog.Filter = "Tệp văn bản (*.txt)|*.txt";
                dialog.DefaultExt = "txt";
                dialog.FileName = "VeXemPhim_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".txt";

                if (dialog.ShowDialog(this) != DialogResult.OK)
                    return;

                try
                {
                    StringBuilder sb = new StringBuilder();
                    sb.AppendLine("========================================");
                    sb.AppendLine("        LỊCH SỬ / VÉ XEM PHIM ĐÃ MUA    ");
                    sb.AppendLine("========================================");
                    sb.AppendLine("Tài khoản   : " + (AppSession.Username ?? AppSession.UserId ?? "N/A"));
                    sb.AppendLine("Thời gian in: " + DateTime.Now.ToString("dd/MM/yyyy HH:mm:ss"));
                    sb.AppendLine("Số lượng vé : " + items.Count);
                    sb.AppendLine("----------------------------------------");

                    decimal total = 0;
                    HashSet<int> countedTxIds = new HashSet<int>();
                    foreach (HistoryExportItem item in items)
                    {
                        sb.AppendLine("Mã GD    : " + (item.TransactionId > 0 ? "#" + item.TransactionId : "N/A"));
                        sb.AppendLine("Phim     : " + item.MovieTitle);
                        sb.AppendLine("Phòng    : " + item.RoomName);
                        sb.AppendLine("Suất     : " + item.ShowtimeText);
                        sb.AppendLine("Ghế      : " + item.SeatId);
                        sb.AppendLine("Giá vé   : " + item.UnitPrice.ToString("N0") + " VNĐ");

                        bool firstRowOfTx = item.TransactionId <= 0 || countedTxIds.Add(item.TransactionId);
                        if (firstRowOfTx)
                        {
                            if (!string.IsNullOrWhiteSpace(item.ComboSummary))
                                sb.AppendLine("Bắp nước : " + item.ComboSummary + " (+" + item.ComboTotal.ToString("N0") + " VNĐ)");
                            if (!string.IsNullOrWhiteSpace(item.VoucherCode) && item.DiscountAmount > 0)
                                sb.AppendLine("Voucher  : " + item.VoucherCode + " (-" + item.DiscountAmount.ToString("N0") + " VNĐ)");
                            total += item.TransactionTotal > 0 ? item.TransactionTotal : item.UnitPrice;
                        }
                        else if (item.TransactionTotal <= 0)
                        {
                            total += item.UnitPrice;
                        }

                        sb.AppendLine("Check-in : " + (item.IsCheckedIn ? ("Đã vào rạp lúc " + (item.CheckedInAt.HasValue ? item.CheckedInAt.Value.ToString("HH:mm dd/MM/yyyy") : "")) : "Chưa soát vé"));
                        sb.AppendLine("Ngày mua : " + item.BuyTime.ToString("dd/MM/yyyy HH:mm"));
                        sb.AppendLine("----------------------------------------");
                    }

                    sb.AppendLine("TỔNG CỘNG   : " + total.ToString("N0") + " VNĐ");
                    sb.AppendLine("========================================");

                    File.WriteAllText(dialog.FileName, sb.ToString(), new UTF8Encoding(true));
                    lblMessage.Text = "Đã xuất " + items.Count + " vé ra file: " + dialog.FileName;
                    MessageBox.Show("Đã xuất file vé thành công:\n" + dialog.FileName, "Xuất vé thành công", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch (Exception ex)
                {
                    MessageBox.Show("Không thể ghi file vé: " + ex.Message, "Lỗi xuất file", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }
    }
}