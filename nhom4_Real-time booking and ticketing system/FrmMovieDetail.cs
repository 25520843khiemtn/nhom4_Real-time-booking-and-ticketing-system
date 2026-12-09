using System;
using System.Drawing;
using System.Windows.Forms;
using TicketBooking.Shared;

namespace nhom4_Real_time_booking_and_ticketing_system
{
    public class FrmMovieDetail : Form
    {
        private readonly MovieModel _movie;
        private readonly PictureBox _picPoster;
        private readonly StatusStrip _stsMain;
        private readonly ToolStripStatusLabel _tsslServer;
        private readonly ToolStripStatusLabel _tsslEndpoint;

        public FrmMovieDetail(MovieModel movie)
        {
            if (movie == null)
                throw new ArgumentNullException("movie");

            _movie = movie;

            Text = "Nội dung phim - " + movie.Title;
            ClientSize = new Size(1020, 680);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(16, 24, 39);
            ForeColor = Color.FromArgb(243, 244, 246);
            Font = new Font("Segoe UI", 10F, FontStyle.Regular);

            // Thanh trạng thái phía dưới đồng bộ với toàn ứng dụng
            _stsMain = new StatusStrip
            {
                BackColor = Color.FromArgb(24, 36, 56),
                SizingGrip = false
            };
            _tsslServer = new ToolStripStatusLabel
            {
                ForeColor = Color.FromArgb(209, 213, 219),
                Text = "Chưa kết nối"
            };
            _tsslEndpoint = new ToolStripStatusLabel
            {
                ForeColor = Color.FromArgb(156, 163, 175),
                Spring = true,
                TextAlign = ContentAlignment.MiddleRight,
                Text = "127.0.0.1:9000"
            };
            _stsMain.Items.AddRange(new ToolStripItem[] { _tsslServer, _tsslEndpoint });

            // Vùng cuộn chính
            Panel pnlScroll = new Panel
            {
                Dock = DockStyle.Fill,
                AutoScroll = true,
                BackColor = Color.FromArgb(16, 24, 39),
                Padding = new Padding(32, 20, 32, 24)
            };

            // Header: "Nội Dung Phim" + nút Quay lại + gạch ngang phân cách
            Panel pnlHeader = new Panel
            {
                Location = new Point(32, 18),
                Size = new Size(940, 52),
                BackColor = Color.Transparent
            };

            Label lblSectionTitle = new Label
            {
                Text = "Nội Dung Phim",
                Font = new Font("Segoe UI", 20F, FontStyle.Bold),
                ForeColor = Color.White,
                Location = new Point(0, 4),
                Size = new Size(420, 40)
            };

            Button btnBackTop = new Button
            {
                Text = "← Quay lại danh sách",
                BackColor = Color.FromArgb(30, 41, 59),
                ForeColor = Color.FromArgb(226, 232, 240),
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
                Cursor = Cursors.Hand,
                Location = new Point(760, 8),
                Size = new Size(180, 36)
            };
            btnBackTop.FlatAppearance.BorderColor = Color.FromArgb(71, 85, 105);
            btnBackTop.FlatAppearance.BorderSize = 1;
            btnBackTop.Click += (s, e) => Close();

            Panel divider = new Panel
            {
                BackColor = Color.FromArgb(51, 65, 85),
                Location = new Point(0, 50),
                Size = new Size(940, 2)
            };

            pnlHeader.Controls.Add(lblSectionTitle);
            pnlHeader.Controls.Add(btnBackTop);
            pnlHeader.Controls.Add(divider);

            // Thẻ nội dung chính (Poster trái + Thông tin phim phải)
            Panel pnlHero = new Panel
            {
                BackColor = Color.FromArgb(24, 36, 56),
                Location = new Point(32, 84),
                Size = new Size(940, 396)
            };

            _picPoster = new PictureBox
            {
                BackColor = Color.FromArgb(15, 23, 42),
                Location = new Point(22, 22),
                Size = new Size(228, 326),
                SizeMode = PictureBoxSizeMode.Zoom,
                Image = PosterHelper.LoadPosterImage(_movie, 228, 326)
            };

            string ratingCode = PosterHelper.GetAgeRatingCode(_movie);
            Color ratingColor = PosterHelper.GetAgeRatingColor(ratingCode);

            Label lblBadgeAge = new Label
            {
                Text = ratingCode,
                BackColor = ratingColor,
                ForeColor = Color.White,
                Font = new Font("Segoe UI", 10F, FontStyle.Bold),
                TextAlign = ContentAlignment.MiddleCenter,
                Location = new Point(22, 356),
                Size = new Size(64, 28)
            };

            Label lblBadgeFormat = new Label
            {
                Text = "2D / IMAX",
                BackColor = Color.FromArgb(15, 23, 42),
                ForeColor = Color.FromArgb(251, 146, 60),
                BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("Segoe UI", 9F, FontStyle.Bold),
                TextAlign = ContentAlignment.MiddleCenter,
                Location = new Point(94, 356),
                Size = new Size(92, 28)
            };

            Label lblMovieTitle = new Label
            {
                Text = _movie.Title.ToUpperInvariant(),
                Font = new Font("Segoe UI", 17F, FontStyle.Bold),
                ForeColor = Color.White,
                Location = new Point(274, 20),
                MaximumSize = new Size(644, 68),
                AutoSize = true
            };

            // Bảng thông tin chi tiết căn hàng sạch đẹp (giống bố cục CGV)
            TableLayoutPanel tblInfo = new TableLayoutPanel
            {
                Location = new Point(274, 88),
                Size = new Size(644, 236),
                ColumnCount = 2,
                RowCount = 7,
                BackColor = Color.Transparent,
                AutoScroll = false
            };
            tblInfo.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 114F));
            tblInfo.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

