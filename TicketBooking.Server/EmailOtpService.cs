using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Mail;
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

    public interface IEmailSender
    {
        Task<EmailSendResult> SendRegistrationOtpAsync(
            string toEmail,
            string fullName,
            string username,
            string otpCode,
            int expiresInSeconds);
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
                    mail.To.Add(new MailAddress(toEmail));
                    mail.Subject = "[Rạp Chiếu Phim] Mã xác nhận đăng ký tài khoản: " + otpCode;
                    mail.SubjectEncoding = Encoding.UTF8;
                    mail.BodyEncoding = Encoding.UTF8;
                    mail.IsBodyHtml = true;
                    mail.Body = BuildHtmlBody(displayName, username, otpCode, expireMinutes);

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
