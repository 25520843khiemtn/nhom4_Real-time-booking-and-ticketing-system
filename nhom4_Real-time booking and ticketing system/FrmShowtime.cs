using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

using TicketBooking.Shared;
using nhom4_Real_time_booking_and_ticketing_system.Network;

namespace nhom4_Real_time_booking_and_ticketing_system
{
    public partial class FrmShowtime : Form
    {
        private readonly MovieModel _selectedMovie;

        private List<ShowtimeModel> _allShowtimes =
            new List<ShowtimeModel>();

        public FrmShowtime(MovieModel selectedMovie)
        {
            InitializeComponent();

            StatusBarHelper.Attach(this, tsslServer, tsslEndpoint);

            if (selectedMovie == null)
                throw new ArgumentNullException("selectedMovie");

            _selectedMovie = selectedMovie;

            lblMovieName.Text = _selectedMovie.Title;

            picMovie.Image = PosterHelper.LoadPosterImage(_selectedMovie, picMovie.Width, picMovie.Height);

            dtpShowDate.MinDate = DateTime.Today;
            dtpShowDate.Value = DateTime.Today;

            Load += FrmShowtime_Load;
            dtpShowDate.ValueChanged += dtpShowDate_ValueChanged;
            btnBack.Click += btnBack_Click;

            flpShowtimes.AutoScroll = true;
            flpShowtimes.WrapContents = true;
        }

        private async void FrmShowtime_Load(object sender, EventArgs e)
        {
            await LoadShowtimesAsync();
        }

        private async Task LoadShowtimesAsync()
        {
            try
            {
                if (AppSession.Connection == null ||
                    !AppSession.Connection.IsConnected)
                {
                    throw new Exception(
                        "Kết nối Server không còn hoạt động."
                    );
                }

                flpShowtimes.Controls.Clear();

                lblRoom.Text = "Đang tải danh sách suất chiếu...";

                ProtocolMessage request = new ProtocolMessage
                {
                    MessageType = MessageTypes.GET_SHOWTIMES,
                    Data = Newtonsoft.Json.Linq.JObject.FromObject(
                        new GetShowtimesPayload
                        {
                            MovieId = _selectedMovie.MovieId
                        }
                    )
                };

                ProtocolMessage response =
                    await AppSession.Connection.SendRequestAsync(request);

                if (response.Status != ResponseStatus.SUCCESS)
                {
                    string errorMessage =
                        "Không thể lấy danh sách suất chiếu.";

                    if (response.Data != null)
                    {
                        errorMessage =
                            response.Data["Message"]?.ToString()
                            ?? errorMessage;
                    }

                    throw new Exception(errorMessage);
                }

                _allShowtimes =
                    response.GetData<List<ShowtimeModel>>()
                    ?? new List<ShowtimeModel>();

                DisplayShowtimesByDate();
            }
            catch (Exception ex)
            {
                flpShowtimes.Controls.Clear();

                lblRoom.Text = "Không thể tải suất chiếu.";

                MessageBox.Show(
                    ex.Message,
                    "Lỗi tải suất chiếu",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error
                );
            }
        }

        private void DisplayShowtimesByDate()
        {
            while (flpShowtimes.Controls.Count > 0)
            {
                Control c = flpShowtimes.Controls[0];
                flpShowtimes.Controls.RemoveAt(0);
                try { c.Dispose(); } catch { }
            }

            DateTime selectedDate = dtpShowDate.Value.Date;

            List<ShowtimeModel> filteredShowtimes =
                _allShowtimes
                    .Where(s => s.StartTime.Date == selectedDate)
                    .OrderBy(s => s.StartTime)
                    .ToList();

            if (filteredShowtimes.Count == 0)
            {
                lblRoom.Text = "Không có suất chiếu trong ngày này.";

                Label lblEmpty = new Label();
                lblEmpty.Text = "Không tìm thấy suất chiếu.";
                lblEmpty.ForeColor = Color.White;
                lblEmpty.AutoSize = true;
                lblEmpty.Margin = new Padding(8);

                flpShowtimes.Controls.Add(lblEmpty);
                return;
            }

            lblRoom.Text =
                "Có " + filteredShowtimes.Count +
                " suất chiếu trong ngày " +
                selectedDate.ToString("dd/MM/yyyy");

            foreach (ShowtimeModel showtime in filteredShowtimes)
            {
                Button button = CreateShowtimeButton(showtime);

                flpShowtimes.Controls.Add(button);
            }
        }

        private Button CreateShowtimeButton(ShowtimeModel showtime)
        {
            bool isPast = showtime.StartTime <= DateTime.Now;

            Button button = new Button();

            button.FlatStyle = FlatStyle.Flat;
            button.FlatAppearance.BorderSize = isPast ? 1 : 0;
            button.FlatAppearance.BorderColor = Color.FromArgb(71, 85, 105);

            button.Font = new Font(
                "Segoe UI", 9.5F, FontStyle.Bold
            );

            button.Size = new Size(210, 92);
            button.Margin = new Padding(8);

            if (isPast)
            {
                button.Enabled = false;
                button.BackColor = Color.FromArgb(51, 65, 85);
                button.ForeColor = Color.FromArgb(148, 163, 184);
                button.Cursor = Cursors.Default;
                button.Text =
                    showtime.StartTime.ToString("HH:mm") + " (Đã qua giờ)" +
                    Environment.NewLine +
                    showtime.RoomName +
                    Environment.NewLine +
                    showtime.TicketPrice.ToString("N0") + " đ";
            }
            else
            {
                button.Enabled = true;
                button.BackColor = Color.FromArgb(37, 99, 235);
                button.ForeColor = Color.White;
                button.Cursor = Cursors.Hand;
                button.Text =
                    showtime.StartTime.ToString("HH:mm") +
                    Environment.NewLine +
                    showtime.RoomName +
                    Environment.NewLine +
                    showtime.TicketPrice.ToString("N0") + " đ";
            }

            button.Tag = showtime;

            button.Click += btnShowtime_Click;

            return button;
        }

        private void dtpShowDate_ValueChanged(object sender, EventArgs e)
        {
            DisplayShowtimesByDate();
        }

        private void btnShowtime_Click(object sender, EventArgs e)
        {
            Button button = sender as Button;

            if (button == null)
                return;

            ShowtimeModel selectedShowtime =
                button.Tag as ShowtimeModel;

            if (selectedShowtime == null)
                return;

            if (selectedShowtime.StartTime <= DateTime.Now)
            {
                MessageBox.Show(
                    "Suất chiếu này đã qua giờ khởi chiếu. Vui lòng chọn suất chiếu khác.",
                    "Suất chiếu đã qua giờ",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                DisplayShowtimesByDate();
                return;
            }

            FrmSeatBooking seatForm =
                new FrmSeatBooking(selectedShowtime);

            Hide();

            seatForm.FormClosed += (s, args) =>
            {
                if (!IsDisposed)
                {
                    DisplayShowtimesByDate();
                    Show();
                }
            };

            seatForm.Show();
        }

        private void btnBack_Click(object sender, EventArgs e)
        {
            Close();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            if (picMovie != null && picMovie.Image != null)
            {
                Image img = picMovie.Image;
                picMovie.Image = null;
                img.Dispose();
            }
            base.OnFormClosed(e);
        }
    }
}