using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Mail;
using System.Net.Mime;
using System.Text;
using System.Threading.Tasks;
using System.Xml.Linq;

namespace TicketBooking.Server
{
    public class EmailSendResult
    {
        public bool Success { get; set; }
        public bool UsedDevLogFallback { get; set; }
        public string ErrorMessage { get; set; }
    }

    public class TicketEmailModel
    {
        public string ToEmail { get; set; }
        public string CustomerName { get; set; }
        public string Username { get; set; }
        public int TransactionId { get; set; }
        public string MovieTitle { get; set; }
        public string RoomName { get; set; }
        public DateTime StartTime { get; set; }
        public DateTime BuyTime { get; set; }
        public List<string> SeatIds { get; set; }
        public string ComboSummary { get; set; }
        public decimal ComboTotal { get; set; }
        public string VoucherCode { get; set; }
        public decimal DiscountAmount { get; set; }
        public decimal TotalPrice { get; set; }
        public string QrPayload { get; set; }
        public byte[] QrPngBytes { get; set; }

        public TicketEmailModel()
        {
            SeatIds = new List<string>();
        }
    }

    public interface IEmailSender
    {
        Task<EmailSendResult> SendRegistrationOtpAsync(
            string toEmail,
            string fullName,
            string username,
            string otpCode,
            int expiresInSeconds);

        Task<EmailSendResult> SendPasswordResetOtpAsync(
            string toEmail,
            string fullName,
            string username,
            string otpCode,
            int expiresInSeconds);

        Task<EmailSendResult> SendElectronicTicketAsync(TicketEmailModel ticket);
    }

    public class EmailOtpService : IEmailSender
    {
        private const string DefaultSmtpHost = "smtp.gmail.com";
        private const int DefaultSmtpPort = 587;
        private const string DefaultSmtpConfigFile = "smtp_config.txt";
        private const string DefaultFromName = "Rạp Chiếu Phim Nhóm 4";

        private readonly Action<string> _log;
        private readonly string _smtpHost;
        private readonly int _smtpPort;
        private readonly string _smtpConfigFile;
        private readonly string _fromName;
        private readonly bool _allowDevOtpInServerLog;

        static EmailOtpService()
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
        }

        public EmailOtpService(Action<string> logCallback = null)
        {
            _log = logCallback;
            _smtpHost = ReadConfigSetting("SmtpHost", DefaultSmtpHost);
            _smtpPort = ReadIntConfigSetting("SmtpPort", DefaultSmtpPort);
            _smtpConfigFile = ReadConfigSetting("SmtpConfigFile", DefaultSmtpConfigFile);
            _fromName = ReadConfigSetting("SmtpFromName", DefaultFromName);
            _allowDevOtpInServerLog = ReadBoolConfigSetting("AllowDevOtpInServerLog", false);
        }

