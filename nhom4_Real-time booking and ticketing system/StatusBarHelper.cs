using System;
using System.Drawing;
using System.Windows.Forms;
using TicketBooking.Shared;
using nhom4_Real_time_booking_and_ticketing_system.Network;

namespace nhom4_Real_time_booking_and_ticketing_system
{
    public static class StatusBarHelper
    {
        public static void Attach(Form form, ToolStripStatusLabel lblServer, ToolStripStatusLabel lblEndpoint)
        {
            Action refresh = delegate
            {
                if (form.IsDisposed || form.Disposing) return;
                var node = ServerSession.Current;
                if (lblServer != null && !lblServer.IsDisposed)
                {
                    lblServer.Text = (ServerSession.IsConnected && node != null) ? "Đã kết nối: " + node.Name : (node != null ? "Mất kết nối - đang thử lại..." : "Chưa kết nối");
                }
                if (lblEndpoint != null && !lblEndpoint.IsDisposed)
                {
                    lblEndpoint.Text = node != null ? node.Endpoint : "—";
                }
            };

            EventHandler onChanged = delegate
            {
                if (form.IsHandleCreated && !form.IsDisposed && !form.Disposing)
                {
                    try { form.BeginInvoke(refresh); } catch { }
                }
            };

            object bindLock = new object();
            bool isFormClosed = false;
            ClientConnection attachedConn = null;
            Action<ProtocolMessage> onMessage = delegate (ProtocolMessage msg)
            {
                if (msg == null || msg.MessageType != MessageTypes.SYSTEM_ANNOUNCEMENT)
                    return;

                if (form.IsDisposed || form.Disposing || !form.IsHandleCreated || !form.Visible)
                    return;

                AnnouncementPayload ann = null;
                try { ann = msg.GetData<AnnouncementPayload>(); } catch { }
                if (ann == null || string.IsNullOrWhiteSpace(ann.Message))
                    return;

                try
                {
                    form.BeginInvoke(new Action(delegate
                    {
                        if (!form.IsDisposed && !form.Disposing && form.Visible)
                        {
                            ShowAnnouncementBanner(form, ann);
                        }
                    }));
                }
                catch { }
            };

            Action bindConnection = delegate
            {
                lock (bindLock)
                {
                    if (attachedConn != null)
                    {
                        attachedConn.MessageReceived -= onMessage;
                        attachedConn = null;
                    }
                    if (!isFormClosed && AppSession.Connection != null)
                    {
                        attachedConn = AppSession.Connection;
                        attachedConn.MessageReceived -= onMessage;
                        attachedConn.MessageReceived += onMessage;
                    }
                }
            };

            Action onReconnected = delegate { bindConnection(); };
            Action onReconnectFailed = delegate
            {
                if (form.IsDisposed || form.Disposing || !form.IsHandleCreated || !form.Visible)
                    return;
                try
                {
                    form.BeginInvoke(new Action(delegate
                    {
                        if (!form.IsDisposed && !form.Disposing && form.Visible)
                        {
                            ShowAnnouncementBanner(form, new AnnouncementPayload
                            {
                                Title = "Mất kết nối hoàn toàn tới cụm Server",
                                Message = "Không thể kết nối lại sau nhiều lần thử. Vui lòng kiểm tra Server/Load Balancer và đăng nhập lại.",
                                Severity = "ALERT"
                            });
                        }
                    }));
                }
                catch { }
            };

            ServerSession.Changed += onChanged;
            AppSession.Reconnected += onReconnected;
            AppSession.ReconnectFailed += onReconnectFailed;
            bindConnection();

            form.FormClosed += delegate
            {
                ServerSession.Changed -= onChanged;
                AppSession.Reconnected -= onReconnected;
                AppSession.ReconnectFailed -= onReconnectFailed;
                lock (bindLock)
                {
                    isFormClosed = true;
                    if (attachedConn != null)
                    {
                        attachedConn.MessageReceived -= onMessage;
                        attachedConn = null;
                    }
                }
            };

            refresh();
        }

        private static void ShowAnnouncementBanner(Form form, AnnouncementPayload ann)
        {
            const string BannerName = "__pnlServerAnnouncementBanner";
            Control existing = null;
            foreach (Control c in form.Controls)
            {
                if (c.Name == BannerName)
                {
                    existing = c;
                    break;
                }
            }
            if (existing != null)
            {
                Timer oldTimer = existing.Tag as Timer;
                if (oldTimer != null)
                {
                    try { oldTimer.Stop(); oldTimer.Dispose(); } catch { }
                }
                form.Controls.Remove(existing);
                existing.Dispose();
            }

            string sev = (ann.Severity ?? "INFO").ToUpperInvariant();
            Color bg = sev == "ALERT" || sev == "URGENT"
                ? Color.FromArgb(153, 27, 27)
                : (sev == "PROMO" ? Color.FromArgb(146, 64, 14) : Color.FromArgb(12, 74, 110));
            Color accent = sev == "ALERT" || sev == "URGENT"
                ? Color.FromArgb(248, 113, 113)
                : (sev == "PROMO" ? Color.FromArgb(251, 191, 36) : Color.FromArgb(56, 189, 248));

            Panel banner = new Panel
            {
                Name = BannerName,
                BackColor = bg,
                Size = new Size(Math.Max(320, form.ClientSize.Width - 28), 54),
                Location = new Point(14, 10),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            };
            banner.Paint += (s, e) =>
            {
                using (Pen pen = new Pen(accent, 2F))
                {
                    e.Graphics.DrawRectangle(pen, 1, 1, banner.Width - 2, banner.Height - 2);
                }
            };

            Label lblTitle = new Label
            {
                Text = "📢  " + (string.IsNullOrWhiteSpace(ann.Title) ? "THÔNG BÁO TỪ RẠP CHIẾU PHIM" : ann.Title.ToUpperInvariant()),
                Font = new Font("Segoe UI", 9F, FontStyle.Bold),
                ForeColor = accent,
                BackColor = Color.Transparent,
                Location = new Point(12, 6),
                Size = new Size(banner.Width - 58, 18),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                AutoEllipsis = true
            };

            Label lblBody = new Label
            {
                Text = ann.Message,
                Font = new Font("Segoe UI", 9F, FontStyle.Regular),
                ForeColor = Color.White,
                BackColor = Color.Transparent,
                Location = new Point(12, 26),
                Size = new Size(banner.Width - 58, 22),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                AutoEllipsis = true
            };

            Timer hideTimer = new Timer { Interval = 12000 };
            banner.Tag = hideTimer;
            Button btnClose = new Button
            {
                Text = "✕",
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.Transparent,
                ForeColor = Color.White,
                Font = new Font("Segoe UI", 9F, FontStyle.Bold),
                Size = new Size(30, 30),
                Location = new Point(banner.Width - 38, 12),
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                Cursor = Cursors.Hand
            };
            btnClose.FlatAppearance.BorderSize = 0;

            Action closeBanner = delegate
            {
                try { hideTimer.Stop(); hideTimer.Dispose(); } catch { }
                if (!form.IsDisposed && !banner.IsDisposed)
                {
                    form.Controls.Remove(banner);
                    banner.Dispose();
                }
            };

            banner.Disposed += (s, e) => { try { hideTimer.Stop(); hideTimer.Dispose(); } catch { } };
            btnClose.Click += (s, e) => closeBanner();
            hideTimer.Tick += (s, e) => closeBanner();

            banner.Controls.Add(lblTitle);
            banner.Controls.Add(lblBody);
            banner.Controls.Add(btnClose);

            form.Controls.Add(banner);
            banner.BringToFront();
            hideTimer.Start();
        }
    }
}
