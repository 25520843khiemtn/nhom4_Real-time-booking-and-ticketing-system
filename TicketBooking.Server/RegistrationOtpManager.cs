using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace TicketBooking.Server
{
    public class OtpRequestResult
    {
        public bool Success { get; set; }
        public string Message { get; set; }
        public string MaskedEmail { get; set; }
        public int ExpiresInSeconds { get; set; }
        public int ResendCooldownSeconds { get; set; }
        public bool UsedDevLogFallback { get; set; }
    }

    public class OtpVerifyResult
    {
        public bool Success { get; set; }
        public string Message { get; set; }
        public string Username { get; set; }
        public string Email { get; set; }
    }

    public class RegistrationOtpManager
    {
        public const int DefaultOtpExpirySeconds = 300;
        public const int DefaultResendCooldownSeconds = 30;
        public const int DefaultMaxFailedAttempts = 5;

        private static readonly Regex UsernameRegex = new Regex(@"^[a-zA-Z0-9_.\-]{3,50}$", RegexOptions.Compiled);
        private static readonly Regex GmailLocalRegex = new Regex(@"^[a-zA-Z0-9._%+\-]{1,64}$", RegexOptions.Compiled);

        private sealed class PendingRegistration
        {
            public readonly object SyncRoot = new object();
            public string Username { get; set; }
            public string Email { get; set; }
            public string FullName { get; set; }
            public string PasswordHash { get; set; }
            public string OtpCode { get; set; }
            public DateTime LastSentAtUtc { get; set; }
            public DateTime ExpiresAtUtc { get; set; }
            public int FailedAttempts { get; set; }
        }

        private sealed class PendingPasswordReset
        {
            public readonly object SyncRoot = new object();
            public string Username { get; set; }
            public string Email { get; set; }
            public string FullName { get; set; }
            public string OtpCode { get; set; }
            public DateTime LastSentAtUtc { get; set; }
            public DateTime ExpiresAtUtc { get; set; }
            public int FailedAttempts { get; set; }
        }

        private readonly BookingService _bookingService;
        private readonly IEmailSender _emailSender;
        private readonly Action<string> _log;
        private readonly Func<DateTime> _utcNowProvider;
        private readonly int _otpExpirySeconds;
        private readonly int _resendCooldownSeconds;
        private readonly int _maxFailedAttempts;

        private readonly ConcurrentDictionary<string, PendingRegistration> _pendingByEmail =
            new ConcurrentDictionary<string, PendingRegistration>(StringComparer.OrdinalIgnoreCase);

        private readonly ConcurrentDictionary<string, PendingPasswordReset> _pendingResetByEmail =
            new ConcurrentDictionary<string, PendingPasswordReset>(StringComparer.OrdinalIgnoreCase);

        // Bảng cooldown độc lập: không bị xóa khi phiên OTP hủy do nhập sai 5 lần
        private readonly ConcurrentDictionary<string, DateTime> _registerCooldownByEmail =
            new ConcurrentDictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);

        private readonly ConcurrentDictionary<string, DateTime> _resetCooldownByEmail =
            new ConcurrentDictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);

        // Khóa chống race condition gửi đồng thời nhiều email OTP cho cùng 1 địa chỉ
        private readonly ConcurrentDictionary<string, byte> _inFlightEmails =
            new ConcurrentDictionary<string, byte>(StringComparer.OrdinalIgnoreCase);

        public RegistrationOtpManager(
            BookingService bookingService,
            IEmailSender emailSender,
            Action<string> logCallback = null,
            int otpExpirySeconds = DefaultOtpExpirySeconds,
            int resendCooldownSeconds = DefaultResendCooldownSeconds,
            int maxFailedAttempts = DefaultMaxFailedAttempts,
            Func<DateTime> utcNowProvider = null)
        {
            _bookingService = bookingService ?? throw new ArgumentNullException(nameof(bookingService));
            _emailSender = emailSender ?? throw new ArgumentNullException(nameof(emailSender));
            _log = logCallback;
            _otpExpirySeconds = Math.Max(30, otpExpirySeconds);
            _resendCooldownSeconds = Math.Max(0, resendCooldownSeconds);
            _maxFailedAttempts = Math.Max(1, maxFailedAttempts);
            _utcNowProvider = utcNowProvider ?? (() => DateTime.UtcNow);
        }

        public static bool IsValidUsername(string username)
        {
            if (string.IsNullOrWhiteSpace(username)) return false;
            return UsernameRegex.IsMatch(username.Trim());
        }

        public static bool IsValidGmailAddress(string email)
        {
            if (string.IsNullOrWhiteSpace(email)) return false;
            string trimmed = email.Trim();
            if (trimmed.Length > 150) return false;
            if (trimmed.IndexOfAny(new[] { ' ', '\t', '\r', '\n' }) >= 0) return false;

            int atIndex = trimmed.IndexOf('@');
            if (atIndex <= 0 || atIndex != trimmed.LastIndexOf('@')) return false;

            string localPart = trimmed.Substring(0, atIndex);
            string domainPart = trimmed.Substring(atIndex + 1);

            if (!string.Equals(domainPart, "gmail.com", StringComparison.OrdinalIgnoreCase))
                return false;

            if (!GmailLocalRegex.IsMatch(localPart))
                return false;

            if (localPart.StartsWith(".") || localPart.EndsWith(".") || localPart.Contains(".."))
                return false;

            return true;
        }

        public static string NormalizeEmail(string email)
        {
            return string.IsNullOrWhiteSpace(email) ? string.Empty : email.Trim().ToLowerInvariant();
        }

        public static string MaskEmail(string email)
        {
            string normalized = NormalizeEmail(email);
            int atIndex = normalized.IndexOf('@');
            if (atIndex <= 0) return normalized;

            string local = normalized.Substring(0, atIndex);
            string domain = normalized.Substring(atIndex);
            if (local.Length <= 2) return local[0] + "***" + domain;
            if (local.Length <= 4) return local.Substring(0, 1) + "***" + local.Substring(local.Length - 1) + domain;

            return local.Substring(0, 2) + "***" + local.Substring(local.Length - 2) + domain;
        }

        public async Task<OtpRequestResult> RequestOtpAsync(string username, string plainPassword, string fullName, string email)
        {
            CleanupExpired();

            string normalizedUsername = string.IsNullOrWhiteSpace(username) ? string.Empty : username.Trim();
            string normalizedEmail = NormalizeEmail(email);
            string normalizedFullName = string.IsNullOrWhiteSpace(fullName) ? string.Empty : fullName.Trim();

            if (!IsValidGmailAddress(normalizedEmail))
            {
                return FailRequest("Vui lòng nhập địa chỉ Gmail hợp lệ (ví dụ: tenban@gmail.com).");
            }

            if (!IsValidUsername(normalizedUsername))
            {
                return FailRequest("Tên đăng nhập phải dài 3-50 ký tự, chỉ gồm chữ, số, '_', '.', '-' và không chứa dấu cách hoặc '@'.");
            }

            if (string.IsNullOrEmpty(plainPassword) || plainPassword.Length < 6 || plainPassword.Length > 100)
            {
                return FailRequest("Mật khẩu phải dài từ 6 đến 100 ký tự.");
            }

            if (normalizedFullName.Length > 100)
            {
                return FailRequest("Họ tên không được vượt quá 100 ký tự.");
            }

            string takenReason;
            if (_bookingService.IsUsernameOrEmailTaken(normalizedUsername, normalizedEmail, out takenReason))
            {
                return FailRequest(takenReason ?? "Tên đăng nhập hoặc địa chỉ Gmail đã được đăng ký.");
            }

            DateTime nowUtc = _utcNowProvider();

            // Kiểm tra cooldown gửi lại mã theo email (bảng độc lập, không bị xóa khi sai 5 lần)
            DateTime lastRegSentUtc;
            if (_registerCooldownByEmail.TryGetValue(normalizedEmail, out lastRegSentUtc))
            {
                double elapsedSeconds = (nowUtc - lastRegSentUtc).TotalSeconds;
                if (elapsedSeconds >= 0 && elapsedSeconds < _resendCooldownSeconds)
                {
                    int waitSeconds = (int)Math.Ceiling(_resendCooldownSeconds - elapsedSeconds);
                    return FailRequest($"Vui lòng chờ {waitSeconds} giây trước khi yêu cầu gửi lại mã mới.");
                }
            }

            // Kiểm tra username có đang nằm trong phiên chờ của email khác chưa hết hạn hay không
            foreach (KeyValuePair<string, PendingRegistration> kv in _pendingByEmail)
            {
                if (string.Equals(kv.Key, normalizedEmail, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (kv.Value.ExpiresAtUtc > nowUtc &&
                    string.Equals(kv.Value.Username, normalizedUsername, StringComparison.OrdinalIgnoreCase))
                {
                    return FailRequest("Tên đăng nhập này đang chờ xác thực từ một yêu cầu khác. Vui lòng chọn tên khác hoặc thử lại sau ít phút.");
                }
            }

            string inFlightKey = "REG:" + normalizedEmail;
            if (!_inFlightEmails.TryAdd(inFlightKey, 1))
            {
                return FailRequest("Hệ thống đang gửi mã xác nhận tới Gmail này. Vui lòng chờ giây lát.");
            }

            try
            {
                string otpCode = GenerateNumericOtp(6);
                string passwordHash = BCrypt.Net.BCrypt.HashPassword(plainPassword);

                EmailSendResult sendResult = await _emailSender
                    .SendRegistrationOtpAsync(normalizedEmail, normalizedFullName, normalizedUsername, otpCode, _otpExpirySeconds)
                    .ConfigureAwait(false);

                if (sendResult == null || !sendResult.Success)
                {
                    return FailRequest(sendResult != null && !string.IsNullOrWhiteSpace(sendResult.ErrorMessage)
                        ? sendResult.ErrorMessage
                        : "Không thể gửi mã xác nhận qua Gmail.");
                }

                DateTime sentUtc = _utcNowProvider();
                _registerCooldownByEmail[normalizedEmail] = sentUtc;
                PendingRegistration pending = new PendingRegistration
                {
                    Username = normalizedUsername,
                    Email = normalizedEmail,
                    FullName = normalizedFullName,
                    PasswordHash = passwordHash,
                    OtpCode = otpCode,
                    LastSentAtUtc = sentUtc,
                    ExpiresAtUtc = sentUtc.AddSeconds(_otpExpirySeconds),
                    FailedAttempts = 0
                };

                _pendingByEmail[normalizedEmail] = pending;

                string masked = MaskEmail(normalizedEmail);
                string successMessage = sendResult.UsedDevLogFallback
                    ? $"Server đang chạy chế độ dự phòng (AllowDevOtpInServerLog). Vui lòng xem mã OTP 6 số trên cửa sổ Log của Server cho {masked}."
                    : $"Đã gửi mã xác nhận 6 chữ số tới {masked}. Vui lòng kiểm tra hộp thư đến (hoặc Spam).";

                return new OtpRequestResult
                {
                    Success = true,
                    Message = successMessage,
                    MaskedEmail = masked,
                    ExpiresInSeconds = _otpExpirySeconds,
                    ResendCooldownSeconds = _resendCooldownSeconds,
                    UsedDevLogFallback = sendResult.UsedDevLogFallback
                };
            }
            finally
            {
                byte removedFlag;
                _inFlightEmails.TryRemove(inFlightKey, out removedFlag);
            }
        }

        public OtpVerifyResult VerifyOtpAndRegister(string email, string otpCode)
        {
            CleanupExpired();

            string normalizedEmail = NormalizeEmail(email);
            string cleanOtp = string.IsNullOrWhiteSpace(otpCode) ? string.Empty : otpCode.Trim();

            if (!IsValidGmailAddress(normalizedEmail))
            {
                return FailVerify("Địa chỉ Gmail không hợp lệ.");
            }

            if (cleanOtp.Length != 6 || !IsAllDigits(cleanOtp))
            {
                return FailVerify("Mã xác nhận phải gồm đúng 6 chữ số.");
            }

            PendingRegistration pending;
            if (!_pendingByEmail.TryGetValue(normalizedEmail, out pending))
            {
                return FailVerify("Mã xác nhận không tồn tại hoặc đã hết hạn. Vui lòng yêu cầu gửi lại mã mới.");
            }

            lock (pending.SyncRoot)
            {
                PendingRegistration current;
                if (!_pendingByEmail.TryGetValue(normalizedEmail, out current) || !ReferenceEquals(current, pending))
                {
                    return FailVerify("Mã xác nhận không tồn tại hoặc đã được sử dụng.");
                }

                if (_utcNowProvider() > pending.ExpiresAtUtc)
                {
                    PendingRegistration removed;
                    _pendingByEmail.TryRemove(normalizedEmail, out removed);
                    return FailVerify("Mã xác nhận đã hết hạn (quá 5 phút). Vui lòng yêu cầu gửi lại mã mới.");
                }

                if (!FixedTimeEquals(pending.OtpCode, cleanOtp))
                {
                    pending.FailedAttempts++;
                    int remaining = _maxFailedAttempts - pending.FailedAttempts;
                    if (remaining <= 0)
                    {
                        PendingRegistration removed;
                        _pendingByEmail.TryRemove(normalizedEmail, out removed);
                        _log?.Invoke($"[OTP_LOCK] Hủy phiên xác thực '{normalizedEmail}' do nhập sai OTP quá {_maxFailedAttempts} lần.");
                        return FailVerify($"Bạn đã nhập sai mã xác nhận quá {_maxFailedAttempts} lần. Vui lòng yêu cầu gửi mã mới.");
                    }

                    return FailVerify($"Mã xác nhận không đúng. Bạn còn {remaining} lần thử.");
                }

                string regError;
                bool created = _bookingService.RegisterVerifiedUserWithHash(
                    pending.Username,
                    pending.PasswordHash,
                    pending.FullName,
                    pending.Email,
                    out regError);

                if (!created)
                {
                    if (!string.IsNullOrWhiteSpace(regError) &&
                        (regError.IndexOf("tồn tại", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         regError.IndexOf("đã được đăng ký", StringComparison.OrdinalIgnoreCase) >= 0))
                    {
                        PendingRegistration removed;
                        _pendingByEmail.TryRemove(normalizedEmail, out removed);
                    }
                    return FailVerify(regError ?? "Không thể lưu tài khoản vào cơ sở dữ liệu.");
                }

                PendingRegistration completed;
                _pendingByEmail.TryRemove(normalizedEmail, out completed);

                _log?.Invoke($"[OTP_REGISTER] Kích hoạt & lưu tài khoản thành công: Username='{pending.Username}', Email='{pending.Email}'.");
                return new OtpVerifyResult
                {
                    Success = true,
                    Message = "Xác thực Gmail thành công! Tài khoản đã được lưu vào hệ thống, bạn có thể đăng nhập ngay.",
                    Username = pending.Username,
                    Email = pending.Email
                };
            }
        }

        public async Task<OtpRequestResult> RequestPasswordResetOtpAsync(string email)
        {
            CleanupExpired();

            string normalizedEmail = NormalizeEmail(email);
            if (!IsValidGmailAddress(normalizedEmail))
            {
                return FailRequest("Vui lòng nhập địa chỉ Gmail hợp lệ (ví dụ: tenban@gmail.com).");
            }

            string username;
            string fullName;
            if (!_bookingService.TryGetUserByEmail(normalizedEmail, out username, out fullName))
            {
                return FailRequest("Không tìm thấy tài khoản nào được đăng ký bằng địa chỉ Gmail này.");
            }

            DateTime nowUtc = _utcNowProvider();
            DateTime lastResetSentUtc;
            if (_resetCooldownByEmail.TryGetValue(normalizedEmail, out lastResetSentUtc))
            {
                double elapsedSeconds = (nowUtc - lastResetSentUtc).TotalSeconds;
                if (elapsedSeconds >= 0 && elapsedSeconds < _resendCooldownSeconds)
                {
                    int waitSeconds = (int)Math.Ceiling(_resendCooldownSeconds - elapsedSeconds);
                    return FailRequest($"Vui lòng chờ {waitSeconds} giây trước khi yêu cầu gửi lại mã mới.");
                }
            }

            string inFlightKey = "RESET:" + normalizedEmail;
            if (!_inFlightEmails.TryAdd(inFlightKey, 1))
            {
                return FailRequest("Hệ thống đang gửi mã xác nhận tới Gmail này. Vui lòng chờ giây lát.");
            }

            try
            {
                string otpCode = GenerateNumericOtp(6);
                EmailSendResult sendResult = await _emailSender
                    .SendPasswordResetOtpAsync(normalizedEmail, fullName, username, otpCode, _otpExpirySeconds)
                    .ConfigureAwait(false);

                if (sendResult == null || !sendResult.Success)
                {
                    return FailRequest(sendResult != null && !string.IsNullOrWhiteSpace(sendResult.ErrorMessage)
                        ? sendResult.ErrorMessage
                        : "Không thể gửi mã xác nhận đặt lại mật khẩu qua Gmail.");
                }

                DateTime sentUtc = _utcNowProvider();
                _resetCooldownByEmail[normalizedEmail] = sentUtc;
                _pendingResetByEmail[normalizedEmail] = new PendingPasswordReset
                {
                    Username = username,
                    Email = normalizedEmail,
                    FullName = fullName,
                    OtpCode = otpCode,
                    LastSentAtUtc = sentUtc,
                    ExpiresAtUtc = sentUtc.AddSeconds(_otpExpirySeconds),
                    FailedAttempts = 0
                };

                string masked = MaskEmail(normalizedEmail);
                string successMessage = sendResult.UsedDevLogFallback
                    ? $"Server đang chạy chế độ dự phòng (AllowDevOtpInServerLog). Vui lòng xem mã OTP quên mật khẩu trên cửa sổ Log của Server cho {masked}."
                    : $"Đã gửi mã xác nhận 6 chữ số tới {masked}. Vui lòng kiểm tra hộp thư Gmail (hoặc Spam).";

                return new OtpRequestResult
                {
                    Success = true,
                    Message = successMessage,
                    MaskedEmail = masked,
                    ExpiresInSeconds = _otpExpirySeconds,
                    ResendCooldownSeconds = _resendCooldownSeconds,
                    UsedDevLogFallback = sendResult.UsedDevLogFallback
                };
            }
            finally
            {
                byte removedFlag;
                _inFlightEmails.TryRemove(inFlightKey, out removedFlag);
            }
        }

        public OtpVerifyResult VerifyAndResetPassword(string email, string otpCode, string newPlainPassword)
        {
            CleanupExpired();

            string normalizedEmail = NormalizeEmail(email);
            string cleanOtp = string.IsNullOrWhiteSpace(otpCode) ? string.Empty : otpCode.Trim();

            if (!IsValidGmailAddress(normalizedEmail))
            {
                return FailVerify("Địa chỉ Gmail không hợp lệ.");
            }

            if (cleanOtp.Length != 6 || !IsAllDigits(cleanOtp))
            {
                return FailVerify("Mã xác nhận phải gồm đúng 6 chữ số.");
            }

            if (string.IsNullOrEmpty(newPlainPassword) || newPlainPassword.Length < 6 || newPlainPassword.Length > 100)
            {
                return FailVerify("Mật khẩu mới phải dài từ 6 đến 100 ký tự.");
            }

            PendingPasswordReset pending;
            if (!_pendingResetByEmail.TryGetValue(normalizedEmail, out pending))
            {
                return FailVerify("Mã xác nhận không tồn tại hoặc đã hết hạn. Vui lòng yêu cầu gửi lại mã mới.");
            }

            lock (pending.SyncRoot)
            {
                PendingPasswordReset current;
                if (!_pendingResetByEmail.TryGetValue(normalizedEmail, out current) || !ReferenceEquals(current, pending))
                {
                    return FailVerify("Mã xác nhận không tồn tại hoặc đã được sử dụng.");
                }

                if (_utcNowProvider() > pending.ExpiresAtUtc)
                {
                    PendingPasswordReset removed;
                    _pendingResetByEmail.TryRemove(normalizedEmail, out removed);
                    return FailVerify("Mã xác nhận đã hết hạn (quá 5 phút). Vui lòng yêu cầu gửi lại mã mới.");
                }

                if (!FixedTimeEquals(pending.OtpCode, cleanOtp))
                {
                    pending.FailedAttempts++;
                    int remaining = _maxFailedAttempts - pending.FailedAttempts;
                    if (remaining <= 0)
                    {
                        PendingPasswordReset removed;
                        _pendingResetByEmail.TryRemove(normalizedEmail, out removed);
                        _log?.Invoke($"[OTP_LOCK] Hủy phiên quên mật khẩu '{normalizedEmail}' do nhập sai OTP quá {_maxFailedAttempts} lần.");
                        return FailVerify($"Bạn đã nhập sai mã xác nhận quá {_maxFailedAttempts} lần. Vui lòng yêu cầu gửi mã mới.");
                    }

                    return FailVerify($"Mã xác nhận không đúng. Bạn còn {remaining} lần thử.");
                }

                string newHash = BCrypt.Net.BCrypt.HashPassword(newPlainPassword);
                string dbError;
                if (!_bookingService.UpdatePasswordHashByEmail(normalizedEmail, newHash, out dbError))
                {
                    return FailVerify(dbError ?? "Không thể cập nhật mật khẩu mới vào cơ sở dữ liệu.");
                }

                PendingPasswordReset completed;
                _pendingResetByEmail.TryRemove(normalizedEmail, out completed);

                _log?.Invoke($"[RESET_PWD] Đặt lại mật khẩu thành công cho tài khoản '{pending.Username}' ({pending.Email}).");
                return new OtpVerifyResult
                {
                    Success = true,
                    Message = "Đổi mật khẩu thành công! Bạn có thể đăng nhập ngay bằng mật khẩu mới.",
                    Username = pending.Username,
                    Email = pending.Email
                };
            }
        }

        private void CleanupExpired()
        {
            DateTime nowUtc = _utcNowProvider();
            foreach (KeyValuePair<string, PendingRegistration> kv in _pendingByEmail)
            {
                if (kv.Value.ExpiresAtUtc <= nowUtc)
                {
                    PendingRegistration removed;
                    _pendingByEmail.TryRemove(kv.Key, out removed);
                }
            }
            foreach (KeyValuePair<string, PendingPasswordReset> kv in _pendingResetByEmail)
            {
                if (kv.Value.ExpiresAtUtc <= nowUtc)
                {
                    PendingPasswordReset removed;
                    _pendingResetByEmail.TryRemove(kv.Key, out removed);
                }
            }
        }

        private static string GenerateNumericOtp(int digits)
        {
            int maxExclusive = 1;
            for (int i = 0; i < digits; i++) maxExclusive *= 10;

            uint limit = uint.MaxValue - (uint.MaxValue % (uint)maxExclusive);
            byte[] buffer = new byte[4];
            using (RandomNumberGenerator rng = RandomNumberGenerator.Create())
            {
                while (true)
                {
                    rng.GetBytes(buffer);
                    uint value = BitConverter.ToUInt32(buffer, 0);
                    if (value < limit)
                    {
                        int code = (int)(value % (uint)maxExclusive);
                        return code.ToString("D" + digits);
                    }
                }
            }
        }

        private static bool IsAllDigits(string text)
        {
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] < '0' || text[i] > '9') return false;
            }
            return true;
        }

        private static bool FixedTimeEquals(string a, string b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            int diff = 0;
            for (int i = 0; i < a.Length; i++)
            {
                diff |= a[i] ^ b[i];
            }
            return diff == 0;
        }

        private static OtpRequestResult FailRequest(string message)
        {
            return new OtpRequestResult { Success = false, Message = message };
        }

        private static OtpVerifyResult FailVerify(string message)
        {
            return new OtpVerifyResult { Success = false, Message = message };
        }
    }
}
