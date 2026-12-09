using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TicketBooking.Server;
using TicketBooking.Shared;
using Xunit;

namespace TransportTests;

public class RegisterOtpTests
{
    private sealed class FakeEmailSender : IEmailSender
    {
        public readonly List<(string To, string FullName, string Username, string OtpCode)> Sent = new();
        public bool ShouldFail { get; set; }
        public bool UsedDevLogFallback { get; set; }

        public Task<EmailSendResult> SendRegistrationOtpAsync(
            string toEmail,
            string fullName,
            string username,
            string otpCode,
            int expiresInSeconds)
        {
            if (ShouldFail)
            {
                return Task.FromResult(new EmailSendResult
                {
                    Success = false,
                    ErrorMessage = "SMTP giả lập lỗi kết nối."
                });
            }

            Sent.Add((toEmail, fullName, username, otpCode));
            return Task.FromResult(new EmailSendResult
            {
                Success = true,
                UsedDevLogFallback = UsedDevLogFallback
            });
        }
    }

    private static (RequestHandler Handler, FakeEmailSender EmailSender, BookingService Booking, Func<DateTime> AdvanceClock) CreateSut(
        out Action<TimeSpan> advanceBy)
    {
        DateTime nowUtc = new DateTime(2026, 12, 8, 12, 0, 0, DateTimeKind.Utc);
        advanceBy = delta => nowUtc = nowUtc.Add(delta);

        var repo = new InMemoryBookingRepository();
        var booking = new BookingService(repo, _ => { });
        var emailSender = new FakeEmailSender();
        var otpManager = new RegistrationOtpManager(
            booking,
            emailSender,
            _ => { },
            otpExpirySeconds: 300,
            resendCooldownSeconds: 30,
            maxFailedAttempts: 5,
            utcNowProvider: () => nowUtc);

        var handler = new RequestHandler(
            booking,
            "Server-OTP-Test",
            _ => { },
            registrationOtpManager: otpManager);

        return (handler, emailSender, booking, () => nowUtc);
    }

    private static ProtocolMessage Send(RequestHandler handler, string type, object data, ClientSession session = null)
    {
        var req = new ProtocolMessage
        {
            MessageType = type,
            Data = data != null ? JToken.FromObject(data) : null
        };
        string rawResp = handler.HandleRawMessageAsync(JsonConvert.SerializeObject(req), session ?? new ClientSession { EndPoint = "127.0.0.1:50000" })
            .GetAwaiter().GetResult();
        return JsonConvert.DeserializeObject<ProtocolMessage>(rawResp);
    }

    [Fact]
    public void Request_otp_rejects_non_gmail_short_password_and_invalid_username()
    {
        var (handler, emailSender, _, _) = CreateSut(out _);

        var nonGmail = Send(handler, MessageTypes.REQUEST_REGISTER_OTP, new RegisterPayload
        {
            Username = "user01",
            Password = Base64Helper.Encode("123456"),
            FullName = "Test User",
            Email = "user01@yahoo.com"
        });
        Assert.Equal(ResponseStatus.ERROR, nonGmail.Status);
        Assert.Empty(emailSender.Sent);

        var usernameWithAt = Send(handler, MessageTypes.REQUEST_REGISTER_OTP, new RegisterPayload
        {
            Username = "user@01",
            Password = Base64Helper.Encode("123456"),
            FullName = "Test User",
            Email = "user01@gmail.com"
        });
        Assert.Equal(ResponseStatus.ERROR, usernameWithAt.Status);
        Assert.Empty(emailSender.Sent);

        var shortPass = Send(handler, MessageTypes.REQUEST_REGISTER_OTP, new RegisterPayload
        {
            Username = "user01",
            Password = Base64Helper.Encode("12345"),
            FullName = "Test User",
            Email = "user01@gmail.com"
        });
        Assert.Equal(ResponseStatus.ERROR, shortPass.Status);
        Assert.Empty(emailSender.Sent);
    }

