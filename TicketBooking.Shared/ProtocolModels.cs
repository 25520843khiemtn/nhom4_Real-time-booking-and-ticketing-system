using System;
using System.Collections.Generic;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace TicketBooking.Shared
{
    public static class MessageTypes
    {
        public const string PING = "PING";
        public const string LOGIN = "LOGIN";
        public const string REGISTER = "REGISTER";
        public const string REQUEST_REGISTER_OTP = "REQUEST_REGISTER_OTP";
        public const string VERIFY_REGISTER_OTP = "VERIFY_REGISTER_OTP";
        public const string REQUEST_RESET_PASSWORD_OTP = "REQUEST_RESET_PASSWORD_OTP";
        public const string RESET_PASSWORD_WITH_OTP = "RESET_PASSWORD_WITH_OTP";
        public const string GET_MOVIES = "GET_MOVIES";
        public const string GET_SHOWTIMES = "GET_SHOWTIMES";
        public const string GET_SEATS = "GET_SEATS";
        public const string HOLD_SEAT = "HOLD_SEAT";
        public const string CANCEL_HOLD = "CANCEL_HOLD";
        public const string BUY_TICKET = "BUY_TICKET";
        public const string GET_HISTORY = "GET_HISTORY";
        public const string SEAT_UPDATED = "SEAT_UPDATED";
        public const string AI_CHAT = "AI_CHAT";

        // Thanh toán xác nhận qua mã QR điện thoại
        public const string CREATE_PAYMENT_QR = "CREATE_PAYMENT_QR";
        public const string GET_PAYMENT_STATUS = "GET_PAYMENT_STATUS";
        public const string CANCEL_PAYMENT_QR = "CANCEL_PAYMENT_QR";
        public const string PAYMENT_UPDATED = "PAYMENT_UPDATED";

        // Đánh giá phim & Chấm điểm sao
        public const string GET_MOVIE_REVIEWS = "GET_MOVIE_REVIEWS";
        public const string ADD_MOVIE_REVIEW = "ADD_MOVIE_REVIEW";

        // Live Presence (số người cùng xem suất chiếu / bộ phim) & Thông báo đẩy từ Server
        public const string VIEW_SHOWTIME = "VIEW_SHOWTIME";
        public const string WATCHERS_UPDATED = "WATCHERS_UPDATED";
        public const string VIEW_MOVIE = "VIEW_MOVIE";
        public const string MOVIE_WATCHERS_UPDATED = "MOVIE_WATCHERS_UPDATED";
        public const string SYSTEM_ANNOUNCEMENT = "SYSTEM_ANNOUNCEMENT";

        // Phòng chat cộng đồng real-time theo từng bộ phim
        public const string JOIN_MOVIE_CHAT = "JOIN_MOVIE_CHAT";
        public const string SEND_MOVIE_CHAT = "SEND_MOVIE_CHAT";
        public const string MOVIE_CHAT_MESSAGE = "MOVIE_CHAT_MESSAGE";

        // Protocol v2: Đồng bộ liên Server (Multi-Server)
        public const string SERVER_SYNC_SEAT = "SERVER_SYNC_SEAT";
        public const string SERVER_SYNC_CHAT = "SERVER_SYNC_CHAT";
        public const string SERVER_SYNC_ANNOUNCEMENT = "SERVER_SYNC_ANNOUNCEMENT";
        public const string SERVER_SYNC_WATCHERS = "SERVER_SYNC_WATCHERS";
        public const string SERVER_HEARTBEAT = "SERVER_HEARTBEAT";
    }

    public static class ResponseStatus
    {
        public const string SUCCESS = "SUCCESS";
        public const string ERROR = "ERROR";
    }

    public enum SeatStatus
    {
        Available = 0,
        Held = 1,
        Sold = 2
    }

    public static class Base64Helper
    {
        public static string Encode(string plainText)
        {
            if (string.IsNullOrEmpty(plainText)) return string.Empty;
            byte[] bytes = Encoding.UTF8.GetBytes(plainText);
            return Convert.ToBase64String(bytes);
        }

        public static string Decode(string base64Text)
        {
            if (string.IsNullOrEmpty(base64Text)) return string.Empty;
            byte[] bytes = Convert.FromBase64String(base64Text);
            return Encoding.UTF8.GetString(bytes);
        }
    }

    public class ProtocolMessage
    {
        public string MessageType { get; set; }
        public string RequestId { get; set; }
        public string UserId { get; set; }
        public string ServerId { get; set; }
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public string PeerToken { get; set; }
        public JToken Data { get; set; }
        public string Status { get; set; }

        public ProtocolMessage()
        {
            RequestId = Guid.NewGuid().ToString();
        }

        public T GetData<T>()
        {
            if (Data == null || Data.Type == JTokenType.Null) return default(T);
            return Data.ToObject<T>();
        }

        public static ProtocolMessage CreateResponse(string messageType, string requestId, string status, object dataObj, string userId = null, string serverId = null)
        {
            return new ProtocolMessage
            {
                MessageType = messageType,
                RequestId = requestId,
                UserId = userId,
                ServerId = serverId,
                Status = status,
                Data = dataObj != null ? JToken.FromObject(dataObj) : null
            };
        }
    }

    public class LoginPayload
    {
        public string Username { get; set; }
        public string Password { get; set; }
    }

    public class RegisterPayload
    {
        public string Username { get; set; }
        public string Password { get; set; }
        public string FullName { get; set; }
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public string Email { get; set; }
    }

    public class VerifyRegisterOtpPayload
    {
        public string Email { get; set; }
        public string OtpCode { get; set; }
    }

    public class RequestResetPasswordOtpPayload
    {
        public string Email { get; set; }
    }

    public class ResetPasswordWithOtpPayload
    {
        public string Email { get; set; }
        public string OtpCode { get; set; }
        public string NewPassword { get; set; }
    }

    public class MovieModel
    {
        public int MovieId { get; set; }
        public string Title { get; set; }
        public int DurationMinutes { get; set; }
        public string Genre { get; set; }
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public string Director { get; set; }
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public string Cast { get; set; }
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public string ReleaseDate { get; set; }
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public string Language { get; set; }
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public string AgeRating { get; set; }
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public string AgeRatingDesc { get; set; }
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public string Description { get; set; }
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public string PosterFile { get; set; }
    }

    public class ShowtimeModel
    {
        public int ShowtimeId { get; set; }
        public int MovieId { get; set; }
        public string RoomName { get; set; }
        public DateTime StartTime { get; set; }
        public decimal TicketPrice { get; set; }
    }

    public class SeatModel
    {
        public int ShowtimeId { get; set; }
        public string SeatId { get; set; }
        public SeatStatus Status { get; set; }
        public string LockedBy { get; set; }
        public DateTime? UnlockTime { get; set; }
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public double? RemainingSeconds { get; set; }
    }

    public class GetShowtimesPayload
    {
        public int MovieId { get; set; }
    }

    public class GetSeatsPayload
    {
        public int ShowtimeId { get; set; }
    }

    public class SeatActionPayload
    {
        public int ShowtimeId { get; set; }
        public string SeatId { get; set; }
    }

    public class ComboOrderItem
    {
        public string ItemCode { get; set; }
        public int Quantity { get; set; }
    }

    public class BuyTicketPayload
    {
        public int ShowtimeId { get; set; }
        public string SeatId { get; set; }
        public List<string> SeatIds { get; set; }
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public List<ComboOrderItem> Combos { get; set; }
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public string VoucherCode { get; set; }
    }

    public class TransactionDetailModel
    {
        public int DetailId { get; set; }
        public int TransactionId { get; set; }
        public string SeatId { get; set; }
        public decimal UnitPrice { get; set; }
    }

    public class TransactionModel
    {
        public int TransactionId { get; set; }
        public string UserId { get; set; }
        public int ShowtimeId { get; set; }
        public DateTime BuyTime { get; set; }
        public decimal TotalPrice { get; set; }
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public string MovieTitle { get; set; }
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public string RoomName { get; set; }
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public DateTime? StartTime { get; set; }
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public string ComboSummary { get; set; }
        [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
        public decimal ComboTotal { get; set; }
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public string VoucherCode { get; set; }
        [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
        public decimal DiscountAmount { get; set; }
        [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
        public bool IsCheckedIn { get; set; }
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public DateTime? CheckedInAt { get; set; }
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public string CheckedInBy { get; set; }
        public List<TransactionDetailModel> Details { get; set; }

        public TransactionModel()
        {
            Details = new List<TransactionDetailModel>();
        }
    }

    public class SeatUpdatedPayload
    {
        public int ShowtimeId { get; set; }
        public SeatModel Seat { get; set; }
        public string Reason { get; set; }
    }

    public class AiChatPayload
    {
        public string Prompt { get; set; }
    }

    public static class PaymentQrStatus
    {
        public const string PENDING = "PENDING";
        public const string PAID = "PAID";
        public const string CANCELLED = "CANCELLED";
        public const string FAILED = "FAILED";
        public const string EXPIRED = "EXPIRED";
    }

    public class CreatePaymentQrPayload
    {
        public int ShowtimeId { get; set; }
        public List<string> SeatIds { get; set; }
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public List<ComboOrderItem> Combos { get; set; }
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public string VoucherCode { get; set; }
    }

    public class PaymentQrActionPayload
    {
        public string PaymentToken { get; set; }
    }

    public class PaymentQrInfoModel
    {
        public string PaymentToken { get; set; }
        public string PaymentUrl { get; set; }
        public string Status { get; set; }
        public int ShowtimeId { get; set; }
        public string MovieTitle { get; set; }
        public string RoomName { get; set; }
        public DateTime StartTime { get; set; }
        public List<string> SeatIds { get; set; }
        public decimal TotalPrice { get; set; }
        [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
        public decimal TicketSubtotal { get; set; }
        [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
        public decimal ComboTotal { get; set; }
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public string ComboSummary { get; set; }
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public string VoucherCode { get; set; }
        [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
        public decimal DiscountAmount { get; set; }
        public double RemainingSeconds { get; set; }
        public string Message { get; set; }
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public TransactionModel Transaction { get; set; }
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public List<SeatModel> Seats { get; set; }

        public PaymentQrInfoModel()
        {
            SeatIds = new List<string>();
        }
    }

    public static class TicketCheckInStatus
    {
        public const string VALID_CHECKED_IN = "VALID_CHECKED_IN";
        public const string ALREADY_USED = "ALREADY_USED";
        public const string NOT_FOUND = "NOT_FOUND";
        public const string INVALID_FORMAT = "INVALID_FORMAT";
        public const string SHOWTIME_MISMATCH = "SHOWTIME_MISMATCH";
    }

    public class TicketCheckInResultModel
    {
        public string Status { get; set; }
        public string Message { get; set; }
        public int TransactionId { get; set; }
        public string CustomerName { get; set; }
        public string MovieTitle { get; set; }
        public string RoomName { get; set; }
        public DateTime? StartTime { get; set; }
        public string SeatsDisplay { get; set; }
        public string ComboSummary { get; set; }
        public decimal TotalPrice { get; set; }
        public DateTime? CheckedInAt { get; set; }
        public string CheckedInBy { get; set; }
    }

    public class GetMovieReviewsPayload
    {
        public int MovieId { get; set; }
    }

    public class AddMovieReviewPayload
    {
        public int MovieId { get; set; }
        public int Rating { get; set; }
        public string Comment { get; set; }
    }

    public class MovieReviewModel
    {
        public int ReviewId { get; set; }
        public int MovieId { get; set; }
        public string UserId { get; set; }
        public string Username { get; set; }
        public string FullName { get; set; }
        public int Rating { get; set; }
        public string Comment { get; set; }
        public bool HasPurchasedTicket { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime UpdatedAt { get; set; }
    }

    public class MovieReviewSummaryModel
    {
        public int MovieId { get; set; }
        public double AverageRating { get; set; }
        public int ReviewCount { get; set; }
        public bool UserHasPurchased { get; set; }
        public List<MovieReviewModel> Reviews { get; set; }

        public MovieReviewSummaryModel()
        {
            Reviews = new List<MovieReviewModel>();
        }
    }

    public class MovieRevenueStat
    {
        public int MovieId { get; set; }
        public string MovieTitle { get; set; }
        public int TicketsSold { get; set; }
        public decimal Revenue { get; set; }
    }

    public class DailyRevenueStat
    {
        public DateTime Date { get; set; }
        public decimal TicketRevenue { get; set; }
        public decimal ComboRevenue { get; set; }
        public decimal TotalRevenue { get; set; }
        public int TransactionsCount { get; set; }
    }

    public class RoomOccupancyStat
    {
        public string RoomName { get; set; }
        public int SoldSeats { get; set; }
        public int TotalSeats { get; set; }
        public double OccupancyPercent { get; set; }
    }

    public class RevenueDashboardModel
    {
        public decimal TotalRevenue { get; set; }
        public decimal TicketRevenue { get; set; }
        public decimal ComboRevenue { get; set; }
        public decimal TotalDiscount { get; set; }
        public int TotalTransactions { get; set; }
        public int TotalTicketsSold { get; set; }
        public int CheckedInTransactions { get; set; }
        public double OverallOccupancyPercent { get; set; }
        public List<MovieRevenueStat> TopMovies { get; set; }
        public List<DailyRevenueStat> DailyRevenues { get; set; }
        public List<RoomOccupancyStat> RoomStats { get; set; }
        public List<TransactionModel> RecentTransactions { get; set; }

        public RevenueDashboardModel()
        {
            TopMovies = new List<MovieRevenueStat>();
            DailyRevenues = new List<DailyRevenueStat>();
            RoomStats = new List<RoomOccupancyStat>();
            RecentTransactions = new List<TransactionModel>();
        }
    }

    public class ViewShowtimePayload
    {
        public int ShowtimeId { get; set; }
    }

    public class ShowtimeWatchersPayload
    {
        public int ShowtimeId { get; set; }
        public int ViewerCount { get; set; }
    }

    public class ViewMoviePayload
    {
        public int MovieId { get; set; }
    }

    public class MovieWatchersPayload
    {
        public int MovieId { get; set; }
        public int ViewerCount { get; set; }
    }

    public class PeerWatchersSyncPayload
    {
        public string SourceServerId { get; set; }
        public Dictionary<int, int> ShowtimeCounts { get; set; }
        public Dictionary<int, int> MovieCounts { get; set; }

        public PeerWatchersSyncPayload()
        {
            ShowtimeCounts = new Dictionary<int, int>();
            MovieCounts = new Dictionary<int, int>();
        }
    }

    public class AnnouncementPayload
    {
        public string Title { get; set; }
        public string Message { get; set; }
        public string Severity { get; set; }
        public string Sender { get; set; }
        public DateTime SentAt { get; set; }
    }

    public class MovieChatJoinPayload
    {
        public int MovieId { get; set; }
    }

    public class SendMovieChatPayload
    {
        public int MovieId { get; set; }
        public string Message { get; set; }
    }

    public class MovieChatMessageModel
    {
        public string MessageId { get; set; }
        public int MovieId { get; set; }
        public string Username { get; set; }
        public string FullName { get; set; }
        public string Message { get; set; }
        public bool HasPurchasedTicket { get; set; }
        public DateTime SentAt { get; set; }
    }

    public class LobbyShowtimeItemModel
    {
        public int ShowtimeId { get; set; }
        public int MovieId { get; set; }
        public string MovieTitle { get; set; }
        public string Genre { get; set; }
        public string AgeRating { get; set; }
        public int DurationMinutes { get; set; }
        public string RoomName { get; set; }
        public DateTime StartTime { get; set; }
        public decimal TicketPrice { get; set; }
        public int TotalSeats { get; set; }
        public int AvailableSeats { get; set; }
        public int HeldSeats { get; set; }
        public int SoldSeats { get; set; }
    }
}