        public async Task<EmailSendResult> SendRegistrationOtpAsync(
            string toEmail,
            string fullName,
            string username,
            string otpCode,
            int expiresInSeconds)
        {
            string senderEmail;
            string appPassword;
            string resolvedPath;
            if (!TryLoadSmtpCredentials(out senderEmail, out appPassword, out resolvedPath))
            {
                if (_allowDevOtpInServerLog)
                {
                    _log?.Invoke(
                        $"[OTP_DEV] Chưa có '{_smtpConfigFile}' nhưng AllowDevOtpInServerLog=true -> Mã OTP cho '{toEmail}' (user '{username}') là: {otpCode} (hạn {expiresInSeconds} giây).");
                    return new EmailSendResult
                    {
                        Success = true,
                        UsedDevLogFallback = true
                    };
                }

                _log?.Invoke($"[OTP_WARN] Chưa cấu hình Gmail SMTP ('{_smtpConfigFile}' tại '{AppDomain.CurrentDomain.BaseDirectory}').");
                return new EmailSendResult
                {
                    Success = false,
                    ErrorMessage = "Server chưa cấu hình Gmail SMTP (smtp_config.txt). Vui lòng liên hệ quản trị viên."
                };
            }

            try
            {
                string displayName = string.IsNullOrWhiteSpace(fullName) ? username : fullName.Trim();
                int expireMinutes = Math.Max(1, (int)Math.Ceiling(expiresInSeconds / 60.0));

                using (MailMessage mail = new MailMessage())
                {
                    mail.From = new MailAddress(senderEmail, _fromName, Encoding.UTF8);
                    mail.ReplyToList.Add(new MailAddress(senderEmail, _fromName, Encoding.UTF8));
                    mail.To.Add(new MailAddress(toEmail));
                    mail.Subject = "Xác nhận đăng ký tài khoản - Mã OTP " + otpCode;
                    mail.SubjectEncoding = Encoding.UTF8;
                    mail.BodyEncoding = Encoding.UTF8;
                    mail.Headers.Add("Auto-Submitted", "auto-generated");

                    AlternateView plainView = AlternateView.CreateAlternateViewFromString(
                        BuildRegistrationOtpPlainText(displayName, username, otpCode, expireMinutes),
                        Encoding.UTF8,
                        MediaTypeNames.Text.Plain);
                    AlternateView htmlView = AlternateView.CreateAlternateViewFromString(
                        BuildHtmlBody(displayName, username, otpCode, expireMinutes),
                        Encoding.UTF8,
                        MediaTypeNames.Text.Html);
                    mail.AlternateViews.Add(plainView);
                    mail.AlternateViews.Add(htmlView);

                    using (SmtpClient client = new SmtpClient(_smtpHost, _smtpPort))
                    {
                        client.EnableSsl = true;
                        client.DeliveryMethod = SmtpDeliveryMethod.Network;
                        client.UseDefaultCredentials = false;
                        client.Credentials = new NetworkCredential(senderEmail, appPassword);
                        client.Timeout = 15000;

                        await client.SendMailAsync(mail).ConfigureAwait(false);
                    }
                }

                _log?.Invoke($"[OTP_MAIL] Đã gửi mã xác nhận đăng ký tới '{toEmail}' (cấu hình: {Path.GetFileName(resolvedPath)}).");
                return new EmailSendResult
                {
                    Success = true,
                    UsedDevLogFallback = false
                };
            }
            catch (Exception ex)
            {
                _log?.Invoke($"[OTP_ERR] Gửi Gmail SMTP tới '{toEmail}' thất bại: {ex.Message}");

                if (_allowDevOtpInServerLog)
                {
                    _log?.Invoke(
                        $"[OTP_DEV] Chế độ dự phòng (AllowDevOtpInServerLog=true) -> Mã OTP cho '{toEmail}' (user '{username}') là: {otpCode} (hạn {expiresInSeconds} giây).");
                    return new EmailSendResult
                    {
                        Success = true,
                        UsedDevLogFallback = true
                    };
                }

                return new EmailSendResult
                {
                    Success = false,
                    ErrorMessage = "Không thể gửi email xác nhận qua Gmail. Vui lòng kiểm tra kết nối mạng hoặc cấu hình SMTP trên Server."
                };
            }
        }

        public async Task<EmailSendResult> SendPasswordResetOtpAsync(
            string toEmail,
            string fullName,
            string username,
            string otpCode,
            int expiresInSeconds)
        {
            string senderEmail;
            string appPassword;
            string resolvedPath;
            if (!TryLoadSmtpCredentials(out senderEmail, out appPassword, out resolvedPath))
            {
                if (_allowDevOtpInServerLog)
                {
                    _log?.Invoke(
                        $"[OTP_DEV] Quên mật khẩu (AllowDevOtpInServerLog=true) -> Mã OTP đặt lại mật khẩu cho '{toEmail}' (user '{username}') là: {otpCode} (hạn {expiresInSeconds} giây).");
                    return new EmailSendResult
                    {
                        Success = true,
                        UsedDevLogFallback = true
                    };
                }

                _log?.Invoke($"[OTP_WARN] Chưa cấu hình Gmail SMTP ('{_smtpConfigFile}') khi gửi OTP quên mật khẩu.");
                return new EmailSendResult
                {
                    Success = false,
                    ErrorMessage = "Server chưa cấu hình Gmail SMTP (smtp_config.txt). Vui lòng liên hệ quản trị viên."
                };
            }

            try
            {
                string displayName = string.IsNullOrWhiteSpace(fullName) ? username : fullName.Trim();
                int expireMinutes = Math.Max(1, (int)Math.Ceiling(expiresInSeconds / 60.0));

                using (MailMessage mail = new MailMessage())
                {
                    mail.From = new MailAddress(senderEmail, _fromName, Encoding.UTF8);
                    mail.ReplyToList.Add(new MailAddress(senderEmail, _fromName, Encoding.UTF8));
                    mail.To.Add(new MailAddress(toEmail));
                    mail.Subject = "Đặt lại mật khẩu tài khoản - Mã xác nhận " + otpCode;
                    mail.SubjectEncoding = Encoding.UTF8;
                    mail.BodyEncoding = Encoding.UTF8;
                    mail.Headers.Add("Auto-Submitted", "auto-generated");

                    AlternateView plainView = AlternateView.CreateAlternateViewFromString(
                        BuildResetPasswordPlainText(displayName, username, otpCode, expireMinutes),
                        Encoding.UTF8,
                        MediaTypeNames.Text.Plain);
                    AlternateView htmlView = AlternateView.CreateAlternateViewFromString(
                        BuildResetPasswordHtmlBody(displayName, username, otpCode, expireMinutes),
                        Encoding.UTF8,
                        MediaTypeNames.Text.Html);
                    mail.AlternateViews.Add(plainView);
                    mail.AlternateViews.Add(htmlView);

                    using (SmtpClient client = new SmtpClient(_smtpHost, _smtpPort))
                    {
                        client.EnableSsl = true;
                        client.DeliveryMethod = SmtpDeliveryMethod.Network;
                        client.UseDefaultCredentials = false;
                        client.Credentials = new NetworkCredential(senderEmail, appPassword);
                        client.Timeout = 15000;

                        await client.SendMailAsync(mail).ConfigureAwait(false);
                    }
                }

                _log?.Invoke($"[OTP_MAIL] Đã gửi mã OTP đặt lại mật khẩu tới '{toEmail}' (cấu hình: {Path.GetFileName(resolvedPath)}).");
                return new EmailSendResult
                {
                    Success = true,
                    UsedDevLogFallback = false
                };
            }
            catch (Exception ex)
            {
                _log?.Invoke($"[OTP_ERR] Gửi Gmail OTP đặt lại mật khẩu tới '{toEmail}' thất bại: {ex.Message}");

                if (_allowDevOtpInServerLog)
                {
                    _log?.Invoke(
                        $"[OTP_DEV] Chế độ dự phòng quên mật khẩu -> Mã OTP cho '{toEmail}' (user '{username}') là: {otpCode} (hạn {expiresInSeconds} giây).");
                    return new EmailSendResult
                    {
                        Success = true,
                        UsedDevLogFallback = true
                    };
                }

                return new EmailSendResult
                {
                    Success = false,
                    ErrorMessage = "Không thể gửi email xác nhận qua Gmail. Vui lòng kiểm tra kết nối mạng hoặc cấu hình SMTP trên Server."
                };
            }
        }