    [Fact]
    public void Full_otp_flow_activates_account_and_allows_login_by_username_or_gmail()
    {
        var (handler, emailSender, _, _) = CreateSut(out _);

        // 1. Yêu cầu gửi mã OTP tới Gmail
        var reqResp = Send(handler, MessageTypes.REQUEST_REGISTER_OTP, new RegisterPayload
        {
            Username = "minhanh2026",
            Password = Base64Helper.Encode("MatKhau#123"),
            FullName = "Nguyễn Minh Anh",
            Email = "MinhAnh.2026@Gmail.com"
        });
        Assert.Equal(ResponseStatus.SUCCESS, reqResp.Status);
        var sentMail = Assert.Single(emailSender.Sent);
        Assert.Equal("minhanh.2026@gmail.com", sentMail.To);
        Assert.Equal(6, sentMail.OtpCode.Length);

        // 2. Chưa xác thực OTP -> chưa được đăng nhập
        var loginBefore = Send(handler, MessageTypes.LOGIN, new LoginPayload
        {
            Username = "minhanh2026",
            Password = Base64Helper.Encode("MatKhau#123")
        });
        Assert.Equal(ResponseStatus.ERROR, loginBefore.Status);

        // 3. Nhập sai OTP -> bị từ chối và còn 4 lần thử
        string wrongOtp = sentMail.OtpCode == "000000" ? "111111" : "000000";
        var wrongResp = Send(handler, MessageTypes.VERIFY_REGISTER_OTP, new VerifyRegisterOtpPayload
        {
            Email = "minhanh.2026@gmail.com",
            OtpCode = wrongOtp
        });
        Assert.Equal(ResponseStatus.ERROR, wrongResp.Status);
        Assert.Contains("4 lần thử", wrongResp.Data["Message"].ToString());

        // 4. Nhập đúng OTP -> kích hoạt và lưu vào hệ thống
        var verifyResp = Send(handler, MessageTypes.VERIFY_REGISTER_OTP, new VerifyRegisterOtpPayload
        {
            Email = "MINHANH.2026@GMAIL.COM",
            OtpCode = sentMail.OtpCode
        });
        Assert.Equal(ResponseStatus.SUCCESS, verifyResp.Status);
        Assert.Equal("minhanh2026", verifyResp.Data["Username"].ToString());

        // 5. Đăng nhập lần sau bằng Tên đăng nhập -> thành công
        var loginByUsername = Send(handler, MessageTypes.LOGIN, new LoginPayload
        {
            Username = "minhanh2026",
            Password = Base64Helper.Encode("MatKhau#123")
        });
        Assert.Equal(ResponseStatus.SUCCESS, loginByUsername.Status);
        Assert.Equal("minhanh2026", loginByUsername.UserId);

        // 6. Đăng nhập lần sau bằng địa chỉ Gmail -> thành công với cùng UserId
        var loginByEmail = Send(handler, MessageTypes.LOGIN, new LoginPayload
        {
            Username = "minhanh.2026@gmail.com",
            Password = Base64Helper.Encode("MatKhau#123")
        });
        Assert.Equal(ResponseStatus.SUCCESS, loginByEmail.Status);
        Assert.Equal("minhanh2026", loginByEmail.UserId);

        // 7. Đăng ký lại trùng Gmail với username khác -> bị từ chối
        var dupEmailResp = Send(handler, MessageTypes.REQUEST_REGISTER_OTP, new RegisterPayload
        {
            Username = "otheruser99",
            Password = Base64Helper.Encode("MatKhau#123"),
            FullName = "Người khác",
            Email = "minhanh.2026@gmail.com"
        });
        Assert.Equal(ResponseStatus.ERROR, dupEmailResp.Status);
        Assert.Contains("Gmail", dupEmailResp.Data["Message"].ToString());
    }

