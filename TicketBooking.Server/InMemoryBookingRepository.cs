using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using TicketBooking.Shared;

namespace TicketBooking.Server
{
    public class InMemoryBookingRepository : IBookingRepository
    {
        private readonly Dictionary<string, string> _users = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> _canonicalUsernames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> _emailToUsername = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly List<MovieModel> _movies = new List<MovieModel>();
        private readonly List<ShowtimeModel> _showtimes = new List<ShowtimeModel>();
        private readonly List<SeatModel> _seats = new List<SeatModel>();
        private readonly List<TransactionModel> _transactions = new List<TransactionModel>();
        private readonly object _ramLock = new object();
        private int _nextTransactionId = 1000;
        private int _nextDetailId = 5000;

        public InMemoryBookingRepository()
        {
            SeedSampleData();
        }

        private void SeedSampleData()
        {
            _users["khiem"] = BCrypt.Net.BCrypt.HashPassword("123456");
            _canonicalUsernames["khiem"] = "khiem";
            _users["hanh"] = BCrypt.Net.BCrypt.HashPassword("123456");
            _canonicalUsernames["hanh"] = "hanh";
            _users["giang"] = BCrypt.Net.BCrypt.HashPassword("123456");
            _canonicalUsernames["giang"] = "giang";

            _movies.Add(new MovieModel
            {
                MovieId = 1,
                Title = "Lật Mặt 8: Vòng Tay Nắng",
                DurationMinutes = 135,
                Genre = "Hành động / Gia đình",
                Director = "Lý Hải",
                Cast = "NSƯT Kim Phương, Long Đẹp Trai, NSƯT Tuyết Thu, Quách Ngọc Tuyên, Đoàn Thế Vinh, Hồ Đông Quan, Tín Nguyễn, Bảo Ngọc",
                ReleaseDate = "30/04/2025",
                Language = "Tiếng Việt - Phụ đề Tiếng Anh",
                AgeRating = "T13",
                AgeRatingDesc = "T13 - PHIM ĐƯỢC PHỔ BIẾN ĐẾN NGƯỜI XEM TỪ ĐỦ 13 TUỔI TRỞ LÊN (13+)",
                Description = "Phim xoay quanh mâu thuẫn thế hệ giữa ba thế hệ trong một gia đình miền Trung nắng gió khi cậu con trai 17 tuổi nuôi ước mơ âm nhạc giữa những kỳ vọng thực tế của người cha.",
                PosterFile = "movie_1.jpg"
            });
            _movies.Add(new MovieModel
            {
                MovieId = 2,
                Title = "Địa Đạo: Mặt Trời Trong Bóng Tối",
                DurationMinutes = 128,
                Genre = "Lịch sử / Chiến tranh",
                Director = "Bùi Thạc Chuyên",
                Cast = "Thái Hòa, Quang Tuấn, Hồ Thu Anh, Diễm Hằng Lamoon, Anh Tú Wilson, NSƯT Cao Minh",
                ReleaseDate = "04/04/2025",
                Language = "Tiếng Việt - Phụ đề Tiếng Anh",
                AgeRating = "T16",
                AgeRatingDesc = "T16 - PHIM ĐƯỢC PHỔ BIẾN ĐẾN NGƯỜI XEM TỪ ĐỦ 16 TUỔI TRỞ LÊN (16+)",
                Description = "Lấy bối cảnh năm 1967 tại Củ Chi, đội du kích 21 người do Bảy Theo chỉ huy bảo vệ nhóm tình báo chiến lược trong lòng địa đạo chằng chịt đầy hiểm nguy.",
                PosterFile = "movie_2.jpg"
            });

            _showtimes.Add(new ShowtimeModel { ShowtimeId = 101, MovieId = 1, RoomName = "Phòng 01", StartTime = DateTime.Today.AddHours(19), TicketPrice = 85000 });
            _showtimes.Add(new ShowtimeModel { ShowtimeId = 102, MovieId = 1, RoomName = "Phòng 02", StartTime = DateTime.Today.AddHours(21), TicketPrice = 95000 });
            _showtimes.Add(new ShowtimeModel { ShowtimeId = 201, MovieId = 2, RoomName = "Phòng IMAX", StartTime = DateTime.Today.AddHours(20), TicketPrice = 120000 });

            int[] showIds = { 101, 102, 201 };
            string[] rows = { "A", "B", "C" };

            foreach (int showId in showIds)
            {
                foreach (string row in rows)
                {
                    for (int col = 1; col <= 5; col++)
                    {
                        _seats.Add(new SeatModel
                        {
                            ShowtimeId = showId,
                            SeatId = row + col,
                            Status = SeatStatus.Available,
                            LockedBy = null,
                            UnlockTime = null
                        });
                    }
                }
            }
        }

