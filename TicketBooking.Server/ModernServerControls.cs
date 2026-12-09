using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace TicketBooking.Server
{
    internal static class ServerTheme
    {
        public static readonly Color BgCanvas = Color.FromArgb(11, 17, 32);        // #0B1120
        public static readonly Color BgSurface = Color.FromArgb(17, 26, 46);       // #111A2E
        public static readonly Color BgCard = Color.FromArgb(22, 34, 56);          // #162238
        public static readonly Color BgInput = Color.FromArgb(13, 21, 38);         // #0D1526
        public static readonly Color BgTerminal = Color.FromArgb(8, 13, 24);       // #080D18
        public static readonly Color BorderSubtle = Color.FromArgb(36, 52, 79);    // #24344F
        public static readonly Color BorderBright = Color.FromArgb(56, 189, 248);  // #38BDF8

        public static readonly Color AccentCyan = Color.FromArgb(56, 189, 248);    // #38BDF8
        public static readonly Color AccentEmerald = Color.FromArgb(16, 185, 129); // #10B981
        public static readonly Color AccentIndigo = Color.FromArgb(129, 140, 248); // #818CF8
        public static readonly Color AccentPurple = Color.FromArgb(192, 132, 252); // #C084FC
        public static readonly Color AccentAmber = Color.FromArgb(251, 191, 36);   // #FBBF24
        public static readonly Color AccentOrange = Color.FromArgb(251, 146, 60);  // #FB923C
        public static readonly Color AccentRed = Color.FromArgb(239, 68, 68);      // #EF4444

        public static readonly Color TextPrimary = Color.FromArgb(248, 250, 252);  // #F8FAFC
        public static readonly Color TextSecondary = Color.FromArgb(148, 163, 184);// #94A3B8
        public static readonly Color TextMuted = Color.FromArgb(100, 116, 139);    // #64748B

        public static GraphicsPath CreateRoundedPath(Rectangle rect, int radius)
        {
            GraphicsPath path = new GraphicsPath();
            int diameter = Math.Max(2, radius * 2);
            if (diameter > rect.Width) diameter = rect.Width;
            if (diameter > rect.Height) diameter = rect.Height;

            Rectangle arc = new Rectangle(rect.Location, new Size(diameter, diameter));
            path.AddArc(arc, 180, 90);
            arc.X = rect.Right - diameter;
            path.AddArc(arc, 270, 90);
            arc.Y = rect.Bottom - diameter;
            path.AddArc(arc, 0, 90);
            arc.X = rect.Left;
            path.AddArc(arc, 90, 90);
            path.CloseFigure();
            return path;
        }

        public static void StyleCyberButton(Button button, Color normalColor, Color hoverColor, Color? borderColor = null)
        {
            if (button == null) return;
            button.FlatStyle = FlatStyle.Flat;
            button.UseVisualStyleBackColor = false;
            button.Cursor = Cursors.Hand;
            button.ForeColor = Color.White;
            button.BackColor = button.Enabled ? normalColor : Color.FromArgb(30, 41, 59);
            button.FlatAppearance.BorderSize = borderColor.HasValue ? 1 : 0;
            if (borderColor.HasValue)
            {
                button.FlatAppearance.BorderColor = borderColor.Value;
            }
            button.FlatAppearance.MouseOverBackColor = hoverColor;
            button.FlatAppearance.MouseDownBackColor = ControlPaint.Dark(hoverColor, 0.1f);

            button.EnabledChanged += (s, e) =>
            {
                if (button.Enabled)
                {
                    button.BackColor = normalColor;
                    button.ForeColor = Color.White;
                }
                else
                {
                    button.BackColor = Color.FromArgb(30, 41, 59);
                    button.ForeColor = TextMuted;
                }
            };
        }

        public static void StyleDarkTextBox(TextBox textBox)
        {
            if (textBox == null) return;
            textBox.BackColor = BgInput;
            textBox.ForeColor = TextPrimary;
            textBox.BorderStyle = BorderStyle.FixedSingle;
            textBox.Font = new Font("Segoe UI", 9.75F, FontStyle.Regular);
        }
    }

    internal sealed class RoundedCardPanel : Panel
    {
        public int CornerRadius { get; set; }
        public Color CardBackColor { get; set; }
        public Color BorderColor { get; set; }
        public Color AccentBarColor { get; set; }
        public bool ShowLeftAccentBar { get; set; }

        public RoundedCardPanel()
        {
            SetStyle(
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw |
                ControlStyles.UserPaint |
                ControlStyles.SupportsTransparentBackColor,
                true);
            DoubleBuffered = true;

            CornerRadius = 12;
            CardBackColor = ServerTheme.BgCard;
            BorderColor = ServerTheme.BorderSubtle;
            AccentBarColor = ServerTheme.AccentCyan;
            ShowLeftAccentBar = false;
            BackColor = Color.Transparent;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            Rectangle rect = new Rectangle(0, 0, Math.Max(1, Width - 1), Math.Max(1, Height - 1));
            using (GraphicsPath path = ServerTheme.CreateRoundedPath(rect, CornerRadius))
            using (SolidBrush fillBrush = new SolidBrush(CardBackColor))
            using (Pen borderPen = new Pen(BorderColor, 1F))
            {
                g.FillPath(fillBrush, path);

                if (ShowLeftAccentBar)
                {
                    Region prevClip = g.Clip;
                    g.SetClip(path);
                    using (LinearGradientBrush accentBrush = new LinearGradientBrush(
                        new Rectangle(0, 0, 5, Math.Max(1, Height)),
                        AccentBarColor,
                        Color.FromArgb(140, AccentBarColor),
                        90F))
                    {
                        g.FillRectangle(accentBrush, 0, 0, 4, Height);
                    }
                    g.Clip = prevClip;
                }

                g.DrawPath(borderPen, path);
            }

            base.OnPaint(e);
        }
    }

    internal sealed class CyberHeaderBanner : Panel
    {
        private bool _isOnline;
        private float _pulsePhase;

        public bool IsOnline
        {
            get { return _isOnline; }
            set
            {
                if (_isOnline != value)
                {
                    _isOnline = value;
                    Invalidate();
                }
            }
        }

        public float PulsePhase
        {
            get { return _pulsePhase; }
            set
            {
                _pulsePhase = value;
                Invalidate(new Rectangle(0, 0, 88, Height));
            }
        }

        public CyberHeaderBanner()
        {
            SetStyle(
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw |
                ControlStyles.UserPaint,
                true);
            DoubleBuffered = true;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            Rectangle bounds = new Rectangle(0, 0, Math.Max(1, Width), Math.Max(1, Height));
            using (LinearGradientBrush bgBrush = new LinearGradientBrush(
                bounds,
                Color.FromArgb(14, 23, 42),
                Color.FromArgb(20, 35, 64),
                0F))
            {
                g.FillRectangle(bgBrush, bounds);
            }

            // Lưới chấm trang trí phong cách NOC ở góc phải
            using (SolidBrush dotBrush = new SolidBrush(Color.FromArgb(28, 56, 189, 248)))
            {
                for (int x = Math.Max(340, Width - 380); x < Width - 12; x += 18)
                {
                    for (int y = 10; y < Height - 10; y += 16)
                    {
                        g.FillEllipse(dotBrush, x, y, 2, 2);
                    }
                }
            }

            // Vẽ logo Server Rack vector sắc nét bên trái
            Rectangle iconBox = new Rectangle(22, 15, 46, 46);
            Color glowColor = _isOnline ? ServerTheme.AccentEmerald : ServerTheme.AccentCyan;
            using (GraphicsPath iconPath = ServerTheme.CreateRoundedPath(iconBox, 11))
            using (LinearGradientBrush iconFill = new LinearGradientBrush(
                iconBox,
                Color.FromArgb(30, 58, 138),
                Color.FromArgb(15, 23, 42),
                135F))
            using (Pen iconBorder = new Pen(Color.FromArgb(170, glowColor), 1.5F))
            {
                g.FillPath(iconFill, iconPath);
                g.DrawPath(iconBorder, iconPath);
            }

            // 3 tầng thanh server rack + đèn LED trạng thái
            Color ledColor = _isOnline
                ? Color.FromArgb((int)(160 + 95 * Math.Sin(_pulsePhase)), 52, 211, 153)
                : ServerTheme.AccentCyan;

            using (SolidBrush rackBrush = new SolidBrush(Color.FromArgb(215, 226, 232, 240)))
            using (SolidBrush ledBrush = new SolidBrush(ledColor))
            {
                for (int i = 0; i < 3; i++)
                {
                    int y = 24 + i * 10;
                    g.FillRectangle(rackBrush, 31, y, 20, 5);
                    g.FillEllipse(ledBrush, 54, y, 5, 5);
                }
            }

            // Đường phát sáng gradient dưới đáy banner
            Rectangle lineRect = new Rectangle(0, Height - 2, Math.Max(1, Width), 2);
            using (LinearGradientBrush lineBrush = new LinearGradientBrush(
                lineRect,
                _isOnline ? ServerTheme.AccentEmerald : ServerTheme.AccentCyan,
                ServerTheme.AccentIndigo,
                0F))
            {
                g.FillRectangle(lineBrush, lineRect);
            }

            base.OnPaint(e);
        }
    }

    internal sealed class PulseStatusBadge : Control
    {
        private bool _isOnline;
        private float _pulsePhase;
        private string _uptimeText = "00:00:00";

        public bool IsOnline
        {
            get { return _isOnline; }
            set
            {
                _isOnline = value;
                Invalidate();
            }
        }

        public string UptimeText
        {
            get { return _uptimeText; }
            set
            {
                _uptimeText = value ?? "00:00:00";
                Invalidate();
            }
        }

        public void StepPulse(float phase)
        {
            _pulsePhase = phase;
            Invalidate();
        }

        public PulseStatusBadge()
        {
            SetStyle(
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw |
                ControlStyles.UserPaint |
                ControlStyles.SupportsTransparentBackColor,
                true);
            DoubleBuffered = true;

            Size = new Size(236, 40);
            BackColor = Color.Transparent;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            Rectangle rect = new Rectangle(1, 1, Math.Max(1, Width - 3), Math.Max(1, Height - 3));
            Color mainColor = _isOnline ? ServerTheme.AccentEmerald : ServerTheme.AccentRed;
            Color bgFill = _isOnline ? Color.FromArgb(20, 48, 42) : Color.FromArgb(44, 24, 34);

            using (GraphicsPath pill = ServerTheme.CreateRoundedPath(rect, rect.Height / 2))
            using (SolidBrush fill = new SolidBrush(bgFill))
            using (Pen border = new Pen(Color.FromArgb(180, mainColor), 1.3F))
            {
                g.FillPath(fill, pill);
                g.DrawPath(border, pill);
            }

            // Vòng sáng LED pulse
            int cx = 20;
            int cy = Height / 2;
            if (_isOnline)
            {
                float wave = (float)((Math.Sin(_pulsePhase) + 1.0) * 0.5); // 0..1
                float haloRadius = 6F + wave * 6F;
                int alpha = (int)(110 * (1F - wave * 0.7F));
                using (SolidBrush haloBrush = new SolidBrush(Color.FromArgb(Math.Max(15, alpha), mainColor)))
                {
                    g.FillEllipse(haloBrush, cx - haloRadius, cy - haloRadius, haloRadius * 2, haloRadius * 2);
                }
            }

            using (SolidBrush coreLed = new SolidBrush(mainColor))
            {
                g.FillEllipse(coreLed, cx - 5, cy - 5, 10, 10);
            }

            string statusText = _isOnline ? "ONLINE" : "OFFLINE";
            string subText = _isOnline ? ("•  " + _uptimeText) : "•  STANDBY";

            using (Font statusFont = new Font("Segoe UI", 9.5F, FontStyle.Bold))
            using (Font subFont = new Font("Consolas", 9.5F, FontStyle.Bold))
            using (SolidBrush statusBrush = new SolidBrush(mainColor))
            using (SolidBrush subBrush = new SolidBrush(ServerTheme.TextPrimary))
            {
                g.DrawString(statusText, statusFont, statusBrush, 35, 10);
                g.DrawString(subText, subFont, subBrush, 100, 11);
            }
        }
    }

    internal sealed class LiveActivitySparkline : Control
    {
        private readonly Queue<int> _samples = new Queue<int>();
        private const int MaxSamples = 32;
        public Color LineColor { get; set; }

        public LiveActivitySparkline()
        {
            SetStyle(
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw |
                ControlStyles.UserPaint |
                ControlStyles.SupportsTransparentBackColor,
                true);
            DoubleBuffered = true;

            LineColor = ServerTheme.AccentCyan;
            BackColor = Color.Transparent;
            for (int i = 0; i < MaxSamples; i++) _samples.Enqueue(0);
        }

        public void PushSample(int value)
        {
            _samples.Enqueue(Math.Max(0, value));
            while (_samples.Count > MaxSamples)
                _samples.Dequeue();
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            int w = Math.Max(10, Width - 4);
            int h = Math.Max(10, Height - 4);

            // Đường lưới ngang mờ
            using (Pen gridPen = new Pen(Color.FromArgb(35, 148, 163, 184), 1F))
            {
                g.DrawLine(gridPen, 2, h / 2 + 2, w + 2, h / 2 + 2);
                g.DrawLine(gridPen, 2, h + 1, w + 2, h + 1);
            }

            int[] values = _samples.ToArray();
            if (values.Length < 2) return;

            int maxVal = 4;
            for (int i = 0; i < values.Length; i++)
            {
                if (values[i] > maxVal) maxVal = values[i];
            }

            PointF[] pts = new PointF[values.Length];
            float stepX = (float)w / (values.Length - 1);
            for (int i = 0; i < values.Length; i++)
            {
                float norm = (float)values[i] / maxVal;
                float x = 2 + i * stepX;
                float y = 2 + h - (norm * (h - 6)) - 2;
                pts[i] = new PointF(x, y);
            }

            // Vùng tô mờ dưới đường sóng
            using (GraphicsPath fillPath = new GraphicsPath())
            {
                fillPath.AddLines(pts);
                fillPath.AddLine(pts[pts.Length - 1].X, h + 2, pts[0].X, h + 2);
                fillPath.CloseFigure();

                using (LinearGradientBrush areaBrush = new LinearGradientBrush(
                    new Rectangle(0, 0, Math.Max(1, Width), Math.Max(1, Height)),
                    Color.FromArgb(85, LineColor),
                    Color.FromArgb(5, LineColor),
                    90F))
                {
                    g.FillPath(areaBrush, fillPath);
                }
            }

            using (Pen linePen = new Pen(LineColor, 2F))
            {
                g.DrawLines(linePen, pts);
            }

            // Điểm sáng tại mẫu mới nhất
            PointF last = pts[pts.Length - 1];
            using (SolidBrush glow = new SolidBrush(Color.FromArgb(90, LineColor)))
            using (SolidBrush dot = new SolidBrush(Color.White))
            {
                g.FillEllipse(glow, last.X - 5, last.Y - 5, 10, 10);
                g.FillEllipse(dot, last.X - 2.5F, last.Y - 2.5F, 5, 5);
            }
        }
    }
}
