using System;
using System.Collections.Generic;
using System.Data;
using System.Data.SqlClient;
using TicketBooking.Shared;
using System.Text;

namespace TicketBooking.Server
{
    public class SqlBookingRepository : IBookingRepository
    {
        private readonly string _connectionString;

        public SqlBookingRepository(string connectionString)
        {
            _connectionString = connectionString;
        }

        private static string NormalizeSeatId(string seatId)
        {
            return string.IsNullOrWhiteSpace(seatId) ? string.Empty : seatId.Trim().ToUpperInvariant();
        }

        private static void SafeRollback(SqlTransaction tx)
        {
            if (tx == null) return;
            try
            {
                if (tx.Connection != null)
                {
                    tx.Rollback();
                }
            }
            catch
            {
            }
        }

        public bool ValidateLogin(string username, string plainPassword, out string userId)
        {
            userId = null;
            if (string.IsNullOrWhiteSpace(username) || string.IsNullOrEmpty(plainPassword))
                return false;

            string identifier = username.Trim();
            using (SqlConnection conn = new SqlConnection(_connectionString))
            {
                conn.Open();
                string sqlWithEmail = "SELECT TOP 1 UserId, PasswordHash FROM Users WHERE Username = @Identifier OR (Email IS NOT NULL AND LOWER(Email) = LOWER(@Identifier))";
                try
                {
                    return TryVerifyLoginQuery(conn, sqlWithEmail, identifier, plainPassword, out userId);
                }
                catch (SqlException ex) when (ex.Number == 207)
                {
                    // Tương thích ngược nếu Database cũ chưa chạy script MIGRATE_ADD_EMAIL.sql
                    string legacySql = "SELECT TOP 1 UserId, PasswordHash FROM Users WHERE Username = @Identifier";
                    return TryVerifyLoginQuery(conn, legacySql, identifier, plainPassword, out userId);
                }
            }
        }