        public bool ValidateLogin(string username, string plainPassword, out string userId)
        {
            userId = null;
            if (string.IsNullOrWhiteSpace(username) || string.IsNullOrEmpty(plainPassword))
                return false;

            string identifier = username.Trim();
            string resolvedUsername = null;
            string storedHash = null;
            lock (_ramLock)
            {
                if (_users.TryGetValue(identifier, out storedHash))
                {
                    string canonical;
                    resolvedUsername = _canonicalUsernames.TryGetValue(identifier, out canonical) ? canonical : identifier;
                }
                else
                {
                    string mappedUsername;
                    if (_emailToUsername.TryGetValue(identifier, out mappedUsername) &&
                        _users.TryGetValue(mappedUsername, out storedHash))
                    {
                        resolvedUsername = mappedUsername;
                    }
                    else
                    {
                        return false;
                    }
                }
            }

            if (BCrypt.Net.BCrypt.Verify(plainPassword, storedHash))
            {
                userId = resolvedUsername;
                return true;
            }
            return false;
        }

        public bool RegisterUser(string username, string plainPassword, string fullName, out string errorMessage)
        {
            errorMessage = null;
            if (string.IsNullOrWhiteSpace(username) || string.IsNullOrEmpty(plainPassword))
            {
                errorMessage = "Tên đăng nhập và mật khẩu không được để trống.";
                return false;
            }

            string normalizedUsername = username.Trim();
            string passwordHash = BCrypt.Net.BCrypt.HashPassword(plainPassword);
            lock (_ramLock)
            {
                if (_users.ContainsKey(normalizedUsername))
                {
                    errorMessage = "Tên đăng nhập đã tồn tại.";
                    return false;
                }
                _users[normalizedUsername] = passwordHash;
                _canonicalUsernames[normalizedUsername] = normalizedUsername;
                return true;
            }
        }

        public bool IsUsernameOrEmailTaken(string username, string email, out string reason)
        {
            reason = null;
            string normalizedUsername = string.IsNullOrWhiteSpace(username) ? string.Empty : username.Trim();
            string normalizedEmail = string.IsNullOrWhiteSpace(email) ? string.Empty : email.Trim().ToLowerInvariant();

            lock (_ramLock)
            {
                if (!string.IsNullOrEmpty(normalizedUsername) && _users.ContainsKey(normalizedUsername))
                {
                    reason = "Tên đăng nhập đã tồn tại.";
                    return true;
                }
                if (!string.IsNullOrEmpty(normalizedEmail) && _emailToUsername.ContainsKey(normalizedEmail))
                {
                    reason = "Địa chỉ Gmail này đã được đăng ký cho một tài khoản khác.";
                    return true;
                }
            }
            return false;
        }

        public bool RegisterVerifiedUserWithHash(string username, string passwordHash, string fullName, string email, out string errorMessage)
        {
            errorMessage = null;
            if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(passwordHash) || string.IsNullOrWhiteSpace(email))
            {
                errorMessage = "Thiếu thông tin tài khoản hoặc email xác thực.";
                return false;
            }

            string normalizedUsername = username.Trim();
            string normalizedEmail = email.Trim().ToLowerInvariant();
            lock (_ramLock)
            {
                if (_users.ContainsKey(normalizedUsername))
                {
                    errorMessage = "Tên đăng nhập đã tồn tại.";
                    return false;
                }
                if (_emailToUsername.ContainsKey(normalizedEmail))
                {
                    errorMessage = "Địa chỉ Gmail này đã được đăng ký cho một tài khoản khác.";
                    return false;
                }

                _users[normalizedUsername] = passwordHash;
                _canonicalUsernames[normalizedUsername] = normalizedUsername;
                _emailToUsername[normalizedEmail] = normalizedUsername;
                return true;
            }
        }

        public List<MovieModel> GetMovies() { return _movies.ToList(); }
        public List<ShowtimeModel> GetShowtimes(int movieId) { return _showtimes.Where(s => s.MovieId == movieId).ToList(); }
        public ShowtimeModel GetShowtimeById(int showtimeId) { return _showtimes.FirstOrDefault(s => s.ShowtimeId == showtimeId); }

        public List<SeatModel> GetSeats(int showtimeId)
        {
            lock (_ramLock)
            {
                return _seats.Where(s => s.ShowtimeId == showtimeId).Select(CloneSeat).ToList();
            }
        }

