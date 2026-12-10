using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Drawing;
using System.Globalization;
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
        private List<MovieModel> _allMovies = new List<MovieModel>();
        private TextBox _txtSearch;
        private ComboBox _cboGenre;
        private ComboBox _cboAgeRating;
        private Label _lblFilterCount;
        private Button _btnTabNowShowing;
        private Button _btnTabComingSoon;
        private bool _showComingSoonTab;
        private bool _suppressFilterEvents;

        public FrmMovieList()
        {
            InitializeComponent();

            StatusBarHelper.Attach(this, tsslServer, tsslEndpoint);

            InitializeFilterBar();

            flpMovielist.AutoScroll = true;
            flpMovielist.WrapContents = true;

            Load += FrmMovieList_Load;
            btnLogout.Click += btnLogout_Click;
            btnHistory.Click += btnHistory_Click;
            btnAI.Click += btnAI_Click;
        }

        private void InitializeFilterBar()
        {
            // Thanh Tab chuyển giữa Phim Đang Chiếu và Phim Sắp Chiếu (giống CGV/Lotte)
            Panel pnlTabs = new Panel
            {
                BackColor = Color.Transparent,
                Location = new Point(32, 62),
                Size = new Size(1120, 40)
            };

            _btnTabNowShowing = new Button
            {
                Text = "PHIM ĐANG CHIẾU",
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 10F, FontStyle.Bold),
                Cursor = Cursors.Hand,
                Location = new Point(0, 2),
                Size = new Size(220, 36)
            };
            _btnTabNowShowing.FlatAppearance.BorderSize = 0;
            _btnTabNowShowing.Click += (s, e) => SwitchMovieTab(false);

            _btnTabComingSoon = new Button
            {
                Text = "PHIM SẮP CHIẾU",
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 10F, FontStyle.Bold),
                Cursor = Cursors.Hand,
                Location = new Point(232, 2),
                Size = new Size(220, 36)
            };
            _btnTabComingSoon.FlatAppearance.BorderSize = 1;
            _btnTabComingSoon.FlatAppearance.BorderColor = Color.FromArgb(71, 85, 105);
            _btnTabComingSoon.Click += (s, e) => SwitchMovieTab(true);

            pnlTabs.Controls.Add(_btnTabNowShowing);
            pnlTabs.Controls.Add(_btnTabComingSoon);
            Controls.Add(pnlTabs);
            pnlTabs.BringToFront();

            // Dịch flpMovielist xuống dưới thanh Tab + thanh tìm kiếm & lọc phim (không sửa Designer)
            flpMovielist.Location = new Point(32, 166);
            flpMovielist.Size = new Size(1120, 416);

            Panel pnlFilter = new Panel
            {
                BackColor = Color.FromArgb(24, 36, 56),
                Location = new Point(32, 108),
                Size = new Size(1120, 50)
            };

            Label lblSearch = new Label
            {
                Text = "Tìm phim:",
                ForeColor = Color.FromArgb(203, 213, 225),
                Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
                Location = new Point(14, 15),
                AutoSize = true
            };

            _txtSearch = new TextBox
            {
                BackColor = Color.FromArgb(16, 24, 39),
                ForeColor = Color.White,
                BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("Segoe UI", 9.75F, FontStyle.Regular),
                Location = new Point(88, 12),
                Size = new Size(300, 26)
            };
            _txtSearch.TextChanged += (s, e) => ApplyMovieFilter();

            Label lblGenre = new Label
            {
                Text = "Thể loại:",
                ForeColor = Color.FromArgb(203, 213, 225),
                Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
                Location = new Point(406, 15),
                AutoSize = true
            };

            _cboGenre = new ComboBox
            {
                BackColor = Color.FromArgb(16, 24, 39),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                DropDownStyle = ComboBoxStyle.DropDownList,
                Font = new Font("Segoe UI", 9.5F, FontStyle.Regular),
                Location = new Point(474, 12),
                Size = new Size(195, 26)
            };
            _cboGenre.Items.Add("Tất cả thể loại");
            _cboGenre.SelectedIndex = 0;
            _cboGenre.SelectedIndexChanged += (s, e) => ApplyMovieFilter();

            Label lblAge = new Label
            {
                Text = "Độ tuổi:",
                ForeColor = Color.FromArgb(203, 213, 225),
                Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
                Location = new Point(684, 15),
                AutoSize = true
            };

            _cboAgeRating = new ComboBox
            {
                BackColor = Color.FromArgb(16, 24, 39),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                DropDownStyle = ComboBoxStyle.DropDownList,
                Font = new Font("Segoe UI", 9.5F, FontStyle.Regular),
                Location = new Point(748, 12),
                Size = new Size(102, 26)
            };
            _cboAgeRating.Items.AddRange(new object[] { "Tất cả", "P", "K", "T13", "T16", "T18" });
            _cboAgeRating.SelectedIndex = 0;
            _cboAgeRating.SelectedIndexChanged += (s, e) => ApplyMovieFilter();

            Button btnReset = new Button
            {
                Text = "Đặt lại",
                BackColor = Color.FromArgb(37, 99, 235),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 9F, FontStyle.Bold),
                Cursor = Cursors.Hand,
                Location = new Point(864, 11),
                Size = new Size(78, 28)
            };
            btnReset.FlatAppearance.BorderSize = 0;
            btnReset.Click += (s, e) =>
            {
                _suppressFilterEvents = true;
                _txtSearch.Clear();
                if (_cboGenre.Items.Count > 0) _cboGenre.SelectedIndex = 0;
                if (_cboAgeRating.Items.Count > 0) _cboAgeRating.SelectedIndex = 0;
                _suppressFilterEvents = false;
                ApplyMovieFilter();
            };

            _lblFilterCount = new Label
            {
                Text = "",
                ForeColor = Color.FromArgb(148, 163, 184),
                Font = new Font("Segoe UI", 9.25F, FontStyle.Regular),
                Location = new Point(952, 15),
                Size = new Size(156, 22),
                TextAlign = ContentAlignment.MiddleRight
            };

            pnlFilter.Controls.Add(lblSearch);
            pnlFilter.Controls.Add(_txtSearch);
            pnlFilter.Controls.Add(lblGenre);
            pnlFilter.Controls.Add(_cboGenre);
            pnlFilter.Controls.Add(lblAge);
            pnlFilter.Controls.Add(_cboAgeRating);
            pnlFilter.Controls.Add(btnReset);
            pnlFilter.Controls.Add(_lblFilterCount);

            Controls.Add(pnlFilter);
            pnlFilter.BringToFront();
            UpdateTabVisuals();
        }

        private void SwitchMovieTab(bool comingSoon)
        {
            if (_showComingSoonTab == comingSoon)
                return;

            _showComingSoonTab = comingSoon;
            UpdateTabVisuals();
            ApplyMovieFilter();
        }

        private void UpdateTabVisuals()
        {
            int nowCount = _allMovies != null ? _allMovies.Count(m => !PosterHelper.IsComingSoonMovie(m)) : 0;
            int soonCount = _allMovies != null ? _allMovies.Count(m => PosterHelper.IsComingSoonMovie(m)) : 0;

            if (lblTitle != null && !lblTitle.IsDisposed)
            {
                lblTitle.Text = _showComingSoonTab ? "Phim sắp chiếu" : "Phim đang chiếu";
            }

            if (_btnTabNowShowing != null)
            {
                _btnTabNowShowing.Text = nowCount > 0
                    ? string.Format("PHIM ĐANG CHIẾU ({0})", nowCount)
                    : "PHIM ĐANG CHIẾU";
                _btnTabNowShowing.BackColor = !_showComingSoonTab
                    ? Color.FromArgb(37, 99, 235)
                    : Color.FromArgb(24, 36, 56);
                _btnTabNowShowing.ForeColor = !_showComingSoonTab
                    ? Color.White
                    : Color.FromArgb(148, 163, 184);
                _btnTabNowShowing.FlatAppearance.BorderSize = !_showComingSoonTab ? 0 : 1;
            }

            if (_btnTabComingSoon != null)
            {
                _btnTabComingSoon.Text = soonCount > 0
                    ? string.Format("PHIM SẮP CHIẾU ({0})", soonCount)
                    : "PHIM SẮP CHIẾU";
                _btnTabComingSoon.BackColor = _showComingSoonTab
                    ? Color.FromArgb(217, 119, 6)
                    : Color.FromArgb(24, 36, 56);
                _btnTabComingSoon.ForeColor = _showComingSoonTab
                    ? Color.White
                    : Color.FromArgb(148, 163, 184);
                _btnTabComingSoon.FlatAppearance.BorderSize = _showComingSoonTab ? 0 : 1;
            }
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
                _allMovies = movies != null ? movies.Where(m => m != null).ToList() : new List<MovieModel>();

                PopulateGenreFilterOptions(_allMovies);
                ApplyMovieFilter();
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

        private void PopulateGenreFilterOptions(List<MovieModel> movies)
        {
            _suppressFilterEvents = true;
            string prevSelected = _cboGenre.SelectedItem != null ? _cboGenre.SelectedItem.ToString() : "Tất cả thể loại";
            _cboGenre.Items.Clear();
            _cboGenre.Items.Add("Tất cả thể loại");

            HashSet<string> uniqueGenres = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (MovieModel movie in movies)
            {
                if (string.IsNullOrWhiteSpace(movie.Genre)) continue;
                string[] parts = movie.Genre.Split(new[] { '/', ',' }, StringSplitOptions.RemoveEmptyEntries);
                foreach (string rawPart in parts)
                {
                    string clean = rawPart.Trim();
                    if (!string.IsNullOrEmpty(clean))
                        uniqueGenres.Add(clean);
                }
            }

            foreach (string g in uniqueGenres.OrderBy(x => x))
            {
                _cboGenre.Items.Add(g);
            }

            int idx = _cboGenre.Items.IndexOf(prevSelected);
            _cboGenre.SelectedIndex = idx >= 0 ? idx : 0;
            _suppressFilterEvents = false;
        }

        private void ApplyMovieFilter()
        {
            if (_suppressFilterEvents) return;

            ClearMovieCards();

            if (_allMovies == null || _allMovies.Count == 0)
            {
                if (_lblFilterCount != null) _lblFilterCount.Text = "0 phim";
                Label lblEmpty = new Label
                {
                    Text = "Hiện chưa có phim nào.",
                    ForeColor = Color.White,
                    AutoSize = true,
                    Margin = new Padding(10)
                };
                flpMovielist.Controls.Add(lblEmpty);
                return;
            }

            UpdateTabVisuals();

            string keywordNorm = NormalizeVietnameseSearch(_txtSearch != null ? _txtSearch.Text : string.Empty);
            string selectedGenre = _cboGenre != null && _cboGenre.SelectedIndex > 0 ? _cboGenre.SelectedItem.ToString() : null;
            string selectedAge = _cboAgeRating != null && _cboAgeRating.SelectedIndex > 0 ? _cboAgeRating.SelectedItem.ToString() : null;

            List<MovieModel> tabMovies = _allMovies
                .Where(m => PosterHelper.IsComingSoonMovie(m) == _showComingSoonTab)
                .ToList();

            List<MovieModel> filtered = tabMovies.Where(m =>
            {
                if (!string.IsNullOrEmpty(keywordNorm))
                {
                    string combined = NormalizeVietnameseSearch(
                        (m.Title ?? string.Empty) + " " +
                        (m.Director ?? string.Empty) + " " +
                        (m.Cast ?? string.Empty) + " " +
                        (m.Genre ?? string.Empty));
                    if (!combined.Contains(keywordNorm))
                        return false;
                }

                if (!string.IsNullOrEmpty(selectedGenre))
                {
                    if (string.IsNullOrWhiteSpace(m.Genre) ||
                        m.Genre.IndexOf(selectedGenre, StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        return false;
                    }
                }

                if (!string.IsNullOrEmpty(selectedAge))
                {
                    string movieAge = PosterHelper.GetAgeRatingCode(m);
                    if (!string.Equals(movieAge, selectedAge, StringComparison.OrdinalIgnoreCase))
                        return false;
                }

                return true;
            }).ToList();

            if (_lblFilterCount != null)
            {
                _lblFilterCount.Text = string.Format("Hiển thị {0}/{1} phim", filtered.Count, tabMovies.Count);
            }

            if (filtered.Count == 0)
            {
                Label lblNoMatch = new Label
                {
                    Text = "Không tìm thấy phim phù hợp với bộ lọc hiện tại. Hãy thử từ khóa khác hoặc bấm 'Đặt lại'.",
                    ForeColor = Color.FromArgb(203, 213, 225),
                    Font = new Font("Segoe UI", 11F, FontStyle.Regular),
                    AutoSize = true,
                    Margin = new Padding(12)
                };
                flpMovielist.Controls.Add(lblNoMatch);
                return;
            }

            flpMovielist.SuspendLayout();
            foreach (MovieModel movie in filtered)
            {
                Panel movieCard = CreateMovieCard(movie);
                flpMovielist.Controls.Add(movieCard);
            }
            flpMovielist.ResumeLayout();
        }

        private static string NormalizeVietnameseSearch(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return string.Empty;
            string formD = text.Trim().Normalize(NormalizationForm.FormD);
            StringBuilder sb = new StringBuilder(formD.Length);
            for (int i = 0; i < formD.Length; i++)
            {
                char ch = formD[i];
                if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark)
                    continue;
                if (ch == 'đ' || ch == 'Đ')
                    sb.Append('d');
                else
                    sb.Append(char.ToLowerInvariant(ch));
            }
            return sb.ToString();
        }

        private void ClearMovieCards()
        {
            while (flpMovielist.Controls.Count > 0)
            {
                Control ctrl = flpMovielist.Controls[0];
                flpMovielist.Controls.RemoveAt(0);
                try { ctrl.Dispose(); } catch { }
            }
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
            card.Size = new Size(340, 392);
            card.Margin = new Padding(8);
            card.Cursor = Cursors.Hand;
            card.Tag = movie;

            Image posterImage = PosterHelper.LoadPosterImage(movie, 290, 220);
            _loadedCardImages.Add(posterImage);

            PictureBox picture = new PictureBox();
            picture.BackColor = Color.FromArgb(16, 24, 39);
            picture.Location = new Point(25, 14);
            picture.Size = new Size(290, 220);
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
            lblBadge.Location = new Point(33, 22);
            lblBadge.Size = new Size(44, 22);
            lblBadge.Cursor = Cursors.Hand;
            lblBadge.Tag = movie;
            lblBadge.Click += MovieCard_OpenDetailClick;

            Label lblName = new Label();
            lblName.Text = movie.Title;
            lblName.Font = new Font("Segoe UI", 12F, FontStyle.Bold);
            lblName.ForeColor = Color.White;
            lblName.Location = new Point(25, 242);
            lblName.Size = new Size(290, 28);
            lblName.AutoEllipsis = true;
            lblName.Cursor = Cursors.Hand;
            lblName.Tag = movie;
            lblName.Click += MovieCard_OpenDetailClick;

            Label lblDuration = new Label();
            lblDuration.Text = "Thời lượng: " + movie.DurationMinutes + " phút  |  " + ratingCode;
            lblDuration.ForeColor = Color.FromArgb(156, 163, 175);
            lblDuration.Location = new Point(25, 274);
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
            lblGenre.Location = new Point(25, 298);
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
            btnDetail.Location = new Point(25, 334);
            btnDetail.Size = new Size(138, 40);
            btnDetail.Tag = movie;
            btnDetail.Click += MovieCard_OpenDetailClick;

            bool isComingSoon = PosterHelper.IsComingSoonMovie(movie);

            Button btnBook = new Button();
            btnBook.FlatStyle = FlatStyle.Flat;
            btnBook.Font = new Font("Segoe UI", 9.5F, FontStyle.Bold);
            btnBook.Location = new Point(173, 334);
            btnBook.Size = new Size(142, 40);
            btnBook.Tag = movie;

            if (isComingSoon)
            {
                btnBook.Text = "Sắp chiếu";
                btnBook.Enabled = false;
                btnBook.BackColor = Color.FromArgb(51, 65, 85);
                btnBook.ForeColor = Color.FromArgb(251, 191, 36);
                btnBook.FlatAppearance.BorderSize = 1;
                btnBook.FlatAppearance.BorderColor = Color.FromArgb(71, 85, 105);
                btnBook.Cursor = Cursors.Default;
            }
            else
            {
                btnBook.Text = "Mua vé";
                btnBook.Enabled = true;
                btnBook.BackColor = Color.FromArgb(220, 38, 38);
                btnBook.ForeColor = Color.White;
                btnBook.FlatAppearance.BorderSize = 0;
                btnBook.Cursor = Cursors.Hand;
                btnBook.Click += btnBookTicket_Click;
            }

            card.Click += MovieCard_OpenDetailClick;

            card.Controls.Add(lblBadge);
            Label lblSoon = null;
            if (isComingSoon)
            {
                lblSoon = new Label();
                lblSoon.Text = "SẮP CHIẾU";
                lblSoon.BackColor = Color.FromArgb(217, 119, 6);
                lblSoon.ForeColor = Color.White;
                lblSoon.Font = new Font("Segoe UI", 8F, FontStyle.Bold);
                lblSoon.TextAlign = ContentAlignment.MiddleCenter;
                lblSoon.Location = new Point(216, 24);
                lblSoon.Size = new Size(90, 22);
                lblSoon.Cursor = Cursors.Hand;
                lblSoon.Tag = movie;
                lblSoon.Click += MovieCard_OpenDetailClick;
                card.Controls.Add(lblSoon);
            }
            card.Controls.Add(picture);
            card.Controls.Add(lblName);
            card.Controls.Add(lblDuration);
            card.Controls.Add(lblGenre);
            card.Controls.Add(btnDetail);
            card.Controls.Add(btnBook);
            lblBadge.BringToFront();
            if (lblSoon != null)
                lblSoon.BringToFront();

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