        public async Task<EmailSendResult> SendElectronicTicketAsync(TicketEmailModel ticket)
        {
            if (ticket == null || string.IsNullOrWhiteSpace(ticket.ToEmail))
            {
                return new EmailSendResult { Success = false, ErrorMessage = "Thiếu địa chỉ email người nhận vé." };
            }

            string senderEmail;
            string appPassword;
            string resolvedPath;
            if (!TryLoadSmtpCredentials(out senderEmail, out appPassword, out resolvedPath))
            {
                _log?.Invoke($"[TICKET_MAIL] Bỏ qua gửi vé điện tử Mã GD #{ticket.TransactionId} tới '{ticket.ToEmail}' do Server chưa cấu hình '{_smtpConfigFile}'.");
                return new EmailSendResult
                {
                    Success = false,
                    ErrorMessage = "Server chưa cấu hình Gmail SMTP."
                };
            }

            try
            {
                // Content-ID duy nhất theo RFC 2392 để Gmail không xung đột cache/thread giữa nhiều vé khác nhau
                string qrCid = string.Format("qr-gd{0}-{1}@ticketbooking.local",
                    ticket.TransactionId,
                    Guid.NewGuid().ToString("N").Substring(0, 8));
                string html = BuildElectronicTicketHtmlBody(ticket, qrCid);
                string plainText = BuildElectronicTicketPlainText(ticket);
                string movieTitle = string.IsNullOrWhiteSpace(ticket.MovieTitle) ? "Đặt vé xem phim" : ticket.MovieTitle.Trim();

                using (MailMessage mail = new MailMessage())
                {
                    mail.From = new MailAddress(senderEmail, _fromName, Encoding.UTF8);
                    mail.ReplyToList.Add(new MailAddress(senderEmail, _fromName, Encoding.UTF8));
                    mail.To.Add(new MailAddress(ticket.ToEmail));
                    mail.Subject = string.Format("Xác nhận vé xem phim #GD{0} - {1}", ticket.TransactionId, movieTitle);
                    mail.SubjectEncoding = Encoding.UTF8;
                    mail.BodyEncoding = Encoding.UTF8;
                    mail.Headers.Add("Auto-Submitted", "auto-generated");

                    // Luôn kèm bản text/plain trước text/html (multipart/alternative chuẩn RFC 2046) để giảm điểm Spam tối đa
                    AlternateView plainView = AlternateView.CreateAlternateViewFromString(plainText, Encoding.UTF8, MediaTypeNames.Text.Plain);
                    AlternateView htmlView = AlternateView.CreateAlternateViewFromString(html, Encoding.UTF8, MediaTypeNames.Text.Html);

                    MemoryStream inlineQrStream = null;
                    MemoryStream attachQrStream = null;
                    try
                    {
                        if (ticket.QrPngBytes != null && ticket.QrPngBytes.Length > 0)
                        {
                            inlineQrStream = new MemoryStream(ticket.QrPngBytes);
                            LinkedResource qrResource = new LinkedResource(inlineQrStream, new ContentType("image/png"));
                            qrResource.ContentId = qrCid;
                            qrResource.TransferEncoding = TransferEncoding.Base64;
                            qrResource.ContentType.Name = "qr_inline_" + ticket.TransactionId + ".png";
                            htmlView.LinkedResources.Add(qrResource);

                            // Tên file đính kèm tách biệt hoàn toàn với inline resource để Gmail không nhầm lẫn CID
                            string attachmentFileName = "VeDienTu_GD" + ticket.TransactionId + ".png";
                            attachQrStream = new MemoryStream(ticket.QrPngBytes);
                            Attachment qrAttachment = new Attachment(attachQrStream, attachmentFileName, "image/png");
                            qrAttachment.TransferEncoding = TransferEncoding.Base64;
                            qrAttachment.ContentDisposition.Inline = false;
                            qrAttachment.ContentDisposition.DispositionType = DispositionTypeNames.Attachment;
                            qrAttachment.ContentDisposition.FileName = attachmentFileName;
                            mail.Attachments.Add(qrAttachment);
                        }

                        mail.AlternateViews.Add(plainView);
                        mail.AlternateViews.Add(htmlView);

                        using (SmtpClient client = new SmtpClient(_smtpHost, _smtpPort))
                        {
                            client.EnableSsl = true;
                            client.DeliveryMethod = SmtpDeliveryMethod.Network;
                            client.UseDefaultCredentials = false;
                            client.Credentials = new NetworkCredential(senderEmail, appPassword);
                            client.Timeout = 15000;

                            await client.SendMailAsync(mail).ConfigureAwait(false);
                        }
                    }
                    finally
                    {
                        if (inlineQrStream != null) inlineQrStream.Dispose();
                        if (attachQrStream != null) attachQrStream.Dispose();
                    }
                }

                _log?.Invoke($"[TICKET_MAIL] Đã gửi Vé Điện Tử kèm mã QR check-in (Mã GD #{ticket.TransactionId}) tới '{ticket.ToEmail}'.");
                return new EmailSendResult { Success = true };
            }
            catch (Exception ex)
            {
                _log?.Invoke($"[TICKET_MAIL] Gửi Vé Điện Tử (Mã GD #{ticket.TransactionId}) tới '{ticket.ToEmail}' thất bại: {ex.Message}");
                return new EmailSendResult { Success = false, ErrorMessage = ex.Message };
            }
        }