        public SeatModel GetSeat(int showtimeId, string seatId)
        {
            lock (_ramLock)
            {
                SeatModel s = _seats.FirstOrDefault(x => x.ShowtimeId == showtimeId && x.SeatId.Equals(seatId, StringComparison.OrdinalIgnoreCase));
                return s != null ? CloneSeat(s) : null;
            }
        }

        public bool TryHoldSeat(string userId, int showtimeId, string seatId, int holdSeconds, out SeatModel resultSeat, out string errorMessage)
        {
            resultSeat = null;
            errorMessage = null;
            lock (_ramLock)
            {
                SeatModel seat = _seats.FirstOrDefault(s => s.ShowtimeId == showtimeId && s.SeatId.Equals(seatId, StringComparison.OrdinalIgnoreCase));
                if (seat == null) { errorMessage = $"Không tìm thấy ghế {seatId}."; return false; }

                if (seat.Status == SeatStatus.Held && seat.UnlockTime.HasValue && seat.UnlockTime.Value <= DateTime.Now)
                {
                    seat.Status = SeatStatus.Available;
                    seat.LockedBy = null;
                    seat.UnlockTime = null;
                }

                if (seat.Status == SeatStatus.Sold) { errorMessage = $"Ghế {seat.SeatId} đã được bán."; return false; }
                if (seat.Status == SeatStatus.Held)
                {
                    errorMessage = seat.LockedBy == userId ? $"Bạn đang giữ ghế {seat.SeatId} rồi." : $"Ghế {seat.SeatId} đang được người khác giữ.";
                    return false;
                }

                seat.Status = SeatStatus.Held;
                seat.LockedBy = userId;
                seat.UnlockTime = DateTime.Now.AddSeconds(holdSeconds);
                resultSeat = CloneSeat(seat);
                return true;
            }
        }

        public bool TryCancelHold(string userId, int showtimeId, string seatId, out SeatModel resultSeat, out string errorMessage)
        {
            resultSeat = null;
            errorMessage = null;
            lock (_ramLock)
            {
                SeatModel seat = _seats.FirstOrDefault(s => s.ShowtimeId == showtimeId && s.SeatId.Equals(seatId, StringComparison.OrdinalIgnoreCase));
                if (seat == null) { errorMessage = $"Không tìm thấy ghế {seatId}."; return false; }
                if (seat.Status != SeatStatus.Held) { errorMessage = $"Ghế {seat.SeatId} hiện không ở trạng thái đang giữ."; return false; }
                if (seat.LockedBy != userId) { errorMessage = $"Bạn không có quyền hủy giữ ghế {seat.SeatId} của người khác."; return false; }

                seat.Status = SeatStatus.Available;
                seat.LockedBy = null;
                seat.UnlockTime = null;
                resultSeat = CloneSeat(seat);
                return true;
            }
        }

        public List<SeatModel> ReleaseSeatsByUser(string userId)
        {
            List<SeatModel> released = new List<SeatModel>();
            lock (_ramLock)
            {
                foreach (SeatModel seat in _seats.Where(s => s.Status == SeatStatus.Held && s.LockedBy == userId))
                {
                    seat.Status = SeatStatus.Available;
                    seat.LockedBy = null;
                    seat.UnlockTime = null;
                    released.Add(CloneSeat(seat));
                }
            }
            return released;
        }

        public List<SeatModel> ReleaseExpiredSeats()
        {
            List<SeatModel> released = new List<SeatModel>();
            DateTime now = DateTime.Now;
            lock (_ramLock)
            {
                foreach (SeatModel seat in _seats.Where(s => s.Status == SeatStatus.Held && s.UnlockTime.HasValue && s.UnlockTime.Value <= now))
                {
                    seat.Status = SeatStatus.Available;
                    seat.LockedBy = null;
                    seat.UnlockTime = null;
                    released.Add(CloneSeat(seat));
                }
            }
            return released;
        }

