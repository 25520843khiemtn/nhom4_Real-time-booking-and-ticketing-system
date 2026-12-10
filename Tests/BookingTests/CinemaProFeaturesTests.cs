using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using TicketBooking.Server;
using TicketBooking.Shared;
using Xunit;

namespace BookingTests;

public class CinemaProFeaturesTests
{
    [Fact]
    public void SeatTier_pricing_and_couple_pair_resolution_work_as_expected()
    {
        Assert.Equal(SeatTier.Standard, CinemaPricingCatalog.GetSeatTier("A1"));
        Assert.Equal(SeatTier.Standard, CinemaPricingCatalog.GetSeatTier("B8"));
        Assert.Equal(SeatTier.Vip, CinemaPricingCatalog.GetSeatTier("C4"));
        Assert.Equal(SeatTier.Vip, CinemaPricingCatalog.GetSeatTier("E2"));
        Assert.Equal(SeatTier.Couple, CinemaPricingCatalog.GetSeatTier("F1"));

        Assert.Equal(85000m, CinemaPricingCatalog.CalculateSeatPrice(85000m, "A1"));
        Assert.Equal(100000m, CinemaPricingCatalog.CalculateSeatPrice(85000m, "C1"));
        Assert.Equal(110000m, CinemaPricingCatalog.CalculateSeatPrice(85000m, "F1"));

        Assert.True(CinemaPricingCatalog.TryGetCouplePartnerSeatId("F1", out string partner1));
        Assert.Equal("F2", partner1);
        Assert.True(CinemaPricingCatalog.TryGetCouplePartnerSeatId("F8", out string partner2));
        Assert.Equal("F7", partner2);
        Assert.False(CinemaPricingCatalog.TryGetCouplePartnerSeatId("C1", out _));
    }

    [Fact]
    public void OrderPricing_calculates_vip_combo_and_voucher_accurately()
    {
        var combos = new List<ComboOrderItem>
        {
            new ComboOrderItem { ItemCode = "CB_COUPLE", Quantity = 1 }, // 109,000
            new ComboOrderItem { ItemCode = "DR_SODA", Quantity = 1 }    // 35,000
        };

        // A1 = 85k, C1 (VIP) = 100k -> Vé = 185k; Combo = 144k; Tổng trước giảm = 329k
        // Voucher NHOM4 = 15% (49,350 -> làm tròn 49,000 <= 50,000) -> Thực thu = 280,000
        var breakdown = CinemaPricingCatalog.CalculateOrderPricing(85000m, new[] { "A1", "C1" }, combos, "NHOM4");

        Assert.True(breakdown.VoucherValid);
        Assert.Equal(185000m, breakdown.TicketSubtotal);
        Assert.Equal(144000m, breakdown.ComboTotal);
        Assert.Equal("NHOM4", breakdown.AppliedVoucherCode);
        Assert.Equal(49000m, breakdown.DiscountAmount);
        Assert.Equal(280000m, breakdown.FinalTotal);
        Assert.Contains("Couple Sweet Combo", breakdown.ComboSummary);
    }

    [Fact]
    public void OrderPricing_rejects_unknown_or_under_minimum_voucher()
    {
        var badCode = CinemaPricingCatalog.CalculateOrderPricing(85000m, new[] { "A1" }, null, "KHONGTONTAI");
        Assert.False(badCode.VoucherValid);
        Assert.Equal(0m, badCode.DiscountAmount);

        var underMin = CinemaPricingCatalog.CalculateOrderPricing(85000m, new[] { "A1" }, null, "GIAM30K");
        Assert.False(underMin.VoucherValid);
        Assert.Equal(0m, underMin.DiscountAmount);
    }

    [Fact]
    public void BuyTickets_persists_vip_combo_and_voucher_and_rejects_invalid_voucher()
    {
        var repo = new InMemoryBookingRepository();
        var service = new BookingService(repo, _ => { });

        Assert.True(service.HoldSeat("khiem", 101, "C1", out _, out _));

        // Voucher sai phải bị chặn ở Server
        Assert.False(service.BuyTickets("khiem", 101, new List<string> { "C1" }, null, "SAI_MA", out _, out _, out string errMsg));
        Assert.Contains("không tồn tại", errMsg);

        // Thanh toán hợp lệ với VIP C1 (100k) + Solo Combo (79k) - SINHVIEN20 (20k) = 159k
        var combos = new List<ComboOrderItem> { new ComboOrderItem { ItemCode = "CB_SOLO", Quantity = 1 } };
        Assert.True(service.BuyTickets("khiem", 101, new List<string> { "C1" }, combos, "SINHVIEN20", out var tx, out var sold, out _));

        Assert.Single(sold);
        Assert.Equal(159000m, tx.TotalPrice);
        Assert.Equal(79000m, tx.ComboTotal);
        Assert.Equal("SINHVIEN20", tx.VoucherCode);
        Assert.Equal(20000m, tx.DiscountAmount);
        Assert.Equal(100000m, tx.Details.Single().UnitPrice);
    }