        private static string BuildResetPasswordHtmlBody(string displayName, string username, string otpCode, int expireMinutes)
        {
            string safeName = EscapeHtml(displayName);
            string safeUsername = EscapeHtml(username);
            string safeOtp = EscapeHtml(otpCode);

            StringBuilder sb = new StringBuilder();
            sb.Append("<!DOCTYPE html><html lang='vi'><body style='font-family:Segoe UI,Arial,sans-serif;background:#f4f6fa;padding:24px;color:#1f2937;'>");
            sb.Append("<div style='max-width:520px;margin:0 auto;background:#ffffff;border-radius:12px;padding:28px;border:1px solid #e5e7eb;'>");
            sb.Append("<h2 style='margin-top:0;color:#1d4ed8;'>Yêu cầu đặt lại mật khẩu</h2>");
            sb.AppendFormat("<p>Xin chào <strong>{0}</strong>,</p>", safeName);
            sb.AppendFormat("<p>Hệ thống nhận được yêu cầu đặt lại mật khẩu cho tài khoản <strong>{0}</strong>.</p>", safeUsername);
            sb.Append("<p>Nhập mã xác nhận 6 chữ số dưới đây trên ứng dụng để tạo mật khẩu mới:</p>");
            sb.AppendFormat("<div style='text-align:center;margin:22px 0;'><span style='display:inline-block;font-size:32px;font-weight:700;letter-spacing:8px;padding:14px 28px;background:#eff6ff;color:#1d4ed8;border:2px dashed #2563eb;border-radius:10px;'>{0}</span></div>", safeOtp);
            sb.AppendFormat("<p>Mã có hiệu lực trong <strong>{0} phút</strong>. Tuyệt đối không chia sẻ mã này cho bất kỳ ai.</p>", expireMinutes);
            sb.Append("<p style='font-size:12px;color:#6b7280;margin-top:24px;'>Nếu bạn không yêu cầu đặt lại mật khẩu, hãy bỏ qua email này — mật khẩu hiện tại của bạn vẫn được giữ an toàn.</p>");
            sb.Append("</div></body></html>");
            return sb.ToString();
        }

        private static string BuildRegistrationOtpPlainText(string displayName, string username, string otpCode, int expireMinutes)
        {
            return string.Format(
                "Xin chào {0},\r\n\r\n" +
                "Bạn vừa yêu cầu đăng ký tài khoản {1} trên hệ thống Rạp Chiếu Phim Nhóm 4.\r\n" +
                "Mã xác nhận (OTP) của bạn là: {2}\r\n" +
                "Mã có hiệu lực trong {3} phút. Vui lòng không chia sẻ mã này cho bất kỳ ai.\r\n\r\n" +
                "Nếu bạn không thực hiện yêu cầu này, hãy bỏ qua email này.\r\n" +
                "Trân trọng,\r\nRạp Chiếu Phim Nhóm 4",
                displayName, username, otpCode, expireMinutes);
        }