        public bool ExecuteBuyTransaction(string userId, int showtimeId, List<string> seatIds, decimal unitPrice, out TransactionModel transaction, out string errorMessage)
        {
            transaction = null;
            errorMessage = null;

            List<string> normalizedSeatIds = BookingService.NormalizeDistinctSeatIds(seatIds);
            if (normalizedSeatIds.Count == 0)
            {
                errorMessage = "Danh sách ghế thanh toán đang trống.";
                return false;
            }

            lock (_ramLock)
            {
                DateTime now = DateTime.Now;
                List<SeatModel> targetSeats = new List<SeatModel>();

                foreach (string id in normalizedSeatIds)
                {
                    SeatModel seat = _seats.FirstOrDefault(s => s.ShowtimeId == showtimeId && s.SeatId.Equals(id, StringComparison.OrdinalIgnoreCase));
                    if (seat == null) { errorMessage = $"Ghế {id} không tồn tại."; return false; }
                    if (seat.Status == SeatStatus.Sold) { errorMessage = $"Ghế {seat.SeatId} đã có người mua trước đó."; return false; }
                    if (seat.Status != SeatStatus.Held || seat.LockedBy != userId) { errorMessage = $"Ghế {seat.SeatId} chưa được bạn giữ hoặc đang bị người khác giữ."; return false; }
                    if (!seat.UnlockTime.HasValue || seat.UnlockTime.Value <= now)
                    {
                        seat.Status = SeatStatus.Available;
                        seat.LockedBy = null;
                        seat.UnlockTime = null;
                        errorMessage = $"Ghế {seat.SeatId} đã hết thời gian giữ 5 phút.";
                        return false;
                    }
                    targetSeats.Add(seat);
                }

                ShowtimeModel show = _showtimes.FirstOrDefault(s => s.ShowtimeId == showtimeId);
                MovieModel movie = show != null ? _movies.FirstOrDefault(m => m.MovieId == show.MovieId) : null;

                TransactionModel tx = new TransactionModel
                {
                    TransactionId = ++_nextTransactionId,
                    UserId = userId,
                    ShowtimeId = showtimeId,
                    BuyTime = DateTime.Now,
                    TotalPrice = unitPrice * targetSeats.Count,
                    MovieTitle = movie != null ? movie.Title : null,
                    RoomName = show != null ? show.RoomName : null,
                    StartTime = show != null ? show.StartTime : (DateTime?)null
                };

                foreach (SeatModel seat in targetSeats)
                {
                    seat.Status = SeatStatus.Sold;
                    seat.LockedBy = userId;
                    seat.UnlockTime = null;

                    tx.Details.Add(new TransactionDetailModel
                    {
                        DetailId = ++_nextDetailId,
                        TransactionId = tx.TransactionId,
                        SeatId = seat.SeatId,
                        UnitPrice = unitPrice
                    });
                }

                _transactions.Add(tx);
                transaction = tx;
                return true;
            }
        }

        public List<TransactionModel> GetUserTransactions(string userId)
        {
            lock (_ramLock)
            {
                return _transactions.Where(t => t.UserId == userId).OrderByDescending(t => t.BuyTime).ToList();
            }
        }

        public void ApplyRemoteSeatSync(SeatModel remoteSeat)
        {
            if (remoteSeat == null || string.IsNullOrWhiteSpace(remoteSeat.SeatId)) return;
            string normalizedSeatId = remoteSeat.SeatId.Trim().ToUpperInvariant();

            lock (_ramLock)
            {
                SeatModel seat = _seats.FirstOrDefault(s =>
                    s.ShowtimeId == remoteSeat.ShowtimeId &&
                    s.SeatId.Equals(normalizedSeatId, StringComparison.OrdinalIgnoreCase));
                if (seat == null) return;

                // Không bao giờ hạ cấp ghế đã bán (Sold) nếu gói sync đến trễ
                if (seat.Status == SeatStatus.Sold && remoteSeat.Status != SeatStatus.Sold)
                    return;

                if (remoteSeat.Status == SeatStatus.Available)
                {
                    seat.Status = SeatStatus.Available;
                    seat.LockedBy = null;
                    seat.UnlockTime = null;
                }
                else if (remoteSeat.Status == SeatStatus.Held)
                {
                    DateTime? syncedUnlock = remoteSeat.RemainingSeconds.HasValue
                        ? DateTime.Now.AddSeconds(Math.Max(0, remoteSeat.RemainingSeconds.Value))
                        : remoteSeat.UnlockTime;

                    if (syncedUnlock.HasValue && syncedUnlock.Value <= DateTime.Now)
                    {
                        seat.Status = SeatStatus.Available;
                        seat.LockedBy = null;
                        seat.UnlockTime = null;
                    }
                    else
                    {
                        seat.Status = SeatStatus.Held;
                        seat.LockedBy = remoteSeat.LockedBy;
                        seat.UnlockTime = syncedUnlock ?? DateTime.Now.AddSeconds(300);
                    }
                }
                else if (remoteSeat.Status == SeatStatus.Sold)
                {
                    seat.Status = SeatStatus.Sold;
                    seat.LockedBy = remoteSeat.LockedBy;
                    seat.UnlockTime = null;
                }
            }
        }

