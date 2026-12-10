using System.Collections.Generic;
using TicketBooking.Shared;

namespace TicketBooking.Server
{
    public interface IBookingRepository
    {
        bool ValidateLogin(string username, string plainPassword, out string userId);
        bool RegisterUser(string username, string plainPassword, string fullName, out string errorMessage);
        bool IsUsernameOrEmailTaken(string username, string email, out string reason);
        bool RegisterVerifiedUserWithHash(string username, string passwordHash, string fullName, string email, out string errorMessage);
        bool TryGetUserByEmail(string email, out string username, out string fullName);
        bool UpdatePasswordHashByEmail(string email, string newPasswordHash, out string errorMessage);
        bool TryGetUserContactById(string userId, out string username, out string fullName, out string email);
        List<MovieModel> GetMovies();
        List<ShowtimeModel> GetShowtimes(int movieId);
        ShowtimeModel GetShowtimeById(int showtimeId);
        List<SeatModel> GetSeats(int showtimeId);
        SeatModel GetSeat(int showtimeId, string seatId);
        bool TryHoldSeat(string userId, int showtimeId, string seatId, int holdSeconds, out SeatModel resultSeat, out string errorMessage);
        bool TryCancelHold(string userId, int showtimeId, string seatId, out SeatModel resultSeat, out string errorMessage);
        List<SeatModel> ReleaseSeatsByUser(string userId);
        List<SeatModel> ReleaseExpiredSeats();
        bool ExecuteBuyTransaction(string userId, int showtimeId, List<string> seatIds, decimal unitPrice, out TransactionModel transaction, out string errorMessage);
        bool ExecuteBuyTransaction(string userId, int showtimeId, List<string> seatIds, OrderPricingBreakdown pricing, out TransactionModel transaction, out string errorMessage);
        List<TransactionModel> GetUserTransactions(string userId);
        TicketCheckInResultModel CheckInTicket(int transactionId, int? expectedShowtimeId, string staffName);
        MovieReviewSummaryModel GetMovieReviews(int movieId, string currentUserId);
        bool AddOrUpdateMovieReview(string userId, int movieId, int rating, string comment, out MovieReviewModel savedReview, out string errorMessage);
        RevenueDashboardModel GetRevenueReport();
        void ApplyRemoteSeatSync(SeatModel seat);
        string GetMovieContextForAi();
    }
}