    [Fact]
    public void Resend_cooldown_and_otp_expiry_and_max_attempts_are_enforced()
    {
        var (handler, emailSender, _, _) = CreateSut(out Action<TimeSpan> advanceBy);

        var first = Send(handler, MessageTypes.REQUEST_REGISTER_OTP, new RegisterPayload
        {
            Username = "cooluser",
            Password = Base64Helper.Encode("secret123"),
            FullName = "Cool User",
            Email = "cooluser@gmail.com"
        });
        Assert.Equal(ResponseStatus.SUCCESS, first.Status);
        string firstOtp = emailSender.Sent[0].OtpCode;

        // Gửi lại sau 10 giây (< 30 giây cooldown) -> từ chối
        advanceBy(TimeSpan.FromSeconds(10));
        var tooSoon = Send(handler, MessageTypes.REQUEST_REGISTER_OTP, new RegisterPayload
        {
            Username = "cooluser",
            Password = Base64Helper.Encode("secret123"),
            FullName = "Cool User",
            Email = "cooluser@gmail.com"
        });
        Assert.Equal(ResponseStatus.ERROR, tooSoon.Status);
        Assert.Single(emailSender.Sent);

        // Sau 31 giây -> cho phép gửi lại mã mới
        advanceBy(TimeSpan.FromSeconds(21));
        var resend = Send(handler, MessageTypes.REQUEST_REGISTER_OTP, new RegisterPayload
        {
            Username = "cooluser",
            Password = Base64Helper.Encode("secret123"),
            FullName = "Cool User",
            Email = "cooluser@gmail.com"
        });
        Assert.Equal(ResponseStatus.SUCCESS, resend.Status);
        Assert.Equal(2, emailSender.Sent.Count);

        // Hết hạn sau hơn 5 phút -> không verify được
        advanceBy(TimeSpan.FromSeconds(301));
        var expired = Send(handler, MessageTypes.VERIFY_REGISTER_OTP, new VerifyRegisterOtpPayload
        {
            Email = "cooluser@gmail.com",
            OtpCode = emailSender.Sent[1].OtpCode
        });
        Assert.Equal(ResponseStatus.ERROR, expired.Status);
        Assert.Contains("hết hạn", expired.Data["Message"].ToString());

        // Yêu cầu mới và nhập sai 5 lần liên tiếp -> khóa phiên
        var fresh = Send(handler, MessageTypes.REQUEST_REGISTER_OTP, new RegisterPayload
        {
            Username = "cooluser",
            Password = Base64Helper.Encode("secret123"),
            FullName = "Cool User",
            Email = "cooluser@gmail.com"
        });
        Assert.Equal(ResponseStatus.SUCCESS, fresh.Status);
        string latestOtp = emailSender.Sent[2].OtpCode;
        string wrong = latestOtp == "999999" ? "888888" : "999999";

        for (int i = 0; i < 5; i++)
        {
            var r = Send(handler, MessageTypes.VERIFY_REGISTER_OTP, new VerifyRegisterOtpPayload
            {
                Email = "cooluser@gmail.com",
                OtpCode = wrong
            });
            Assert.Equal(ResponseStatus.ERROR, r.Status);
        }

        // Sau lần sai thứ 5, dù nhập đúng OTP vẫn bị từ chối vì phiên đã hủy
        var afterLock = Send(handler, MessageTypes.VERIFY_REGISTER_OTP, new VerifyRegisterOtpPayload
        {
            Email = "cooluser@gmail.com",
            OtpCode = latestOtp
        });
        Assert.Equal(ResponseStatus.ERROR, afterLock.Status);
        Assert.NotEqual(string.Empty, firstOtp);
    }

    [Fact]
    public void Smtp_config_parser_supports_key_value_and_plain_two_lines()
    {
        Assert.True(EmailOtpService.ParseCredentialsLines(
            new[] { "# comment", "Email=nhom4.demo@gmail.com", "AppPassword=abcd efgh ijkl mnop" },
            out string email1,
            out string pass1));
        Assert.Equal("nhom4.demo@gmail.com", email1);
        Assert.Equal("abcdefghijklmnop", pass1);

        Assert.True(EmailOtpService.ParseCredentialsLines(
            new[] { "nhom4.demo@gmail.com", "1234 5678 9012 3456" },
            out string email2,
            out string pass2));
        Assert.Equal("nhom4.demo@gmail.com", email2);
        Assert.Equal("1234567890123456", pass2);
    }
}