            AddInfoRow(tblInfo, 0, "Đạo diễn:", SafeText(_movie.Director, "Đang cập nhật"), false);
            AddInfoRow(tblInfo, 1, "Diễn viên:", SafeText(_movie.Cast, "Đang cập nhật"), false);
            AddInfoRow(tblInfo, 2, "Thể loại:", SafeText(_movie.Genre, "Đang cập nhật"), false);
            AddInfoRow(tblInfo, 3, "Khởi chiếu:", SafeText(_movie.ReleaseDate, "Đang chiếu"), false);
            AddInfoRow(tblInfo, 4, "Thời lượng:", _movie.DurationMinutes + " phút", false);
            AddInfoRow(tblInfo, 5, "Ngôn ngữ:", SafeText(_movie.Language, "Tiếng Việt"), false);
            AddInfoRow(tblInfo, 6, "Rated:", PosterHelper.GetAgeRatingDescription(_movie), true);

            // Nút MUA VÉ màu đỏ nổi bật giống mẫu CGV
            Button btnBuyTicket = new Button
            {
                Text = "MUA VÉ",
                BackColor = Color.FromArgb(220, 38, 38),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 11.5F, FontStyle.Bold),
                Cursor = Cursors.Hand,
                Location = new Point(274, 336),
                Size = new Size(190, 44)
            };
            btnBuyTicket.FlatAppearance.BorderSize = 0;
            btnBuyTicket.Click += BtnBuyTicket_Click;

            Label lblHint = new Label
            {
                Text = "Chọn ngày và suất chiếu để giữ ghế thời gian thực",
                ForeColor = Color.FromArgb(148, 163, 184),
                Font = new Font("Segoe UI", 9.5F, FontStyle.Italic),
                Location = new Point(478, 348),
                AutoSize = true
            };

            pnlHero.Controls.Add(_picPoster);
            pnlHero.Controls.Add(lblBadgeAge);
            pnlHero.Controls.Add(lblBadgeFormat);
            pnlHero.Controls.Add(lblMovieTitle);
            pnlHero.Controls.Add(tblInfo);
            pnlHero.Controls.Add(btnBuyTicket);
            pnlHero.Controls.Add(lblHint);

            // Điều chỉnh vị trí tblInfo nếu tiêu đề phim dài 2 dòng
            int titleBottom = lblMovieTitle.Bottom + 8;
            if (titleBottom > 92)
            {
                tblInfo.Location = new Point(274, titleBottom);
                int desiredHeroHeight = Math.Max(396, tblInfo.Bottom + 64);
                pnlHero.Size = new Size(940, desiredHeroHeight);
                btnBuyTicket.Location = new Point(274, pnlHero.Height - 58);
                lblHint.Location = new Point(478, pnlHero.Height - 46);
            }

            // Khối Nội dung tóm tắt phía dưới (ribbon đỏ "Chi tiết" + đoạn tóm tắt)
            Panel pnlSynopsis = new Panel
            {
                BackColor = Color.FromArgb(24, 36, 56),
                Location = new Point(32, pnlHero.Bottom + 16),
                Size = new Size(940, 152)
            };

            Label lblRibbon = new Label
            {
                Text = "Chi tiết nội dung phim",
                BackColor = Color.FromArgb(220, 38, 38),
                ForeColor = Color.White,
                Font = new Font("Segoe UI", 10.5F, FontStyle.Bold),
                TextAlign = ContentAlignment.MiddleCenter,
                Location = new Point(360, 14),
                Size = new Size(220, 32)
            };

            Label lblDescription = new Label
            {
                Text = SafeText(_movie.Description, "Nội dung tóm tắt của bộ phim đang được cập nhật."),
                ForeColor = Color.FromArgb(226, 232, 240),
                Font = new Font("Segoe UI", 10.5F, FontStyle.Regular),
                Location = new Point(24, 58),
                MaximumSize = new Size(892, 0),
                AutoSize = true
            };

            pnlSynopsis.Controls.Add(lblRibbon);
            pnlSynopsis.Controls.Add(lblDescription);
            pnlSynopsis.Height = Math.Max(148, lblDescription.Bottom + 24);

            // Khoảng đệm dưới để thanh cuộn thoải mái
            Panel bottomSpacer = new Panel
            {
                Location = new Point(32, pnlSynopsis.Bottom + 8),
                Size = new Size(940, 16),
                BackColor = Color.Transparent
            };

            pnlScroll.Controls.Add(pnlHeader);
            pnlScroll.Controls.Add(pnlHero);
            pnlScroll.Controls.Add(pnlSynopsis);
            pnlScroll.Controls.Add(bottomSpacer);

            Controls.Add(pnlScroll);
            Controls.Add(_stsMain);

            AcceptButton = btnBuyTicket;
            CancelButton = btnBackTop;

            StatusBarHelper.Attach(this, _tsslServer, _tsslEndpoint);
        }

        private static string SafeText(string value, string fallback)
        {
            return string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
        }

        private static void AddInfoRow(TableLayoutPanel table, int rowIndex, string labelText, string valueText, bool highlight)
        {
            table.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            Label lblKey = new Label
            {
                Text = labelText,
                Font = new Font("Segoe UI", 10F, FontStyle.Bold),
                ForeColor = Color.FromArgb(203, 213, 225),
                AutoSize = true,
                Margin = new Padding(0, 3, 6, 4)
            };

            Label lblVal = new Label
            {
                Text = valueText,
                Font = highlight
                    ? new Font("Segoe UI", 10F, FontStyle.Bold)
                    : new Font("Segoe UI", 10F, FontStyle.Regular),
                ForeColor = highlight
                    ? Color.FromArgb(251, 191, 36)
                    : Color.FromArgb(248, 250, 252),
                AutoSize = true,
                MaximumSize = new Size(520, 0),
                Margin = new Padding(0, 3, 0, 4)
            };

            table.Controls.Add(lblKey, 0, rowIndex);
            table.Controls.Add(lblVal, 1, rowIndex);
        }

        private void BtnBuyTicket_Click(object sender, EventArgs e)
        {
            FrmShowtime showtimeForm = new FrmShowtime(_movie);
            Hide();

            showtimeForm.FormClosed += (s, args) =>
            {
                if (!IsDisposed)
                    Show();
            };

            showtimeForm.Show();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            if (_picPoster != null && _picPoster.Image != null)
            {
                Image img = _picPoster.Image;
                _picPoster.Image = null;
                img.Dispose();
            }
            base.OnFormClosed(e);
        }
    }
}