        private static string BuildResetPasswordPlainText(string displayName, string username, string otpCode, int expireMinutes)
        {
            return string.Format(
                "Xin chào {0},\r\n\r\n" +
                "Hệ thống nhận được yêu cầu đặt lại mật khẩu cho tài khoản {1}.\r\n" +
                "Mã xác nhận đặt lại mật khẩu của bạn là: {2}\r\n" +
                "Mã có hiệu lực trong {3} phút. Vui lòng không chia sẻ mã này cho bất kỳ ai.\r\n\r\n" +
                "Nếu bạn không yêu cầu đặt lại mật khẩu, hãy bỏ qua email này.\r\n" +
                "Trân trọng,\r\nRạp Chiếu Phim Nhóm 4",
                displayName, username, otpCode, expireMinutes);
        }

        internal static string BuildElectronicTicketPlainText(TicketEmailModel ticket)
        {
            string customer = string.IsNullOrWhiteSpace(ticket.CustomerName) ? ticket.Username : ticket.CustomerName;
            string movie = string.IsNullOrWhiteSpace(ticket.MovieTitle) ? "Suất chiếu rạp" : ticket.MovieTitle;
            string room = string.IsNullOrWhiteSpace(ticket.RoomName) ? "Phòng chiếu" : ticket.RoomName;
            string seats = ticket.SeatIds != null && ticket.SeatIds.Count > 0
                ? string.Join(", ", ticket.SeatIds.Select(TicketBooking.Shared.CinemaPricingCatalog.FormatSeatWithTier))
                : "N/A";

            StringBuilder sb = new StringBuilder();
            sb.AppendFormat("Xin chào {0},\r\n\r\n", customer);
            sb.AppendLine("Cảm ơn bạn đã đặt vé thành công tại Rạp Chiếu Phim Nhóm 4.");
            sb.AppendLine("Thông tin vé điện tử của bạn:");
            sb.AppendFormat("- Mã giao dịch: #GD{0}\r\n", ticket.TransactionId);
            sb.AppendFormat("- Phim: {0}\r\n", movie);
            sb.AppendFormat("- Phòng chiếu: {0}\r\n", room);
            sb.AppendFormat("- Suất chiếu: {0:HH:mm - dd/MM/yyyy}\r\n", ticket.StartTime);
            sb.AppendFormat("- Ghế đã chọn: {0}\r\n", seats);
            if (!string.IsNullOrWhiteSpace(ticket.ComboSummary))
                sb.AppendFormat("- Combo bắp nước: {0} (+{1:N0} VNĐ)\r\n", ticket.ComboSummary, ticket.ComboTotal);
            if (!string.IsNullOrWhiteSpace(ticket.VoucherCode) && ticket.DiscountAmount > 0)
                sb.AppendFormat("- Mã giảm giá ({0}): -{1:N0} VNĐ\r\n", ticket.VoucherCode, ticket.DiscountAmount);
            sb.AppendFormat("- Tổng thanh toán: {0:N0} VNĐ\r\n", ticket.TotalPrice);
            sb.AppendFormat("- Thời gian mua: {0:HH:mm:ss dd/MM/yyyy}\r\n", ticket.BuyTime);
            sb.AppendFormat("- Mã kiểm tra QR: {0}\r\n\r\n", ticket.QrPayload ?? ("GD#" + ticket.TransactionId));
            sb.AppendLine("Vui lòng xuất trình ảnh mã QR đính kèm trong email này tại quầy soát vé trước giờ chiếu 15 phút.");
            sb.AppendLine("Chúc bạn có những giây phút xem phim vui vẻ!");
            return sb.ToString();
        }

