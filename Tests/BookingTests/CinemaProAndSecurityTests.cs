using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using TicketBooking.Server;
using TicketBooking.Shared;
using Xunit;

namespace BookingTests;

public class CinemaProAndSecurityTests
{
    [Theory]
    [InlineData("A1", SeatTier.Standard, 85000)]
    [InlineData("B8", SeatTier.Standard, 85000)]
    [InlineData("C4", SeatTier.Vip, 100000)]
    [InlineData("E1", SeatTier.Vip, 100000)]
    [InlineData("F1", SeatTier.Couple, 110000)]
    [InlineData("F8", SeatTier.Couple, 110000)]
    public void Seat_tier_and_pricing_calculates_correctly(string seatId, SeatTier expectedTier, decimal expectedPrice)
    {
        Assert.Equal(expectedTier, CinemaPricingCatalog.GetSeatTier(seatId));
        Assert.Equal(expectedPrice, CinemaPricingCatalog.CalculateSeatPrice(85000m, seatId));
    }

    [Theory]
    [InlineData("F1", true, "F2")]
    [InlineData("F2", true, "F1")]
    [InlineData("F7", true, "F8")]
    [InlineData("F8", true, "F7")]
    [InlineData("A1", false, null)]
    [InlineData("F0", false, null)]
    public void Couple_seat_partner_lookup_works(string seatId, bool expectedOk, string expectedPartner)
    {
        bool ok = CinemaPricingCatalog.TryGetCouplePartnerSeatId(seatId, out string partner);
        Assert.Equal(expectedOk, ok);
        Assert.Equal(expectedPartner, partner);
    }

    [Fact]
    public void ValidateCoupleSeatSelection_rejects_single_couple_seat_and_allows_pair()
    {
        Assert.False(CinemaPricingCatalog.ValidateCoupleSeatSelection(new[] { "F1" }, out string err1));
        Assert.Contains("F2", err1);

        Assert.False(CinemaPricingCatalog.ValidateCoupleSeatSelection(new[] { "A1", "F3" }, out string err2));
        Assert.Contains("F4", err2);

        Assert.True(CinemaPricingCatalog.ValidateCoupleSeatSelection(new[] { "F1", "F2" }, out string err3));
        Assert.Null(err3);

        Assert.True(CinemaPricingCatalog.ValidateCoupleSeatSelection(new[] { "A1", "C2" }, out string err4));
        Assert.Null(err4);
    }

    [Fact]
    public void Voucher_VIP10_requires_vip_or_couple_seat()
    {
        var standardOnly = CinemaPricingCatalog.CalculateOrderPricing(
            85000m,
            new[] { "A1", "A2" },
            null,
            "VIP10");
        Assert.False(standardOnly.VoucherValid);
        Assert.Equal(0m, standardOnly.DiscountAmount);

        var withVip = CinemaPricingCatalog.CalculateOrderPricing(
            85000m,
            new[] { "C1", "C2" },
            null,
            "VIP10");
        Assert.True(withVip.VoucherValid);
        Assert.Equal("VIP10", withVip.AppliedVoucherCode);
        Assert.True(withVip.DiscountAmount > 0m);
    }

    [Fact]
    public void Voucher_GIAM30K_requires_combo_and_minimum_order()
    {
        var noCombo = CinemaPricingCatalog.CalculateOrderPricing(
            85000m,
            new[] { "A1", "A2", "A3" },
            null,
            "GIAM30K");
        Assert.False(noCombo.VoucherValid);
        Assert.Equal(0m, noCombo.DiscountAmount);

        var withCombo = CinemaPricingCatalog.CalculateOrderPricing(
            85000m,
            new[] { "A1", "A2" },
            new[] { new ComboOrderItem { ItemCode = "CB_COUPLE", Quantity = 1 } },
            "GIAM30K");
        Assert.True(withCombo.VoucherValid);
        Assert.Equal("GIAM30K", withCombo.AppliedVoucherCode);
        Assert.Equal(30000m, withCombo.DiscountAmount);
        Assert.Equal(withCombo.TicketSubtotal + withCombo.ComboTotal - 30000m, withCombo.FinalTotal);
    }

    [Fact]
    public void Combo_pricing_merges_duplicates_caps_at_20_and_ignores_invalid()
    {
        var breakdown = CinemaPricingCatalog.CalculateOrderPricing(
            85000m,
            new[] { "A1" },
            new[]
            {
                new ComboOrderItem { ItemCode = "CB_SOLO", Quantity = 15 },
                new ComboOrderItem { ItemCode = "CB_SOLO", Quantity = 15 },
                new ComboOrderItem { ItemCode = "CB_SOLO", Quantity = -5 },
                new ComboOrderItem { ItemCode = "INVALID_CODE", Quantity = 2 }
            },
            null);

        var solo = CinemaPricingCatalog.FindConcessionItem("CB_SOLO");
        Assert.NotNull(solo);
        Assert.Equal(solo.Price * 20, breakdown.ComboTotal);
        Assert.Contains("20x", breakdown.ComboSummary);
    }

