using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using TicketBooking.Shared;

namespace TicketBooking.Server
{
    public partial class FrmShowtimeAdmin : Form
    {
        private readonly string _sqlConnectionString;
        private readonly string _serverId;
        private readonly string _port;
        private readonly BookingService _liveBookingService;
        private SqlBookingRepository _sqlRepo;

        private List<MovieModel> _movies = new List<MovieModel>();
        private List<RoomModel> _rooms = new List<RoomModel>();
        private List<ShowtimeAdminModel> _allShowtimes = new List<ShowtimeAdminModel>();
        private bool _suppressFilters;

        private sealed class FilterOption
        {
            public int? Id { get; set; }
            public string Text { get; set; }
            public override string ToString() { return Text; }
        }

        public FrmShowtimeAdmin() : this(null, "Server-1", "8001", null)
        {
        }

        public FrmShowtimeAdmin(string sqlConnectionString, string serverId, string port, BookingService liveBookingService = null)
        {
            InitializeComponent();
            _sqlConnectionString = sqlConnectionString != null ? sqlConnectionString.Trim() : string.Empty;
            _serverId = string.IsNullOrWhiteSpace(serverId) ? "Server-1" : serverId.Trim();
            _port = string.IsNullOrWhiteSpace(port) ? "8001" : port.Trim();
            _liveBookingService = liveBookingService;

            dtpFilterDate.ShowCheckBox = true;
            dtpFilterDate.Checked = false;
            dtpFilterDate.Value = DateTime.Today;

            btnRefresh.Click += btnRefresh_Click;
            btnUpdate.Click += btnUpdate_Click;
            btnDelete.Click += btnDelete_Click;
            cboFilterMovie.SelectedIndexChanged += FilterChanged;
            cboFilterRoom.SelectedIndexChanged += FilterChanged;
            dtpFilterDate.ValueChanged += FilterChanged;

            ApplyModernDarkTheme();
        }

        private void ApplyModernDarkTheme()
        {
            Text = "Quản lý suất chiếu — TicketBooking Server";
            BackColor = ServerTheme.BgCanvas;
            ForeColor = ServerTheme.TextPrimary;
            StartPosition = FormStartPosition.CenterScreen;
            DoubleBuffered = true;

            lblTitle.Text = "●  QUẢN LÝ SUẤT CHIẾU";
            lblTitle.ForeColor = ServerTheme.AccentCyan;
            lblTitle.Font = new Font("Segoe UI", 15F, FontStyle.Bold);

            Label[] mutedLabels = { lblFilterMovie, lblFilterDate, lblFilterRoom, lblMovie, lblRoom, lblStartDate, lblStartTime, lblPrice };
            foreach (Label lbl in mutedLabels)
            {
                if (lbl != null)
                {
                    lbl.ForeColor = ServerTheme.TextSecondary;
                    lbl.Font = new Font("Segoe UI", 8.5F, FontStyle.Bold);
                }
            }

            pnlEdit.BackColor = ServerTheme.BgSurface;
            pnlEdit.Paint += (s, e) =>
            {
                using (Pen borderPen = new Pen(ServerTheme.BorderSubtle, 1F))
                {
                    e.Graphics.DrawRectangle(borderPen, 0, 0, pnlEdit.Width - 1, pnlEdit.Height - 1);
                }
            };

            lblEditTitle.ForeColor = ServerTheme.AccentCyan;
            lblEditTitle.Font = new Font("Segoe UI", 10.5F, FontStyle.Bold);

            ComboBox[] combos = { cboFilterMovie, cboFilterRoom, cboMovie, cboRoom };
            foreach (ComboBox cb in combos)
            {
                if (cb != null)
                {
                    cb.BackColor = ServerTheme.BgInput;
                    cb.ForeColor = ServerTheme.TextPrimary;
                    cb.FlatStyle = FlatStyle.Flat;
                }
            }

            nudPrice.BackColor = ServerTheme.BgInput;
            nudPrice.ForeColor = ServerTheme.TextPrimary;
            nudPrice.BorderStyle = BorderStyle.FixedSingle;

            dgvShowtimes.BackgroundColor = ServerTheme.BgTerminal;
            dgvShowtimes.BorderStyle = BorderStyle.FixedSingle;
            dgvShowtimes.GridColor = ServerTheme.BorderSubtle;
            dgvShowtimes.EnableHeadersVisualStyles = false;
            dgvShowtimes.RowHeadersVisible = false;
            dgvShowtimes.RowTemplate.Height = 32;
            dgvShowtimes.ColumnHeadersHeight = 36;
            dgvShowtimes.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single;
            dgvShowtimes.ColumnHeadersDefaultCellStyle.BackColor = ServerTheme.BgCard;
            dgvShowtimes.ColumnHeadersDefaultCellStyle.ForeColor = ServerTheme.AccentCyan;
            dgvShowtimes.ColumnHeadersDefaultCellStyle.Font = new Font("Segoe UI", 9.5F, FontStyle.Bold);
            dgvShowtimes.ColumnHeadersDefaultCellStyle.SelectionBackColor = ServerTheme.BgCard;
            dgvShowtimes.DefaultCellStyle.BackColor = Color.FromArgb(15, 23, 42);
            dgvShowtimes.DefaultCellStyle.ForeColor = ServerTheme.TextPrimary;
            dgvShowtimes.DefaultCellStyle.SelectionBackColor = Color.FromArgb(14, 116, 144);
            dgvShowtimes.DefaultCellStyle.SelectionForeColor = Color.White;
            dgvShowtimes.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(20, 31, 53);
            dgvShowtimes.AlternatingRowsDefaultCellStyle.ForeColor = ServerTheme.TextPrimary;

            ServerTheme.StyleCyberButton(btnRefresh, Color.FromArgb(2, 132, 199), Color.FromArgb(3, 105, 161));
            ServerTheme.StyleCyberButton(btnAdd, ServerTheme.AccentEmerald, Color.FromArgb(5, 150, 105));
            ServerTheme.StyleCyberButton(btnUpdate, Color.FromArgb(79, 70, 229), Color.FromArgb(67, 56, 202));
            ServerTheme.StyleCyberButton(btnDelete, ServerTheme.AccentRed, Color.FromArgb(220, 38, 38));
            ServerTheme.StyleCyberButton(btnClear, Color.FromArgb(51, 65, 85), Color.FromArgb(71, 85, 105), ServerTheme.BorderSubtle);

            stsMain.BackColor = ServerTheme.BgSurface;
            tsslServer.ForeColor = ServerTheme.AccentEmerald;
            tsslEndpoint.ForeColor = ServerTheme.TextSecondary;
        }