        internal static string BuildElectronicTicketHtmlBody(TicketEmailModel ticket, string qrContentId = "ticket-qr")
        {
            string safeCustomer = EscapeHtml(string.IsNullOrWhiteSpace(ticket.CustomerName) ? ticket.Username : ticket.CustomerName);
            string safeMovie = EscapeHtml(string.IsNullOrWhiteSpace(ticket.MovieTitle) ? "Suất chiếu rạp" : ticket.MovieTitle);
            string safeRoom = EscapeHtml(string.IsNullOrWhiteSpace(ticket.RoomName) ? "Phòng chiếu" : ticket.RoomName);
            string safeSeats = EscapeHtml(ticket.SeatIds != null && ticket.SeatIds.Count > 0
                ? string.Join(", ", ticket.SeatIds.Select(TicketBooking.Shared.CinemaPricingCatalog.FormatSeatWithTier))
                : "N/A");
            string safeQrText = EscapeHtml(ticket.QrPayload ?? ("GD#" + ticket.TransactionId));
            string safeQrCid = EscapeHtml(string.IsNullOrWhiteSpace(qrContentId) ? "ticket-qr" : qrContentId);
            string showTimeText = ticket.StartTime.ToString("HH:mm - dd/MM/yyyy");
            string buyTimeText = ticket.BuyTime.ToString("HH:mm:ss dd/MM/yyyy");
            string priceText = string.Format("{0:N0} VNĐ", ticket.TotalPrice);

            StringBuilder sb = new StringBuilder();
            sb.Append("<!DOCTYPE html><html lang='vi'><body style='margin:0;padding:24px;background:#f1f5f9;font-family:Segoe UI,Arial,sans-serif;color:#1e293b;'>");
            sb.Append("<div style='max-width:560px;margin:0 auto;background:#ffffff;border-radius:14px;overflow:hidden;border:1px solid #e2e8f0;'>");

            // Header giao dịch thanh lịch (tránh màu đỏ gắt / gradient kiểu quảng cáo để hạn chế Spam filter)
            sb.Append("<div style='background:#1e293b;padding:22px 26px;color:#ffffff;'>");
            sb.Append("<div style='font-size:12px;letter-spacing:1px;color:#94a3b8;'>Vé điện tử • Rạp Chiếu Phim Nhóm 4</div>");
            sb.AppendFormat("<h2 style='margin:6px 0 0 0;font-size:21px;line-height:1.35;color:#ffffff;'>{0}</h2>", safeMovie);
            sb.Append("</div>");

            // Thông tin vé
            sb.Append("<div style='padding:24px 26px 18px 26px;'>");
            sb.AppendFormat("<p style='margin-top:0;line-height:1.5;'>Xin chào <strong>{0}</strong>, đơn đặt vé của bạn đã được xác nhận thành công. Vui lòng xuất trình mã QR bên dưới tại quầy soát vé trước giờ chiếu 15 phút.</p>", safeCustomer);

            sb.Append("<table style='width:100%;border-collapse:collapse;font-size:14px;margin-top:14px;'>");
            sb.AppendFormat("<tr><td style='padding:8px 0;color:#64748b;width:42%;border-bottom:1px solid #f1f5f9;'>Mã giao dịch</td><td style='padding:8px 0;font-weight:700;color:#0f172a;border-bottom:1px solid #f1f5f9;'>#GD{0}</td></tr>", ticket.TransactionId);
            sb.AppendFormat("<tr><td style='padding:8px 0;color:#64748b;border-bottom:1px solid #f1f5f9;'>Phòng chiếu</td><td style='padding:8px 0;font-weight:700;color:#0f172a;border-bottom:1px solid #f1f5f9;'>{0}</td></tr>", safeRoom);
            sb.AppendFormat("<tr><td style='padding:8px 0;color:#64748b;border-bottom:1px solid #f1f5f9;'>Suất chiếu</td><td style='padding:8px 0;font-weight:700;color:#0f172a;border-bottom:1px solid #f1f5f9;'>{0}</td></tr>", showTimeText);
            sb.AppendFormat("<tr><td style='padding:8px 0;color:#64748b;border-bottom:1px solid #f1f5f9;'>Ghế đã chọn</td><td style='padding:8px 0;font-weight:700;color:#1d4ed8;font-size:15px;border-bottom:1px solid #f1f5f9;'>{0}</td></tr>", safeSeats);
            if (!string.IsNullOrWhiteSpace(ticket.ComboSummary))
            {
                sb.AppendFormat("<tr><td style='padding:8px 0;color:#64748b;border-bottom:1px solid #f1f5f9;'>Combo bắp nước</td><td style='padding:8px 0;font-weight:600;color:#0284c7;border-bottom:1px solid #f1f5f9;'>{0} (+{1:N0} đ)</td></tr>", EscapeHtml(ticket.ComboSummary), ticket.ComboTotal);
            }
            if (!string.IsNullOrWhiteSpace(ticket.VoucherCode) && ticket.DiscountAmount > 0)
            {
                sb.AppendFormat("<tr><td style='padding:8px 0;color:#64748b;border-bottom:1px solid #f1f5f9;'>Mã giảm giá ({0})</td><td style='padding:8px 0;font-weight:600;color:#15803d;border-bottom:1px solid #f1f5f9;'>-{1:N0} VNĐ</td></tr>", EscapeHtml(ticket.VoucherCode), ticket.DiscountAmount);
            }
            sb.AppendFormat("<tr><td style='padding:8px 0;color:#64748b;border-bottom:1px solid #f1f5f9;'>Tổng thanh toán</td><td style='padding:8px 0;font-weight:700;color:#15803d;font-size:15px;border-bottom:1px solid #f1f5f9;'>{0}</td></tr>", priceText);
            sb.AppendFormat("<tr><td style='padding:8px 0;color:#64748b;'>Thời gian mua</td><td style='padding:8px 0;color:#334155;'>{0}</td></tr>", buyTimeText);
            sb.Append("</table>");
            sb.Append("</div>");

            // Đường cắt cuống vé + Mã QR check-in
            sb.Append("<div style='border-top:2px dashed #cbd5e1;margin:0 24px;'></div>");
            sb.Append("<div style='padding:22px 26px 26px 26px;text-align:center;background:#f8fafc;'>");
            sb.Append("<div style='font-size:13px;font-weight:700;color:#334155;margin-bottom:12px;'>Mã QR Check-in vào rạp</div>");

            if (ticket.QrPngBytes != null && ticket.QrPngBytes.Length > 0)
            {
                sb.Append("<div style='display:inline-block;padding:12px;background:#ffffff;border:1px solid #cbd5e1;border-radius:10px;'>");
                sb.AppendFormat("<img src='cid:{0}' alt='Mã QR Check-in vé #GD{1}' width='210' height='210' style='display:block;width:210px;height:210px;border:0;outline:none;text-decoration:none;' />", safeQrCid, ticket.TransactionId);
                sb.Append("</div>");
                sb.AppendFormat("<div style='margin-top:8px;font-size:11px;color:#64748b;'>Nếu hộp thư đang tạm ẩn ảnh, vui lòng chọn \"Hiển thị hình ảnh\" hoặc mở file <strong>VeDienTu_GD{0}.png</strong> đính kèm bên dưới.</div>", ticket.TransactionId);
            }

            sb.AppendFormat("<div style='margin-top:10px;font-family:Consolas,monospace;font-size:11px;color:#475569;word-break:break-all;'>{0}</div>", safeQrText);
            sb.Append("<div style='margin-top:12px;font-size:12px;color:#64748b;'>Chúc bạn có những giây phút xem phim vui vẻ cùng Rạp Chiếu Phim Nhóm 4!</div>");
            sb.Append("</div>");

            sb.Append("</div></body></html>");
            return sb.ToString();
        }

