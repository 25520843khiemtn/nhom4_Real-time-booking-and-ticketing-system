using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace TicketBooking.Shared
{
    /// <summary>
    /// Bộ mã hóa mã QR chuẩn ISO/IEC 18004 (Byte Mode UTF-8, ECC Level M, Version 1..10) viết thuần C# không cần thư viện ngoài.
    /// </summary>
    public static class QrCodeEncoder
    {
        private struct VersionSpec
        {
            public int Version;
            public int TotalDataCodewords;
            public int EcCodewordsPerBlock;
            public int Group1Blocks;
            public int Group1DataCodewords;
            public int Group2Blocks;
            public int Group2DataCodewords;
            public int[] AlignmentCenters;
        }

        // Đặc tả chuẩn ISO/IEC 18004 cho ECC Level M (Version 1 -> 10, dung lượng tối đa 213 byte UTF-8).
        private static readonly VersionSpec[] SpecsM =
        {
            new VersionSpec { Version = 1, TotalDataCodewords = 16, EcCodewordsPerBlock = 10, Group1Blocks = 1, Group1DataCodewords = 16, Group2Blocks = 0, Group2DataCodewords = 0, AlignmentCenters = new int[0] },
            new VersionSpec { Version = 2, TotalDataCodewords = 28, EcCodewordsPerBlock = 16, Group1Blocks = 1, Group1DataCodewords = 28, Group2Blocks = 0, Group2DataCodewords = 0, AlignmentCenters = new[] { 6, 18 } },
            new VersionSpec { Version = 3, TotalDataCodewords = 44, EcCodewordsPerBlock = 26, Group1Blocks = 1, Group1DataCodewords = 44, Group2Blocks = 0, Group2DataCodewords = 0, AlignmentCenters = new[] { 6, 22 } },
            new VersionSpec { Version = 4, TotalDataCodewords = 64, EcCodewordsPerBlock = 18, Group1Blocks = 2, Group1DataCodewords = 32, Group2Blocks = 0, Group2DataCodewords = 0, AlignmentCenters = new[] { 6, 26 } },
            new VersionSpec { Version = 5, TotalDataCodewords = 86, EcCodewordsPerBlock = 24, Group1Blocks = 2, Group1DataCodewords = 43, Group2Blocks = 0, Group2DataCodewords = 0, AlignmentCenters = new[] { 6, 30 } },
            new VersionSpec { Version = 6, TotalDataCodewords = 108, EcCodewordsPerBlock = 16, Group1Blocks = 4, Group1DataCodewords = 27, Group2Blocks = 0, Group2DataCodewords = 0, AlignmentCenters = new[] { 6, 34 } },
            new VersionSpec { Version = 7, TotalDataCodewords = 124, EcCodewordsPerBlock = 18, Group1Blocks = 4, Group1DataCodewords = 31, Group2Blocks = 0, Group2DataCodewords = 0, AlignmentCenters = new[] { 6, 22, 38 } },
            new VersionSpec { Version = 8, TotalDataCodewords = 154, EcCodewordsPerBlock = 22, Group1Blocks = 2, Group1DataCodewords = 38, Group2Blocks = 2, Group2DataCodewords = 39, AlignmentCenters = new[] { 6, 24, 42 } },
            new VersionSpec { Version = 9, TotalDataCodewords = 182, EcCodewordsPerBlock = 22, Group1Blocks = 3, Group1DataCodewords = 36, Group2Blocks = 2, Group2DataCodewords = 37, AlignmentCenters = new[] { 6, 26, 46 } },
            new VersionSpec { Version = 10, TotalDataCodewords = 216, EcCodewordsPerBlock = 26, Group1Blocks = 4, Group1DataCodewords = 43, Group2Blocks = 1, Group2DataCodewords = 44, AlignmentCenters = new[] { 6, 28, 50 } }
        };

        public static bool[,] Encode(string text)
        {
            if (text == null)
                throw new ArgumentNullException("text");

            byte[] utf8Bytes = Encoding.UTF8.GetBytes(text);
            VersionSpec spec = SelectVersion(utf8Bytes.Length);
            byte[] dataCodewords = BuildDataCodewords(utf8Bytes, spec);
            byte[] allCodewords = AppendEccAndInterleave(dataCodewords, spec);

            int size = 17 + spec.Version * 4;
            bool[,] modules = new bool[size, size];
            bool[,] isFunction = new bool[size, size];

            DrawFunctionPatterns(modules, isFunction, spec);
            DrawCodewords(modules, isFunction, allCodewords);

            int bestMask = 0;
            int bestPenalty = int.MaxValue;
            for (int mask = 0; mask < 8; mask++)
            {
                ApplyMask(modules, isFunction, mask);
                DrawFormatBits(modules, isFunction, mask);
                int penalty = ComputePenaltyScore(modules);
                if (penalty < bestPenalty)
                {
                    bestPenalty = penalty;
                    bestMask = mask;
                }
                ApplyMask(modules, isFunction, mask);
            }

            ApplyMask(modules, isFunction, bestMask);
            DrawFormatBits(modules, isFunction, bestMask);
            return modules;
        }

        private static VersionSpec SelectVersion(int byteCount)
        {
            for (int i = 0; i < SpecsM.Length; i++)
            {
                VersionSpec spec = SpecsM[i];
                int charCountBits = spec.Version <= 9 ? 8 : 16;
                int requiredBits = 4 + charCountBits + byteCount * 8;
                if (requiredBits <= spec.TotalDataCodewords * 8)
                {
                    return spec;
                }
            }

            throw new ArgumentException("Nội dung QR quá dài (tối đa 213 byte UTF-8).");
        }

        private static byte[] BuildDataCodewords(byte[] data, VersionSpec spec)
        {
            List<bool> bits = new List<bool>(spec.TotalDataCodewords * 8);

            // Byte mode indicator: 0100
            AppendBits(bits, 0x4, 4);

            // Character count indicator: 8 bit cho V1..9, 16 bit cho V10
            int charCountBits = spec.Version <= 9 ? 8 : 16;
            AppendBits(bits, data.Length, charCountBits);

            foreach (byte b in data)
            {
                AppendBits(bits, b, 8);
            }

            int capacityBits = spec.TotalDataCodewords * 8;
            int terminatorBits = Math.Min(4, capacityBits - bits.Count);
            AppendBits(bits, 0, terminatorBits);

            int padZeroBits = (8 - (bits.Count % 8)) % 8;
            AppendBits(bits, 0, padZeroBits);

            byte[] result = new byte[spec.TotalDataCodewords];
            int idx = 0;
            for (int i = 0; i < bits.Count; i += 8)
            {
                byte val = 0;
                for (int b = 0; b < 8; b++)
                {
                    val = (byte)((val << 1) | (bits[i + b] ? 1 : 0));
                }
                result[idx++] = val;
            }

            byte padByte = 0xEC;
            while (idx < result.Length)
            {
                result[idx++] = padByte;
                padByte = padByte == 0xEC ? (byte)0x11 : (byte)0xEC;
            }

            return result;
        }

        private static void AppendBits(List<bool> bits, int value, int length)
        {
            for (int i = length - 1; i >= 0; i--)
            {
                bits.Add(((value >> i) & 1) != 0);
            }
        }

        private static byte[] AppendEccAndInterleave(byte[] data, VersionSpec spec)
        {
            int totalBlocks = spec.Group1Blocks + spec.Group2Blocks;
            byte[][] dataBlocks = new byte[totalBlocks][];
            byte[][] ecBlocks = new byte[totalBlocks][];
            byte[] generator = ComputeReedSolomonGenerator(spec.EcCodewordsPerBlock);

            int offset = 0;
            int blockIdx = 0;
            for (int i = 0; i < spec.Group1Blocks; i++)
            {
                byte[] block = new byte[spec.Group1DataCodewords];
                Array.Copy(data, offset, block, 0, spec.Group1DataCodewords);
                offset += spec.Group1DataCodewords;
                dataBlocks[blockIdx] = block;
                ecBlocks[blockIdx] = ComputeReedSolomonRemainder(block, generator);
                blockIdx++;
            }

            for (int i = 0; i < spec.Group2Blocks; i++)
            {
                byte[] block = new byte[spec.Group2DataCodewords];
                Array.Copy(data, offset, block, 0, spec.Group2DataCodewords);
                offset += spec.Group2DataCodewords;
                dataBlocks[blockIdx] = block;
                ecBlocks[blockIdx] = ComputeReedSolomonRemainder(block, generator);
                blockIdx++;
            }

            int maxDataLen = Math.Max(spec.Group1DataCodewords, spec.Group2DataCodewords);
            List<byte> interleaved = new List<byte>(spec.TotalDataCodewords + totalBlocks * spec.EcCodewordsPerBlock);

            for (int i = 0; i < maxDataLen; i++)
            {
                for (int b = 0; b < totalBlocks; b++)
                {
                    if (i < dataBlocks[b].Length)
                        interleaved.Add(dataBlocks[b][i]);
                }
            }

            for (int i = 0; i < spec.EcCodewordsPerBlock; i++)
            {
                for (int b = 0; b < totalBlocks; b++)
                {
                    interleaved.Add(ecBlocks[b][i]);
                }
            }

            return interleaved.ToArray();
        }

        private static byte[] ComputeReedSolomonGenerator(int degree)
        {
            byte[] poly = new byte[degree];
            poly[degree - 1] = 1;

            int root = 1;
            for (int i = 0; i < degree; i++)
            {
                for (int j = 0; j < degree; j++)
                {
                    poly[j] = MultiplyGf256(poly[j], (byte)root);
                    if (j + 1 < degree)
                    {
                        poly[j] ^= poly[j + 1];
                    }
                }
                root = MultiplyGf256((byte)root, 0x02);
            }
            return poly;
        }

        private static byte[] ComputeReedSolomonRemainder(byte[] data, byte[] generator)
        {
            byte[] rem = new byte[generator.Length];
            for (int i = 0; i < data.Length; i++)
            {
                byte factor = (byte)(data[i] ^ rem[0]);
                Array.Copy(rem, 1, rem, 0, rem.Length - 1);
                rem[rem.Length - 1] = 0;
                for (int j = 0; j < generator.Length; j++)
                {
                    rem[j] ^= MultiplyGf256(generator[j], factor);
                }
            }
            return rem;
        }

        private static byte MultiplyGf256(byte x, byte y)
        {
            int z = 0;
            for (int i = 7; i >= 0; i--)
            {
                z = (z << 1) ^ ((z >> 7) * 0x11D);
                z ^= ((y >> i) & 1) * x;
            }
            return (byte)z;
        }

        private static void SetFunctionModule(bool[,] modules, bool[,] isFunction, int x, int y, bool isDark)
        {
            modules[y, x] = isDark;
            isFunction[y, x] = true;
        }

        private static void DrawFunctionPatterns(bool[,] modules, bool[,] isFunction, VersionSpec spec)
        {
            int size = modules.GetLength(0);

            // Timing patterns
            for (int i = 0; i < size; i++)
            {
                SetFunctionModule(modules, isFunction, 6, i, i % 2 == 0);
                SetFunctionModule(modules, isFunction, i, 6, i % 2 == 0);
            }

            // 3 Finder patterns + separators
            DrawFinderPattern(modules, isFunction, 3, 3);
            DrawFinderPattern(modules, isFunction, size - 4, 3);
            DrawFinderPattern(modules, isFunction, 3, size - 4);

            // Alignment patterns (Version >= 2)
            int[] centers = spec.AlignmentCenters;
            int n = centers.Length;
            for (int i = 0; i < n; i++)
            {
                for (int j = 0; j < n; j++)
                {
                    if ((i == 0 && j == 0) || (i == 0 && j == n - 1) || (i == n - 1 && j == 0))
                        continue;

                    DrawAlignmentPattern(modules, isFunction, centers[i], centers[j]);
                }
            }

            // Reserve format info modules (sẽ ghi đè sau khi chọn mask tốt nhất)
            DrawFormatBits(modules, isFunction, 0);

            // Version info bits (Version >= 7)
            if (spec.Version >= 7)
            {
                DrawVersionBits(modules, isFunction, spec.Version);
            }
        }

        private static void DrawFinderPattern(bool[,] modules, bool[,] isFunction, int cx, int cy)
        {
            int size = modules.GetLength(0);
            for (int dy = -4; dy <= 4; dy++)
            {
                for (int dx = -4; dx <= 4; dx++)
                {
                    int x = cx + dx;
                    int y = cy + dy;
                    if (x >= 0 && x < size && y >= 0 && y < size)
                    {
                        int dist = Math.Max(Math.Abs(dx), Math.Abs(dy));
                        bool dark = dist != 2 && dist != 4;
                        SetFunctionModule(modules, isFunction, x, y, dark);
                    }
                }
            }
        }

        private static void DrawAlignmentPattern(bool[,] modules, bool[,] isFunction, int cx, int cy)
        {
            for (int dy = -2; dy <= 2; dy++)
            {
                for (int dx = -2; dx <= 2; dx++)
                {
                    int dist = Math.Max(Math.Abs(dx), Math.Abs(dy));
                    SetFunctionModule(modules, isFunction, cx + dx, cy + dy, dist != 1);
                }
            }
        }

        internal static int ComputeFormatBitsForLevelM(int mask)
        {
            // ECC Level M có format indicator = 00 (0)
            int data = (0 << 3) | (mask & 0x7);
            int rem = data;
            for (int i = 0; i < 10; i++)
            {
                rem = (rem << 1) ^ ((rem >> 9) * 0x537);
            }
            return ((data << 10) | rem) ^ 0x5412;
        }

        internal static int ComputeVersionBits(int version)
        {
            int rem = version;
            for (int i = 0; i < 12; i++)
            {
                rem = (rem << 1) ^ ((rem >> 11) * 0x1F25);
            }
            return (version << 12) | rem;
        }

        private static void DrawFormatBits(bool[,] modules, bool[,] isFunction, int mask)
        {
            int size = modules.GetLength(0);
            int bits = ComputeFormatBitsForLevelM(mask);

            // Bản sao 1 quanh góc trên-trái
            for (int i = 0; i <= 5; i++)
                SetFunctionModule(modules, isFunction, 8, i, ((bits >> i) & 1) != 0);
            SetFunctionModule(modules, isFunction, 8, 7, ((bits >> 6) & 1) != 0);
            SetFunctionModule(modules, isFunction, 8, 8, ((bits >> 7) & 1) != 0);
            SetFunctionModule(modules, isFunction, 7, 8, ((bits >> 8) & 1) != 0);
            for (int i = 9; i < 15; i++)
                SetFunctionModule(modules, isFunction, 14 - i, 8, ((bits >> i) & 1) != 0);

            // Bản sao 2 ở góc dưới-trái và trên-phải
            for (int i = 0; i < 8; i++)
                SetFunctionModule(modules, isFunction, size - 1 - i, 8, ((bits >> i) & 1) != 0);
            for (int i = 8; i < 15; i++)
                SetFunctionModule(modules, isFunction, 8, size - 15 + i, ((bits >> i) & 1) != 0);

            // Dark module cố định
            SetFunctionModule(modules, isFunction, 8, size - 8, true);
        }

        private static void DrawVersionBits(bool[,] modules, bool[,] isFunction, int version)
        {
            int size = modules.GetLength(0);
            int bits = ComputeVersionBits(version);
            for (int i = 0; i < 18; i++)
            {
                bool bit = ((bits >> i) & 1) != 0;
                int a = size - 11 + (i % 3);
                int b = i / 3;
                SetFunctionModule(modules, isFunction, a, b, bit);
                SetFunctionModule(modules, isFunction, b, a, bit);
            }
        }

        private static void DrawCodewords(bool[,] modules, bool[,] isFunction, byte[] data)
        {
            int size = modules.GetLength(0);
            int bitIndex = 0;
            int totalBits = data.Length * 8;

            for (int right = size - 1; right >= 1; right -= 2)
            {
                if (right == 6)
                    right = 5;

                bool upward = ((right + 1) & 2) == 0;
                for (int vert = 0; vert < size; vert++)
                {
                    int y = upward ? size - 1 - vert : vert;
                    for (int j = 0; j < 2; j++)
                    {
                        int x = right - j;
                        if (!isFunction[y, x])
                        {
                            bool dark = false;
                            if (bitIndex < totalBits)
                            {
                                dark = ((data[bitIndex >> 3] >> (7 - (bitIndex & 7))) & 1) != 0;
                                bitIndex++;
                            }
                            modules[y, x] = dark;
                        }
                    }
                }
            }
        }

        private static void ApplyMask(bool[,] modules, bool[,] isFunction, int mask)
        {
            int size = modules.GetLength(0);
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    if (isFunction[y, x])
                        continue;

                    bool invert;
                    switch (mask)
                    {
                        case 0: invert = (x + y) % 2 == 0; break;
                        case 1: invert = y % 2 == 0; break;
                        case 2: invert = x % 3 == 0; break;
                        case 3: invert = (x + y) % 3 == 0; break;
                        case 4: invert = (x / 3 + y / 2) % 2 == 0; break;
                        case 5: invert = ((x * y) % 2) + ((x * y) % 3) == 0; break;
                        case 6: invert = ((((x * y) % 2) + ((x * y) % 3)) % 2) == 0; break;
                        default: invert = ((((x + y) % 2) + ((x * y) % 3)) % 2) == 0; break;
                    }

                    if (invert)
                        modules[y, x] = !modules[y, x];
                }
            }
        }

        private static int ComputePenaltyScore(bool[,] modules)
        {
            int size = modules.GetLength(0);
            int score = 0;

            // Rule 1: 5+ ô liên tiếp cùng màu theo hàng & cột
            for (int y = 0; y < size; y++)
            {
                bool runColor = modules[y, 0];
                int runLen = 1;
                for (int x = 1; x < size; x++)
                {
                    if (modules[y, x] == runColor)
                    {
                        runLen++;
                        if (runLen == 5) score += 3;
                        else if (runLen > 5) score += 1;
                    }
                    else
                    {
                        runColor = modules[y, x];
                        runLen = 1;
                    }
                }
            }

            for (int x = 0; x < size; x++)
            {
                bool runColor = modules[0, x];
                int runLen = 1;
                for (int y = 1; y < size; y++)
                {
                    if (modules[y, x] == runColor)
                    {
                        runLen++;
                        if (runLen == 5) score += 3;
                        else if (runLen > 5) score += 1;
                    }
                    else
                    {
                        runColor = modules[y, x];
                        runLen = 1;
                    }
                }
            }

            // Rule 2: Khối 2x2 cùng màu
            for (int y = 0; y < size - 1; y++)
            {
                for (int x = 0; x < size - 1; x++)
                {
                    bool c = modules[y, x];
                    if (c == modules[y, x + 1] && c == modules[y + 1, x] && c == modules[y + 1, x + 1])
                        score += 3;
                }
            }

            // Rule 3: Mẫu giống finder pattern (10111010000 hoặc 00001011101)
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x <= size - 11; x++)
                {
                    if (MatchesFinderLikeRow(modules, x, y)) score += 40;
                    if (MatchesFinderLikeCol(modules, y, x)) score += 40;
                }
            }

            // Rule 4: Cân bằng tỷ lệ ô tối/sáng quanh 50%
            int darkCount = 0;
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                    if (modules[y, x]) darkCount++;

            int total = size * size;
            int k = Math.Abs(darkCount * 20 - total * 10) / total;
            score += k * 10;

            return score;
        }

        private static bool MatchesFinderLikeRow(bool[,] m, int x, int y)
        {
            return (m[y, x] && !m[y, x + 1] && m[y, x + 2] && m[y, x + 3] && m[y, x + 4] && !m[y, x + 5] && m[y, x + 6] && !m[y, x + 7] && !m[y, x + 8] && !m[y, x + 9] && !m[y, x + 10])
                || (!m[y, x] && !m[y, x + 1] && !m[y, x + 2] && !m[y, x + 3] && m[y, x + 4] && !m[y, x + 5] && m[y, x + 6] && m[y, x + 7] && m[y, x + 8] && !m[y, x + 9] && m[y, x + 10]);
        }

        private static bool MatchesFinderLikeCol(bool[,] m, int x, int y)
        {
            return (m[y, x] && !m[y + 1, x] && m[y + 2, x] && m[y + 3, x] && m[y + 4, x] && !m[y + 5, x] && m[y + 6, x] && !m[y + 7, x] && !m[y + 8, x] && !m[y + 9, x] && !m[y + 10, x])
                || (!m[y, x] && !m[y + 1, x] && !m[y + 2, x] && !m[y + 3, x] && m[y + 4, x] && !m[y + 5, x] && m[y + 6, x] && m[y + 7, x] && m[y + 8, x] && !m[y + 9, x] && m[y + 10, x]);
        }

        /// <summary>
        /// Xuất mã QR trực tiếp thành mảng byte ảnh PNG chuẩn Truecolor RGB 24-bit (không phụ thuộc System.Drawing/GDI+).
        /// Dùng để đính kèm hình QR sắc nét và tương thích tuyệt đối với Gmail Web/Mobile, Outlook, Apple Mail.
        /// </summary>
        public static byte[] EncodeToPngBytes(string text, int pixelsPerModule = 6, int quietZoneModules = 4)
        {
            bool[,] modules = Encode(text);
            int scale = Math.Max(2, pixelsPerModule);
            int quiet = Math.Max(2, quietZoneModules);
            int moduleCount = modules.GetLength(0);
            int totalModules = moduleCount + quiet * 2;
            int imageSize = totalModules * scale;

            // Mỗi hàng PNG gồm 1 byte filter (0 = None) + imageSize * 3 byte RGB (0,0,0 = đen; 255,255,255 = trắng)
            int stride = 1 + (imageSize * 3);
            byte[] rawImage = new byte[stride * imageSize];

            for (int y = 0; y < imageSize; y++)
            {
                int rowOffset = y * stride;
                rawImage[rowOffset] = 0; // Filter None
                int my = (y / scale) - quiet;
                bool inY = my >= 0 && my < moduleCount;

                for (int x = 0; x < imageSize; x++)
                {
                    int mx = (x / scale) - quiet;
                    bool isDark = inY && mx >= 0 && mx < moduleCount && modules[my, mx];
                    byte channel = isDark ? (byte)0 : (byte)255;
                    int pixelOffset = rowOffset + 1 + (x * 3);
                    rawImage[pixelOffset] = channel;
                    rawImage[pixelOffset + 1] = channel;
                    rawImage[pixelOffset + 2] = channel;
                }
            }

            byte[] zlibData = CompressZlib(rawImage);

            using (MemoryStream png = new MemoryStream())
            {
                // PNG Signature
                png.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }, 0, 8);

                // IHDR chunk (13 bytes): Width, Height, BitDepth=8, ColorType=2 (Truecolor RGB 24-bit), Compression=0, Filter=0, Interlace=0
                byte[] ihdr = new byte[13];
                WriteBigEndianInt32(ihdr, 0, imageSize);
                WriteBigEndianInt32(ihdr, 4, imageSize);
                ihdr[8] = 8;
                ihdr[9] = 2;
                ihdr[10] = 0;
                ihdr[11] = 0;
                ihdr[12] = 0;
                WritePngChunk(png, "IHDR", ihdr);

                // IDAT chunk
                WritePngChunk(png, "IDAT", zlibData);

                // IEND chunk
                WritePngChunk(png, "IEND", new byte[0]);

                return png.ToArray();
            }
        }

        private static byte[] CompressZlib(byte[] rawData)
        {
            using (MemoryStream ms = new MemoryStream())
            {
                // Header Zlib (CM=8 Deflate, CINFO=7 32KB window, FCHECK hợp lệ -> 0x78 0x9C)
                ms.WriteByte(0x78);
                ms.WriteByte(0x9C);

                using (DeflateStream ds = new DeflateStream(ms, CompressionLevel.Optimal, leaveOpen: true))
                {
                    ds.Write(rawData, 0, rawData.Length);
                }

                uint adler = ComputeAdler32(rawData);
                byte[] adlerBytes = new byte[4];
                WriteBigEndianUInt32(adlerBytes, 0, adler);
                ms.Write(adlerBytes, 0, 4);

                return ms.ToArray();
            }
        }

        private static uint ComputeAdler32(byte[] data)
        {
            const uint modAdler = 65521;
            uint a = 1;
            uint b = 0;
            for (int i = 0; i < data.Length; i++)
            {
                a = (a + data[i]) % modAdler;
                b = (b + a) % modAdler;
            }
            return (b << 16) | a;
        }

        private static void WritePngChunk(Stream output, string chunkType, byte[] data)
        {
            byte[] lenBytes = new byte[4];
            WriteBigEndianInt32(lenBytes, 0, data.Length);
            output.Write(lenBytes, 0, 4);

            byte[] typeBytes = Encoding.ASCII.GetBytes(chunkType);
            output.Write(typeBytes, 0, 4);

            if (data.Length > 0)
                output.Write(data, 0, data.Length);

            uint crc = ComputeCrc32(typeBytes, data);
            byte[] crcBytes = new byte[4];
            WriteBigEndianUInt32(crcBytes, 0, crc);
            output.Write(crcBytes, 0, 4);
        }

        private static uint ComputeCrc32(byte[] typeBytes, byte[] data)
        {
            uint crc = 0xFFFFFFFFu;
            crc = UpdateCrc32(crc, typeBytes);
            crc = UpdateCrc32(crc, data);
            return crc ^ 0xFFFFFFFFu;
        }

        private static uint UpdateCrc32(uint crc, byte[] buffer)
        {
            for (int i = 0; i < buffer.Length; i++)
            {
                crc ^= buffer[i];
                for (int bit = 0; bit < 8; bit++)
                {
                    if ((crc & 1u) != 0)
                        crc = (crc >> 1) ^ 0xEDB88320u;
                    else
                        crc >>= 1;
                }
            }
            return crc;
        }

        private static void WriteBigEndianInt32(byte[] buffer, int offset, int value)
        {
            WriteBigEndianUInt32(buffer, offset, (uint)value);
        }

        private static void WriteBigEndianUInt32(byte[] buffer, int offset, uint value)
        {
            buffer[offset] = (byte)((value >> 24) & 0xFF);
            buffer[offset + 1] = (byte)((value >> 16) & 0xFF);
            buffer[offset + 2] = (byte)((value >> 8) & 0xFF);
            buffer[offset + 3] = (byte)(value & 0xFF);
        }
    }
}