        private void FrmShowtimeAdmin_Load(object sender, EventArgs e)
        {
            tsslEndpoint.Text = $"{_serverId} (Port {_port})";
            lblMessage.Text = "";
            btnUpdate.Enabled = false;
            btnDelete.Enabled = false;

            if (string.IsNullOrWhiteSpace(_sqlConnectionString))
            {
                tsslServer.Text = "Chế độ RAM (chưa có SQL Conn)";
                btnAdd.Enabled = false;
                LoadInMemoryReadOnly();
                SetStatusMessage("Đang chạy RAM mode: hãy nhập SQL Conn ở cửa sổ Server chính để Thêm/Sửa/Xóa suất chiếu thật trong Database.", isError: true);
                return;
            }

            _sqlRepo = new SqlBookingRepository(_sqlConnectionString);
            tsslServer.Text = "Đã kết nối SQL Server";
            LoadFromDatabase();
        }

        private void LoadInMemoryReadOnly()
        {
            BookingService source = _liveBookingService ?? new BookingService(new InMemoryBookingRepository(), _ => { });
            _movies = source.GetMovies() ?? new List<MovieModel>();
            _rooms = new List<RoomModel>
            {
                new RoomModel { RoomId = 1, RoomName = "Phòng 01", TotalSeats = 15 },
                new RoomModel { RoomId = 2, RoomName = "Phòng 02", TotalSeats = 15 },
                new RoomModel { RoomId = 3, RoomName = "Phòng IMAX", TotalSeats = 15 }
            };

            _allShowtimes = new List<ShowtimeAdminModel>();
            foreach (MovieModel m in _movies)
            {
                foreach (ShowtimeModel s in source.GetShowtimes(m.MovieId))
                {
                    List<SeatModel> seats = source.GetSeats(s.ShowtimeId) ?? new List<SeatModel>();
                    int free = seats.Count(x => x.Status == SeatStatus.Available);
                    RoomModel matchedRoom = _rooms.FirstOrDefault(r => string.Equals(r.RoomName, s.RoomName, StringComparison.OrdinalIgnoreCase));
                    _allShowtimes.Add(new ShowtimeAdminModel
                    {
                        ShowtimeId = s.ShowtimeId,
                        MovieId = m.MovieId,
                        MovieTitle = m.Title,
                        RoomId = matchedRoom != null ? matchedRoom.RoomId : 1,
                        RoomName = s.RoomName,
                        StartTime = s.StartTime,
                        TicketPrice = s.TicketPrice,
                        FreeSeats = free,
                        BusySeats = Math.Max(0, seats.Count - free)
                    });
                }
            }

            BindComboBoxes();
            ApplyFilterGrid();
        }