        private SeatModel CloneSeat(SeatModel source)
        {
            double? remaining = null;
            if (source.Status == SeatStatus.Held && source.UnlockTime.HasValue)
            {
                remaining = Math.Max(0, (source.UnlockTime.Value - DateTime.Now).TotalSeconds);
            }

            return new SeatModel
            {
                ShowtimeId = source.ShowtimeId,
                SeatId = source.SeatId,
                Status = source.Status,
                LockedBy = source.LockedBy,
                UnlockTime = source.UnlockTime,
                RemainingSeconds = remaining
            };
        }
        public string GetMovieContextForAi()
        {
            StringBuilder sb = new StringBuilder();

            lock (_ramLock)
            {
                sb.AppendLine("DANH SÁCH PHIM ĐANG CHIẾU (Xếp theo độ phổ biến giảm dần):");

                var movieStats = _movies
                    .Select(m =>
                    {
                        List<ShowtimeModel> shows = _showtimes.Where(st => st.MovieId == m.MovieId).ToList();
                        HashSet<int> showIds = new HashSet<int>(shows.Select(st => st.ShowtimeId));
                        int soldCount = _seats.Count(s => showIds.Contains(s.ShowtimeId) && s.Status == SeatStatus.Sold);
                        int freeCount = _seats.Count(s => showIds.Contains(s.ShowtimeId) && s.Status == SeatStatus.Available);
                        decimal minPrice = shows.Count > 0 ? shows.Min(st => st.TicketPrice) : 0;
                        decimal maxPrice = shows.Count > 0 ? shows.Max(st => st.TicketPrice) : 0;
                        return new
                        {
                            Movie = m,
                            SoldCount = soldCount,
                            FreeCount = freeCount,
                            MinPrice = minPrice,
                            MaxPrice = maxPrice
                        };
                    })
                    .OrderByDescending(x => x.SoldCount)
                    .ThenBy(x => x.Movie.MovieId)
                    .ToList();

                int rank = 1;
                foreach (var item in movieStats)
                {
                    string extra = string.Empty;
                    if (!string.IsNullOrWhiteSpace(item.Movie.Director))
                        extra += " | Đạo diễn: " + BookingService.SanitizeAiContextText(item.Movie.Director);
                    if (!string.IsNullOrWhiteSpace(item.Movie.AgeRating))
                        extra += " | Độ tuổi: " + BookingService.SanitizeAiContextText(item.Movie.AgeRating);

                    sb.AppendLine(string.Format(
                        "- Top {0}: \"{1}\" | Thể loại: {2} | {3} phút{4} | Đã bán: {5} vé | Còn: {6} ghế | Giá: {7:N0}đ - {8:N0}đ",
                        rank++,
                        BookingService.SanitizeAiContextText(item.Movie.Title),
                        BookingService.SanitizeAiContextText(item.Movie.Genre),
                        item.Movie.DurationMinutes,
                        extra,
                        item.SoldCount,
                        item.FreeCount,
                        item.MinPrice,
                        item.MaxPrice));
                }

                sb.AppendLine();
                sb.AppendLine("LỊCH SUẤT CHIẾU HIỆN CÓ:");

                List<ShowtimeModel> orderedShows = _showtimes
                    .OrderBy(st => st.StartTime)
                    .ThenBy(st => st.ShowtimeId)
                    .Take(30)
                    .ToList();

                if (orderedShows.Count == 0)
                {
                    sb.AppendLine("- Hiện chưa có suất chiếu nào.");
                }
                else
                {
                    foreach (ShowtimeModel st in orderedShows)
                    {
                        MovieModel movie = _movies.FirstOrDefault(m => m.MovieId == st.MovieId);
                        string title = movie != null ? BookingService.SanitizeAiContextText(movie.Title) : "Phim đang chiếu";
                        int freeSeats = _seats.Count(s => s.ShowtimeId == st.ShowtimeId && s.Status == SeatStatus.Available);
                        sb.AppendLine(string.Format(
                            "- \"{0}\" | {1} | Giờ chiếu: {2:HH:mm dd/MM/yyyy} | Giá: {3:N0}đ | Còn: {4} ghế trống",
                            title,
                            BookingService.SanitizeAiContextText(st.RoomName),
                            st.StartTime,
                            st.TicketPrice,
                            freeSeats));
                    }
                }
            }

            return sb.ToString();
        }
    }
}