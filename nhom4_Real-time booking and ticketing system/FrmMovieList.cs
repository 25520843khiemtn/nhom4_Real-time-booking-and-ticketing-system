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
    public partial class FrmMovieList : Form
    {
        private readonly List<Image> _loadedCardImages = new List<Image>();

        public FrmMovieList()
        {
            InitializeComponent();

            StatusBarHelper.Attach(this, tsslServer, tsslEndpoint);

            flpMovielist.AutoScroll = true;
            flpMovielist.WrapContents = true;

            Load += FrmMovieList_Load;
            btnLogout.Click += btnLogout_Click;
            btnHistory.Click += btnHistory_Click;
            btnAI.Click += btnAI_Click;
        }

        private async void FrmMovieList_Load(object sender, EventArgs e)
        {
            lblWelcome.Text = "Xin chào, " + (AppSession.Username ?? AppSession.UserId);
            await LoadMoviesAsync();
        }

        private async Task LoadMoviesAsync()
        {
            try
            {
                if (AppSession.Connection == null || !AppSession.Connection.IsConnected)
                {
                    MessageBox.Show(
                        "Kết nối Server không còn hoạt động.",
                        "Thông báo",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning
                    );

                    return;
                }

                ClearMovieCards();

                Label lblLoading = new Label();
                lblLoading.Text = "Đang tải danh sách phim...";
                lblLoading.ForeColor = Color.White;
                lblLoading.AutoSize = true;
                lblLoading.Margin = new Padding(10);

                flpMovielist.Controls.Add(lblLoading);

                ProtocolMessage request = new ProtocolMessage
                {
                    MessageType = MessageTypes.GET_MOVIES
                };

                ProtocolMessage response = await AppSession.Connection.SendRequestAsync(request);

                if (response.Status != ResponseStatus.SUCCESS)
                {
                    string errorMessage = "Không thể lấy danh sách phim.";

                    if (response.Data != null)
                    {
                        errorMessage = response.Data["Message"]?.ToString() ?? errorMessage;
                    }

                    throw new Exception(errorMessage);
                }

                List<MovieModel> movies = response.GetData<List<MovieModel>>();

                ClearMovieCards();

                if (movies == null || movies.Count == 0)
                {
                    Label lblEmpty = new Label();
                    lblEmpty.Text = "Hiện chưa có phim nào.";
                    lblEmpty.ForeColor = Color.White;
                    lblEmpty.AutoSize = true;
                    lblEmpty.Margin = new Padding(10);

                    flpMovielist.Controls.Add(lblEmpty);
                    return;
                }

                foreach (MovieModel movie in movies)
                {
                    if (movie != null)
                    {
                        Panel movieCard = CreateMovieCard(movie);
                        flpMovielist.Controls.Add(movieCard);
                    }
                }
            }
            catch (Exception ex)
            {
                ClearMovieCards();

                Label lblError = new Label();
                lblError.Text = "Không thể tải danh sách phim.";
                lblError.ForeColor = Color.FromArgb(252, 165, 165);
                lblError.AutoSize = true;
                lblError.Margin = new Padding(10);

                flpMovielist.Controls.Add(lblError);

                MessageBox.Show(
                    ex.Message,
                    "Lỗi tải danh sách phim",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error
                );
            }
        }

        private void ClearMovieCards()
        {
            flpMovielist.Controls.Clear();
            foreach (Image img in _loadedCardImages)
            {
                try { img.Dispose(); } catch { }
            }
            _loadedCardImages.Clear();
        }

        private Panel CreateMovieCard(MovieModel movie)
        {
            Panel card = new Panel();

            card.BackColor = Color.FromArgb(24, 36, 56);
            card.Size = new Size(340, 446);
            card.Margin = new Padding(8);
            card.Cursor = Cursors.Hand;
            card.Tag = movie;

            Image posterImage = PosterHelper.LoadPosterImage(movie, 290, 270);
            _loadedCardImages.Add(posterImage);

            PictureBox picture = new PictureBox();
            picture.BackColor = Color.FromArgb(16, 24, 39);
            picture.Location = new Point(25, 16);
            picture.Size = new Size(290, 270);
            picture.SizeMode = PictureBoxSizeMode.Zoom;
            picture.Image = posterImage;
            picture.Cursor = Cursors.Hand;
            picture.Tag = movie;
            picture.Click += MovieCard_OpenDetailClick;

            string ratingCode = PosterHelper.GetAgeRatingCode(movie);
            Label lblBadge = new Label();
            lblBadge.Text = ratingCode;
            lblBadge.BackColor = PosterHelper.GetAgeRatingColor(ratingCode);
            lblBadge.ForeColor = Color.White;
            lblBadge.Font = new Font("Segoe UI", 8.5F, FontStyle.Bold);
            lblBadge.TextAlign = ContentAlignment.MiddleCenter;
            lblBadge.Location = new Point(33, 24);
            lblBadge.Size = new Size(44, 22);
            lblBadge.Cursor = Cursors.Hand;
            lblBadge.Tag = movie;
            lblBadge.Click += MovieCard_OpenDetailClick;

            Label lblName = new Label();
            lblName.Text = movie.Title;
            lblName.Font = new Font("Segoe UI", 12.5F, FontStyle.Bold);
            lblName.ForeColor = Color.White;
            lblName.Location = new Point(25, 294);
            lblName.Size = new Size(290, 30);
            lblName.AutoEllipsis = true;
            lblName.Cursor = Cursors.Hand;
            lblName.Tag = movie;
            lblName.Click += MovieCard_OpenDetailClick;

            Label lblDuration = new Label();
            lblDuration.Text = "Thời lượng: " + movie.DurationMinutes + " phút  |  " + ratingCode;
            lblDuration.ForeColor = Color.FromArgb(156, 163, 175);
            lblDuration.Location = new Point(25, 328);
            lblDuration.Size = new Size(290, 22);
            lblDuration.Cursor = Cursors.Hand;
            lblDuration.Tag = movie;
            lblDuration.Click += MovieCard_OpenDetailClick;

            Label lblGenre = new Label();
            lblGenre.Text = "Thể loại: " +
                (string.IsNullOrWhiteSpace(movie.Genre)
                    ? "Chưa cập nhật"
                    : movie.Genre);
            lblGenre.ForeColor = Color.FromArgb(156, 163, 175);
            lblGenre.Location = new Point(25, 352);
            lblGenre.Size = new Size(290, 22);
            lblGenre.AutoEllipsis = true;
            lblGenre.Cursor = Cursors.Hand;
            lblGenre.Tag = movie;
            lblGenre.Click += MovieCard_OpenDetailClick;

            Button btnDetail = new Button();
            btnDetail.Text = "Xem chi tiết";
            btnDetail.BackColor = Color.FromArgb(30, 41, 59);
            btnDetail.ForeColor = Color.FromArgb(226, 232, 240);
            btnDetail.FlatStyle = FlatStyle.Flat;
            btnDetail.FlatAppearance.BorderColor = Color.FromArgb(71, 85, 105);
            btnDetail.FlatAppearance.BorderSize = 1;
            btnDetail.Font = new Font("Segoe UI", 9.5F, FontStyle.Bold);
            btnDetail.Cursor = Cursors.Hand;
            btnDetail.Location = new Point(25, 386);
            btnDetail.Size = new Size(138, 42);
            btnDetail.Tag = movie;
            btnDetail.Click += MovieCard_OpenDetailClick;

            Button btnBook = new Button();
            btnBook.Text = "Mua vé";
            btnBook.BackColor = Color.FromArgb(220, 38, 38);
            btnBook.ForeColor = Color.White;
            btnBook.FlatStyle = FlatStyle.Flat;
            btnBook.FlatAppearance.BorderSize = 0;
            btnBook.Font = new Font("Segoe UI", 9.5F, FontStyle.Bold);
            btnBook.Cursor = Cursors.Hand;
            btnBook.Location = new Point(173, 386);
            btnBook.Size = new Size(142, 42);
            btnBook.Tag = movie;
            btnBook.Click += btnBookTicket_Click;

            card.Click += MovieCard_OpenDetailClick;

            card.Controls.Add(lblBadge);
            card.Controls.Add(picture);
            card.Controls.Add(lblName);
            card.Controls.Add(lblDuration);
            card.Controls.Add(lblGenre);
            card.Controls.Add(btnDetail);
            card.Controls.Add(btnBook);
            lblBadge.BringToFront();

            return card;
        }

        private void MovieCard_OpenDetailClick(object sender, EventArgs e)
        {
            Control control = sender as Control;
            MovieModel selectedMovie = control != null ? control.Tag as MovieModel : null;
            if (selectedMovie == null)
                return;

            FrmMovieDetail detailForm = new FrmMovieDetail(selectedMovie);
            Hide();

            detailForm.FormClosed += (s, args) =>
            {
                if (!IsDisposed)
                    Show();
            };

            detailForm.Show();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            ClearMovieCards();
            base.OnFormClosed(e);
        }

        private void btnBookTicket_Click(object sender, EventArgs e)
        {
            Button button = sender as Button;

            if (button == null)
                return;

            MovieModel selectedMovie = button.Tag as MovieModel;

            if (selectedMovie == null)
                return;

            FrmShowtime showtimeForm = new FrmShowtime(selectedMovie);

            Hide();

            showtimeForm.FormClosed += (s, args) =>
            {
                if (!IsDisposed)
                    Show();
            };

            showtimeForm.Show();
        }
        public bool LoggingOut { get; private set; }

        private void btnLogout_Click(object sender, EventArgs e)
        {
            DialogResult result = MessageBox.Show("Bạn có chắc chắn muốn đăng xuất?", "Xác nhận đăng xuất", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (result != DialogResult.Yes) 
                return;

            LoggingOut = true;
            Close();
        }
        private void btnHistory_Click(object sender, EventArgs e)
        {
            FrmHistory history = new FrmHistory();
            Hide();
            history.FormClosed += (s, args) => { if (!IsDisposed) Show(); };
            history.Show();
        }

        private void btnAI_Click(object sender, EventArgs e)
        {
            FrmAI aiForm = new FrmAI();
            Hide();
            aiForm.FormClosed += (s, args) => { if (!IsDisposed) Show(); };
            aiForm.Show();
        }
    }
}