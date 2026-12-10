using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using TicketBooking.Shared;

namespace TicketBooking.Server
{
    /// <summary>
    /// Quản lý các phiên xác nhận thanh toán qua mã QR (tạo token, xác nhận mua vé atomic, hủy giữ nguyên ghế).
    /// </summary>
    public class PaymentQrManager
    {
        private sealed class PaymentSession
        {
            public readonly object SyncLock = new object();
            public string Token;
            public string PaymentUrl;
            public string UserId;
            public string ConnectionId;
            public int ShowtimeId;
            public string MovieTitle;
            public string RoomName;
            public DateTime StartTime;
            public List<string> SeatIds;
            public List<ComboOrderItem> Combos;
            public string ComboSummary;
            public decimal TicketSubtotal;
            public decimal ComboTotal;
            public string VoucherCode;
            public decimal DiscountAmount;
            public decimal TotalPrice;
            public DateTime ExpiresAtUtc;
            public string Status;
            public string Message;
            public TransactionModel Transaction;
            public List<SeatModel> Seats;
            public bool Processing;
        }

        private readonly BookingService _bookingService;
        private readonly Action<string> _log;
        private readonly ConcurrentDictionary<string, PaymentSession> _sessions =
            new ConcurrentDictionary<string, PaymentSession>(StringComparer.OrdinalIgnoreCase);

        public event Action<string, PaymentQrInfoModel> OnPaymentResolved;

        public PaymentQrManager(BookingService bookingService, Action<string> logCallback)
        {
            _bookingService = bookingService;
            _log = logCallback;
        }

        public bool CreateSession(
            string userId,
            string connectionId,
            int showtimeId,
            List<string> rawSeatIds,
            string publicBaseUrl,
            out PaymentQrInfoModel info,
            out string errorMessage)
        {
            return CreateSession(userId, connectionId, showtimeId, rawSeatIds, null, null, publicBaseUrl, out info, out errorMessage);
        }

        public bool CreateSession(
            string userId,
            string connectionId,
            int showtimeId,
            List<string> rawSeatIds,
            List<ComboOrderItem> combos,
            string voucherCode,
            string publicBaseUrl,
            out PaymentQrInfoModel info,
            out string errorMessage)
        {
            info = null;
            errorMessage = null;

            if (string.IsNullOrWhiteSpace(userId))
            {
                errorMessage = "Vui lòng đăng nhập trước khi thanh toán.";
                return false;
            }

            List<string> seatIds = BookingService.NormalizeDistinctSeatIds(rawSeatIds);
            if (seatIds.Count == 0)
            {
                errorMessage = "Danh sách ghế thanh toán không được để trống.";
                return false;
            }

            ShowtimeModel bookableShowtime;
            string bookableErr;
            if (!_bookingService.ValidateShowtimeBookable(showtimeId, out bookableShowtime, out bookableErr))
            {
                errorMessage = bookableErr;
                return false;
            }

            string coupleErr;
            if (!CinemaPricingCatalog.ValidateCoupleSeatSelection(seatIds, out coupleErr))
            {
                errorMessage = coupleErr;
                return false;
            }

            ShowtimeModel showtime;
            string movieTitle;
            if (!_bookingService.GetShowtimeWithMovieTitle(showtimeId, out showtime, out movieTitle))
            {
                errorMessage = $"Suất chiếu {showtimeId} không tồn tại.";
                return false;
            }

            OrderPricingBreakdown pricing = CinemaPricingCatalog.CalculateOrderPricing(showtime.TicketPrice, seatIds, combos, voucherCode);
            if (!string.IsNullOrWhiteSpace(voucherCode) && !pricing.VoucherValid)
            {
                errorMessage = pricing.VoucherMessage ?? "Mã giảm giá không hợp lệ.";
                return false;
            }

            List<SeatModel> allSeats = _bookingService.GetSeats(showtimeId);
            double minRemainingSec = 300;
            foreach (string seatId in seatIds)
            {
                SeatModel seat = allSeats.FirstOrDefault(s =>
                    s != null && string.Equals(s.SeatId, seatId, StringComparison.OrdinalIgnoreCase));

                if (seat == null)
                {
                    errorMessage = $"Ghế {seatId} không tồn tại trong suất chiếu này.";
                    return false;
                }

                if (seat.Status != SeatStatus.Held || !string.Equals(seat.LockedBy, userId, StringComparison.Ordinal))
                {
                    errorMessage = $"Ghế {seatId} không còn được bạn giữ. Vui lòng kiểm tra lại sơ đồ ghế.";
                    return false;
                }

                double seatRem = seat.RemainingSeconds.HasValue
                    ? seat.RemainingSeconds.Value
                    : (seat.UnlockTime.HasValue ? (seat.UnlockTime.Value - DateTime.Now).TotalSeconds : 300);

                if (seatRem <= 1)
                {
                    errorMessage = $"Ghế {seatId} đã hết thời gian giữ 5 phút. Vui lòng chọn lại.";
                    return false;
                }

                if (seatRem < minRemainingSec)
                    minRemainingSec = seatRem;
            }

            CleanupOldSessions();
            CancelPendingSessionsForUser(userId);

            string token = GenerateToken();
            string baseUrl = string.IsNullOrWhiteSpace(publicBaseUrl)
                ? "http://127.0.0.1:9001"
                : publicBaseUrl.TrimEnd('/');

            double qrDurationSec = Math.Min(300, Math.Max(2, minRemainingSec));
            PaymentSession session = new PaymentSession
            {
                Token = token,
                PaymentUrl = baseUrl + "/pay/" + token,
                UserId = userId,
                ConnectionId = connectionId,
                ShowtimeId = showtimeId,
                MovieTitle = movieTitle,
                RoomName = showtime.RoomName ?? "Phòng chiếu",
                StartTime = showtime.StartTime,
                SeatIds = seatIds,
                Combos = combos != null ? new List<ComboOrderItem>(combos) : null,
                ComboSummary = pricing.ComboSummary,
                TicketSubtotal = pricing.TicketSubtotal,
                ComboTotal = pricing.ComboTotal,
                VoucherCode = pricing.AppliedVoucherCode,
                DiscountAmount = pricing.DiscountAmount,
                TotalPrice = pricing.FinalTotal,
                ExpiresAtUtc = DateTime.UtcNow.AddSeconds(qrDurationSec),
                Status = PaymentQrStatus.PENDING,
                Message = "Đang chờ xác nhận thanh toán qua mã QR."
            };

            _sessions[token] = session;
            _log?.Invoke($"[PAYMENT_QR] Tạo phiên QR {token} cho User '{userId}' ({string.Join(", ", seatIds)} - {session.TotalPrice:N0} VNĐ).");

            info = ToInfoModel(session);
            return true;
        }