        private static bool TryVerifyLoginQuery(SqlConnection conn, string sql, string identifier, string plainPassword, out string userId)
        {
            userId = null;
            using (SqlCommand cmd = new SqlCommand(sql, conn))
            {
                cmd.Parameters.AddWithValue("@Identifier", identifier);
                using (SqlDataReader reader = cmd.ExecuteReader())
                {
                    if (reader.Read())
                    {
                        string dbUserId = reader["UserId"].ToString();
                        string hash = reader["PasswordHash"].ToString();
                        if (BCrypt.Net.BCrypt.Verify(plainPassword, hash))
                        {
                            userId = dbUserId;
                            return true;
                        }
                    }
                }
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
            using (SqlConnection conn = new SqlConnection(_connectionString))
            {
                conn.Open();
                string checkSql = "SELECT COUNT(1) FROM Users WHERE Username = @Username";
                using (SqlCommand checkCmd = new SqlCommand(checkSql, conn))
                {
                    checkCmd.Parameters.AddWithValue("@Username", normalizedUsername);
                    if ((int)checkCmd.ExecuteScalar() > 0)
                    {
                        errorMessage = "Tên đăng nhập đã tồn tại.";
                        return false;
                    }
                }

                string insertSql = "INSERT INTO Users (Username, PasswordHash, FullName) VALUES (@Username, @PasswordHash, @FullName)";
                try
                {
                    using (SqlCommand cmd = new SqlCommand(insertSql, conn))
                    {
                        cmd.Parameters.AddWithValue("@Username", normalizedUsername);
                        cmd.Parameters.AddWithValue("@PasswordHash", passwordHash);
                        cmd.Parameters.AddWithValue("@FullName", string.IsNullOrWhiteSpace(fullName) ? (object)DBNull.Value : fullName.Trim());
                        cmd.ExecuteNonQuery();
                    }
                }
                catch (SqlException ex) when (ex.Number == 2627 || ex.Number == 2601)
                {
                    errorMessage = "Tên đăng nhập đã tồn tại.";
                    return false;
                }
            }
            return true;
        }

        public bool IsUsernameOrEmailTaken(string username, string email, out string reason)
        {
            reason = null;
            string normalizedUsername = string.IsNullOrWhiteSpace(username) ? string.Empty : username.Trim();
            string normalizedEmail = string.IsNullOrWhiteSpace(email) ? string.Empty : email.Trim().ToLowerInvariant();

            using (SqlConnection conn = new SqlConnection(_connectionString))
            {
                conn.Open();

                if (!string.IsNullOrEmpty(normalizedUsername))
                {
                    using (SqlCommand checkUserCmd = new SqlCommand("SELECT COUNT(1) FROM Users WHERE Username = @Username", conn))
                    {
                        checkUserCmd.Parameters.AddWithValue("@Username", normalizedUsername);
                        if ((int)checkUserCmd.ExecuteScalar() > 0)
                        {
                            reason = "Tên đăng nhập đã tồn tại.";
                            return true;
                        }
                    }
                }

                if (!string.IsNullOrEmpty(normalizedEmail))
                {
                    try
                    {
                        using (SqlCommand checkEmailCmd = new SqlCommand("SELECT COUNT(1) FROM Users WHERE Email IS NOT NULL AND LOWER(Email) = LOWER(@Email)", conn))
                        {
                            checkEmailCmd.Parameters.AddWithValue("@Email", normalizedEmail);
                            if ((int)checkEmailCmd.ExecuteScalar() > 0)
                            {
                                reason = "Địa chỉ Gmail này đã được đăng ký cho một tài khoản khác.";
                                return true;
                            }
                        }
                    }
                    catch (SqlException ex) when (ex.Number == 207)
                    {
                        reason = "Database chưa cập nhật cột Email. Vui lòng chạy file Database/MIGRATE_ADD_EMAIL.sql trong SQL Server Management Studio (SSMS).";
                        return true;
                    }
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

            using (SqlConnection conn = new SqlConnection(_connectionString))
            {
                conn.Open();

                using (SqlCommand checkUserCmd = new SqlCommand("SELECT COUNT(1) FROM Users WHERE Username = @Username", conn))
                {
                    checkUserCmd.Parameters.AddWithValue("@Username", normalizedUsername);
                    if ((int)checkUserCmd.ExecuteScalar() > 0)
                    {
                        errorMessage = "Tên đăng nhập đã tồn tại.";
                        return false;
                    }
                }

                try
                {
                    using (SqlCommand checkEmailCmd = new SqlCommand("SELECT COUNT(1) FROM Users WHERE Email IS NOT NULL AND LOWER(Email) = LOWER(@Email)", conn))
                    {
                        checkEmailCmd.Parameters.AddWithValue("@Email", normalizedEmail);
                        if ((int)checkEmailCmd.ExecuteScalar() > 0)
                        {
                            errorMessage = "Địa chỉ Gmail này đã được đăng ký cho một tài khoản khác.";
                            return false;
                        }
                    }

                    string insertSql = "INSERT INTO Users (Username, PasswordHash, FullName, Email, IsEmailVerified) VALUES (@Username, @PasswordHash, @FullName, @Email, 1)";
                    using (SqlCommand cmd = new SqlCommand(insertSql, conn))
                    {
                        cmd.Parameters.AddWithValue("@Username", normalizedUsername);
                        cmd.Parameters.AddWithValue("@PasswordHash", passwordHash);
                        cmd.Parameters.AddWithValue("@FullName", string.IsNullOrWhiteSpace(fullName) ? (object)DBNull.Value : fullName.Trim());
                        cmd.Parameters.AddWithValue("@Email", normalizedEmail);
                        cmd.ExecuteNonQuery();
                    }
                }
                catch (SqlException ex) when (ex.Number == 207)
                {
                    errorMessage = "Database chưa cập nhật cột Email. Vui lòng chạy file Database/MIGRATE_ADD_EMAIL.sql trong SQL Server Management Studio (SSMS).";
                    return false;
                }
                catch (SqlException ex) when (ex.Number == 2627 || ex.Number == 2601)
                {
                    if (ex.Message != null && ex.Message.IndexOf("UX_Users_Email", StringComparison.OrdinalIgnoreCase) >= 0)
                        errorMessage = "Địa chỉ Gmail này đã được đăng ký cho một tài khoản khác.";
                    else
                        errorMessage = "Tên đăng nhập hoặc Gmail đã tồn tại.";
                    return false;
                }
            }

            return true;
        }

        public List<MovieModel> GetMovies()
        {
            List<MovieModel> list = new List<MovieModel>();
            using (SqlConnection conn = new SqlConnection(_connectionString))
            {
                conn.Open();
                string detailedSql = @"SELECT MovieId, Title, DurationMinutes, Genre,
                                              Director, [Cast], ReleaseDate, [Language],
                                              AgeRating, AgeRatingDesc, [Description], PosterFile
                                       FROM Movies
                                       ORDER BY MovieId ASC";
                try
                {
                    using (SqlCommand cmd = new SqlCommand(detailedSql, conn))
                    using (SqlDataReader r = cmd.ExecuteReader())
                    {
                        while (r.Read())
                        {
                            list.Add(new MovieModel
                            {
                                MovieId = Convert.ToInt32(r["MovieId"]),
                                Title = r["Title"].ToString(),
                                DurationMinutes = Convert.ToInt32(r["DurationMinutes"]),
                                Genre = r["Genre"].ToString(),
                                Director = r["Director"] == DBNull.Value ? null : r["Director"].ToString(),
                                Cast = r["Cast"] == DBNull.Value ? null : r["Cast"].ToString(),
                                ReleaseDate = r["ReleaseDate"] == DBNull.Value ? null : r["ReleaseDate"].ToString(),
                                Language = r["Language"] == DBNull.Value ? null : r["Language"].ToString(),
                                AgeRating = r["AgeRating"] == DBNull.Value ? null : r["AgeRating"].ToString(),
                                AgeRatingDesc = r["AgeRatingDesc"] == DBNull.Value ? null : r["AgeRatingDesc"].ToString(),
                                Description = r["Description"] == DBNull.Value ? null : r["Description"].ToString(),
                                PosterFile = r["PosterFile"] == DBNull.Value ? null : r["PosterFile"].ToString()
                            });
                        }
                    }
                }
                catch (SqlException ex) when (ex.Number == 207)
                {
                    // Tương thích ngược nếu Database cũ chưa chạy MIGRATE_ADD_MOVIE_DETAILS.sql
                    using (SqlCommand cmd = new SqlCommand("SELECT MovieId, Title, DurationMinutes, Genre FROM Movies ORDER BY MovieId ASC", conn))
                    using (SqlDataReader r = cmd.ExecuteReader())
                    {
                        while (r.Read())
                        {
                            list.Add(new MovieModel
                            {
                                MovieId = Convert.ToInt32(r["MovieId"]),
                                Title = r["Title"].ToString(),
                                DurationMinutes = Convert.ToInt32(r["DurationMinutes"]),
                                Genre = r["Genre"].ToString()
                            });
                        }
                    }
                }
            }
            return list;
        }

        public List<ShowtimeModel> GetShowtimes(int movieId)
        {
            List<ShowtimeModel> list = new List<ShowtimeModel>();
            using (SqlConnection conn = new SqlConnection(_connectionString))
            {
                conn.Open();
                string sql = @"SELECT s.ShowtimeId, s.MovieId, r.RoomName, s.StartTime, s.TicketPrice 
                               FROM Showtimes s JOIN Rooms r ON s.RoomId = r.RoomId 
                               WHERE s.MovieId = @MovieId";
                using (SqlCommand cmd = new SqlCommand(sql, conn))
                {
                    cmd.Parameters.AddWithValue("@MovieId", movieId);
                    using (SqlDataReader r = cmd.ExecuteReader())
                    {
                        while (r.Read())
                        {
                            list.Add(new ShowtimeModel
                            {
                                ShowtimeId = Convert.ToInt32(r["ShowtimeId"]),
                                MovieId = Convert.ToInt32(r["MovieId"]),
                                RoomName = r["RoomName"].ToString(),
                                StartTime = Convert.ToDateTime(r["StartTime"]),
                                TicketPrice = Convert.ToDecimal(r["TicketPrice"])
                            });
                        }
                    }
                }
            }
            return list;
        }

        public ShowtimeModel GetShowtimeById(int showtimeId)
        {
            using (SqlConnection conn = new SqlConnection(_connectionString))
            {
                conn.Open();
                string sql = @"SELECT s.ShowtimeId, s.MovieId, r.RoomName, s.StartTime, s.TicketPrice 
                               FROM Showtimes s JOIN Rooms r ON s.RoomId = r.RoomId 
                               WHERE s.ShowtimeId = @ShowtimeId";
                using (SqlCommand cmd = new SqlCommand(sql, conn))
                {
                    cmd.Parameters.AddWithValue("@ShowtimeId", showtimeId);
                    using (SqlDataReader r = cmd.ExecuteReader())
                    {
                        if (r.Read())
                        {
                            return new ShowtimeModel
                            {
                                ShowtimeId = Convert.ToInt32(r["ShowtimeId"]),
                                MovieId = Convert.ToInt32(r["MovieId"]),
                                RoomName = r["RoomName"].ToString(),
                                StartTime = Convert.ToDateTime(r["StartTime"]),
                                TicketPrice = Convert.ToDecimal(r["TicketPrice"])
                            };
                        }
                    }
                }
            }
            return null;
        }

        public List<SeatModel> GetSeats(int showtimeId)
        {
            List<SeatModel> list = new List<SeatModel>();
            using (SqlConnection conn = new SqlConnection(_connectionString))
            {
                conn.Open();
                string sql = @"SELECT ShowtimeId, SeatId, Status, LockedBy, UnlockTime,
                                      CASE WHEN Status = 1 AND UnlockTime > GETDATE() THEN DATEDIFF(SECOND, GETDATE(), UnlockTime)
                                           WHEN Status = 1 THEN 0
                                           ELSE NULL END AS RemainingSec
                               FROM SeatReservations
                               WHERE ShowtimeId = @ShowtimeId";
                using (SqlCommand cmd = new SqlCommand(sql, conn))
                {
                    cmd.Parameters.AddWithValue("@ShowtimeId", showtimeId);
                    using (SqlDataReader r = cmd.ExecuteReader())
                    {
                        while (r.Read())
                        {
                            list.Add(ReadSeatModel(r));
                        }
                    }
                }
            }
            return list;
        }

        public SeatModel GetSeat(int showtimeId, string seatId)
        {
            string normalizedSeatId = NormalizeSeatId(seatId);
            if (string.IsNullOrEmpty(normalizedSeatId)) return null;

            using (SqlConnection conn = new SqlConnection(_connectionString))
            {
                conn.Open();
                string sql = @"SELECT ShowtimeId, SeatId, Status, LockedBy, UnlockTime,
                                      CASE WHEN Status = 1 AND UnlockTime > GETDATE() THEN DATEDIFF(SECOND, GETDATE(), UnlockTime)
                                           WHEN Status = 1 THEN 0
                                           ELSE NULL END AS RemainingSec
                               FROM SeatReservations
                               WHERE ShowtimeId = @ShowtimeId AND SeatId = @SeatId";
                using (SqlCommand cmd = new SqlCommand(sql, conn))
                {
                    cmd.Parameters.AddWithValue("@ShowtimeId", showtimeId);
                    cmd.Parameters.AddWithValue("@SeatId", normalizedSeatId);
                    using (SqlDataReader r = cmd.ExecuteReader())
                    {
                        if (r.Read())
                        {
                            return ReadSeatModel(r);
                        }
                    }
                }
            }
            return null;
        }

        private static SeatModel ReadSeatModel(SqlDataReader r)
        {
            return new SeatModel
            {
                ShowtimeId = Convert.ToInt32(r["ShowtimeId"]),
                SeatId = r["SeatId"].ToString(),
                Status = (SeatStatus)Convert.ToInt32(r["Status"]),
                LockedBy = r["LockedBy"] == DBNull.Value ? null : r["LockedBy"].ToString(),
                UnlockTime = r["UnlockTime"] == DBNull.Value ? (DateTime?)null : Convert.ToDateTime(r["UnlockTime"]),
                RemainingSeconds = r["RemainingSec"] == DBNull.Value ? (double?)null : Math.Max(0, Convert.ToDouble(r["RemainingSec"]))
            };
        }

        public bool TryHoldSeat(string userId, int showtimeId, string seatId, int holdSeconds, out SeatModel resultSeat, out string errorMessage)
        {
            resultSeat = null;
            errorMessage = null;
            string normalizedSeatId = NormalizeSeatId(seatId);
            if (string.IsNullOrEmpty(normalizedSeatId))
            {
                errorMessage = "Mã ghế không hợp lệ.";
                return false;
            }

            using (SqlConnection conn = new SqlConnection(_connectionString))
            {
                conn.Open();
                using (SqlTransaction tx = conn.BeginTransaction(IsolationLevel.ReadCommitted))
                {
                    try
                    {
                        // Khóa mức dòng UPDLOCK + ROWLOCK để Server 1 và Server 2 không bao giờ giữ trùng ghế
                        string selectSql = @"SELECT Status, LockedBy, UnlockTime, GETDATE() AS DbNow
                                             FROM SeatReservations WITH (UPDLOCK, ROWLOCK)
                                             WHERE ShowtimeId = @ShowtimeId AND SeatId = @SeatId";

                        int status;
                        string lockedBy;
                        DateTime? unlockTime;
                        DateTime dbNow;

                        using (SqlCommand cmd = new SqlCommand(selectSql, conn, tx))
                        {
                            cmd.Parameters.AddWithValue("@ShowtimeId", showtimeId);
                            cmd.Parameters.AddWithValue("@SeatId", normalizedSeatId);
                            using (SqlDataReader r = cmd.ExecuteReader())
                            {
                                if (!r.Read())
                                {
                                    SafeRollback(tx);
                                    errorMessage = $"Không tìm thấy ghế {normalizedSeatId}.";
                                    return false;
                                }
                                status = Convert.ToInt32(r["Status"]);
                                lockedBy = r["LockedBy"] == DBNull.Value ? null : r["LockedBy"].ToString();
                                unlockTime = r["UnlockTime"] == DBNull.Value ? (DateTime?)null : Convert.ToDateTime(r["UnlockTime"]);
                                dbNow = Convert.ToDateTime(r["DbNow"]);
                            }
                        }

                        if (status == (int)SeatStatus.Sold)
                        {
                            SafeRollback(tx);
                            errorMessage = $"Ghế {normalizedSeatId} đã được bán.";
                            return false;
                        }

                        if (status == (int)SeatStatus.Held && unlockTime.HasValue && unlockTime.Value > dbNow)
                        {
                            SafeRollback(tx);
                            errorMessage = lockedBy == userId ? $"Bạn đang giữ ghế {normalizedSeatId} rồi." : $"Ghế {normalizedSeatId} đang được người khác giữ.";
                            return false;
                        }

                        DateTime newUnlock;
                        string updateSql = @"UPDATE SeatReservations
                                             SET Status = @Status, LockedBy = @LockedBy, UnlockTime = DATEADD(SECOND, @HoldSeconds, GETDATE())
                                             OUTPUT INSERTED.UnlockTime
                                             WHERE ShowtimeId = @ShowtimeId AND SeatId = @SeatId";
                        using (SqlCommand upCmd = new SqlCommand(updateSql, conn, tx))
                        {
                            upCmd.Parameters.AddWithValue("@Status", (int)SeatStatus.Held);
                            upCmd.Parameters.AddWithValue("@LockedBy", userId);
                            upCmd.Parameters.AddWithValue("@HoldSeconds", holdSeconds);
                            upCmd.Parameters.AddWithValue("@ShowtimeId", showtimeId);
                            upCmd.Parameters.AddWithValue("@SeatId", normalizedSeatId);
                            newUnlock = Convert.ToDateTime(upCmd.ExecuteScalar());
                        }

                        tx.Commit();
                        resultSeat = new SeatModel
                        {
                            ShowtimeId = showtimeId,
                            SeatId = normalizedSeatId,
                            Status = SeatStatus.Held,
                            LockedBy = userId,
                            UnlockTime = newUnlock,
                            RemainingSeconds = Math.Max(0, holdSeconds)
                        };
                        return true;
                    }
                    catch (Exception ex)
                    {
                        SafeRollback(tx);
                        errorMessage = "Lỗi SQL khi giữ ghế: " + ex.Message;
                        return false;
                    }
                }
            }
        }

        public bool TryCancelHold(string userId, int showtimeId, string seatId, out SeatModel resultSeat, out string errorMessage)
        {
            resultSeat = null;
            errorMessage = null;
            string normalizedSeatId = NormalizeSeatId(seatId);
            if (string.IsNullOrEmpty(normalizedSeatId))
            {
                errorMessage = "Mã ghế không hợp lệ.";
                return false;
            }

            using (SqlConnection conn = new SqlConnection(_connectionString))
            {
                conn.Open();
                string sql = @"UPDATE SeatReservations 
                               SET Status = 0, LockedBy = NULL, UnlockTime = NULL 
                               WHERE ShowtimeId = @ShowtimeId AND SeatId = @SeatId AND Status = 1 AND LockedBy = @UserId";
                using (SqlCommand cmd = new SqlCommand(sql, conn))
                {
                    cmd.Parameters.AddWithValue("@ShowtimeId", showtimeId);
                    cmd.Parameters.AddWithValue("@SeatId", normalizedSeatId);
                    cmd.Parameters.AddWithValue("@UserId", userId);
                    int rows = cmd.ExecuteNonQuery();
                    if (rows == 0)
                    {
                        errorMessage = $"Không thể hủy giữ ghế {normalizedSeatId} (ghế không ở trạng thái giữ bởi bạn).";
                        return false;
                    }
                }
            }

            resultSeat = new SeatModel
            {
                ShowtimeId = showtimeId,
                SeatId = normalizedSeatId,
                Status = SeatStatus.Available,
                LockedBy = null,
                UnlockTime = null,
                RemainingSeconds = null
            };
            return true;
        }

        public List<SeatModel> ReleaseSeatsByUser(string userId)
        {
            List<SeatModel> released = new List<SeatModel>();
            using (SqlConnection conn = new SqlConnection(_connectionString))
            {
                conn.Open();
                string sql = @"UPDATE SeatReservations 
                               SET Status = 0, LockedBy = NULL, UnlockTime = NULL 
                               OUTPUT DELETED.ShowtimeId, DELETED.SeatId 
                               WHERE Status = 1 AND LockedBy = @UserId";
                using (SqlCommand cmd = new SqlCommand(sql, conn))
                {
                    cmd.Parameters.AddWithValue("@UserId", userId);
                    using (SqlDataReader r = cmd.ExecuteReader())
                    {
                        while (r.Read())
                        {
                            released.Add(new SeatModel
                            {
                                ShowtimeId = Convert.ToInt32(r["ShowtimeId"]),
                                SeatId = r["SeatId"].ToString(),
                                Status = SeatStatus.Available
                            });
                        }
                    }
                }
            }
            return released;
        }

        public List<SeatModel> ReleaseExpiredSeats()
        {
            List<SeatModel> released = new List<SeatModel>();
            using (SqlConnection conn = new SqlConnection(_connectionString))
            {
                conn.Open();
                // Câu lệnh UPDATE nguyên tử kèm OUTPUT: chỉ 1 Server Node lấy được dòng hết hạn, chống quét đè
                string sql = @"UPDATE SeatReservations 
                               SET Status = 0, LockedBy = NULL, UnlockTime = NULL 
                               OUTPUT DELETED.ShowtimeId, DELETED.SeatId 
                               WHERE Status = 1 AND UnlockTime <= GETDATE()";
                using (SqlCommand cmd = new SqlCommand(sql, conn))
                using (SqlDataReader r = cmd.ExecuteReader())
                {
                    while (r.Read())
                    {
                        released.Add(new SeatModel
                        {
                            ShowtimeId = Convert.ToInt32(r["ShowtimeId"]),
                            SeatId = r["SeatId"].ToString(),
                            Status = SeatStatus.Available
                        });
                    }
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

            using (SqlConnection conn = new SqlConnection(_connectionString))
            {
                conn.Open();
                using (SqlTransaction tx = conn.BeginTransaction(IsolationLevel.ReadCommitted))
                {
                    try
                    {
                        foreach (string seatId in normalizedSeatIds)
                        {
                            string lockSql = @"SELECT Status, LockedBy, UnlockTime, GETDATE() AS DbNow
                                               FROM SeatReservations WITH (UPDLOCK, ROWLOCK)
                                               WHERE ShowtimeId = @ShowtimeId AND SeatId = @SeatId";
                            using (SqlCommand cmd = new SqlCommand(lockSql, conn, tx))
                            {
                                cmd.Parameters.AddWithValue("@ShowtimeId", showtimeId);
                                cmd.Parameters.AddWithValue("@SeatId", seatId);
                                using (SqlDataReader r = cmd.ExecuteReader())
                                {
                                    if (!r.Read())
                                    {
                                        SafeRollback(tx);
                                        errorMessage = $"Ghế {seatId} không tồn tại.";
                                        return false;
                                    }
                                    int status = Convert.ToInt32(r["Status"]);
                                    string lockedBy = r["LockedBy"] == DBNull.Value ? null : r["LockedBy"].ToString();
                                    DateTime? unlockTime = r["UnlockTime"] == DBNull.Value ? (DateTime?)null : Convert.ToDateTime(r["UnlockTime"]);
                                    DateTime dbNow = Convert.ToDateTime(r["DbNow"]);

                                    if (status != (int)SeatStatus.Held || lockedBy != userId || !unlockTime.HasValue || unlockTime.Value <= dbNow)
                                    {
                                        SafeRollback(tx);
                                        errorMessage = $"Ghế {seatId} không hợp lệ hoặc đã hết hạn giữ 5 phút.";
                                        return false;
                                    }
                                }
                            }
                        }

                        decimal totalPrice = unitPrice * normalizedSeatIds.Count;
                        DateTime buyTime;
                        string insertTxSql = @"INSERT INTO Transactions (UserId, ShowtimeId, BuyTime, TotalPrice)
                                               OUTPUT INSERTED.TransactionId, INSERTED.BuyTime
                                               VALUES (@UserId, @ShowtimeId, GETDATE(), @TotalPrice)";
                        int txId;
                        using (SqlCommand txCmd = new SqlCommand(insertTxSql, conn, tx))
                        {
                            txCmd.Parameters.AddWithValue("@UserId", userId);
                            txCmd.Parameters.AddWithValue("@ShowtimeId", showtimeId);
                            txCmd.Parameters.AddWithValue("@TotalPrice", totalPrice);
                            using (SqlDataReader r = txCmd.ExecuteReader())
                            {
                                r.Read();
                                txId = Convert.ToInt32(r["TransactionId"]);
                                buyTime = Convert.ToDateTime(r["BuyTime"]);
                            }
                        }

                        TransactionModel createdTx = new TransactionModel
                        {
                            TransactionId = txId,
                            UserId = userId,
                            ShowtimeId = showtimeId,
                            BuyTime = buyTime,
                            TotalPrice = totalPrice
                        };

                        foreach (string seatId in normalizedSeatIds)
                        {
                            string updateSeatSql = @"UPDATE SeatReservations 
                                                     SET Status = 2, LockedBy = @UserId, UnlockTime = NULL 
                                                     WHERE ShowtimeId = @ShowtimeId AND SeatId = @SeatId";
                            using (SqlCommand upCmd = new SqlCommand(updateSeatSql, conn, tx))
                            {
                                upCmd.Parameters.AddWithValue("@UserId", userId);
                                upCmd.Parameters.AddWithValue("@ShowtimeId", showtimeId);
                                upCmd.Parameters.AddWithValue("@SeatId", seatId);
                                upCmd.ExecuteNonQuery();
                            }

                            string insertDetailSql = @"INSERT INTO TransactionDetails (TransactionId, SeatId, UnitPrice) 
                                                       OUTPUT INSERTED.DetailId 
                                                       VALUES (@TransactionId, @SeatId, @UnitPrice)";
                            using (SqlCommand detCmd = new SqlCommand(insertDetailSql, conn, tx))
                            {
                                detCmd.Parameters.AddWithValue("@TransactionId", txId);
                                detCmd.Parameters.AddWithValue("@SeatId", seatId);
                                detCmd.Parameters.AddWithValue("@UnitPrice", unitPrice);
                                int detailId = Convert.ToInt32(detCmd.ExecuteScalar());
                                createdTx.Details.Add(new TransactionDetailModel
                                {
                                    DetailId = detailId,
                                    TransactionId = txId,
                                    SeatId = seatId.ToUpper(),
                                    UnitPrice = unitPrice
                                });
                            }
                        }

                        tx.Commit();
                        transaction = createdTx;
                        return true;
                    }
                    catch (Exception ex)
                    {
                        SafeRollback(tx);
                        errorMessage = "Giao dịch thất bại (đã Rollback): " + ex.Message;
                        return false;
                    }
                }
            }
        }

        public List<TransactionModel> GetUserTransactions(string userId)
        {
            List<TransactionModel> list = new List<TransactionModel>();
            Dictionary<int, TransactionModel> map = new Dictionary<int, TransactionModel>();
            using (SqlConnection conn = new SqlConnection(_connectionString))
            {
                conn.Open();
                string sql = @"SELECT t.TransactionId, t.UserId, t.ShowtimeId, t.BuyTime, t.TotalPrice,
                                      m.Title AS MovieTitle, r.RoomName, st.StartTime,
                                      d.DetailId, d.SeatId, d.UnitPrice
                               FROM Transactions t
                               LEFT JOIN Showtimes st ON t.ShowtimeId = st.ShowtimeId
                               LEFT JOIN Movies m ON st.MovieId = m.MovieId
                               LEFT JOIN Rooms r ON st.RoomId = r.RoomId
                               LEFT JOIN TransactionDetails d ON t.TransactionId = d.TransactionId
                               WHERE t.UserId = @UserId
                               ORDER BY t.BuyTime DESC, t.TransactionId DESC, d.DetailId ASC";
                using (SqlCommand cmd = new SqlCommand(sql, conn))
                {
                    cmd.Parameters.AddWithValue("@UserId", userId);
                    using (SqlDataReader r = cmd.ExecuteReader())
                    {
                        while (r.Read())
                        {
                            int txId = Convert.ToInt32(r["TransactionId"]);
                            TransactionModel txModel;
                            if (!map.TryGetValue(txId, out txModel))
                            {
                                txModel = new TransactionModel
                                {
                                    TransactionId = txId,
                                    UserId = r["UserId"].ToString(),
                                    ShowtimeId = Convert.ToInt32(r["ShowtimeId"]),
                                    BuyTime = Convert.ToDateTime(r["BuyTime"]),
                                    TotalPrice = Convert.ToDecimal(r["TotalPrice"]),
                                    MovieTitle = r["MovieTitle"] == DBNull.Value ? null : r["MovieTitle"].ToString(),
                                    RoomName = r["RoomName"] == DBNull.Value ? null : r["RoomName"].ToString(),
                                    StartTime = r["StartTime"] == DBNull.Value ? (DateTime?)null : Convert.ToDateTime(r["StartTime"])
                                };
                                map[txId] = txModel;
                                list.Add(txModel);
                            }

                            if (r["DetailId"] != DBNull.Value)
                            {
                                txModel.Details.Add(new TransactionDetailModel
                                {
                                    DetailId = Convert.ToInt32(r["DetailId"]),
                                    TransactionId = txId,
                                    SeatId = r["SeatId"].ToString(),
                                    UnitPrice = Convert.ToDecimal(r["UnitPrice"])
                                });
                            }
                        }
                    }
                }
            }
            return list;
        }

        public void ApplyRemoteSeatSync(SeatModel seat)
        {
            // SQL Server dùng chung là nguồn chân lý tập trung, không ghi đè lại DB khi nhận sự kiện sync.
        }
        public string GetMovieContextForAi()
        {
            var sb = new StringBuilder();
            sb.AppendLine("DANH SÁCH PHIM ĐANG CHIẾU (Xếp theo độ phổ biến giảm dần):");

            string movieSql = @"
        SELECT 
            m.MovieId,
            m.Title,
            m.Genre,
            m.DurationMinutes,
            COUNT(CASE WHEN sr.Status = 2 THEN 1 END) AS VeDaBan,
            COUNT(CASE WHEN sr.Status = 0 THEN 1 END) AS GheConTrong,
            ISNULL(MIN(st.TicketPrice), 0) AS GiaThapNhat,
            ISNULL(MAX(st.TicketPrice), 0) AS GiaCaoNhat
        FROM Movies m
        LEFT JOIN Showtimes st ON m.MovieId = st.MovieId
        LEFT JOIN SeatReservations sr ON st.ShowtimeId = sr.ShowtimeId
        GROUP BY m.MovieId, m.Title, m.Genre, m.DurationMinutes
        ORDER BY VeDaBan DESC, m.MovieId ASC;";

            string detailedMovieSql = @"
        SELECT 
            m.Title,
            m.Genre,
            m.DurationMinutes,
            m.Director,
            m.AgeRating,
            m.[Language],
            COUNT(CASE WHEN sr.Status = 2 THEN 1 END) AS VeDaBan,
            COUNT(CASE WHEN sr.Status = 0 THEN 1 END) AS GheConTrong,
            ISNULL(MIN(st.TicketPrice), 0) AS GiaThapNhat,
            ISNULL(MAX(st.TicketPrice), 0) AS GiaCaoNhat
        FROM Movies m
        LEFT JOIN Showtimes st ON m.MovieId = st.MovieId
        LEFT JOIN SeatReservations sr ON st.ShowtimeId = sr.ShowtimeId
        GROUP BY m.MovieId, m.Title, m.Genre, m.DurationMinutes, m.Director, m.AgeRating, m.[Language]
        ORDER BY VeDaBan DESC, m.MovieId ASC;";

            string showtimeSql = @"
        SELECT TOP 30
            m.Title,
            r.RoomName,
            st.StartTime,
            st.TicketPrice,
            COUNT(CASE WHEN sr.Status = 0 THEN 1 END) AS GheConTrong
        FROM Showtimes st
        JOIN Movies m ON st.MovieId = m.MovieId
        JOIN Rooms r ON st.RoomId = r.RoomId
        LEFT JOIN SeatReservations sr ON st.ShowtimeId = sr.ShowtimeId
        WHERE st.StartTime >= CAST(GETDATE() AS DATE)
        GROUP BY st.ShowtimeId, m.Title, r.RoomName, st.StartTime, st.TicketPrice
        ORDER BY st.StartTime ASC, st.ShowtimeId ASC;";

            using (var conn = new SqlConnection(_connectionString))
            {
                conn.Open();
                try
                {
                    using (var cmd = new SqlCommand(detailedMovieSql, conn))
                    using (var reader = cmd.ExecuteReader())
                    {
                        int rank = 1;
                        while (reader.Read())
                        {
                            string director = reader["Director"] == DBNull.Value ? string.Empty : BookingService.SanitizeAiContextText(reader["Director"].ToString());
                            string ageRating = reader["AgeRating"] == DBNull.Value ? string.Empty : BookingService.SanitizeAiContextText(reader["AgeRating"].ToString());
                            string extra = string.Empty;
                            if (!string.IsNullOrEmpty(director)) extra += " | Đạo diễn: " + director;
                            if (!string.IsNullOrEmpty(ageRating)) extra += " | Độ tuổi: " + ageRating;

                            sb.AppendLine(string.Format(
                                "- Top {0}: \"{1}\" | Thể loại: {2} | {3} phút{4} | Đã bán: {5} vé | Còn: {6} ghế | Giá: {7:N0}đ - {8:N0}đ",
                                rank++,
                                BookingService.SanitizeAiContextText(reader["Title"].ToString()),
                                BookingService.SanitizeAiContextText(reader["Genre"].ToString()),
                                reader["DurationMinutes"],
                                extra,
                                reader["VeDaBan"],
                                reader["GheConTrong"],
                                Convert.ToDecimal(reader["GiaThapNhat"]),
                                Convert.ToDecimal(reader["GiaCaoNhat"])));
                        }
                    }
                }
                catch (SqlException ex) when (ex.Number == 207)
                {
                    using (var cmd = new SqlCommand(movieSql, conn))
                    using (var reader = cmd.ExecuteReader())
                    {
                        int rank = 1;
                        while (reader.Read())
                        {
                            sb.AppendLine(string.Format(
                                "- Top {0}: \"{1}\" | Thể loại: {2} | {3} phút | Đã bán: {4} vé | Còn: {5} ghế | Giá: {6:N0}đ - {7:N0}đ",
                                rank++,
                                BookingService.SanitizeAiContextText(reader["Title"].ToString()),
                                BookingService.SanitizeAiContextText(reader["Genre"].ToString()),
                                reader["DurationMinutes"],
                                reader["VeDaBan"],
                                reader["GheConTrong"],
                                Convert.ToDecimal(reader["GiaThapNhat"]),
                                Convert.ToDecimal(reader["GiaCaoNhat"])));
                        }
                    }
                }

                sb.AppendLine();
                sb.AppendLine("LỊCH SUẤT CHIẾU TRONG NGÀY & SẮP TỚI:");

                int showCount = 0;
                using (var showCmd = new SqlCommand(showtimeSql, conn))
                using (var showReader = showCmd.ExecuteReader())
                {
                    while (showReader.Read())
                    {
                        showCount++;
                        sb.AppendLine(string.Format(
                            "- \"{0}\" | {1} | Giờ chiếu: {2:HH:mm dd/MM/yyyy} | Giá: {3:N0}đ | Còn: {4} ghế trống",
                            BookingService.SanitizeAiContextText(showReader["Title"].ToString()),
                            BookingService.SanitizeAiContextText(showReader["RoomName"].ToString()),
                            Convert.ToDateTime(showReader["StartTime"]),
                            Convert.ToDecimal(showReader["TicketPrice"]),
                            showReader["GheConTrong"]));
                    }
                }

                if (showCount == 0)
                {
                    sb.AppendLine("- Hiện chưa có suất chiếu sắp tới.");
                }
            }
            return sb.ToString();
        }

        public List<RoomModel> GetRooms()
        {
            List<RoomModel> list = new List<RoomModel>();
            using (SqlConnection conn = new SqlConnection(_connectionString))
            {
                conn.Open();
                string sql = "SELECT RoomId, RoomName, TotalSeats FROM Rooms ORDER BY RoomId";
                using (SqlCommand cmd = new SqlCommand(sql, conn))
                using (SqlDataReader r = cmd.ExecuteReader())
                {
                    while (r.Read())
                    {
                        list.Add(new RoomModel
                        {
                            RoomId = Convert.ToInt32(r["RoomId"]),
                            RoomName = r["RoomName"].ToString(),
                            TotalSeats = Convert.ToInt32(r["TotalSeats"])
                        });
                    }
                }
            }
            return list;
        }

        public List<ShowtimeAdminModel> GetShowtimesForAdmin()
        {
            List<ShowtimeAdminModel> list = new List<ShowtimeAdminModel>();
            using (SqlConnection conn = new SqlConnection(_connectionString))
            {
                conn.Open();
                string sql = @"
                    SELECT st.ShowtimeId, st.MovieId, m.Title AS MovieTitle, st.RoomId, r.RoomName,
                           st.StartTime, st.TicketPrice,
                           COUNT(CASE WHEN sr.Status = 0 THEN 1 END) AS FreeSeats,
                           COUNT(CASE WHEN sr.Status > 0 THEN 1 END) AS BusySeats
                    FROM Showtimes st
                    JOIN Movies m ON st.MovieId = m.MovieId
                    JOIN Rooms r ON st.RoomId = r.RoomId
                    LEFT JOIN SeatReservations sr ON st.ShowtimeId = sr.ShowtimeId
                    GROUP BY st.ShowtimeId, st.MovieId, m.Title, st.RoomId, r.RoomName, st.StartTime, st.TicketPrice
                    ORDER BY st.StartTime DESC, st.ShowtimeId DESC";
                using (SqlCommand cmd = new SqlCommand(sql, conn))
                using (SqlDataReader r = cmd.ExecuteReader())
                {
                    while (r.Read())
                    {
                        list.Add(new ShowtimeAdminModel
                        {
                            ShowtimeId = Convert.ToInt32(r["ShowtimeId"]),
                            MovieId = Convert.ToInt32(r["MovieId"]),
                            MovieTitle = r["MovieTitle"].ToString(),
                            RoomId = Convert.ToInt32(r["RoomId"]),
                            RoomName = r["RoomName"].ToString(),
                            StartTime = Convert.ToDateTime(r["StartTime"]),
                            TicketPrice = Convert.ToDecimal(r["TicketPrice"]),
                            FreeSeats = Convert.ToInt32(r["FreeSeats"]),
                            BusySeats = Convert.ToInt32(r["BusySeats"])
                        });
                    }
                }
            }
            return list;
        }

        public bool AddShowtime(int movieId, int roomId, DateTime startTime, decimal ticketPrice, out int newShowtimeId, out string errorMessage)
        {
            newShowtimeId = 0;
            errorMessage = null;

            try
            {
                using (SqlConnection conn = new SqlConnection(_connectionString))
                {
                    conn.Open();
                    string conflictSql = "SELECT COUNT(1) FROM Showtimes WHERE RoomId = @RoomId AND ABS(DATEDIFF(MINUTE, StartTime, @StartTime)) < 30";
                    using (SqlCommand checkCmd = new SqlCommand(conflictSql, conn))
                    {
                        checkCmd.Parameters.AddWithValue("@RoomId", roomId);
                        checkCmd.Parameters.AddWithValue("@StartTime", startTime);
                        if ((int)checkCmd.ExecuteScalar() > 0)
                        {
                            errorMessage = "Phòng này đã có suất chiếu sát giờ trong vòng 30 phút.";
                            return false;
                        }
                    }

                    // Dùng SCOPE_IDENTITY() thay cho OUTPUT INSERTED vì bảng Showtimes có trigger AFTER INSERT
                    string insertSql = @"INSERT INTO Showtimes (MovieId, RoomId, StartTime, TicketPrice)
                                         VALUES (@MovieId, @RoomId, @StartTime, @TicketPrice);
                                         SELECT CAST(SCOPE_IDENTITY() AS INT);";
                    using (SqlCommand cmd = new SqlCommand(insertSql, conn))
                    {
                        cmd.Parameters.AddWithValue("@MovieId", movieId);
                        cmd.Parameters.AddWithValue("@RoomId", roomId);
                        cmd.Parameters.AddWithValue("@StartTime", startTime);
                        cmd.Parameters.AddWithValue("@TicketPrice", ticketPrice);
                        object scalar = cmd.ExecuteScalar();
                        newShowtimeId = scalar != null && scalar != DBNull.Value ? Convert.ToInt32(scalar) : 0;
                    }
                }
                return newShowtimeId > 0;
            }
            catch (Exception ex)
            {
                errorMessage = "Lỗi SQL khi thêm suất chiếu: " + ex.Message;
                return false;
            }
        }

        public bool UpdateShowtime(int showtimeId, int movieId, int roomId, DateTime startTime, decimal ticketPrice, out string errorMessage)
        {
            errorMessage = null;
            using (SqlConnection conn = new SqlConnection(_connectionString))
            {
                conn.Open();
                using (SqlTransaction tx = conn.BeginTransaction(IsolationLevel.ReadCommitted))
                {
                    try
                    {
                        int currentMovieId;
                        int currentRoomId;
                        string selectSql = "SELECT MovieId, RoomId FROM Showtimes WITH (UPDLOCK, ROWLOCK) WHERE ShowtimeId = @ShowtimeId";
                        using (SqlCommand selCmd = new SqlCommand(selectSql, conn, tx))
                        {
                            selCmd.Parameters.AddWithValue("@ShowtimeId", showtimeId);
                            using (SqlDataReader r = selCmd.ExecuteReader())
                            {
                                if (!r.Read())
                                {
                                    SafeRollback(tx);
                                    errorMessage = "Suất chiếu không còn tồn tại.";
                                    return false;
                                }
                                currentMovieId = Convert.ToInt32(r["MovieId"]);
                                currentRoomId = Convert.ToInt32(r["RoomId"]);
                            }
                        }

                        string busySql = @"SELECT COUNT(1) FROM SeatReservations WHERE ShowtimeId = @ShowtimeId AND Status > 0";
                        int busyCount;
                        using (SqlCommand busyCmd = new SqlCommand(busySql, conn, tx))
                        {
                            busyCmd.Parameters.AddWithValue("@ShowtimeId", showtimeId);
                            busyCount = (int)busyCmd.ExecuteScalar();
                        }

                        if (busyCount > 0 && (movieId != currentMovieId || roomId != currentRoomId))
                        {
                            SafeRollback(tx);
                            errorMessage = "Suất chiếu đã có ghế được giữ/bán, không thể đổi Phim hoặc Phòng.";
                            return false;
                        }

                        string conflictSql = "SELECT COUNT(1) FROM Showtimes WHERE RoomId = @RoomId AND ShowtimeId <> @ShowtimeId AND ABS(DATEDIFF(MINUTE, StartTime, @StartTime)) < 30";
                        using (SqlCommand conflictCmd = new SqlCommand(conflictSql, conn, tx))
                        {
                            conflictCmd.Parameters.AddWithValue("@RoomId", roomId);
                            conflictCmd.Parameters.AddWithValue("@ShowtimeId", showtimeId);
                            conflictCmd.Parameters.AddWithValue("@StartTime", startTime);
                            if ((int)conflictCmd.ExecuteScalar() > 0)
                            {
                                SafeRollback(tx);
                                errorMessage = "Phòng này đã có suất chiếu khác sát giờ trong vòng 30 phút.";
                                return false;
                            }
                        }

                        string updateSql = @"UPDATE Showtimes
                                             SET MovieId = @MovieId, RoomId = @RoomId, StartTime = @StartTime, TicketPrice = @TicketPrice
                                             WHERE ShowtimeId = @ShowtimeId";
                        using (SqlCommand upCmd = new SqlCommand(updateSql, conn, tx))
                        {
                            upCmd.Parameters.AddWithValue("@MovieId", movieId);
                            upCmd.Parameters.AddWithValue("@RoomId", roomId);
                            upCmd.Parameters.AddWithValue("@StartTime", startTime);
                            upCmd.Parameters.AddWithValue("@TicketPrice", ticketPrice);
                            upCmd.Parameters.AddWithValue("@ShowtimeId", showtimeId);
                            upCmd.ExecuteNonQuery();
                        }

                        if (roomId != currentRoomId)
                        {
                            using (SqlCommand delSeats = new SqlCommand("DELETE FROM SeatReservations WHERE ShowtimeId = @ShowtimeId", conn, tx))
                            {
                                delSeats.Parameters.AddWithValue("@ShowtimeId", showtimeId);
                                delSeats.ExecuteNonQuery();
                            }

                            string initSeats = @"INSERT INTO SeatReservations (ShowtimeId, SeatId, Status, LockedBy, UnlockTime)
                                                 SELECT @ShowtimeId, SeatId, 0, NULL, NULL FROM Seats WHERE RoomId = @RoomId";
                            using (SqlCommand insSeats = new SqlCommand(initSeats, conn, tx))
                            {
                                insSeats.Parameters.AddWithValue("@ShowtimeId", showtimeId);
                                insSeats.Parameters.AddWithValue("@RoomId", roomId);
                                insSeats.ExecuteNonQuery();
                            }
                        }

                        tx.Commit();
                        return true;
                    }
                    catch (Exception ex)
                    {
                        SafeRollback(tx);
                        errorMessage = "Lỗi SQL khi cập nhật suất chiếu: " + ex.Message;
                        return false;
                    }
                }
            }
        }

        public bool DeleteShowtime(int showtimeId, out string errorMessage)
        {
            errorMessage = null;
            using (SqlConnection conn = new SqlConnection(_connectionString))
            {
                conn.Open();
                using (SqlTransaction tx = conn.BeginTransaction(IsolationLevel.ReadCommitted))
                {
                    try
                    {
                        string busySql = @"SELECT 
                                            (SELECT COUNT(1) FROM SeatReservations WITH (UPDLOCK, ROWLOCK) WHERE ShowtimeId = @ShowtimeId AND Status > 0) +
                                            (SELECT COUNT(1) FROM Transactions WHERE ShowtimeId = @ShowtimeId)";
                        using (SqlCommand checkCmd = new SqlCommand(busySql, conn, tx))
                        {
                            checkCmd.Parameters.AddWithValue("@ShowtimeId", showtimeId);
                            if ((int)checkCmd.ExecuteScalar() > 0)
                            {
                                SafeRollback(tx);
                                errorMessage = "Không thể xóa suất chiếu đã có giao dịch hoặc có ghế đang giữ/đã bán.";
                                return false;
                            }
                        }

                        using (SqlCommand delSeats = new SqlCommand("DELETE FROM SeatReservations WHERE ShowtimeId = @ShowtimeId", conn, tx))
                        {
                            delSeats.Parameters.AddWithValue("@ShowtimeId", showtimeId);
                            delSeats.ExecuteNonQuery();
                        }

                        using (SqlCommand delShow = new SqlCommand("DELETE FROM Showtimes WHERE ShowtimeId = @ShowtimeId", conn, tx))
                        {
                            delShow.Parameters.AddWithValue("@ShowtimeId", showtimeId);
                            int rows = delShow.ExecuteNonQuery();
                            if (rows == 0)
                            {
                                SafeRollback(tx);
                                errorMessage = "Không tìm thấy suất chiếu để xóa.";
                                return false;
                            }
                        }

                        tx.Commit();
                        return true;
                    }
                    catch (Exception ex)
                    {
                        SafeRollback(tx);
                        errorMessage = "Lỗi SQL khi xóa suất chiếu: " + ex.Message;
                        return false;
                    }
                }
            }
        }

        /// <summary>
        /// Nếu toàn bộ suất chiếu trong Database đều đã nằm trong quá khứ (MAX(StartTime) &lt; Hôm nay),
        /// tự động tịnh tiến ngày chiếu lên bắt đầu từ Hôm nay (giữ nguyên giờ chiếu, tài khoản và giao dịch).
        /// </summary>
        public int RefreshStaleShowtimesToToday()
        {
            using (SqlConnection conn = new SqlConnection(_connectionString))
            {
                conn.Open();
                using (SqlTransaction tx = conn.BeginTransaction(IsolationLevel.Serializable))
                {
                    try
                    {
                        string sql = @"
DECLARE @today DATE = CAST(GETDATE() AS DATE);
DECLARE @minDate DATE;
DECLARE @maxDate DATE;

SELECT @minDate = MIN(CAST(StartTime AS DATE)),
       @maxDate = MAX(CAST(StartTime AS DATE))
FROM Showtimes WITH (UPDLOCK, HOLDLOCK);

IF @maxDate IS NOT NULL AND @maxDate < @today
BEGIN
    DECLARE @shiftDays INT = DATEDIFF(DAY, @minDate, @today);
    IF @shiftDays > 0
    BEGIN
        UPDATE Showtimes
        SET StartTime = DATEADD(DAY, @shiftDays, StartTime);
        SELECT @@ROWCOUNT;
        RETURN;
    END
END

SELECT 0;";
                        int updatedCount;
                        using (SqlCommand cmd = new SqlCommand(sql, conn, tx))
                        {
                            object scalar = cmd.ExecuteScalar();
                            updatedCount = scalar != null && scalar != DBNull.Value ? Convert.ToInt32(scalar) : 0;
                        }

                        tx.Commit();
                        return updatedCount;
                    }
                    catch
                    {
                        SafeRollback(tx);
                        throw;
                    }
                }
            }
        }
    }

    public class RoomModel
    {
        public int RoomId { get; set; }
        public string RoomName { get; set; }
        public int TotalSeats { get; set; }
    }

    public class ShowtimeAdminModel
    {
        public int ShowtimeId { get; set; }
        public int MovieId { get; set; }
        public string MovieTitle { get; set; }
        public int RoomId { get; set; }
        public string RoomName { get; set; }
        public DateTime StartTime { get; set; }
        public decimal TicketPrice { get; set; }
        public int FreeSeats { get; set; }
        public int BusySeats { get; set; }
    }
}