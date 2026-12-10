using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using TicketBooking.Shared;

namespace nhom4_Real_time_booking_and_ticketing_system
{
    public static class PosterHelper
    {
        private static readonly object CacheLock = new object();
        private static readonly Dictionary<string, byte[]> ImageBytesCache =
            new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);

        private static readonly string[] SupportedExtensions = { ".jpg", ".jpeg", ".png", ".bmp" };

        public static Image LoadPosterImage(MovieModel movie, int fallbackWidth = 260, int fallbackHeight = 370)
        {
            if (movie != null)
            {
                string filePath = ResolvePosterFilePath(movie);
                if (!string.IsNullOrWhiteSpace(filePath))
                {
                    Image img = LoadImageFromBytesCached(filePath);
                    if (img != null)
                        return img;
                }
            }

            return CreateFallbackPoster(movie, fallbackWidth, fallbackHeight);
        }

        public static Color GetAgeRatingColor(string ageRating)
        {
            string code = string.IsNullOrWhiteSpace(ageRating)
                ? "P"
                : ageRating.Trim().ToUpperInvariant();

            switch (code)
            {
                case "P":
                    return Color.FromArgb(22, 163, 74);   // Xanh lá
                case "K":
                    return Color.FromArgb(37, 99, 235);   // Xanh dương
                case "T13":
                    return Color.FromArgb(217, 119, 6);   // Vàng cam
                case "T16":
                    return Color.FromArgb(234, 88, 12);   // Cam đậm
                case "T18":
                    return Color.FromArgb(220, 38, 38);   // Đỏ
                default:
                    return Color.FromArgb(71, 85, 105);   // Xám xanh
            }
        }

        public static string GetAgeRatingCode(MovieModel movie)
        {
            if (movie == null || string.IsNullOrWhiteSpace(movie.AgeRating))
                return "P";
            return movie.AgeRating.Trim().ToUpperInvariant();
        }

        public static string GetAgeRatingDescription(MovieModel movie)
        {
            if (movie != null && !string.IsNullOrWhiteSpace(movie.AgeRatingDesc))
                return movie.AgeRatingDesc.Trim();

            string code = GetAgeRatingCode(movie);
            switch (code)
            {
                case "P":
                    return "P - PHIM ĐƯỢC PHÉP PHỔ BIẾN ĐẾN NGƯỜI XEM Ở MỌI ĐỘ TUỔI";
                case "K":
                    return "K - PHIM DÀNH CHO NGƯỜI XEM DƯỚI 13 TUỔI VỚI ĐIỀU KIỆN XEM CÙNG CHA, MẸ HOẶC NGƯỜI GIÁM HỘ";
                case "T13":
                    return "T13 - PHIM ĐƯỢC PHỔ BIẾN ĐẾN NGƯỜI XEM TỪ ĐỦ 13 TUỔI TRỞ LÊN (13+)";
                case "T16":
                    return "T16 - PHIM ĐƯỢC PHỔ BIẾN ĐẾN NGƯỜI XEM TỪ ĐỦ 16 TUỔI TRỞ LÊN (16+)";
                case "T18":
                    return "T18 - PHIM ĐƯỢC PHỔ BIẾN ĐẾN NGƯỜI XEM TỪ ĐỦ 18 TUỔI TRỞ LÊN (18+)";
                default:
                    return code;
            }
        }

        private static string ResolvePosterFilePath(MovieModel movie)
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string[] posterDirs =
            {
                Path.Combine(baseDir, "Posters"),
                Path.GetFullPath(Path.Combine(baseDir, "..", "..", "Posters")),
                Path.GetFullPath(Path.Combine(baseDir, "..", "..", "..", "nhom4_Real-time booking and ticketing system", "Posters"))
            };

            foreach (string dir in posterDirs)
            {
                if (!Directory.Exists(dir))
                    continue;

                if (!string.IsNullOrWhiteSpace(movie.PosterFile))
                {
                    string explicitName = Path.GetFileName(movie.PosterFile.Trim());
                    string explicitPath = Path.Combine(dir, explicitName);
                    if (File.Exists(explicitPath))
                        return explicitPath;
                }

                for (int i = 0; i < SupportedExtensions.Length; i++)
                {
                    string byIdPath = Path.Combine(dir, "movie_" + movie.MovieId + SupportedExtensions[i]);
                    if (File.Exists(byIdPath))
                        return byIdPath;
                }
            }

            return null;
        }

        private static Image LoadImageFromBytesCached(string filePath)
        {
            try
            {
                byte[] bytes;
                lock (CacheLock)
                {
                    if (!ImageBytesCache.TryGetValue(filePath, out bytes))
                    {
                        bytes = File.ReadAllBytes(filePath);
                        ImageBytesCache[filePath] = bytes;
                    }
                }

                using (MemoryStream ms = new MemoryStream(bytes))
                using (Image decoded = Image.FromStream(ms))
                {
                    return new Bitmap(decoded);
                }
            }
            catch
            {
                return null;
            }
        }

        private static Image CreateFallbackPoster(MovieModel movie, int width, int height)
        {
            int w = Math.Max(160, width);
            int h = Math.Max(220, height);
            Bitmap bmp = new Bitmap(w, h);

            int seed = movie != null ? Math.Abs(movie.MovieId) : 1;
            Color[] paletteTop =
            {
                Color.FromArgb(30, 58, 138),
                Color.FromArgb(127, 29, 29),
                Color.FromArgb(6, 78, 59),
                Color.FromArgb(88, 28, 135),
                Color.FromArgb(124, 45, 18)
            };
            Color topColor = paletteTop[seed % paletteTop.Length];
            Color bottomColor = Color.FromArgb(15, 23, 42);

            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

                using (LinearGradientBrush bg = new LinearGradientBrush(new Rectangle(0, 0, w, h), topColor, bottomColor, 90F))
                {
                    g.FillRectangle(bg, 0, 0, w, h);
                }

                using (Pen borderPen = new Pen(Color.FromArgb(70, 255, 255, 255), 2F))
                {
                    g.DrawRectangle(borderPen, 6, 6, w - 12, h - 12);
                }

                string title = movie != null && !string.IsNullOrWhiteSpace(movie.Title)
                    ? movie.Title
                    : "Đang cập nhật";
                string genre = movie != null && !string.IsNullOrWhiteSpace(movie.Genre)
                    ? movie.Genre
                    : "Rạp Chiếu Phim";

                using (Font titleFont = new Font("Segoe UI", 13F, FontStyle.Bold))
                using (Font subFont = new Font("Segoe UI", 9.5F, FontStyle.Regular))
                using (Brush whiteBrush = new SolidBrush(Color.White))
                using (Brush mutedBrush = new SolidBrush(Color.FromArgb(203, 213, 225)))
                using (StringFormat center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                {
                    g.DrawString(title.ToUpperInvariant(), titleFont, whiteBrush, new RectangleF(16, 40, w - 32, h - 110), center);
                    g.DrawString(genre, subFont, mutedBrush, new RectangleF(16, h - 62, w - 32, 42), center);
                }
            }

            return bmp;
        }

        public static bool IsComingSoonMovie(MovieModel movie)
        {
            return CinemaPricingCatalog.IsComingSoonMovie(movie);
        }
    }
}