        public PaymentQrInfoModel GetSessionInfo(string token)
        {
            if (string.IsNullOrWhiteSpace(token)) return null;

            PaymentSession session;
            if (!_sessions.TryGetValue(token.Trim(), out session))
                return null;

            lock (session.SyncLock)
            {
                MarkExpiredIfNeededLocked(session);
                return ToInfoModel(session);
            }
        }

        public bool TryGetSessionInfoForUser(string token, string userId, out PaymentQrInfoModel info, out string errorMessage)
        {
            info = null;
            errorMessage = null;

            if (string.IsNullOrWhiteSpace(token))
            {
                errorMessage = "Thiếu mã phiên thanh toán QR.";
                return false;
            }

            PaymentSession session;
            if (!_sessions.TryGetValue(token.Trim(), out session))
            {
                errorMessage = "Phiên thanh toán QR không tồn tại hoặc đã hết hạn.";
                return false;
            }

            lock (session.SyncLock)
            {
                if (!string.Equals(session.UserId, userId, StringComparison.Ordinal))
                {
                    errorMessage = "Bạn không có quyền truy cập phiên thanh toán này.";
                    return false;
                }

                MarkExpiredIfNeededLocked(session);
                info = ToInfoModel(session);
                return true;
            }
        }

        public PaymentQrInfoModel ConfirmPayment(string token)
        {
            if (string.IsNullOrWhiteSpace(token)) return null;

            PaymentSession session;
            if (!_sessions.TryGetValue(token.Trim(), out session))
                return null;

            string userId;
            int showtimeId;
            List<string> seatIds;
            List<ComboOrderItem> combos;
            string voucherCode;
            string connectionId;

            lock (session.SyncLock)
            {
                MarkExpiredIfNeededLocked(session);
                if (session.Status != PaymentQrStatus.PENDING || session.Processing)
                {
                    return ToInfoModel(session);
                }

                session.Processing = true;
                userId = session.UserId;
                showtimeId = session.ShowtimeId;
                seatIds = new List<string>(session.SeatIds);
                combos = session.Combos != null ? new List<ComboOrderItem>(session.Combos) : null;
                voucherCode = session.VoucherCode;
                connectionId = session.ConnectionId;
            }

            TransactionModel tx;
            List<SeatModel> soldSeats;
            string buyMessage;
            bool ok = _bookingService.BuyTickets(userId, showtimeId, seatIds, combos, voucherCode, out tx, out soldSeats, out buyMessage);

            PaymentQrInfoModel snapshot;
            lock (session.SyncLock)
            {
                session.Processing = false;
                if (ok)
                {
                    session.Status = PaymentQrStatus.PAID;
                    session.Transaction = tx;
                    session.Seats = soldSeats;
                    session.Message = buyMessage ?? "Thanh toán thành công!";
                    _log?.Invoke($"[PAYMENT_QR] Xác nhận thanh toán THÀNH CÔNG phiên {session.Token} (User '{userId}', Mã GD #{tx?.TransactionId}).");
                }
                else
                {
                    session.Status = PaymentQrStatus.FAILED;
                    session.Message = buyMessage ?? "Thanh toán thất bại.";
                    _log?.Invoke($"[PAYMENT_QR] Xác nhận thanh toán THẤT BẠI phiên {session.Token}: {session.Message}");
                }

                snapshot = ToInfoModel(session);
            }

            OnPaymentResolved?.Invoke(connectionId, snapshot);
            return snapshot;
        }