        private static string BuildHtmlBody(string displayName, string username, string otpCode, int expireMinutes)
        {
            string safeName = EscapeHtml(displayName);
            string safeUsername = EscapeHtml(username);
            string safeOtp = EscapeHtml(otpCode);

            StringBuilder sb = new StringBuilder();
            sb.Append("<!DOCTYPE html><html lang='vi'><body style='font-family:Segoe UI,Arial,sans-serif;background:#f4f6fa;padding:24px;color:#1f2937;'>");
            sb.Append("<div style='max-width:520px;margin:0 auto;background:#ffffff;border-radius:12px;padding:28px;border:1px solid #e5e7eb;'>");
            sb.Append("<h2 style='margin-top:0;color:#b91c1c;'>Xác nhận đăng ký tài khoản</h2>");
            sb.AppendFormat("<p>Xin chào <strong>{0}</strong>,</p>", safeName);
            sb.AppendFormat("<p>Bạn vừa yêu cầu đăng ký tài khoản <strong>{0}</strong> trên hệ thống đặt vé xem phim thời gian thực.</p>", safeUsername);
            sb.Append("<p>Vui lòng nhập mã xác nhận gồm 6 chữ số dưới đây để kích hoạt tài khoản:</p>");
            sb.AppendFormat("<div style='text-align:center;margin:22px 0;'><span style='display:inline-block;font-size:32px;font-weight:700;letter-spacing:8px;padding:14px 28px;background:#fef2f2;color:#b91c1c;border:2px dashed #dc2626;border-radius:10px;'>{0}</span></div>", safeOtp);
            sb.AppendFormat("<p>Mã xác nhận có hiệu lực trong <strong>{0} phút</strong>. Tuyệt đối không chia sẻ mã này cho bất kỳ ai.</p>", expireMinutes);
            sb.Append("<p style='font-size:12px;color:#6b7280;margin-top:24px;'>Nếu bạn không thực hiện yêu cầu này, hãy bỏ qua email này. Tài khoản sẽ không được tạo khi chưa nhập đúng mã xác nhận.</p>");
            sb.Append("</div></body></html>");
            return sb.ToString();
        }

