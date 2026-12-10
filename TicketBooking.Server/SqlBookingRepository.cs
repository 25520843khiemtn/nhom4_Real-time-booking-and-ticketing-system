using System;
using System.Collections.Generic;
using System.Data;
using System.Data.SqlClient;
using System.Linq;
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

                string passwordHash = BCrypt.Net.BCrypt.HashPassword(plainPassword);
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

        public bool TryGetUserByEmail(string email, out string username, out string fullName)
        {
            username = null;
            fullName = null;
            if (string.IsNullOrWhiteSpace(email)) return false;

            string normalizedEmail = email.Trim().ToLowerInvariant();
            using (SqlConnection conn = new SqlConnection(_connectionString))
            {
                conn.Open();
                try
                {
                    string sql = "SELECT TOP 1 Username, FullName FROM Users WHERE Email IS NOT NULL AND LOWER(Email) = LOWER(@Email)";
                    using (SqlCommand cmd = new SqlCommand(sql, conn))
                    {
                        cmd.Parameters.AddWithValue("@Email", normalizedEmail);
                        using (SqlDataReader reader = cmd.ExecuteReader())
                        {
                            if (reader.Read())
                            {
                                username = reader["Username"].ToString();
                                fullName = reader["FullName"] == DBNull.Value ? username : reader["FullName"].ToString();
                                return true;
                            }
                        }
                    }
                }
                catch (SqlException ex) when (ex.Number == 207)
                {
                    return false;
                }
            }
            return false;
        }

        public bool UpdatePasswordHashByEmail(string email, string newPasswordHash, out string errorMessage)
        {
            errorMessage = null;
            if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(newPasswordHash))
            {
                errorMessage = "Thiếu thông tin email hoặc mật khẩu mới.";
                return false;
            }

            string normalizedEmail = email.Trim().ToLowerInvariant();
            using (SqlConnection conn = new SqlConnection(_connectionString))
            {
                conn.Open();
                try
                {
                    string sql = "UPDATE Users SET PasswordHash = @PasswordHash WHERE Email IS NOT NULL AND LOWER(Email) = LOWER(@Email)";
                    using (SqlCommand cmd = new SqlCommand(sql, conn))
                    {
                        cmd.Parameters.AddWithValue("@PasswordHash", newPasswordHash);
                        cmd.Parameters.AddWithValue("@Email", normalizedEmail);
                        int affected = cmd.ExecuteNonQuery();
                        if (affected <= 0)
                        {
                            errorMessage = "Không tìm thấy tài khoản gắn với địa chỉ Gmail này.";
                            return false;
                        }
                        return true;
                    }
                }
                catch (SqlException ex) when (ex.Number == 207)
                {
                    errorMessage = "Database chưa cập nhật cột Email. Vui lòng chạy Database/MIGRATE_ADD_EMAIL.sql trong SSMS.";
                    return false;
                }
            }
        }

        public bool TryGetUserContactById(string userId, out string username, out string fullName, out string email)
        {
            username = null;
            fullName = null;
            email = null;
            if (string.IsNullOrWhiteSpace(userId)) return false;

            using (SqlConnection conn = new SqlConnection(_connectionString))
            {
                conn.Open();
                try
                {
                    int numericId;
                    string sql = int.TryParse(userId.Trim(), out numericId)
                        ? "SELECT TOP 1 Username, FullName, Email FROM Users WHERE UserId = @UserId"
                        : "SELECT TOP 1 Username, FullName, Email FROM Users WHERE Username = @Username";

                    using (SqlCommand cmd = new SqlCommand(sql, conn))
                    {
                        if (int.TryParse(userId.Trim(), out numericId))
                            cmd.Parameters.AddWithValue("@UserId", numericId);
                        else
                            cmd.Parameters.AddWithValue("@Username", userId.Trim());

                        using (SqlDataReader reader = cmd.ExecuteReader())
                        {
                            if (reader.Read())
                            {
                                username = reader["Username"].ToString();
                                fullName = reader["FullName"] == DBNull.Value ? username : reader["FullName"].ToString();
                                email = reader["Email"] == DBNull.Value ? null : reader["Email"].ToString();
                                return true;
                            }
                        }
                    }
                }
                catch (SqlException ex) when (ex.Number == 207)
                {
                    return false;
                }
            }
            return false;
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
                               WHERE s.MovieId = @MovieId
                                 AND s.StartTime >= CAST(GETDATE() AS DATE)
                               ORDER BY s.StartTime ASC";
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

            const int maxAttempts = 3;
            for (int attempt = 1; attempt <= maxAttempts; attempt++)
            {
                try
                {
                    using (SqlConnection conn = new SqlConnection(_connectionString))
                    {
                        conn.Open();

                        // 1 câu lệnh UPDATE nguyên tử duy nhất (giữ khóa cực ngắn < 1ms, tránh deadlock 2 bước SELECT->UPDATE)
                        string atomicHoldSql = @"UPDATE SeatReservations WITH (UPDLOCK, ROWLOCK)
                                                 SET Status = @HeldStatus, LockedBy = @LockedBy, UnlockTime = DATEADD(SECOND, @HoldSeconds, GETDATE())
                                                 OUTPUT INSERTED.UnlockTime
                                                 WHERE ShowtimeId = @ShowtimeId
                                                   AND SeatId = @SeatId
                                                   AND (Status = 0 OR (Status = 1 AND UnlockTime <= GETDATE()))";

                        object unlockObj;
                        using (SqlCommand upCmd = new SqlCommand(atomicHoldSql, conn))
                        {
                            upCmd.Parameters.AddWithValue("@HeldStatus", (int)SeatStatus.Held);
                            upCmd.Parameters.AddWithValue("@LockedBy", userId);
                            upCmd.Parameters.AddWithValue("@HoldSeconds", holdSeconds);
                            upCmd.Parameters.AddWithValue("@ShowtimeId", showtimeId);
                            upCmd.Parameters.AddWithValue("@SeatId", normalizedSeatId);
                            unlockObj = upCmd.ExecuteScalar();
                        }

                        if (unlockObj != null && unlockObj != DBNull.Value)
                        {
                            resultSeat = new SeatModel
                            {
                                ShowtimeId = showtimeId,
                                SeatId = normalizedSeatId,
                                Status = SeatStatus.Held,
                                LockedBy = userId,
                                UnlockTime = Convert.ToDateTime(unlockObj),
                                RemainingSeconds = Math.Max(0, holdSeconds)
                            };
                            return true;
                        }

                        // Không cập nhật được -> đọc lý do cụ thể (đã bán, người khác đang giữ, hoặc không tồn tại)
                        string reasonSql = @"SELECT Status, LockedBy
                                             FROM SeatReservations WITH (NOLOCK)
                                             WHERE ShowtimeId = @ShowtimeId AND SeatId = @SeatId";
                        using (SqlCommand cmd = new SqlCommand(reasonSql, conn))
                        {
                            cmd.Parameters.AddWithValue("@ShowtimeId", showtimeId);
                            cmd.Parameters.AddWithValue("@SeatId", normalizedSeatId);
                            using (SqlDataReader r = cmd.ExecuteReader())
                            {
                                if (!r.Read())
                                {
                                    errorMessage = $"Không tìm thấy ghế {normalizedSeatId}.";
                                    return false;
                                }

                                int status = Convert.ToInt32(r["Status"]);
                                string lockedBy = r["LockedBy"] == DBNull.Value ? null : r["LockedBy"].ToString();

                                if (status == (int)SeatStatus.Sold)
                                    errorMessage = $"Ghế {normalizedSeatId} đã được bán.";
                                else if (lockedBy == userId)
                                    errorMessage = $"Bạn đang giữ ghế {normalizedSeatId} rồi.";
                                else
                                    errorMessage = $"Ghế {normalizedSeatId} đang được người khác giữ.";
                                return false;
                            }
                        }
                    }
                }
                catch (SqlException ex) when (ex.Number == 1205 && attempt < maxAttempts)
                {
                    // Retry nhẹ nếu gặp SQL Server Deadlock Victim (1205) khi nhiều luồng tranh chấp cao
                    System.Threading.Thread.Sleep(15 * attempt);
                }
                catch (Exception ex)
                {
                    errorMessage = "Lỗi SQL khi giữ ghế: " + ex.Message;
                    return false;
                }
            }

            errorMessage = $"Ghế {normalizedSeatId} đang có tranh chấp cao, vui lòng thử lại.";
            return false;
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
            OrderPricingBreakdown simple = new OrderPricingBreakdown();
            List<string> normalized = BookingService.NormalizeDistinctSeatIds(seatIds);
            foreach (string s in normalized)
            {
                simple.SeatPrices[s] = unitPrice;
                simple.TicketSubtotal += unitPrice;
            }
            simple.FinalTotal = simple.TicketSubtotal;
            simple.VoucherValid = true;
            return ExecuteBuyTransaction(userId, showtimeId, normalized, simple, out transaction, out errorMessage);
        }

        public bool ExecuteBuyTransaction(string userId, int showtimeId, List<string> seatIds, OrderPricingBreakdown pricing, out TransactionModel transaction, out string errorMessage)
        {
            transaction = null;
            errorMessage = null;

            List<string> normalizedSeatIds = BookingService.NormalizeDistinctSeatIds(seatIds);
            if (normalizedSeatIds.Count == 0)
            {
                errorMessage = "Danh sách ghế thanh toán đang trống.";
                return false;
            }

            if (pricing == null)
            {
                errorMessage = "Thông tin tính giá đơn hàng không hợp lệ.";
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

                        decimal totalPrice = pricing.FinalTotal;
                        DateTime buyTime;
                        int txId;

                        try
                        {
                            string insertTxSql = @"INSERT INTO Transactions (UserId, ShowtimeId, BuyTime, TotalPrice, ComboSummary, ComboTotal, VoucherCode, DiscountAmount, IsCheckedIn)
                                                   OUTPUT INSERTED.TransactionId, INSERTED.BuyTime
                                                   VALUES (@UserId, @ShowtimeId, GETDATE(), @TotalPrice, @ComboSummary, @ComboTotal, @VoucherCode, @DiscountAmount, 0)";
                            using (SqlCommand txCmd = new SqlCommand(insertTxSql, conn, tx))
                            {
                                txCmd.Parameters.AddWithValue("@UserId", userId);
                                txCmd.Parameters.AddWithValue("@ShowtimeId", showtimeId);
                                txCmd.Parameters.AddWithValue("@TotalPrice", totalPrice);
                                txCmd.Parameters.AddWithValue("@ComboSummary", string.IsNullOrWhiteSpace(pricing.ComboSummary) ? (object)DBNull.Value : pricing.ComboSummary);
                                txCmd.Parameters.AddWithValue("@ComboTotal", pricing.ComboTotal);
                                txCmd.Parameters.AddWithValue("@VoucherCode", string.IsNullOrWhiteSpace(pricing.AppliedVoucherCode) ? (object)DBNull.Value : pricing.AppliedVoucherCode);
                                txCmd.Parameters.AddWithValue("@DiscountAmount", pricing.DiscountAmount);
                                using (SqlDataReader r = txCmd.ExecuteReader())
                                {
                                    r.Read();
                                    txId = Convert.ToInt32(r["TransactionId"]);
                                    buyTime = Convert.ToDateTime(r["BuyTime"]);
                                }
                            }
                        }
                        catch (SqlException ex) when (ex.Number == 207)
                        {
                            string fallbackTxSql = @"INSERT INTO Transactions (UserId, ShowtimeId, BuyTime, TotalPrice)
                                                     OUTPUT INSERTED.TransactionId, INSERTED.BuyTime
                                                     VALUES (@UserId, @ShowtimeId, GETDATE(), @TotalPrice)";
                            using (SqlCommand txCmd = new SqlCommand(fallbackTxSql, conn, tx))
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
                        }

                        TransactionModel createdTx = new TransactionModel
                        {
                            TransactionId = txId,
                            UserId = userId,
                            ShowtimeId = showtimeId,
                            BuyTime = buyTime,
                            TotalPrice = totalPrice,
                            ComboSummary = pricing.ComboSummary,
                            ComboTotal = pricing.ComboTotal,
                            VoucherCode = pricing.AppliedVoucherCode,
                            DiscountAmount = pricing.DiscountAmount,
                            IsCheckedIn = false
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

                            decimal seatUnitPrice;
                            if (!pricing.SeatPrices.TryGetValue(seatId, out seatUnitPrice))
                            {
                                seatUnitPrice = 0m;
                            }

                            string insertDetailSql = @"INSERT INTO TransactionDetails (TransactionId, SeatId, UnitPrice) 
                                                       OUTPUT INSERTED.DetailId 
                                                       VALUES (@TransactionId, @SeatId, @UnitPrice)";
                            using (SqlCommand detCmd = new SqlCommand(insertDetailSql, conn, tx))
                            {
                                detCmd.Parameters.AddWithValue("@TransactionId", txId);
                                detCmd.Parameters.AddWithValue("@SeatId", seatId);
                                detCmd.Parameters.AddWithValue("@UnitPrice", seatUnitPrice);
                                int detailId = Convert.ToInt32(detCmd.ExecuteScalar());
                                createdTx.Details.Add(new TransactionDetailModel
                                {
                                    DetailId = detailId,
                                    TransactionId = txId,
                                    SeatId = seatId.ToUpper(),
                                    UnitPrice = seatUnitPrice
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
                string fullSql = @"SELECT t.TransactionId, t.UserId, t.ShowtimeId, t.BuyTime, t.TotalPrice,
                                          t.ComboSummary, t.ComboTotal, t.VoucherCode, t.DiscountAmount,
                                          t.IsCheckedIn, t.CheckedInAt, t.CheckedInBy,
                                          m.Title AS MovieTitle, r.RoomName, st.StartTime,
                                          d.DetailId, d.SeatId, d.UnitPrice
                                   FROM Transactions t
                                   LEFT JOIN Showtimes st ON t.ShowtimeId = st.ShowtimeId
                                   LEFT JOIN Movies m ON st.MovieId = m.MovieId
                                   LEFT JOIN Rooms r ON st.RoomId = r.RoomId
                                   LEFT JOIN TransactionDetails d ON t.TransactionId = d.TransactionId
                                   WHERE t.UserId = @UserId
                                   ORDER BY t.BuyTime DESC, t.TransactionId DESC, d.DetailId ASC";
                string legacySql = @"SELECT t.TransactionId, t.UserId, t.ShowtimeId, t.BuyTime, t.TotalPrice,
                                            m.Title AS MovieTitle, r.RoomName, st.StartTime,
                                            d.DetailId, d.SeatId, d.UnitPrice
                                     FROM Transactions t
                                     LEFT JOIN Showtimes st ON t.ShowtimeId = st.ShowtimeId
                                     LEFT JOIN Movies m ON st.MovieId = m.MovieId
                                     LEFT JOIN Rooms r ON st.RoomId = r.RoomId
                                     LEFT JOIN TransactionDetails d ON t.TransactionId = d.TransactionId
                                     WHERE t.UserId = @UserId
                                     ORDER BY t.BuyTime DESC, t.TransactionId DESC, d.DetailId ASC";

                try
                {
                    ReadTransactionsQuery(conn, fullSql, userId, true, list, map);
                }
                catch (SqlException ex) when (ex.Number == 207)
                {
                    list.Clear();
                    map.Clear();
                    ReadTransactionsQuery(conn, legacySql, userId, false, list, map);
                }
            }
            return list;
        }

        private static void ReadTransactionsQuery(
            SqlConnection conn,
            string sql,
            string userId,
            bool hasExtendedCols,
            List<TransactionModel> list,
            Dictionary<int, TransactionModel> map)
        {
            using (SqlCommand cmd = new SqlCommand(sql, conn))
            {
                if (userId != null)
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

                            if (hasExtendedCols)
                            {
                                txModel.ComboSummary = r["ComboSummary"] == DBNull.Value ? null : r["ComboSummary"].ToString();
                                txModel.ComboTotal = r["ComboTotal"] == DBNull.Value ? 0m : Convert.ToDecimal(r["ComboTotal"]);
                                txModel.VoucherCode = r["VoucherCode"] == DBNull.Value ? null : r["VoucherCode"].ToString();
                                txModel.DiscountAmount = r["DiscountAmount"] == DBNull.Value ? 0m : Convert.ToDecimal(r["DiscountAmount"]);
                                txModel.IsCheckedIn = r["IsCheckedIn"] != DBNull.Value && Convert.ToBoolean(r["IsCheckedIn"]);
                                txModel.CheckedInAt = r["CheckedInAt"] == DBNull.Value ? (DateTime?)null : Convert.ToDateTime(r["CheckedInAt"]);
                                txModel.CheckedInBy = r["CheckedInBy"] == DBNull.Value ? null : r["CheckedInBy"].ToString();
                            }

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

        public TicketCheckInResultModel CheckInTicket(int transactionId, int? expectedShowtimeId, string staffName)
        {
            string safeStaff = string.IsNullOrWhiteSpace(staffName) ? "Server Console" : staffName.Trim();
            using (SqlConnection conn = new SqlConnection(_connectionString))
            {
                conn.Open();
                try
                {
                    int showtimeId = 0;
                    string customerName = null;
                    string movieTitle = null;
                    string roomName = null;
                    DateTime? startTime = null;
                    string comboSummary = null;
                    decimal totalPrice = 0m;
                    bool isCheckedIn = false;
                    DateTime? checkedInAt = null;
                    string checkedInBy = null;
                    List<string> seatIds = new List<string>();

                    string querySql = @"SELECT t.TransactionId, t.ShowtimeId, t.TotalPrice, t.ComboSummary,
                                               t.IsCheckedIn, t.CheckedInAt, t.CheckedInBy,
                                               ISNULL(NULLIF(LTRIM(RTRIM(u.FullName)), ''), u.Username) AS CustomerName,
                                               m.Title AS MovieTitle, r.RoomName, st.StartTime,
                                               d.SeatId
                                        FROM Transactions t
                                        LEFT JOIN Users u ON t.UserId = u.UserId
                                        LEFT JOIN Showtimes st ON t.ShowtimeId = st.ShowtimeId
                                        LEFT JOIN Movies m ON st.MovieId = m.MovieId
                                        LEFT JOIN Rooms r ON st.RoomId = r.RoomId
                                        LEFT JOIN TransactionDetails d ON t.TransactionId = d.TransactionId
                                        WHERE t.TransactionId = @TxId
                                        ORDER BY d.DetailId ASC";
                    bool found = false;
                    using (SqlCommand cmd = new SqlCommand(querySql, conn))
                    {
                        cmd.Parameters.AddWithValue("@TxId", transactionId);
                        using (SqlDataReader r = cmd.ExecuteReader())
                        {
                            while (r.Read())
                            {
                                if (!found)
                                {
                                    found = true;
                                    showtimeId = Convert.ToInt32(r["ShowtimeId"]);
                                    totalPrice = Convert.ToDecimal(r["TotalPrice"]);
                                    comboSummary = r["ComboSummary"] == DBNull.Value ? null : r["ComboSummary"].ToString();
                                    isCheckedIn = r["IsCheckedIn"] != DBNull.Value && Convert.ToBoolean(r["IsCheckedIn"]);
                                    checkedInAt = r["CheckedInAt"] == DBNull.Value ? (DateTime?)null : Convert.ToDateTime(r["CheckedInAt"]);
                                    checkedInBy = r["CheckedInBy"] == DBNull.Value ? null : r["CheckedInBy"].ToString();
                                    customerName = r["CustomerName"] == DBNull.Value ? "Khách hàng" : r["CustomerName"].ToString();
                                    movieTitle = r["MovieTitle"] == DBNull.Value ? ("Suất #" + showtimeId) : r["MovieTitle"].ToString();
                                    roomName = r["RoomName"] == DBNull.Value ? "-" : r["RoomName"].ToString();
                                    startTime = r["StartTime"] == DBNull.Value ? (DateTime?)null : Convert.ToDateTime(r["StartTime"]);
                                }
                                if (r["SeatId"] != DBNull.Value)
                                    seatIds.Add(CinemaPricingCatalog.FormatSeatWithTier(r["SeatId"].ToString()));
                            }
                        }
                    }

                    if (!found)
                    {
                        return new TicketCheckInResultModel
                        {
                            Status = TicketCheckInStatus.NOT_FOUND,
                            TransactionId = transactionId,
                            Message = $"Không tìm thấy vé với mã giao dịch #GD{transactionId}."
                        };
                    }

                    if (expectedShowtimeId.HasValue && showtimeId != expectedShowtimeId.Value)
                    {
                        return new TicketCheckInResultModel
                        {
                            Status = TicketCheckInStatus.SHOWTIME_MISMATCH,
                            TransactionId = transactionId,
                            Message = $"Mã QR không khớp suất chiếu của giao dịch #GD{transactionId}."
                        };
                    }

                    string seatsDisplay = seatIds.Count > 0 ? string.Join(", ", seatIds) : "-";

                    if (isCheckedIn)
                    {
                        return new TicketCheckInResultModel
                        {
                            Status = TicketCheckInStatus.ALREADY_USED,
                            TransactionId = transactionId,
                            CustomerName = customerName,
                            MovieTitle = movieTitle,
                            RoomName = roomName,
                            StartTime = startTime,
                            SeatsDisplay = seatsDisplay,
                            ComboSummary = comboSummary,
                            TotalPrice = totalPrice,
                            CheckedInAt = checkedInAt,
                            CheckedInBy = checkedInBy,
                            Message = $"CẢNH BÁO: Vé #GD{transactionId} ĐÃ ĐƯỢC SỬ DỤNG lúc {checkedInAt:HH:mm:ss dd/MM/yyyy} bởi {checkedInBy ?? "Nhân viên"}!"
                        };
                    }

                    // Cập nhật nguyên tử chống 2 máy quét trùng cùng thời điểm
                    DateTime? stampedTime = null;
                    string updateSql = @"UPDATE Transactions
                                         SET IsCheckedIn = 1, CheckedInAt = GETDATE(), CheckedInBy = @Staff
                                         OUTPUT INSERTED.CheckedInAt
                                         WHERE TransactionId = @TxId AND ISNULL(IsCheckedIn, 0) = 0";
                    using (SqlCommand upCmd = new SqlCommand(updateSql, conn))
                    {
                        upCmd.Parameters.AddWithValue("@Staff", safeStaff);
                        upCmd.Parameters.AddWithValue("@TxId", transactionId);
                        object res = upCmd.ExecuteScalar();
                        if (res != null && res != DBNull.Value)
                            stampedTime = Convert.ToDateTime(res);
                    }

                    if (!stampedTime.HasValue)
                    {
                        // Vừa bị quét bởi nhân viên khác trong tích tắc
                        return new TicketCheckInResultModel
                        {
                            Status = TicketCheckInStatus.ALREADY_USED,
                            TransactionId = transactionId,
                            CustomerName = customerName,
                            MovieTitle = movieTitle,
                            RoomName = roomName,
                            StartTime = startTime,
                            SeatsDisplay = seatsDisplay,
                            ComboSummary = comboSummary,
                            TotalPrice = totalPrice,
                            Message = $"CẢNH BÁO: Vé #GD{transactionId} vừa được soát bởi quầy khác!"
                        };
                    }

                    return new TicketCheckInResultModel
                    {
                        Status = TicketCheckInStatus.VALID_CHECKED_IN,
                        TransactionId = transactionId,
                        CustomerName = customerName,
                        MovieTitle = movieTitle,
                        RoomName = roomName,
                        StartTime = startTime,
                        SeatsDisplay = seatsDisplay,
                        ComboSummary = comboSummary,
                        TotalPrice = totalPrice,
                        CheckedInAt = stampedTime,
                        CheckedInBy = safeStaff,
                        Message = $"VÉ HỢP LỆ! Đã xác nhận vào rạp cho #GD{transactionId} ({seatsDisplay})."
                    };
                }
                catch (SqlException ex) when (ex.Number == 207)
                {
                    return new TicketCheckInResultModel
                    {
                        Status = TicketCheckInStatus.INVALID_FORMAT,
                        TransactionId = transactionId,
                        Message = "Database chưa chạy script nâng cấp MIGRATE_ADD_CINEMA_PRO.sql cho tính năng Check-in."
                    };
                }
            }
        }

        public MovieReviewSummaryModel GetMovieReviews(int movieId, string currentUserId)
        {
            MovieReviewSummaryModel summary = new MovieReviewSummaryModel { MovieId = movieId };
            using (SqlConnection conn = new SqlConnection(_connectionString))
            {
                conn.Open();
                int parsedCurrentUser;
                bool hasCurrentUser = int.TryParse(currentUserId, out parsedCurrentUser);
                if (hasCurrentUser)
                {
                    string checkPurchasedSql = @"SELECT COUNT(1)
                                                 FROM Transactions t
                                                 INNER JOIN Showtimes st ON t.ShowtimeId = st.ShowtimeId
                                                 WHERE t.UserId = @UserId AND st.MovieId = @MovieId";
                    using (SqlCommand cmd = new SqlCommand(checkPurchasedSql, conn))
                    {
                        cmd.Parameters.AddWithValue("@UserId", parsedCurrentUser);
                        cmd.Parameters.AddWithValue("@MovieId", movieId);
                        summary.UserHasPurchased = Convert.ToInt32(cmd.ExecuteScalar()) > 0;
                    }
                }

                try
                {
                    string sql = @"SELECT r.ReviewId, r.MovieId, r.UserId, r.Username, r.FullName,
                                          r.Rating, r.Comment, r.CreatedAt, r.UpdatedAt,
                                          CASE WHEN EXISTS (
                                              SELECT 1
                                              FROM Transactions t
                                              INNER JOIN Showtimes st ON t.ShowtimeId = st.ShowtimeId
                                              WHERE t.UserId = r.UserId AND st.MovieId = r.MovieId
                                          ) THEN 1 ELSE 0 END AS HasPurchased
                                   FROM MovieReviews r
                                   WHERE r.MovieId = @MovieId
                                   ORDER BY r.UpdatedAt DESC, r.ReviewId DESC";
                    using (SqlCommand cmd = new SqlCommand(sql, conn))
                    {
                        cmd.Parameters.AddWithValue("@MovieId", movieId);
                        using (SqlDataReader rd = cmd.ExecuteReader())
                        {
                            while (rd.Read())
                            {
                                summary.Reviews.Add(new MovieReviewModel
                                {
                                    ReviewId = Convert.ToInt32(rd["ReviewId"]),
                                    MovieId = Convert.ToInt32(rd["MovieId"]),
                                    UserId = rd["UserId"].ToString(),
                                    Username = rd["Username"].ToString(),
                                    FullName = rd["FullName"] == DBNull.Value ? rd["Username"].ToString() : rd["FullName"].ToString(),
                                    Rating = Convert.ToInt32(rd["Rating"]),
                                    Comment = rd["Comment"] == DBNull.Value ? string.Empty : rd["Comment"].ToString(),
                                    HasPurchasedTicket = Convert.ToInt32(rd["HasPurchased"]) == 1,
                                    CreatedAt = Convert.ToDateTime(rd["CreatedAt"]),
                                    UpdatedAt = Convert.ToDateTime(rd["UpdatedAt"])
                                });
                            }
                        }
                    }
                }
                catch (SqlException ex) when (ex.Number == 208)
                {
                    return summary;
                }
            }

            summary.ReviewCount = summary.Reviews.Count;
            summary.AverageRating = summary.ReviewCount > 0
                ? Math.Round(summary.Reviews.Average(x => x.Rating), 1)
                : 0.0;
            return summary;
        }

        public bool AddOrUpdateMovieReview(string userId, int movieId, int rating, string comment, out MovieReviewModel savedReview, out string errorMessage)
        {
            savedReview = null;
            errorMessage = null;

            int parsedUserId;
            if (!int.TryParse(userId, out parsedUserId))
            {
                errorMessage = "Tài khoản không hợp lệ để đánh giá phim.";
                return false;
            }
            if (rating < 1 || rating > 5)
            {
                errorMessage = "Điểm đánh giá phải từ 1 đến 5 sao.";
                return false;
            }

            string cleanComment = string.IsNullOrWhiteSpace(comment) ? string.Empty : comment.Trim();
            if (cleanComment.Length > 1000)
                cleanComment = cleanComment.Substring(0, 1000);

            string username;
            string fullName;
            string email;
            if (!TryGetUserContactById(userId, out username, out fullName, out email))
            {
                errorMessage = "Không tìm thấy thông tin người dùng.";
                return false;
            }
            if (string.IsNullOrWhiteSpace(fullName))
                fullName = username;

            using (SqlConnection conn = new SqlConnection(_connectionString))
            {
                conn.Open();
                try
                {
                    string upsertSql = @"
IF EXISTS (SELECT 1 FROM MovieReviews WHERE MovieId = @MovieId AND UserId = @UserId)
BEGIN
    UPDATE MovieReviews
    SET Rating = @Rating, Comment = @Comment, FullName = @FullName, UpdatedAt = GETDATE()
    WHERE MovieId = @MovieId AND UserId = @UserId;
END
ELSE
BEGIN
    INSERT INTO MovieReviews (MovieId, UserId, Username, FullName, Rating, Comment, CreatedAt, UpdatedAt)
    VALUES (@MovieId, @UserId, @Username, @FullName, @Rating, @Comment, GETDATE(), GETDATE());
END

SELECT TOP 1 r.ReviewId, r.MovieId, r.UserId, r.Username, r.FullName, r.Rating, r.Comment, r.CreatedAt, r.UpdatedAt,
       CASE WHEN EXISTS (
           SELECT 1 FROM Transactions t INNER JOIN Showtimes st ON t.ShowtimeId = st.ShowtimeId
           WHERE t.UserId = r.UserId AND st.MovieId = r.MovieId
       ) THEN 1 ELSE 0 END AS HasPurchased
FROM MovieReviews r
WHERE r.MovieId = @MovieId AND r.UserId = @UserId;";

                    using (SqlCommand cmd = new SqlCommand(upsertSql, conn))
                    {
                        cmd.Parameters.AddWithValue("@MovieId", movieId);
                        cmd.Parameters.AddWithValue("@UserId", parsedUserId);
                        cmd.Parameters.AddWithValue("@Username", username);
                        cmd.Parameters.AddWithValue("@FullName", fullName);
                        cmd.Parameters.AddWithValue("@Rating", rating);
                        cmd.Parameters.AddWithValue("@Comment", cleanComment);

                        using (SqlDataReader rd = cmd.ExecuteReader())
                        {
                            if (rd.Read())
                            {
                                savedReview = new MovieReviewModel
                                {
                                    ReviewId = Convert.ToInt32(rd["ReviewId"]),
                                    MovieId = Convert.ToInt32(rd["MovieId"]),
                                    UserId = rd["UserId"].ToString(),
                                    Username = rd["Username"].ToString(),
                                    FullName = rd["FullName"] == DBNull.Value ? username : rd["FullName"].ToString(),
                                    Rating = Convert.ToInt32(rd["Rating"]),
                                    Comment = rd["Comment"] == DBNull.Value ? string.Empty : rd["Comment"].ToString(),
                                    HasPurchasedTicket = Convert.ToInt32(rd["HasPurchased"]) == 1,
                                    CreatedAt = Convert.ToDateTime(rd["CreatedAt"]),
                                    UpdatedAt = Convert.ToDateTime(rd["UpdatedAt"])
                                };
                            }
                        }
                    }

                    return savedReview != null;
                }
                catch (SqlException ex) when (ex.Number == 208)
                {
                    errorMessage = "Database chưa có bảng MovieReviews. Hãy chạy MIGRATE_ADD_CINEMA_PRO.sql.";
                    return false;
                }
            }
        }

        public RevenueDashboardModel GetRevenueReport()
        {
            RevenueDashboardModel report = new RevenueDashboardModel();
            using (SqlConnection conn = new SqlConnection(_connectionString))
            {
                conn.Open();

                // 1. Lấy tất cả giao dịch (tối đa 500 giao dịch gần nhất đủ thống kê chuẩn)
                List<TransactionModel> allTx = new List<TransactionModel>();
                Dictionary<int, TransactionModel> map = new Dictionary<int, TransactionModel>();
                string fullTxSql = @"SELECT t.TransactionId, ISNULL(u.Username, CAST(t.UserId AS NVARCHAR(50))) AS UserId,
                                            t.ShowtimeId, t.BuyTime, t.TotalPrice,
                                            t.ComboSummary, t.ComboTotal, t.VoucherCode, t.DiscountAmount,
                                            t.IsCheckedIn, t.CheckedInAt, t.CheckedInBy,
                                            m.Title AS MovieTitle, r.RoomName, st.StartTime,
                                            d.DetailId, d.SeatId, d.UnitPrice
                                     FROM Transactions t
                                     LEFT JOIN Users u ON t.UserId = u.UserId
                                     LEFT JOIN Showtimes st ON t.ShowtimeId = st.ShowtimeId
                                     LEFT JOIN Movies m ON st.MovieId = m.MovieId
                                     LEFT JOIN Rooms r ON st.RoomId = r.RoomId
                                     LEFT JOIN TransactionDetails d ON t.TransactionId = d.TransactionId
                                     ORDER BY t.BuyTime DESC, t.TransactionId DESC, d.DetailId ASC";
                string legacyTxSql = @"SELECT t.TransactionId, ISNULL(u.Username, CAST(t.UserId AS NVARCHAR(50))) AS UserId,
                                              t.ShowtimeId, t.BuyTime, t.TotalPrice,
                                              m.Title AS MovieTitle, r.RoomName, st.StartTime,
                                              d.DetailId, d.SeatId, d.UnitPrice
                                       FROM Transactions t
                                       LEFT JOIN Users u ON t.UserId = u.UserId
                                       LEFT JOIN Showtimes st ON t.ShowtimeId = st.ShowtimeId
                                       LEFT JOIN Movies m ON st.MovieId = m.MovieId
                                       LEFT JOIN Rooms r ON st.RoomId = r.RoomId
                                       LEFT JOIN TransactionDetails d ON t.TransactionId = d.TransactionId
                                       ORDER BY t.BuyTime DESC, t.TransactionId DESC, d.DetailId ASC";

                try
                {
                    ReadTransactionsQuery(conn, fullTxSql, null, true, allTx, map);
                }
                catch (SqlException ex) when (ex.Number == 207)
                {
                    allTx.Clear();
                    map.Clear();
                    ReadTransactionsQuery(conn, legacyTxSql, null, false, allTx, map);
                }

                report.TotalTransactions = allTx.Count;
                report.CheckedInTransactions = allTx.Count(t => t.IsCheckedIn);
                report.TotalRevenue = allTx.Sum(t => t.TotalPrice);
                report.ComboRevenue = allTx.Sum(t => t.ComboTotal);
                report.TotalDiscount = allTx.Sum(t => t.DiscountAmount);
                report.TicketRevenue = allTx.Sum(t => t.Details != null ? t.Details.Sum(d => d.UnitPrice) : 0m);
                report.TotalTicketsSold = allTx.Sum(t => t.Details != null ? t.Details.Count : 0);
                report.RecentTransactions = allTx.Take(100).ToList();

                // 2. Top phim theo doanh thu
                Dictionary<string, MovieRevenueStat> movieMap = new Dictionary<string, MovieRevenueStat>(StringComparer.OrdinalIgnoreCase);
                foreach (TransactionModel tx in allTx)
                {
                    string title = !string.IsNullOrWhiteSpace(tx.MovieTitle) ? tx.MovieTitle : ("Suất #" + tx.ShowtimeId);
                    MovieRevenueStat stat;
                    if (!movieMap.TryGetValue(title, out stat))
                    {
                        stat = new MovieRevenueStat { MovieTitle = title };
                        movieMap[title] = stat;
                    }
                    stat.TicketsSold += tx.Details != null ? tx.Details.Count : 0;
                    stat.Revenue += tx.TotalPrice;
                }
                report.TopMovies = movieMap.Values.OrderByDescending(x => x.Revenue).Take(6).ToList();

                // 3. Doanh thu 7 ngày gần nhất
                DateTime startDay = DateTime.Today.AddDays(-6);
                for (int i = 0; i < 7; i++)
                {
                    DateTime day = startDay.AddDays(i);
                    List<TransactionModel> dayTxs = allTx.Where(t => t.BuyTime.Date == day).ToList();
                    report.DailyRevenues.Add(new DailyRevenueStat
                    {
                        Date = day,
                        TicketRevenue = dayTxs.Sum(t => t.Details != null ? t.Details.Sum(d => d.UnitPrice) : 0m),
                        ComboRevenue = dayTxs.Sum(t => t.ComboTotal),
                        TotalRevenue = dayTxs.Sum(t => t.TotalPrice),
                        TransactionsCount = dayTxs.Count
                    });
                }

                // 4. Tỷ lệ lấp đầy từng phòng chiếu từ SeatReservations
                string roomSql = @"SELECT r.RoomName,
                                          COUNT(sr.SeatId) AS TotalSeats,
                                          SUM(CASE WHEN sr.Status = 2 THEN 1 ELSE 0 END) AS SoldSeats
                                   FROM Rooms r
                                   LEFT JOIN Showtimes st ON r.RoomId = st.RoomId
                                   LEFT JOIN SeatReservations sr ON st.ShowtimeId = sr.ShowtimeId
                                   GROUP BY r.RoomName
                                   ORDER BY r.RoomName";
                int totalSeatsAll = 0;
                int soldSeatsAll = 0;
                using (SqlCommand cmd = new SqlCommand(roomSql, conn))
                using (SqlDataReader r = cmd.ExecuteReader())
                {
                    while (r.Read())
                    {
                        int total = r["TotalSeats"] == DBNull.Value ? 0 : Convert.ToInt32(r["TotalSeats"]);
                        int sold = r["SoldSeats"] == DBNull.Value ? 0 : Convert.ToInt32(r["SoldSeats"]);
                        totalSeatsAll += total;
                        soldSeatsAll += sold;
                        report.RoomStats.Add(new RoomOccupancyStat
                        {
                            RoomName = r["RoomName"].ToString(),
                            TotalSeats = total,
                            SoldSeats = sold,
                            OccupancyPercent = total > 0 ? Math.Round(sold * 100.0 / total, 1) : 0.0
                        });
                    }
                }
                report.OverallOccupancyPercent = totalSeatsAll > 0 ? Math.Round(soldSeatsAll * 100.0 / totalSeatsAll, 1) : 0.0;
            }
            return report;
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
                        DateTime currentStartTime;
                        decimal currentTicketPrice;
                        string selectSql = "SELECT MovieId, RoomId, StartTime, TicketPrice FROM Showtimes WITH (UPDLOCK, ROWLOCK) WHERE ShowtimeId = @ShowtimeId";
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
                                currentStartTime = Convert.ToDateTime(r["StartTime"]);
                                currentTicketPrice = Convert.ToDecimal(r["TicketPrice"]);
                            }
                        }

                        string busySql = @"SELECT COUNT(1) FROM SeatReservations WITH (UPDLOCK, HOLDLOCK) WHERE ShowtimeId = @ShowtimeId AND Status > 0";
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

                        if (busyCount > 0 && ticketPrice != currentTicketPrice)
                        {
                            SafeRollback(tx);
                            errorMessage = "Suất chiếu đang có ghế được giữ hoặc đã bán, không thể thay đổi giá vé để tránh lệch giá thanh toán.";
                            return false;
                        }

                        bool roomOrTimeChanged = roomId != currentRoomId ||
                            Math.Abs((startTime - currentStartTime).TotalMinutes) >= 1.0;

                        if (roomOrTimeChanged)
                        {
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
        /// Danh sách khung giờ chiếu chuẩn hằng ngày theo mẫu rạp phim (CGV/Lotte).
        /// </summary>
        public static List<DailyShowtimeTemplate> GetStandardDailyScheduleSlots()
        {
            return new List<DailyShowtimeTemplate>
            {
                new DailyShowtimeTemplate(9, 30, 75000m),
                new DailyShowtimeTemplate(12, 15, 85000m),
                new DailyShowtimeTemplate(15, 0, 90000m),
                new DailyShowtimeTemplate(17, 45, 110000m),
                new DailyShowtimeTemplate(20, 15, 105000m),
                new DailyShowtimeTemplate(22, 45, 85000m)
            };
        }

        /// <summary>
        /// Ủy quyền sang CinemaPricingCatalog.IsComingSoonMovie để thống nhất quy tắc giữa Server và Client.
        /// </summary>
        public static bool IsComingSoonMovie(string title, string releaseDate)
        {
            return CinemaPricingCatalog.IsComingSoonMovie(title, releaseDate);
        }

        /// <summary>
        /// Đảm bảo mỗi phim Đang chiếu trong bảng Movies đều có đủ 6 khung giờ chuẩn mỗi ngày
        /// trong cửa sổ cuốn chiếu [Hôm nay .. Hôm nay + daysAhead - 1].
        /// Tương thích với trigger TRG_Showtimes_AfterInsert_InitSeats (dùng SCOPE_IDENTITY + sp_getapplock).
        /// Idempotent: không trùng lặp, không xóa hay sửa suất chiếu/vé đã bán.
        /// </summary>
        public int EnsureDailyShowtimesSchedule(int daysAhead = 7)
        {
            if (daysAhead <= 0)
                daysAhead = 7;

            DateTime today = DateTime.Today;
            List<DailyShowtimeTemplate> templates = GetStandardDailyScheduleSlots();

            using (SqlConnection conn = new SqlConnection(_connectionString))
            {
                conn.Open();
                using (SqlTransaction tx = conn.BeginTransaction(IsolationLevel.ReadCommitted))
                {
                    try
                    {
                        using (SqlCommand cmdLock = new SqlCommand(
                            @"DECLARE @res INT;
                              EXEC @res = sp_getapplock
                                @Resource = N'TicketBooking_EnsureDailyShowtimes',
                                @LockMode = 'Exclusive',
                                @LockOwner = 'Transaction',
                                @LockTimeout = 15000;
                              SELECT @res;",
                            conn,
                            tx))
                        {
                            object lockObj = cmdLock.ExecuteScalar();
                            int lockRes = lockObj != null && lockObj != DBNull.Value ? Convert.ToInt32(lockObj) : -999;
                            if (lockRes < 0)
                            {
                                SafeRollback(tx);
                                return 0;
                            }
                        }

                        List<int> movieIds = new List<int>();
                        try
                        {
                            using (SqlCommand cmdMovies = new SqlCommand(
                                "SELECT MovieId, Title, ReleaseDate FROM Movies ORDER BY MovieId",
                                conn,
                                tx))
                            using (SqlDataReader r = cmdMovies.ExecuteReader())
                            {
                                while (r.Read())
                                {
                                    int mid = Convert.ToInt32(r["MovieId"]);
                                    string title = r["Title"] == DBNull.Value ? string.Empty : r["Title"].ToString();
                                    string releaseDate = r["ReleaseDate"] == DBNull.Value ? string.Empty : r["ReleaseDate"].ToString();
                                    if (!CinemaPricingCatalog.IsComingSoonMovie(title, releaseDate))
                                    {
                                        movieIds.Add(mid);
                                    }
                                }
                            }
                        }
                        catch (SqlException ex) when (ex.Number == 207)
                        {
                            movieIds.Clear();
                            using (SqlCommand cmdMoviesFallback = new SqlCommand(
                                "SELECT MovieId, Title FROM Movies ORDER BY MovieId",
                                conn,
                                tx))
                            using (SqlDataReader r = cmdMoviesFallback.ExecuteReader())
                            {
                                while (r.Read())
                                {
                                    int mid = Convert.ToInt32(r["MovieId"]);
                                    string title = r["Title"] == DBNull.Value ? string.Empty : r["Title"].ToString();
                                    if (!CinemaPricingCatalog.IsComingSoonMovie(title, null))
                                    {
                                        movieIds.Add(mid);
                                    }
                                }
                            }
                        }

                        List<RoomModel> rooms = new List<RoomModel>();
                        using (SqlCommand cmdRooms = new SqlCommand("SELECT RoomId, RoomName, TotalSeats FROM Rooms ORDER BY RoomId", conn, tx))
                        using (SqlDataReader r = cmdRooms.ExecuteReader())
                        {
                            while (r.Read())
                            {
                                rooms.Add(new RoomModel
                                {
                                    RoomId = Convert.ToInt32(r["RoomId"]),
                                    RoomName = r["RoomName"].ToString(),
                                    TotalSeats = Convert.ToInt32(r["TotalSeats"])
                                });
                            }
                        }

                        if (movieIds.Count == 0 || rooms.Count == 0)
                        {
                            tx.Commit();
                            return 0;
                        }

                        HashSet<string> existingKeys = new HashSet<string>(StringComparer.Ordinal);
                        using (SqlCommand cmdExisting = new SqlCommand(
                            "SELECT MovieId, StartTime FROM Showtimes WHERE StartTime >= @Today",
                            conn,
                            tx))
                        {
                            cmdExisting.Parameters.AddWithValue("@Today", today);
                            using (SqlDataReader r = cmdExisting.ExecuteReader())
                            {
                                while (r.Read())
                                {
                                    int mid = Convert.ToInt32(r["MovieId"]);
                                    DateTime st = Convert.ToDateTime(r["StartTime"]);
                                    existingKeys.Add(mid + "|" + st.ToString("yyyy-MM-dd HH:mm"));
                                }
                            }
                        }

                        int insertedCount = 0;
                        using (SqlCommand cmdInsertShowtime = new SqlCommand(
                            @"INSERT INTO Showtimes (MovieId, RoomId, StartTime, TicketPrice)
                              VALUES (@MovieId, @RoomId, @StartTime, @TicketPrice);
                              SELECT CAST(SCOPE_IDENTITY() AS INT);",
                            conn,
                            tx))
                        using (SqlCommand cmdInitSeatsFallback = new SqlCommand(
                            @"INSERT INTO SeatReservations (ShowtimeId, SeatId, Status, LockedBy, UnlockTime)
                              SELECT @ShowtimeId, s.SeatId, 0, NULL, NULL
                              FROM Seats s
                              WHERE s.RoomId = @RoomId
                                AND NOT EXISTS (
                                    SELECT 1 FROM SeatReservations sr
                                    WHERE sr.ShowtimeId = @ShowtimeId AND sr.SeatId = s.SeatId
                                );",
                            conn,
                            tx))
                        {
                            cmdInsertShowtime.CommandTimeout = 60;
                            cmdInitSeatsFallback.CommandTimeout = 60;

                            cmdInsertShowtime.Parameters.Add("@MovieId", SqlDbType.Int);
                            cmdInsertShowtime.Parameters.Add("@RoomId", SqlDbType.Int);
                            cmdInsertShowtime.Parameters.Add("@StartTime", SqlDbType.DateTime);
                            SqlParameter priceParam = cmdInsertShowtime.Parameters.Add("@TicketPrice", SqlDbType.Decimal);
                            priceParam.Precision = 18;
                            priceParam.Scale = 0;

                            cmdInitSeatsFallback.Parameters.Add("@ShowtimeId", SqlDbType.Int);
                            cmdInitSeatsFallback.Parameters.Add("@RoomId", SqlDbType.Int);

                            for (int dayOffset = 0; dayOffset < daysAhead; dayOffset++)
                            {
                                DateTime targetDate = today.AddDays(dayOffset);
                                for (int mIdx = 0; mIdx < movieIds.Count; mIdx++)
                                {
                                    int movieId = movieIds[mIdx];
                                    for (int sIdx = 0; sIdx < templates.Count; sIdx++)
                                    {
                                        DailyShowtimeTemplate slot = templates[sIdx];
                                        DateTime startTime = targetDate.AddHours(slot.Hour).AddMinutes(slot.Minute);
                                        string key = movieId + "|" + startTime.ToString("yyyy-MM-dd HH:mm");

                                        if (existingKeys.Contains(key))
                                            continue;

                                        RoomModel room = rooms[(movieId + sIdx) % rooms.Count];
                                        decimal ticketPrice = slot.BasePrice;
                                        if (room.RoomName != null &&
                                            room.RoomName.IndexOf("IMAX", StringComparison.OrdinalIgnoreCase) >= 0 &&
                                            ticketPrice < 120000m)
                                        {
                                            ticketPrice += 15000m;
                                        }

                                        cmdInsertShowtime.Parameters["@MovieId"].Value = movieId;
                                        cmdInsertShowtime.Parameters["@RoomId"].Value = room.RoomId;
                                        cmdInsertShowtime.Parameters["@StartTime"].Value = startTime;
                                        cmdInsertShowtime.Parameters["@TicketPrice"].Value = ticketPrice;

                                        object scalar = cmdInsertShowtime.ExecuteScalar();
                                        int newShowtimeId = scalar != null && scalar != DBNull.Value
                                            ? Convert.ToInt32(scalar)
                                            : 0;

                                        if (newShowtimeId > 0)
                                        {
                                            cmdInitSeatsFallback.Parameters["@ShowtimeId"].Value = newShowtimeId;
                                            cmdInitSeatsFallback.Parameters["@RoomId"].Value = room.RoomId;
                                            cmdInitSeatsFallback.ExecuteNonQuery();
                                        }

                                        existingKeys.Add(key);
                                        insertedCount++;
                                    }
                                }
                            }
                        }

                        tx.Commit();
                        return insertedCount;
                    }
                    catch
                    {
                        SafeRollback(tx);
                        throw;
                    }
                }
            }
        }

        /// <summary>
        /// Giữ tương thích ngược với caller cũ: tự động đảm bảo đủ lịch chiếu 7 ngày cuốn chiếu.
        /// </summary>
        public int RefreshStaleShowtimesToToday()
        {
            return EnsureDailyShowtimesSchedule(7);
        }
    }

    public sealed class DailyShowtimeTemplate
    {
        public int Hour { get; private set; }
        public int Minute { get; private set; }
        public decimal BasePrice { get; private set; }

        public DailyShowtimeTemplate(int hour, int minute, decimal basePrice)
        {
            Hour = hour;
            Minute = minute;
            BasePrice = basePrice;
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