        public PaymentQrInfoModel CancelPayment(string token, string expectedUserId = null, bool notifyClient = true)
        {
            if (string.IsNullOrWhiteSpace(token)) return null;

            PaymentSession session;
            if (!_sessions.TryGetValue(token.Trim(), out session))
                return null;

            PaymentQrInfoModel snapshot;
            string connectionId;
            bool transitioned = false;

            lock (session.SyncLock)
            {
                if (expectedUserId != null && !string.Equals(session.UserId, expectedUserId, StringComparison.Ordinal))
                {
                    return null;
                }

                MarkExpiredIfNeededLocked(session);
                if (session.Status == PaymentQrStatus.PENDING && !session.Processing)
                {
                    // Phương án A: Hủy phiên thanh toán nhưng vẫn giữ nguyên các ghế đang giữ trong thời gian còn lại.
                    session.Status = PaymentQrStatus.CANCELLED;
                    session.Message = "Thanh toán thất bại: Bạn đã hủy thanh toán. Các ghế vẫn đang được giữ trong thời gian còn lại.";
                    transitioned = true;
                    _log?.Invoke($"[PAYMENT_QR] Phiên {session.Token} đã bị HỦY (User '{session.UserId}', giữ nguyên ghế).");
                }

                connectionId = session.ConnectionId;
                snapshot = ToInfoModel(session);
            }

            if (transitioned && notifyClient)
            {
                OnPaymentResolved?.Invoke(connectionId, snapshot);
            }

            return snapshot;
        }

        public bool HasActivePendingSession(string userId)
        {
            if (string.IsNullOrWhiteSpace(userId))
                return false;

            foreach (PaymentSession session in _sessions.Values)
            {
                if (!string.Equals(session.UserId, userId, StringComparison.Ordinal))
                    continue;

                lock (session.SyncLock)
                {
                    MarkExpiredIfNeededLocked(session);
                    if (session.Status == PaymentQrStatus.PENDING || session.Processing)
                        return true;
                }
            }

            return false;
        }

        private void CancelPendingSessionsForUser(string userId)
        {
            if (string.IsNullOrWhiteSpace(userId))
                return;

            foreach (PaymentSession existing in _sessions.Values)
            {
                if (!string.Equals(existing.UserId, userId, StringComparison.Ordinal))
                    continue;

                lock (existing.SyncLock)
                {
                    MarkExpiredIfNeededLocked(existing);
                    if (existing.Status == PaymentQrStatus.PENDING && !existing.Processing)
                    {
                        existing.Status = PaymentQrStatus.CANCELLED;
                        existing.Message = "Phiên QR cũ đã được thay thế bởi mã QR thanh toán mới.";
                    }
                }
            }
        }

        private static void MarkExpiredIfNeededLocked(PaymentSession session)
        {
            if (session.Status == PaymentQrStatus.PENDING && !session.Processing && DateTime.UtcNow >= session.ExpiresAtUtc)
            {
                session.Status = PaymentQrStatus.EXPIRED;
                session.Message = "Phiên thanh toán QR đã hết hạn giữ ghế.";
            }
        }

        private static PaymentQrInfoModel ToInfoModel(PaymentSession s)
        {
            double rem = Math.Max(0, (s.ExpiresAtUtc - DateTime.UtcNow).TotalSeconds);
            return new PaymentQrInfoModel
            {
                PaymentToken = s.Token,
                PaymentUrl = s.PaymentUrl,
                Status = s.Status,
                ShowtimeId = s.ShowtimeId,
                MovieTitle = s.MovieTitle,
                RoomName = s.RoomName,
                StartTime = s.StartTime,
                SeatIds = new List<string>(s.SeatIds),
                TicketSubtotal = s.TicketSubtotal,
                ComboTotal = s.ComboTotal,
                ComboSummary = s.ComboSummary,
                VoucherCode = s.VoucherCode,
                DiscountAmount = s.DiscountAmount,
                TotalPrice = s.TotalPrice,
                RemainingSeconds = s.Status == PaymentQrStatus.PENDING ? rem : 0,
                Message = s.Message,
                Transaction = s.Transaction,
                Seats = s.Seats
            };
        }

        private void CleanupOldSessions()
        {
            DateTime cutoff = DateTime.UtcNow.AddMinutes(-30);
            foreach (KeyValuePair<string, PaymentSession> kv in _sessions)
            {
                if (kv.Value.ExpiresAtUtc < cutoff)
                {
                    PaymentSession removed;
                    _sessions.TryRemove(kv.Key, out removed);
                }
            }
        }

        private static string GenerateToken()
        {
            byte[] bytes = new byte[12];
            using (RNGCryptoServiceProvider rng = new RNGCryptoServiceProvider())
            {
                rng.GetBytes(bytes);
            }
            return BitConverter.ToString(bytes).Replace("-", string.Empty).ToLowerInvariant();
        }
    }
}