        private static string EscapeHtml(string text)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            return text
                .Replace("&", "&amp;")
                .Replace("<", "&lt;")
                .Replace(">", "&gt;")
                .Replace("\"", "&quot;")
                .Replace("'", "&#39;");
        }

        internal bool TryLoadSmtpCredentials(out string senderEmail, out string appPassword, out string resolvedPath)
        {
            senderEmail = null;
            appPassword = null;
            resolvedPath = ResolveConfigFilePath(_smtpConfigFile);

            if (!string.IsNullOrWhiteSpace(resolvedPath) && File.Exists(resolvedPath))
            {
                try
                {
                    string[] lines = File.ReadAllLines(resolvedPath, Encoding.UTF8);
                    return ParseCredentialsLines(lines, out senderEmail, out appPassword);
                }
                catch (Exception ex)
                {
                    _log?.Invoke($"[OTP_ERR] Không đọc được file cấu hình SMTP '{resolvedPath}': {ex.Message}");
                    return false;
                }
            }

            // Hỗ trợ thêm biến môi trường nếu người dùng muốn cấu hình không cần file
            string envEmail = Environment.GetEnvironmentVariable("TICKETBOOKING_SMTP_EMAIL");
            string envPass = Environment.GetEnvironmentVariable("TICKETBOOKING_SMTP_APP_PASSWORD");
            if (!string.IsNullOrWhiteSpace(envEmail) && !string.IsNullOrWhiteSpace(envPass))
            {
                senderEmail = envEmail.Trim();
                appPassword = NormalizeAppPassword(envPass);
                resolvedPath = "ENV:TICKETBOOKING_SMTP";
                return !string.IsNullOrWhiteSpace(senderEmail) && !string.IsNullOrWhiteSpace(appPassword);
            }

            return false;
        }

        internal static bool ParseCredentialsLines(string[] rawLines, out string senderEmail, out string appPassword)
        {
            senderEmail = null;
            appPassword = null;
            if (rawLines == null || rawLines.Length == 0) return false;

            string positionalEmail = null;
            string positionalPass = null;

            foreach (string raw in rawLines)
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                string line = raw.Trim();
                if (line.StartsWith("#") || line.StartsWith("//") || line.StartsWith(";")) continue;

                int eqIndex = line.IndexOf('=');
                if (eqIndex > 0)
                {
                    string key = line.Substring(0, eqIndex).Trim().ToLowerInvariant();
                    string val = line.Substring(eqIndex + 1).Trim();
                    if (key == "email" || key == "username" || key == "sender" || key == "from")
                    {
                        senderEmail = val;
                        continue;
                    }
                    if (key == "apppassword" || key == "password" || key == "pass")
                    {
                        appPassword = NormalizeAppPassword(val);
                        continue;
                    }
                }

                if (positionalEmail == null)
                    positionalEmail = line;
                else if (positionalPass == null)
                    positionalPass = NormalizeAppPassword(line);
            }

            if (string.IsNullOrWhiteSpace(senderEmail)) senderEmail = positionalEmail;
            if (string.IsNullOrWhiteSpace(appPassword)) appPassword = positionalPass;

            return !string.IsNullOrWhiteSpace(senderEmail)
                && senderEmail.Contains("@")
                && !string.IsNullOrWhiteSpace(appPassword);
        }

        private static string NormalizeAppPassword(string rawPassword)
        {
            if (string.IsNullOrWhiteSpace(rawPassword)) return string.Empty;
            // Google hiển thị App Password dạng "xxxx xxxx xxxx xxxx" -> tự loại khoảng trắng
            return new string(rawPassword.Where(c => !char.IsWhiteSpace(c)).ToArray());
        }

        private static string ResolveConfigFilePath(string fileName)
        {
            if (string.IsNullOrWhiteSpace(fileName)) return null;
            if (Path.IsPathRooted(fileName))
                return File.Exists(fileName) ? fileName : null;

            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string[] candidates =
            {
                Path.Combine(baseDir, fileName),
                Path.GetFullPath(Path.Combine(baseDir, "..", "..", fileName)),
                Path.GetFullPath(Path.Combine(baseDir, "..", "..", "..", fileName))
            };

            return candidates.FirstOrDefault(File.Exists);
        }

        private static string ReadConfigSetting(string key, string fallback)
        {
            try
            {
                string baseDir = AppDomain.CurrentDomain.BaseDirectory;
                string[] candidates =
                {
                    Path.Combine(baseDir, "TicketBooking.Server.exe.config"),
                    Path.Combine(baseDir, AppDomain.CurrentDomain.FriendlyName + ".config")
                };

                string configPath = candidates.FirstOrDefault(File.Exists);
                if (!string.IsNullOrWhiteSpace(configPath))
                {
                    XDocument doc = XDocument.Load(configPath);
                    XElement entry = doc
                        .Descendants("appSettings")
                        .Elements("add")
                        .FirstOrDefault(e => string.Equals((string)e.Attribute("key"), key, StringComparison.OrdinalIgnoreCase));

                    string value = entry != null ? (string)entry.Attribute("value") : null;
                    if (!string.IsNullOrWhiteSpace(value)) return value.Trim();
                }
            }
            catch
            {
            }
            return fallback;
        }

        private static int ReadIntConfigSetting(string key, int fallback)
        {
            string raw = ReadConfigSetting(key, string.Empty);
            int parsed;
            return int.TryParse(raw, out parsed) && parsed > 0 ? parsed : fallback;
        }

        private static bool ReadBoolConfigSetting(string key, bool fallback)
        {
            string raw = ReadConfigSetting(key, string.Empty);
            bool parsed;
            return bool.TryParse(raw, out parsed) ? parsed : fallback;
        }
    }
}
