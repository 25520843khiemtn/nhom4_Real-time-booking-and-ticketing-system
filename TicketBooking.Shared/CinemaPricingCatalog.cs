using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace TicketBooking.Shared
{
    public enum SeatTier
    {
        Standard = 0,
        Vip = 1,
        Couple = 2
    }

    public sealed class ConcessionItemModel
    {
        public string Code { get; set; }
        public string Name { get; set; }
        public string Category { get; set; }
        public string Description { get; set; }
        public decimal Price { get; set; }
        public string Tag { get; set; }
    }

    public sealed class VoucherDefinition
    {
        public string Code { get; set; }
        public string Title { get; set; }
        public string Description { get; set; }
        public bool IsPercent { get; set; }
        public decimal Value { get; set; }
        public decimal MaxDiscount { get; set; }
        public decimal MinOrderAmount { get; set; }
    }

    public sealed class OrderPricingBreakdown
    {
        public Dictionary<string, decimal> SeatPrices { get; set; }
        public decimal TicketSubtotal { get; set; }
        public decimal ComboTotal { get; set; }
        public string ComboSummary { get; set; }
        public string AppliedVoucherCode { get; set; }
        public decimal DiscountAmount { get; set; }
        public string VoucherMessage { get; set; }
        public bool VoucherValid { get; set; }
        public decimal FinalTotal { get; set; }

        public OrderPricingBreakdown()
        {
            SeatPrices = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        }
    }

    public static class CinemaPricingCatalog
    {
        public const decimal VipSurcharge = 15000m;
        public const decimal CoupleSurchargePerSeat = 25000m;

        private static readonly List<ConcessionItemModel> _menu = new List<ConcessionItemModel>
        {
            new ConcessionItemModel
            {
                Code = "CB_U22",
                Name = "U22 Student Combo",
                Category = "Combo Tiết Kiệm",
                Description = "1 Bắp Ngọt cỡ vừa + 1 Nước ngọt cỡ vừa (ưu đãi học sinh - sinh viên)",
                Price = 59000m,
                Tag = "HSSV"
            },
            new ConcessionItemModel
            {
                Code = "CB_SOLO",
                Name = "Solo Combo",
                Category = "Combo Tiết Kiệm",
                Description = "1 Bắp Ngọt cỡ lớn (32oz) + 1 Coca-Cola / Sprite / Fanta lớn (22oz)",
                Price = 79000m,
                Tag = "1 NGƯỜI"
            },
            new ConcessionItemModel
            {
                Code = "CB_COUPLE",
                Name = "Couple Sweet Combo",
                Category = "Combo Tiết Kiệm",
                Description = "1 Bắp Lớn tự chọn vị + 2 Nước ngọt cỡ lớn (Combo bán chạy nhất tại rạp)",
                Price = 109000m,
                Tag = "HOT NHẤT"
            },
            new ConcessionItemModel
            {
                Code = "CB_PREMIUM",
                Name = "VIP Cheese / Caramel Combo",
                Category = "Combo Tiết Kiệm",
                Description = "1 Bắp Phô Mai hoặc Caramel lớn + 2 Nước lớn + 1 Snack khoai tây",
                Price = 129000m,
                Tag = "PREMIUM"
            },
            new ConcessionItemModel
            {
                Code = "CB_FAMILY",
                Name = "Family / Party Combo",
                Category = "Combo Tiết Kiệm",
                Description = "2 Bắp lớn mix 2 vị + 4 Nước ngọt lớn + 1 Xúc xích Đức nướng",
                Price = 189000m,
                Tag = "NHÓM BẠN"
            },
            new ConcessionItemModel
            {
                Code = "SN_POP_REG",
                Name = "Bắp Rang Bơ Ngọt / Mặn (Lớn)",
                Category = "Bắp & Nước Lẻ",
                Description = "Bắp nóng giòn thơm bơ chuẩn rạp chiếu phim cỡ lớn 32oz",
                Price = 45000m,
                Tag = "BẮP LẺ"
            },
            new ConcessionItemModel
            {
                Code = "SN_POP_CHEESE",
                Name = "Bắp Phô Mai / Caramel (Lớn)",
                Category = "Bắp & Nước Lẻ",
                Description = "Phủ sốt phô mai đậm đà hoặc lớp caramel giòn rụm",
                Price = 55000m,
                Tag = "VỊ ĐẶC BIỆT"
            },
            new ConcessionItemModel
            {
                Code = "DR_SODA",
                Name = "Coca-Cola / Sprite / Fanta (Lớn)",
                Category = "Bắp & Nước Lẻ",
                Description = "Nước ngọt có gas tươi mát kèm đá cỡ lớn 22oz",
                Price = 35000m,
                Tag = "NƯỚC NGỌT"
            },
            new ConcessionItemModel
            {
                Code = "DR_TEA",
                Name = "Trà Đào Cam Sả / Trà Vải",
                Category = "Bắp & Nước Lẻ",
                Description = "Trà trái cây tươi thanh mát cỡ lớn kèm topping đào/vải",
                Price = 45000m,
                Tag = "TRÀ TƯƠI"
            },
            new ConcessionItemModel
            {
                Code = "SN_HOTDOG",
                Name = "Xúc Xích Đức Nướng & Sốt",
                Category = "Bắp & Nước Lẻ",
                Description = "Xúc xích nướng nóng hổi kèm tương ớt và sốt mayonnaise",
                Price = 39000m,
                Tag = "ĂN VẶT"
            }
        };

        private static readonly List<VoucherDefinition> _vouchers = new List<VoucherDefinition>
        {
            new VoucherDefinition
            {
                Code = "NHOM4",
                Title = "Giảm 15% tối đa 50.000đ",
                Description = "Ưu đãi thành viên Nhóm 4 Cinema (đơn từ 80.000đ)",
                IsPercent = true,
                Value = 15m,
                MaxDiscount = 50000m,
                MinOrderAmount = 80000m
            },
            new VoucherDefinition
            {
                Code = "SINHVIEN20",
                Title = "Giảm thẳng 20.000đ",
                Description = "Ưu đãi học sinh - sinh viên (đơn từ 70.000đ)",
                IsPercent = false,
                Value = 20000m,
                MaxDiscount = 20000m,
                MinOrderAmount = 70000m
            },
            new VoucherDefinition
            {
                Code = "VIP10",
                Title = "Giảm 10% tối đa 40.000đ",
                Description = "Ưu đãi đặt vé VIP & Couple (đơn từ 100.000đ)",
                IsPercent = true,
                Value = 10m,
                MaxDiscount = 40000m,
                MinOrderAmount = 100000m
            },
            new VoucherDefinition
            {
                Code = "GIAM30K",
                Title = "Giảm thẳng 30.000đ",
                Description = "Ưu đãi hóa đơn vé + combo từ 180.000đ",
                IsPercent = false,
                Value = 30000m,
                MaxDiscount = 30000m,
                MinOrderAmount = 180000m
            }
        };

        public static IReadOnlyList<ConcessionItemModel> GetConcessionMenu()
        {
            return _menu;
        }

        public static ConcessionItemModel FindConcessionItem(string code)
        {
            if (string.IsNullOrWhiteSpace(code)) return null;
            string trimmed = code.Trim();
            return _menu.FirstOrDefault(x => string.Equals(x.Code, trimmed, StringComparison.OrdinalIgnoreCase));
        }

        public static IReadOnlyList<VoucherDefinition> GetAvailableVouchers()
        {
            return _vouchers;
        }

        public static SeatTier GetSeatTier(string seatId)
        {
            if (string.IsNullOrWhiteSpace(seatId))
                return SeatTier.Standard;

            char row = char.ToUpperInvariant(seatId.Trim()[0]);
            if (row == 'F')
                return SeatTier.Couple;
            if (row == 'C' || row == 'D' || row == 'E')
                return SeatTier.Vip;
            return SeatTier.Standard;
        }

        public static decimal GetSeatSurcharge(string seatId)
        {
            SeatTier tier = GetSeatTier(seatId);
            if (tier == SeatTier.Vip) return VipSurcharge;
            if (tier == SeatTier.Couple) return CoupleSurchargePerSeat;
            return 0m;
        }

        public static decimal CalculateSeatPrice(decimal baseTicketPrice, string seatId)
        {
            decimal safeBase = Math.Max(0m, baseTicketPrice);
            return safeBase + GetSeatSurcharge(seatId);
        }

        public static string GetSeatTierLabel(string seatId)
        {
            SeatTier tier = GetSeatTier(seatId);
            if (tier == SeatTier.Vip) return "VIP";
            if (tier == SeatTier.Couple) return "Couple";
            return "Thường";
        }

        public static bool TryGetCouplePartnerSeatId(string seatId, out string partnerSeatId)
        {
            partnerSeatId = null;
            if (string.IsNullOrWhiteSpace(seatId))
                return false;

            string trimmed = seatId.Trim().ToUpperInvariant();
            if (trimmed.Length < 2 || trimmed[0] != 'F')
                return false;

            int col;
            if (!int.TryParse(trimmed.Substring(1), out col) || col <= 0)
                return false;

            int partnerCol = (col % 2 == 1) ? col + 1 : col - 1;
            if (partnerCol <= 0)
                return false;

            partnerSeatId = "F" + partnerCol;
            return true;
        }

        public static string FormatSeatWithTier(string seatId)
        {
            if (string.IsNullOrWhiteSpace(seatId)) return string.Empty;
            string id = seatId.Trim().ToUpperInvariant();
            SeatTier tier = GetSeatTier(id);
            if (tier == SeatTier.Vip) return id + " (VIP)";
            if (tier == SeatTier.Couple) return id + " (Couple)";
            return id;
        }

        public static bool EvaluateVoucher(string rawCode, decimal subtotalBeforeDiscount, out VoucherDefinition matchedVoucher, out decimal discountAmount, out string message)
        {
            return EvaluateVoucher(rawCode, subtotalBeforeDiscount, true, true, out matchedVoucher, out discountAmount, out message);
        }

        public static bool EvaluateVoucher(
            string rawCode,
            decimal subtotalBeforeDiscount,
            bool hasVipOrCoupleSeat,
            bool hasCombo,
            out VoucherDefinition matchedVoucher,
            out decimal discountAmount,
            out string message)
        {
            matchedVoucher = null;
            discountAmount = 0m;
            message = null;

            if (string.IsNullOrWhiteSpace(rawCode))
            {
                return true;
            }

            string code = rawCode.Trim().ToUpperInvariant();
            VoucherDefinition def = _vouchers.FirstOrDefault(v => string.Equals(v.Code, code, StringComparison.OrdinalIgnoreCase));
            if (def == null)
            {
                message = $"Mã giảm giá '{code}' không tồn tại hoặc đã hết hạn.";
                return false;
            }

            if (string.Equals(def.Code, "VIP10", StringComparison.OrdinalIgnoreCase) && !hasVipOrCoupleSeat)
            {
                message = "Mã VIP10 chỉ áp dụng khi đơn có ít nhất 1 ghế VIP hoặc ghế Couple.";
                return false;
            }

            if (string.Equals(def.Code, "GIAM30K", StringComparison.OrdinalIgnoreCase) && !hasCombo)
            {
                message = "Mã GIAM30K chỉ áp dụng cho hóa đơn có kèm Combo bắp nước.";
                return false;
            }

            if (subtotalBeforeDiscount < def.MinOrderAmount)
            {
                message = $"Mã {def.Code} áp dụng cho đơn từ {def.MinOrderAmount:N0} đ trở lên.";
                return false;
            }

            decimal rawDiscount = def.IsPercent
                ? Math.Round(subtotalBeforeDiscount * (def.Value / 100m) / 1000m, MidpointRounding.AwayFromZero) * 1000m
                : def.Value;

            if (def.MaxDiscount > 0m && rawDiscount > def.MaxDiscount)
                rawDiscount = def.MaxDiscount;

            if (rawDiscount > subtotalBeforeDiscount)
                rawDiscount = subtotalBeforeDiscount;

            matchedVoucher = def;
            discountAmount = Math.Max(0m, rawDiscount);
            message = $"Áp dụng mã {def.Code}: giảm {discountAmount:N0} đ ({def.Title}).";
            return true;
        }

        public static OrderPricingBreakdown CalculateOrderPricing(
            decimal baseTicketPrice,
            IEnumerable<string> seatIds,
            IEnumerable<ComboOrderItem> combos,
            string voucherCode)
        {
            OrderPricingBreakdown result = new OrderPricingBreakdown();

            if (seatIds != null)
            {
                foreach (string rawSeat in seatIds)
                {
                    if (string.IsNullOrWhiteSpace(rawSeat)) continue;
                    string seatId = rawSeat.Trim().ToUpperInvariant();
                    if (result.SeatPrices.ContainsKey(seatId)) continue;

                    decimal price = CalculateSeatPrice(baseTicketPrice, seatId);
                    result.SeatPrices[seatId] = price;
                    result.TicketSubtotal += price;
                }
            }

            List<string> comboParts = new List<string>();
            if (combos != null)
            {
                Dictionary<string, int> merged = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                foreach (ComboOrderItem c in combos)
                {
                    if (c == null || string.IsNullOrWhiteSpace(c.ItemCode) || c.Quantity <= 0) continue;
                    int qty = Math.Min(c.Quantity, 20);
                    int prev;
                    merged.TryGetValue(c.ItemCode.Trim(), out prev);
                    merged[c.ItemCode.Trim()] = Math.Min(prev + qty, 20);
                }

                foreach (ConcessionItemModel item in _menu)
                {
                    int qty;
                    if (merged.TryGetValue(item.Code, out qty) && qty > 0)
                    {
                        result.ComboTotal += item.Price * qty;
                        comboParts.Add(qty + "x " + item.Name);
                    }
                }
            }

            result.ComboSummary = comboParts.Count > 0 ? string.Join(", ", comboParts) : null;

            decimal subtotal = result.TicketSubtotal + result.ComboTotal;
            bool hasVipOrCoupleSeat = result.SeatPrices.Keys.Any(s =>
            {
                SeatTier tier = GetSeatTier(s);
                return tier == SeatTier.Vip || tier == SeatTier.Couple;
            });
            bool hasCombo = result.ComboTotal > 0m;
            VoucherDefinition voucher;
            decimal discount;
            string voucherMsg;
            bool ok = EvaluateVoucher(voucherCode, subtotal, hasVipOrCoupleSeat, hasCombo, out voucher, out discount, out voucherMsg);
            result.VoucherValid = ok;
            result.VoucherMessage = voucherMsg;
            if (ok && voucher != null)
            {
                result.AppliedVoucherCode = voucher.Code;
                result.DiscountAmount = discount;
            }
            else
            {
                result.AppliedVoucherCode = null;
                result.DiscountAmount = 0m;
            }

            result.FinalTotal = Math.Max(0m, subtotal - result.DiscountAmount);
            return result;
        }

        public static bool TryParseTicketCheckInCode(string rawCode, out int transactionId, out int? expectedShowtimeId)
        {
            transactionId = 0;
            expectedShowtimeId = null;

            if (string.IsNullOrWhiteSpace(rawCode))
                return false;

            string text = rawCode.Trim();

            // Định dạng QR đầy đủ: TICKET|GD#123|SHOW#5|SEATS:A1,A2|...
            Match qrMatch = Regex.Match(text, @"GD#?(\d+)", RegexOptions.IgnoreCase);
            if (qrMatch.Success && int.TryParse(qrMatch.Groups[1].Value, out transactionId) && transactionId > 0)
            {
                Match showMatch = Regex.Match(text, @"SHOW#?(\d+)", RegexOptions.IgnoreCase);
                int parsedShow;
                if (showMatch.Success && int.TryParse(showMatch.Groups[1].Value, out parsedShow) && parsedShow > 0)
                {
                    expectedShowtimeId = parsedShow;
                }
                return true;
            }

            // Định dạng ngắn: #123 hoặc 123
            Match shortMatch = Regex.Match(text, @"^#?(\d+)$");
            if (shortMatch.Success && int.TryParse(shortMatch.Groups[1].Value, out transactionId) && transactionId > 0)
            {
                return true;
            }

            return false;
        }

        /// <summary>
        /// Kiểm tra danh sách ghế đặt mua không được để lẻ cặp ghế Couple (hàng F: F1-F2, F3-F4, F5-F6, F7-F8).
        /// </summary>
        public static bool ValidateCoupleSeatSelection(IEnumerable<string> seatIds, out string errorMessage)
        {
            errorMessage = null;
            if (seatIds == null)
                return true;

            HashSet<string> normalized = new HashSet<string>(
                seatIds.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim().ToUpperInvariant()),
                StringComparer.OrdinalIgnoreCase);

            foreach (string seatId in normalized)
            {
                string partner;
                if (TryGetCouplePartnerSeatId(seatId, out partner) && !normalized.Contains(partner))
                {
                    errorMessage = string.Format(
                        "Ghế {0} là ghế Couple (hàng F), bắt buộc phải đặt cùng cặp với ghế {1}.",
                        seatId,
                        partner);
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Nguồn chân lý dùng chung cho cả Server và Client để phân loại phim Sắp chiếu.
        /// </summary>
        public static bool IsComingSoonMovie(MovieModel movie)
        {
            if (movie == null)
                return false;

            return IsComingSoonMovie(movie.Title, movie.ReleaseDate);
        }

        public static bool IsComingSoonMovie(string title, string releaseDate)
        {
            if (!string.IsNullOrWhiteSpace(title))
            {
                if (title.IndexOf("Avengers: Doomsday", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    title.IndexOf("Spider-Man: Brand New Day", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    title.IndexOf("The Odyssey", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }

            if (!string.IsNullOrWhiteSpace(releaseDate))
            {
                DateTime parsedDate;
                if (DateTime.TryParseExact(
                        releaseDate.Trim(),
                        new[] { "dd/MM/yyyy", "d/M/yyyy", "yyyy-MM-dd" },
                        CultureInfo.InvariantCulture,
                        DateTimeStyles.None,
                        out parsedDate) &&
                    parsedDate.Date > DateTime.Today)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Escape ô CSV an toàn, chống lỗ hổng Excel Formula / CSV Injection (=, +, -, @, tab, CR).
        /// </summary>
        public static string SanitizeCsvCell(string raw)
        {
            if (string.IsNullOrEmpty(raw))
                return string.Empty;

            string text = raw;
            char first = text[0];
            if (first == '=' || first == '+' || first == '-' || first == '@' || first == '\t' || first == '\r')
            {
                text = "'" + text;
            }

            if (text.IndexOf(',') >= 0 || text.IndexOf('"') >= 0 || text.IndexOf('\n') >= 0 || text.IndexOf('\r') >= 0)
            {
                return "\"" + text.Replace("\"", "\"\"") + "\"";
            }

            return text;
        }
    }

    /// <summary>
    /// Bộ đọc dòng UTF-8 có giới hạn số byte tối đa trên mỗi dòng nhằm chống tấn công OOM DoS
    /// (thay thế cho StreamReader.ReadLineAsync() vốn không giới hạn độ dài dòng).
    /// </summary>
    public sealed class BoundedLineReader
    {
        private readonly Stream _stream;
        private readonly int _maxLineBytes;
        private readonly byte[] _buffer;
        private int _pos;
        private int _len;

        public BoundedLineReader(Stream stream, int maxLineBytes = 65536, int bufferSize = 4096)
        {
            if (stream == null) throw new ArgumentNullException(nameof(stream));
            _stream = stream;
            _maxLineBytes = Math.Max(256, maxLineBytes);
            _buffer = new byte[Math.Max(256, bufferSize)];
        }

        public async Task<string> ReadLineAsync(CancellationToken token)
        {
            using (MemoryStream ms = new MemoryStream())
            {
                while (true)
                {
                    if (_pos >= _len)
                    {
                        _pos = 0;
                        _len = await _stream.ReadAsync(_buffer, 0, _buffer.Length, token).ConfigureAwait(false);
                        if (_len == 0)
                        {
                            if (ms.Length == 0)
                                return null;
                            return StripTrailingCr(Encoding.UTF8.GetString(ms.ToArray()));
                        }
                    }

                    int start = _pos;
                    int newlineIndex = -1;
                    for (int i = _pos; i < _len; i++)
                    {
                        if (_buffer[i] == (byte)'\n')
                        {
                            newlineIndex = i;
                            break;
                        }
                    }

                    if (newlineIndex >= 0)
                    {
                        int count = newlineIndex - start;
                        if (ms.Length + count > _maxLineBytes)
                            throw new InvalidDataException("Gói tin vượt quá kích thước dòng tối đa cho phép (" + _maxLineBytes + " bytes).");

                        if (count > 0)
                            ms.Write(_buffer, start, count);

                        _pos = newlineIndex + 1;
                        return StripTrailingCr(Encoding.UTF8.GetString(ms.ToArray()));
                    }
                    else
                    {
                        int count = _len - start;
                        if (ms.Length + count > _maxLineBytes)
                            throw new InvalidDataException("Gói tin vượt quá kích thước dòng tối đa cho phép (" + _maxLineBytes + " bytes).");

                        ms.Write(_buffer, start, count);
                        _pos = _len;
                    }
                }
            }
        }

        public async Task<byte[]> ReadExactBytesAsync(int count, CancellationToken token)
        {
            if (count <= 0)
                return new byte[0];

            byte[] result = new byte[count];
            int copied = 0;

            if (_pos < _len)
            {
                int avail = Math.Min(count, _len - _pos);
                Buffer.BlockCopy(_buffer, _pos, result, 0, avail);
                _pos += avail;
                copied += avail;
            }

            while (copied < count)
            {
                int read = await _stream.ReadAsync(result, copied, count - copied, token).ConfigureAwait(false);
                if (read == 0)
                    break;
                copied += read;
            }

            if (copied == count)
                return result;

            byte[] truncated = new byte[copied];
            Buffer.BlockCopy(result, 0, truncated, 0, copied);
            return truncated;
        }

        private static string StripTrailingCr(string s)
        {
            if (!string.IsNullOrEmpty(s) && s[s.Length - 1] == '\r')
                return s.Substring(0, s.Length - 1);
            return s;
        }
    }
}