    [Theory]
    [InlineData("TICKET|GD#42|SHOW#101|SEATS:A1,A2", true, 42, 101)]
    [InlineData("#GD15", true, 15, null)]
    [InlineData("#9", true, 9, null)]
    [InlineData("123", true, 123, null)]
    [InlineData("INVALID", false, 0, null)]
    [InlineData("-5", false, 0, null)]
    public void TryParseTicketCheckInCode_parses_valid_and_rejects_invalid(string raw, bool expectedOk, int expectedTxId, int? expectedShowId)
    {
        bool ok = CinemaPricingCatalog.TryParseTicketCheckInCode(raw, out int txId, out int? showId);
        Assert.Equal(expectedOk, ok);
        Assert.Equal(expectedTxId, txId);
        Assert.Equal(expectedShowId, showId);
    }

    [Fact]
    public void IsComingSoonMovie_identifies_upcoming_movies_and_future_dates()
    {
        Assert.True(CinemaPricingCatalog.IsComingSoonMovie("Avengers: Doomsday", "18/12/2026"));
        Assert.True(CinemaPricingCatalog.IsComingSoonMovie("Spider-Man: Brand New Day", "31/07/2026"));
        Assert.True(CinemaPricingCatalog.IsComingSoonMovie("The Odyssey", "17/07/2026"));
        Assert.True(CinemaPricingCatalog.IsComingSoonMovie("Phim Mới Tương Lai", DateTime.Today.AddDays(30).ToString("dd/MM/yyyy")));

        Assert.False(CinemaPricingCatalog.IsComingSoonMovie("Lật Mặt 8: Vòng Tay Nắng", "30/04/2025"));
        Assert.False(CinemaPricingCatalog.IsComingSoonMovie("Phim Không Ngày", null));
    }

    [Theory]
    [InlineData("=CMD|' /C calc'!A0", "'=CMD|' /C calc'!A0")]
    [InlineData("+1+1", "'+1+1")]
    [InlineData("-2+3", "'-2+3")]
    [InlineData("@SUM(A1:A2)", "'@SUM(A1:A2)")]
    [InlineData("Binh thuong", "Binh thuong")]
    [InlineData("Phim, \"Hay\"", "\"Phim, \"\"Hay\"\"\"")]
    public void SanitizeCsvCell_neutralizes_excel_formula_injection(string input, string expected)
    {
        Assert.Equal(expected, CinemaPricingCatalog.SanitizeCsvCell(input));
    }

    [Fact]
    public async Task BoundedLineReader_reads_valid_lines_and_blocks_oversized_DoS_line()
    {
        byte[] okBytes = Encoding.UTF8.GetBytes("{\"MessageType\":\"PING\"}\r\nSECOND\n");
        using (var ms = new MemoryStream(okBytes))
        {
            var reader = new BoundedLineReader(ms, maxLineBytes: 512);
            Assert.Equal("{\"MessageType\":\"PING\"}", await reader.ReadLineAsync(CancellationToken.None));
            Assert.Equal("SECOND", await reader.ReadLineAsync(CancellationToken.None));
            Assert.Null(await reader.ReadLineAsync(CancellationToken.None));
        }

        byte[] hugeBytes = Encoding.UTF8.GetBytes(new string('A', 2000) + "\n");
        using (var ms = new MemoryStream(hugeBytes))
        {
            var reader = new BoundedLineReader(ms, maxLineBytes: 512);
            await Assert.ThrowsAsync<InvalidDataException>(() => reader.ReadLineAsync(CancellationToken.None));
        }
    }

    [Fact]
    public void CheckInTicket_prevents_double_use_and_is_thread_safe()
    {
        var repo = new InMemoryBookingRepository();
        var service = new BookingService(repo, _ => { });

        Assert.True(service.HoldSeat("khiem", 101, "A1", out _, out _));
        Assert.True(service.BuyTickets("khiem", 101, new List<string> { "A1" }, out var tx, out _, out _));
        string qr = $"TICKET|GD#{tx.TransactionId}|SHOW#101|SEATS:A1";

        // Quét sai suất chiếu
        var mismatch = service.CheckInTicket($"TICKET|GD#{tx.TransactionId}|SHOW#102|SEATS:A1", "Staff");
        Assert.Equal(TicketCheckInStatus.SHOWTIME_MISMATCH, mismatch.Status);

        // 8 nhân viên quét đồng thời 1 vé -> đúng 1 người hợp lệ, 7 người báo ALREADY_USED
        var results = new TicketCheckInResultModel[8];
        Parallel.For(0, 8, i =>
        {
            results[i] = service.CheckInTicket(qr, "Staff-" + i);
        });

        Assert.Equal(1, results.Count(r => r.Status == TicketCheckInStatus.VALID_CHECKED_IN));
        Assert.Equal(7, results.Count(r => r.Status == TicketCheckInStatus.ALREADY_USED));
    }

    [Fact]
    public void BuyTickets_rejects_single_couple_seat_at_server_layer()
    {
        var repo = new InMemoryBookingRepository();
        var service = new BookingService(repo, _ => { });

        bool ok = service.BuyTickets("khiem", 101, new List<string> { "F1" }, out _, out _, out string msg);
        Assert.False(ok);
        Assert.Contains("Couple", msg);
    }
}