        private void LoadFromDatabase()
        {
            try
            {
                _movies = _sqlRepo.GetMovies();
                _rooms = _sqlRepo.GetRooms();
                _allShowtimes = _sqlRepo.GetShowtimesForAdmin();

                BindComboBoxes();
                ApplyFilterGrid();
                btnAdd.Enabled = true;
                SetStatusMessage($"Đã tải {_allShowtimes.Count} suất chiếu từ SQL Server.", isError: false);
            }
            catch (Exception ex)
            {
                tsslServer.Text = "Lỗi kết nối SQL Server";
                btnAdd.Enabled = false;
                SetStatusMessage("Không tải được dữ liệu SQL: " + ex.Message, isError: true);
            }
        }

        private void BindComboBoxes()
        {
            _suppressFilters = true;
            try
            {
                cboMovie.Items.Clear();
                cboFilterMovie.Items.Clear();
                cboFilterMovie.Items.Add(new FilterOption { Id = null, Text = "Tất cả phim" });
                foreach (MovieModel m in _movies)
                {
                    var item = new FilterOption { Id = m.MovieId, Text = m.Title };
                    cboMovie.Items.Add(item);
                    cboFilterMovie.Items.Add(item);
                }
                cboFilterMovie.SelectedIndex = 0;

                cboRoom.Items.Clear();
                cboFilterRoom.Items.Clear();
                cboFilterRoom.Items.Add(new FilterOption { Id = null, Text = "Tất cả phòng" });
                foreach (RoomModel r in _rooms)
                {
                    var item = new FilterOption { Id = r.RoomId, Text = r.RoomName };
                    cboRoom.Items.Add(item);
                    cboFilterRoom.Items.Add(item);
                }
                cboFilterRoom.SelectedIndex = 0;
            }
            finally
            {
                _suppressFilters = false;
            }
        }

        private void ApplyFilterGrid()
        {
            FilterOption movieFilter = cboFilterMovie.SelectedItem as FilterOption;
            FilterOption roomFilter = cboFilterRoom.SelectedItem as FilterOption;
            bool filterByDate = dtpFilterDate.Checked;
            DateTime targetDate = dtpFilterDate.Value.Date;

            IEnumerable<ShowtimeAdminModel> query = _allShowtimes;
            if (movieFilter != null && movieFilter.Id.HasValue)
                query = query.Where(s => s.MovieId == movieFilter.Id.Value);
            if (roomFilter != null && roomFilter.Id.HasValue)
                query = query.Where(s => s.RoomId == roomFilter.Id.Value || string.Equals(s.RoomName, roomFilter.Text, StringComparison.OrdinalIgnoreCase));
            if (filterByDate)
                query = query.Where(s => s.StartTime.Date == targetDate);

            CultureInfo vi = new CultureInfo("vi-VN");
            dgvShowtimes.Rows.Clear();
            foreach (ShowtimeAdminModel s in query)
            {
                string status = s.StartTime <= DateTime.Now ? "Đã chiếu / Đóng" : "Đang mở bán";
                int idx = dgvShowtimes.Rows.Add(
                    s.ShowtimeId,
                    s.MovieTitle,
                    s.RoomName,
                    s.StartTime.ToString("HH:mm dd/MM/yyyy"),
                    s.TicketPrice.ToString("N0", vi) + " đ",
                    s.FreeSeats,
                    status);
                dgvShowtimes.Rows[idx].Tag = s;
            }

            dgvShowtimes.ClearSelection();
            btnUpdate.Enabled = false;
            btnDelete.Enabled = false;
        }

        private void FilterChanged(object sender, EventArgs e)
        {
            if (_suppressFilters) return;
            ApplyFilterGrid();
        }

        private void btnRefresh_Click(object sender, EventArgs e)
        {
            if (_sqlRepo != null) LoadFromDatabase();
            else LoadInMemoryReadOnly();
        }

        private void dgvShowtimes_SelectionChanged(object sender, EventArgs e)
        {
            bool hasRow = dgvShowtimes.SelectedRows.Count > 0;
            bool canEdit = hasRow && _sqlRepo != null;
            btnUpdate.Enabled = canEdit;
            btnDelete.Enabled = canEdit;

            if (!hasRow) return;
            ShowtimeAdminModel selected = dgvShowtimes.SelectedRows[0].Tag as ShowtimeAdminModel;
            if (selected == null) return;

            SelectOptionById(cboMovie, selected.MovieId);
            SelectOptionById(cboRoom, selected.RoomId);
            dtpStartDate.Value = selected.StartTime.Date;
            dtpStartTime.Value = selected.StartTime;
            decimal price = Math.Max(nudPrice.Minimum, Math.Min(nudPrice.Maximum, selected.TicketPrice));
            nudPrice.Value = price;
        }

