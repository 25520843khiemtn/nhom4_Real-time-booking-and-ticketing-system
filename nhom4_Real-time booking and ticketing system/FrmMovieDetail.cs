using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using Newtonsoft.Json.Linq;
using nhom4_Real_time_booking_and_ticketing_system.Network;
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

        private readonly Label _lblHeroRating;
        private readonly Label _lblMovieWatchers;
        private readonly Panel _pnlReviewsSection;
        private readonly Panel _pnlBottomSpacer;
        private readonly FlowLayoutPanel _flpReviewsList;
        private readonly TextBox _txtReviewComment;
        private readonly Button _btnSubmitReview;
        private readonly Label _lblStarDesc;
        private readonly Label _lblReviewStatus;
        private readonly Button[] _starButtons = new Button[5];
        private int _selectedStars = 5;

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
                Size = new Size(250, 40)
            };

            _lblMovieWatchers = new Label
            {
                Text = "● Đang có 1 người xem phim này",
                Font = new Font("Segoe UI", 8.8F, FontStyle.Bold),
                ForeColor = Color.FromArgb(253, 224, 71),
                BackColor = Color.FromArgb(30, 41, 59),
                TextAlign = ContentAlignment.MiddleCenter,
                Location = new Point(448, 12),
                Size = new Size(298, 28)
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
            pnlHeader.Controls.Add(_lblMovieWatchers);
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
                Location = new Point(274, 16),
                MaximumSize = new Size(644, 62),
                AutoSize = true
            };

            _lblHeroRating = new Label
            {
                Text = "★ Đang tải đánh giá khán giả...",
                Font = new Font("Segoe UI", 9.8F, FontStyle.Bold),
                ForeColor = Color.FromArgb(251, 191, 36),
                Location = new Point(274, lblMovieTitle.Bottom + 4),
                AutoSize = true
            };

            // Bảng thông tin chi tiết căn hàng sạch đẹp (giống bố cục CGV)
            TableLayoutPanel tblInfo = new TableLayoutPanel
            {
                Location = new Point(274, _lblHeroRating.Bottom + 8),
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

            bool isComingSoon = PosterHelper.IsComingSoonMovie(_movie);

            // Nút MUA VÉ màu đỏ nổi bật giống mẫu CGV (hoặc khóa nếu phim Sắp chiếu)
            Button btnBuyTicket = new Button
            {
                Text = isComingSoon ? "SẮP KHỞI CHIẾU" : "MUA VÉ",
                Enabled = !isComingSoon,
                BackColor = isComingSoon ? Color.FromArgb(51, 65, 85) : Color.FromArgb(220, 38, 38),
                ForeColor = isComingSoon ? Color.FromArgb(251, 191, 36) : Color.White,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 11F, FontStyle.Bold),
                Cursor = isComingSoon ? Cursors.Default : Cursors.Hand,
                Location = new Point(274, 336),
                Size = new Size(190, 44)
            };
            btnBuyTicket.FlatAppearance.BorderSize = isComingSoon ? 1 : 0;
            btnBuyTicket.FlatAppearance.BorderColor = Color.FromArgb(71, 85, 105);
            if (!isComingSoon)
            {
                btnBuyTicket.Click += BtnBuyTicket_Click;
            }

            Button btnLiveChat = new Button
            {
                Text = "Thảo luận phim (Live)",
                BackColor = Color.FromArgb(2, 132, 199),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 10F, FontStyle.Bold),
                Cursor = Cursors.Hand,
                Location = new Point(478, 336),
                Size = new Size(192, 44)
            };
            btnLiveChat.FlatAppearance.BorderSize = 0;
            btnLiveChat.Click += (s, e) =>
            {
                using (FrmMovieChat chatForm = new FrmMovieChat(_movie))
                {
                    chatForm.ShowDialog(this);
                }
            };

            Label lblHint = new Label
            {
                Text = isComingSoon
                    ? "Phim chưa mở bán vé • Vẫn có thể xem chi tiết & thảo luận"
                    : "Giữ ghế thời gian thực • Chat cùng khán giả",
                ForeColor = isComingSoon ? Color.FromArgb(251, 191, 36) : Color.FromArgb(148, 163, 184),
                Font = new Font("Segoe UI", 9F, FontStyle.Italic),
                Location = new Point(682, 342),
                MaximumSize = new Size(242, 0),
                AutoSize = true
            };

            pnlHero.Controls.Add(_picPoster);
            pnlHero.Controls.Add(lblBadgeAge);
            pnlHero.Controls.Add(lblBadgeFormat);
            pnlHero.Controls.Add(lblMovieTitle);
            pnlHero.Controls.Add(_lblHeroRating);
            pnlHero.Controls.Add(tblInfo);
            pnlHero.Controls.Add(btnBuyTicket);
            pnlHero.Controls.Add(btnLiveChat);
            pnlHero.Controls.Add(lblHint);

            // Điều chỉnh vị trí tblInfo động theo chiều cao tiêu đề + điểm sao
            _lblHeroRating.Location = new Point(274, lblMovieTitle.Bottom + 4);
            tblInfo.Location = new Point(274, _lblHeroRating.Bottom + 8);
            int desiredHeroHeight = Math.Max(410, tblInfo.Bottom + 66);
            pnlHero.Size = new Size(940, desiredHeroHeight);
            btnBuyTicket.Location = new Point(274, pnlHero.Height - 56);
            btnLiveChat.Location = new Point(478, pnlHero.Height - 56);
            lblHint.Location = new Point(682, pnlHero.Height - 44);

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

            // Khối Đánh Giá & Bình Luận Khán Giả
            _pnlReviewsSection = new Panel
            {
                BackColor = Color.FromArgb(24, 36, 56),
                Location = new Point(32, pnlSynopsis.Bottom + 16),
                Size = new Size(940, 360)
            };

            Label lblReviewRibbon = new Label
            {
                Text = "Đánh Giá & Bình Luận Khán Giả",
                BackColor = Color.FromArgb(217, 119, 6),
                ForeColor = Color.White,
                Font = new Font("Segoe UI", 10.5F, FontStyle.Bold),
                TextAlign = ContentAlignment.MiddleCenter,
                Location = new Point(330, 14),
                Size = new Size(280, 32)
            };

            Panel pnlCompose = new Panel
            {
                BackColor = Color.FromArgb(15, 23, 42),
                Location = new Point(24, 58),
                Size = new Size(892, 134)
            };

            Label lblChooseStar = new Label
            {
                Text = "Chấm điểm của bạn:",
                Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
                ForeColor = Color.FromArgb(203, 213, 225),
                Location = new Point(14, 14),
                AutoSize = true
            };

            for (int i = 0; i < 5; i++)
            {
                int starValue = i + 1;
                Button starBtn = new Button
                {
                    Text = "★",
                    Location = new Point(160 + i * 36, 6),
                    Size = new Size(34, 34),
                    FlatStyle = FlatStyle.Flat,
                    BackColor = Color.Transparent,
                    ForeColor = Color.FromArgb(251, 191, 36),
                    Font = new Font("Segoe UI", 16F, FontStyle.Bold),
                    Cursor = Cursors.Hand
                };
                starBtn.FlatAppearance.BorderSize = 0;
                starBtn.FlatAppearance.MouseOverBackColor = Color.FromArgb(30, 41, 59);
                starBtn.Click += (s, e) => SelectStars(starValue);
                _starButtons[i] = starBtn;
                pnlCompose.Controls.Add(starBtn);
            }

            _lblStarDesc = new Label
            {
                Text = "5/5 — Xuất sắc!",
                Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
                ForeColor = Color.FromArgb(253, 224, 71),
                Location = new Point(352, 14),
                AutoSize = true
            };

            _lblReviewStatus = new Label
            {
                Text = "",
                Font = new Font("Segoe UI", 8.8F),
                ForeColor = Color.FromArgb(148, 163, 184),
                TextAlign = ContentAlignment.MiddleRight,
                Location = new Point(540, 14),
                Size = new Size(338, 20)
            };

            _txtReviewComment = new TextBox
            {
                Location = new Point(14, 48),
                Size = new Size(712, 72),
                Multiline = true,
                MaxLength = 1000,
                BackColor = Color.FromArgb(30, 41, 59),
                ForeColor = Color.White,
                BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("Segoe UI", 9.5F)
            };

            _btnSubmitReview = new Button
            {
                Text = "Gửi đánh giá",
                Location = new Point(738, 48),
                Size = new Size(140, 72),
                BackColor = Color.FromArgb(22, 163, 74),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 10F, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            _btnSubmitReview.FlatAppearance.BorderSize = 0;
            _btnSubmitReview.Click += async (s, e) => await SubmitReviewAsync();

            pnlCompose.Controls.Add(lblChooseStar);
            pnlCompose.Controls.Add(_lblStarDesc);
            pnlCompose.Controls.Add(_lblReviewStatus);
            pnlCompose.Controls.Add(_txtReviewComment);
            pnlCompose.Controls.Add(_btnSubmitReview);

            _flpReviewsList = new FlowLayoutPanel
            {
                Location = new Point(24, 204),
                Size = new Size(892, 140),
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = Color.Transparent
            };

            _pnlReviewsSection.Controls.Add(lblReviewRibbon);
            _pnlReviewsSection.Controls.Add(pnlCompose);
            _pnlReviewsSection.Controls.Add(_flpReviewsList);

            // Khoảng đệm dưới để thanh cuộn thoải mái
            _pnlBottomSpacer = new Panel
            {
                Location = new Point(32, _pnlReviewsSection.Bottom + 8),
                Size = new Size(940, 20),
                BackColor = Color.Transparent
            };

            pnlScroll.Controls.Add(pnlHeader);
            pnlScroll.Controls.Add(pnlHero);
            pnlScroll.Controls.Add(pnlSynopsis);
            pnlScroll.Controls.Add(_pnlReviewsSection);
            pnlScroll.Controls.Add(_pnlBottomSpacer);

            Controls.Add(pnlScroll);
            Controls.Add(_stsMain);

            AcceptButton = btnBuyTicket;
            CancelButton = btnBackTop;

            SelectStars(5);
            StatusBarHelper.Attach(this, _tsslServer, _tsslEndpoint);

            if (AppSession.Connection != null)
            {
                AppSession.Connection.MessageReceived -= Connection_MessageReceived;
                AppSession.Connection.MessageReceived += Connection_MessageReceived;
            }
            AppSession.Reconnected -= AppSession_Reconnected;
            AppSession.Reconnected += AppSession_Reconnected;

            Load += async (s, e) =>
            {
                NotifyViewingMovieAsync(_movie.MovieId);
                await LoadReviewsAsync();
            };
        }

        private void NotifyViewingMovieAsync(int movieId)
        {
            if (AppSession.Connection == null || !AppSession.Connection.IsConnected)
                return;

            _ = Task.Run(async () =>
            {
                try
                {
                    ProtocolMessage resp = await AppSession.Connection.SendRequestAsync(new ProtocolMessage
                    {
                        MessageType = MessageTypes.VIEW_MOVIE,
                        UserId = AppSession.UserId,
                        Data = JObject.FromObject(new ViewMoviePayload { MovieId = movieId })
                    });

                    if (movieId > 0 && resp != null && resp.Status == ResponseStatus.SUCCESS)
                    {
                        MovieWatchersPayload payload = resp.GetData<MovieWatchersPayload>();
                        if (payload != null && payload.MovieId == _movie.MovieId &&
                            !IsDisposed && !Disposing && IsHandleCreated)
                        {
                            try { BeginInvoke(new Action<int>(UpdateMovieWatchersBadge), payload.ViewerCount); }
                            catch (ObjectDisposedException) { }
                            catch (InvalidOperationException) { }
                        }
                    }
                }
                catch { }
            });
        }

        private void Connection_MessageReceived(ProtocolMessage message)
        {
            if (message == null || message.MessageType != MessageTypes.MOVIE_WATCHERS_UPDATED)
                return;
            if (IsDisposed || Disposing || !IsHandleCreated)
                return;

            try
            {
                MovieWatchersPayload payload = message.GetData<MovieWatchersPayload>();
                if (payload == null || payload.MovieId != _movie.MovieId)
                    return;

                BeginInvoke(new Action<int>(UpdateMovieWatchersBadge), payload.ViewerCount);
            }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
            catch { }
        }

        private void AppSession_Reconnected()
        {
            if (IsDisposed || Disposing || !IsHandleCreated) return;
            try
            {
                BeginInvoke(new Action(() =>
                {
                    if (IsDisposed || Disposing) return;
                    if (AppSession.Connection != null)
                    {
                        AppSession.Connection.MessageReceived -= Connection_MessageReceived;
                        AppSession.Connection.MessageReceived += Connection_MessageReceived;
                    }
                    NotifyViewingMovieAsync(_movie.MovieId);
                }));
            }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        private void UpdateMovieWatchersBadge(int viewerCount)
        {
            if (IsDisposed || Disposing || _lblMovieWatchers == null || _lblMovieWatchers.IsDisposed)
                return;

            int count = Math.Max(1, viewerCount);
            _lblMovieWatchers.Text = count > 1
                ? string.Format("● HOT: Đang có {0} người cùng xem phim này", count)
                : "● Đang có 1 người xem phim này";
            _lblMovieWatchers.ForeColor = count > 1
                ? Color.FromArgb(251, 113, 133)
                : Color.FromArgb(253, 224, 71);
        }

        private void SelectStars(int stars)
        {
            _selectedStars = Math.Max(1, Math.Min(5, stars));
            for (int i = 0; i < 5; i++)
            {
                if (_starButtons[i] != null)
                {
                    _starButtons[i].ForeColor = (i < _selectedStars)
                        ? Color.FromArgb(251, 191, 36)
                        : Color.FromArgb(71, 85, 105);
                }
            }

            string[] labels = { "1/5 — Tệ", "2/5 — Chưa ấn tượng", "3/5 — Khá ổn", "4/5 — Rất hay", "5/5 — Xuất sắc!" };
            if (_lblStarDesc != null)
                _lblStarDesc.Text = labels[_selectedStars - 1];
        }

        private async Task LoadReviewsAsync()
        {
            if (AppSession.Connection == null || !AppSession.Connection.IsConnected)
            {
                _lblHeroRating.Text = "★ Chưa kết nối Server để tải đánh giá";
                return;
            }

            try
            {
                ProtocolMessage req = new ProtocolMessage
                {
                    MessageType = MessageTypes.GET_MOVIE_REVIEWS,
                    UserId = AppSession.UserId,
                    Data = JObject.FromObject(new GetMovieReviewsPayload { MovieId = _movie.MovieId })
                };
                ProtocolMessage resp = await AppSession.Connection.SendRequestAsync(req);
                if (IsDisposed || Disposing) return;

                if (resp != null && resp.Status == ResponseStatus.SUCCESS)
                {
                    MovieReviewSummaryModel summary = resp.GetData<MovieReviewSummaryModel>();
                    RenderReviewSummary(summary);
                }
                else
                {
                    _lblHeroRating.Text = "★ Chưa có đánh giá";
                }
            }
            catch
            {
                if (!IsDisposed && !Disposing)
                    _lblHeroRating.Text = "★ Không thể tải đánh giá";
            }
        }

        private async Task SubmitReviewAsync()
        {
            if (AppSession.Connection == null || !AppSession.Connection.IsConnected)
            {
                MessageBox.Show("Chưa kết nối tới Server.", "Thông báo", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            string comment = _txtReviewComment.Text != null ? _txtReviewComment.Text.Trim() : string.Empty;
            _btnSubmitReview.Enabled = false;
            _lblReviewStatus.Text = "Đang gửi đánh giá...";
            _lblReviewStatus.ForeColor = Color.FromArgb(147, 197, 253);

            try
            {
                ProtocolMessage req = new ProtocolMessage
                {
                    MessageType = MessageTypes.ADD_MOVIE_REVIEW,
                    UserId = AppSession.UserId,
                    Data = JObject.FromObject(new AddMovieReviewPayload
                    {
                        MovieId = _movie.MovieId,
                        Rating = _selectedStars,
                        Comment = comment
                    })
                };

                ProtocolMessage resp = await AppSession.Connection.SendRequestAsync(req);
                if (IsDisposed || Disposing) return;

                if (resp != null && resp.Status == ResponseStatus.SUCCESS)
                {
                    MovieReviewSummaryModel summary = resp.Data?["Summary"]?.ToObject<MovieReviewSummaryModel>();
                    if (summary != null)
                        RenderReviewSummary(summary);
                    else
                        await LoadReviewsAsync();

                    _lblReviewStatus.Text = "Đã lưu đánh giá của bạn!";
                    _lblReviewStatus.ForeColor = Color.FromArgb(74, 222, 128);
                }
                else
                {
                    string err = resp != null ? resp.Data?["Message"]?.ToString() : null;
                    _lblReviewStatus.Text = err ?? "Không thể gửi đánh giá.";
                    _lblReviewStatus.ForeColor = Color.FromArgb(248, 113, 113);
                }
            }
            catch (Exception ex)
            {
                if (!IsDisposed && !Disposing)
                {
                    _lblReviewStatus.Text = "Lỗi: " + ex.Message;
                    _lblReviewStatus.ForeColor = Color.FromArgb(248, 113, 113);
                }
            }
            finally
            {
                if (!IsDisposed && !Disposing)
                    _btnSubmitReview.Enabled = true;
            }
        }

        private void RenderReviewSummary(MovieReviewSummaryModel summary)
        {
            if (summary == null)
            {
                _lblHeroRating.Text = "★ Chưa có đánh giá";
                return;
            }

            if (summary.ReviewCount > 0)
            {
                _lblHeroRating.Text = string.Format("★ {0:0.0} / 5.0  ({1} đánh giá từ khán giả)", summary.AverageRating, summary.ReviewCount);
            }
            else
            {
                _lblHeroRating.Text = "★ Chưa có đánh giá — Hãy là người đầu tiên chấm điểm phim này!";
            }

            // Kiểm tra xem người dùng hiện tại đã từng đánh giá phim này chưa
            MovieReviewModel myReview = summary.Reviews != null
                ? summary.Reviews.FirstOrDefault(r =>
                    string.Equals(r.UserId, AppSession.UserId, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(r.Username, AppSession.Username, StringComparison.OrdinalIgnoreCase))
                : null;

            if (myReview != null)
            {
                _btnSubmitReview.Text = "Cập nhật\nđánh giá";
                SelectStars(myReview.Rating);
                if (string.IsNullOrWhiteSpace(_txtReviewComment.Text) && !string.IsNullOrWhiteSpace(myReview.Comment))
                    _txtReviewComment.Text = myReview.Comment;
            }
            else
            {
                _btnSubmitReview.Text = "Gửi đánh giá";
            }

            _flpReviewsList.SuspendLayout();
            _flpReviewsList.Controls.Clear();

            if (summary.Reviews == null || summary.Reviews.Count == 0)
            {
                Label lblEmpty = new Label
                {
                    Text = "Chưa có bình luận nào cho bộ phim này. Hãy chấm sao và chia sẻ cảm nhận của bạn ở trên!",
                    ForeColor = Color.FromArgb(148, 163, 184),
                    Font = new Font("Segoe UI", 9.5F, FontStyle.Italic),
                    Size = new Size(880, 36),
                    TextAlign = ContentAlignment.MiddleLeft
                };
                _flpReviewsList.Controls.Add(lblEmpty);
            }
            else
            {
                foreach (MovieReviewModel rev in summary.Reviews)
                {
                    Panel card = new Panel
                    {
                        Width = 886,
                        BackColor = Color.FromArgb(15, 23, 42),
                        Margin = new Padding(0, 0, 0, 10),
                        Padding = new Padding(14, 10, 14, 10)
                    };

                    string displayName = string.IsNullOrWhiteSpace(rev.FullName) ? rev.Username : rev.FullName;
                    Label lblAuthor = new Label
                    {
                        Text = displayName + " (@" + rev.Username + ")",
                        Font = new Font("Segoe UI", 9.8F, FontStyle.Bold),
                        ForeColor = Color.White,
                        Location = new Point(14, 10),
                        AutoSize = true
                    };
                    card.Controls.Add(lblAuthor);

                    int badgeLeft = lblAuthor.Right + 10;
                    if (rev.HasPurchasedTicket)
                    {
                        Label lblVerified = new Label
                        {
                            Text = "✓ Đã mua vé",
                            BackColor = Color.FromArgb(20, 83, 45),
                            ForeColor = Color.FromArgb(134, 239, 172),
                            Font = new Font("Segoe UI", 8F, FontStyle.Bold),
                            TextAlign = ContentAlignment.MiddleCenter,
                            Location = new Point(badgeLeft, 10),
                            Size = new Size(86, 20)
                        };
                        card.Controls.Add(lblVerified);
                    }

                    string starStr = new string('★', Math.Max(1, Math.Min(5, rev.Rating))) +
                                     new string('☆', 5 - Math.Max(1, Math.Min(5, rev.Rating)));
                    Label lblStars = new Label
                    {
                        Text = starStr + "  •  " + rev.UpdatedAt.ToString("dd/MM/yyyy HH:mm"),
                        Font = new Font("Segoe UI", 9F, FontStyle.Bold),
                        ForeColor = Color.FromArgb(251, 191, 36),
                        TextAlign = ContentAlignment.MiddleRight,
                        Location = new Point(560, 10),
                        Size = new Size(312, 20)
                    };
                    card.Controls.Add(lblStars);

                    string commentText = string.IsNullOrWhiteSpace(rev.Comment)
                        ? "(Không có nội dung nhận xét)"
                        : rev.Comment;
                    Label lblBody = new Label
                    {
                        Text = commentText,
                        Font = new Font("Segoe UI", 9.5F),
                        ForeColor = string.IsNullOrWhiteSpace(rev.Comment)
                            ? Color.FromArgb(100, 116, 139)
                            : Color.FromArgb(226, 232, 240),
                        Location = new Point(14, 36),
                        MaximumSize = new Size(858, 0),
                        AutoSize = true
                    };
                    card.Controls.Add(lblBody);
                    card.Height = Math.Max(68, lblBody.Bottom + 12);

                    _flpReviewsList.Controls.Add(card);
                }
            }

            _flpReviewsList.ResumeLayout(true);
            _pnlReviewsSection.Height = Math.Max(260, _flpReviewsList.Bottom + 20);
            _pnlBottomSpacer.Location = new Point(32, _pnlReviewsSection.Bottom + 8);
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
            if (PosterHelper.IsComingSoonMovie(_movie))
                return;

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
            NotifyViewingMovieAsync(0);
            AppSession.Reconnected -= AppSession_Reconnected;
            if (AppSession.Connection != null)
            {
                AppSession.Connection.MessageReceived -= Connection_MessageReceived;
            }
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