    [Fact]
    public async Task CheckInTicket_validates_once_blocks_reuse_and_is_atomic_under_concurrency()
    {
        var repo = new InMemoryBookingRepository();
        var service = new BookingService(repo, _ => { });

        Assert.True(service.HoldSeat("khiem", 101, "A1", out _, out _));
        Assert.True(service.BuyTickets("khiem", 101, new List<string> { "A1" }, out var tx, out _, out _));

        // Sai Showtime trong chuỗi QR bị từ chối
        var mismatch = service.CheckInTicket($"TICKET|GD#{tx.TransactionId}|SHOW#999|SEATS:A1|USER:khiem", "Staff A");
        Assert.Equal(TicketCheckInStatus.SHOWTIME_MISMATCH, mismatch.Status);

        // 10 nhân viên quét cùng 1 mã QR đồng thời -> chỉ đúng 1 lượt VALID_CHECKED_IN, 9 lượt ALREADY_USED
        string validQr = $"TICKET|GD#{tx.TransactionId}|SHOW#101|SEATS:A1|USER:khiem|TIME:2026-12-09 19:00";
        var tasks = Enumerable.Range(1, 10)
            .Select(i => Task.Run(() => service.CheckInTicket(validQr, "Staff-" + i)))
            .ToArray();
        var results = (await Task.WhenAll(tasks)).ToList();
        Assert.Equal(1, results.Count(r => r.Status == TicketCheckInStatus.VALID_CHECKED_IN));
        Assert.Equal(9, results.Count(r => r.Status == TicketCheckInStatus.ALREADY_USED));

        // Quét lại lần nữa bằng mã ngắn #GD... vẫn bị chặn
        var secondScan = service.CheckInTicket("#GD" + tx.TransactionId, "Staff B");
        Assert.Equal(TicketCheckInStatus.ALREADY_USED, secondScan.Status);
    }

    [Fact]
    public void MovieReviews_support_rating_upsert_and_verified_purchase_badge()
    {
        var repo = new InMemoryBookingRepository();
        var service = new BookingService(repo, _ => { });

        // khiem mua vé phim 1 (showtime 101), hanh chưa mua
        Assert.True(service.HoldSeat("khiem", 101, "A1", out _, out _));
        Assert.True(service.BuyTickets("khiem", 101, new List<string> { "A1" }, out _, out _, out _));

        // Điểm ngoài [1..5] bị chặn
        Assert.False(service.AddOrUpdateMovieReview("khiem", 1, 6, "Quá đỉnh", out _, out _));
        Assert.False(service.AddOrUpdateMovieReview("khiem", 1, 0, "Tệ", out _, out _));

        // khiem chấm 5 sao, hanh chấm 3 sao -> trung bình 4.0
        Assert.True(service.AddOrUpdateMovieReview("khiem", 1, 5, "Phim rất cảm động!", out var r1, out _));
        Assert.True(r1.HasPurchasedTicket);

        Assert.True(service.AddOrUpdateMovieReview("hanh", 1, 3, "Xem giải trí ổn.", out var r2, out _));
        Assert.False(r2.HasPurchasedTicket);

        var summary = service.GetMovieReviews(1, "khiem");
        Assert.Equal(2, summary.ReviewCount);
        Assert.Equal(4.0, summary.AverageRating);
        Assert.True(summary.UserHasPurchased);

        // hanh cập nhật đánh giá lên 5 sao -> không bị nhân đôi bản ghi, trung bình thành 5.0
        Assert.True(service.AddOrUpdateMovieReview("hanh", 1, 5, "Xem lại thấy rất hay!", out _, out _));
        var updated = service.GetMovieReviews(1, "hanh");
        Assert.Equal(2, updated.ReviewCount);
        Assert.Equal(5.0, updated.AverageRating);
    }

    [Fact]
    public void RevenueDashboard_aggregates_tickets_combos_discounts_and_checkins()
    {
        var repo = new InMemoryBookingRepository();
        var service = new BookingService(repo, _ => { });

        Assert.True(service.HoldSeat("khiem", 101, "A1", out _, out _));
        Assert.True(service.HoldSeat("khiem", 101, "C1", out _, out _));
        var combos = new List<ComboOrderItem> { new ComboOrderItem { ItemCode = "CB_SOLO", Quantity = 1 } }; // 79,000
        Assert.True(service.BuyTickets("khiem", 101, new List<string> { "A1", "C1" }, combos, "SINHVIEN20", out var tx, out _, out _));

        // Check-in giao dịch vừa mua
        var check = service.CheckInTicket("#GD" + tx.TransactionId, "Admin");
        Assert.Equal(TicketCheckInStatus.VALID_CHECKED_IN, check.Status);

        // Vé: A1 (85k) + C1 VIP (100k) = 185k | Combo: 79k | Giảm: 20k | Thực thu: 244k
        var report = service.GetRevenueReport();
        Assert.Equal(1, report.TotalTransactions);
        Assert.Equal(2, report.TotalTicketsSold);
        Assert.Equal(1, report.CheckedInTransactions);
        Assert.Equal(185000m, report.TicketRevenue);
        Assert.Equal(79000m, report.ComboRevenue);
        Assert.Equal(20000m, report.TotalDiscount);
        Assert.Equal(244000m, report.TotalRevenue);
        Assert.Single(report.TopMovies);
        Assert.Equal(7, report.DailyRevenues.Count);
        Assert.NotEmpty(report.RoomStats);
    }
}