        private static void SelectOptionById(ComboBox box, int id)
        {
            for (int i = 0; i < box.Items.Count; i++)
            {
                FilterOption opt = box.Items[i] as FilterOption;
                if (opt != null && opt.Id == id)
                {
                    box.SelectedIndex = i;
                    return;
                }
            }
            box.SelectedIndex = -1;
        }

        private string ValidateInput(out FilterOption movieOpt, out FilterOption roomOpt, out DateTime startTime)
        {
            movieOpt = cboMovie.SelectedItem as FilterOption;
            roomOpt = cboRoom.SelectedItem as FilterOption;
            startTime = dtpStartDate.Value.Date + dtpStartTime.Value.TimeOfDay;

            if (movieOpt == null || !movieOpt.Id.HasValue || roomOpt == null || !roomOpt.Id.HasValue)
                return "Vui lòng chọn phim và phòng chiếu.";

            if (startTime <= DateTime.Now)
                return "Giờ chiếu phải sau thời điểm hiện tại.";

            if (nudPrice.Value <= 0)
                return "Giá vé phải lớn hơn 0.";

            return null;
        }

        private void btnAdd_Click(object sender, EventArgs e)
        {
            if (_sqlRepo == null)
            {
                SetStatusMessage("Chưa kết nối SQL Server.", isError: true);
                return;
            }

            FilterOption movieOpt;
            FilterOption roomOpt;
            DateTime start;
            string error = ValidateInput(out movieOpt, out roomOpt, out start);
            if (error != null)
            {
                SetStatusMessage(error, isError: true);
                return;
            }

            int newId;
            string dbError;
            if (!_sqlRepo.AddShowtime(movieOpt.Id.Value, roomOpt.Id.Value, start, nudPrice.Value, out newId, out dbError))
            {
                SetStatusMessage(dbError ?? "Không thể thêm suất chiếu.", isError: true);
                return;
            }

            LoadFromDatabase();
            SetStatusMessage($"Đã thêm suất chiếu #{newId} (Trigger SQL đã tự tạo ghế cho phòng).", isError: false);
        }

        private void btnUpdate_Click(object sender, EventArgs e)
        {
            if (_sqlRepo == null || dgvShowtimes.SelectedRows.Count == 0) return;
            ShowtimeAdminModel selected = dgvShowtimes.SelectedRows[0].Tag as ShowtimeAdminModel;
            if (selected == null) return;

            FilterOption movieOpt;
            FilterOption roomOpt;
            DateTime start;
            string error = ValidateInput(out movieOpt, out roomOpt, out start);
            if (error != null)
            {
                SetStatusMessage(error, isError: true);
                return;
            }

            string dbError;
            if (!_sqlRepo.UpdateShowtime(selected.ShowtimeId, movieOpt.Id.Value, roomOpt.Id.Value, start, nudPrice.Value, out dbError))
            {
                SetStatusMessage(dbError ?? "Không thể cập nhật suất chiếu.", isError: true);
                return;
            }

            LoadFromDatabase();
            SetStatusMessage($"Đã cập nhật suất chiếu #{selected.ShowtimeId}.", isError: false);
        }

        private void btnDelete_Click(object sender, EventArgs e)
        {
            if (_sqlRepo == null || dgvShowtimes.SelectedRows.Count == 0) return;
            ShowtimeAdminModel selected = dgvShowtimes.SelectedRows[0].Tag as ShowtimeAdminModel;
            if (selected == null) return;

            DialogResult confirm = MessageBox.Show(
                $"Bạn có chắc chắn muốn xóa suất chiếu #{selected.ShowtimeId} ({selected.MovieTitle} - {selected.StartTime:HH:mm dd/MM/yyyy})?",
                "Xác nhận xóa",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning);

            if (confirm != DialogResult.Yes) return;

            string dbError;
            if (!_sqlRepo.DeleteShowtime(selected.ShowtimeId, out dbError))
            {
                SetStatusMessage(dbError ?? "Không thể xóa suất chiếu.", isError: true);
                return;
            }

            LoadFromDatabase();
            SetStatusMessage($"Đã xóa suất chiếu #{selected.ShowtimeId}.", isError: false);
        }

        private void btnClear_Click(object sender, EventArgs e)
        {
            cboMovie.SelectedIndex = -1;
            cboRoom.SelectedIndex = -1;
            dtpStartDate.Value = DateTime.Today;
            dtpStartTime.Value = DateTime.Now.AddHours(1);
            nudPrice.Value = 90000;
            lblMessage.Text = "";
            dgvShowtimes.ClearSelection();
        }

        private void SetStatusMessage(string msg, bool isError)
        {
            lblMessage.ForeColor = isError ? Color.Salmon : Color.LightGreen;
            lblMessage.Text = msg;
        }
    }
}
