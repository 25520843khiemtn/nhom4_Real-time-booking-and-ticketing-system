using Newtonsoft.Json.Linq;
using nhom4_Real_time_booking_and_ticketing_system.Network;
using System;
using System.Drawing;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using TicketBooking.Shared;

namespace nhom4_Real_time_booking_and_ticketing_system
{
    public partial class FrmRegister : Form
    {
        private static readonly Regex UsernameRegex = new Regex(@"^[a-zA-Z0-9_.\-]{3,50}$", RegexOptions.Compiled);
        private static readonly Regex GmailRegex = new Regex(@"^[a-zA-Z0-9._%+\-]{1,64}@gmail\.com$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private readonly string _host;
        private readonly int _port;

        public string RegisteredUsername { get; private set; }

        public FrmRegister() : this("127.0.0.1", 9000) { }

        public FrmRegister(string host, int port)
        {
            InitializeComponent();
            _host = string.IsNullOrWhiteSpace(host) ? "127.0.0.1" : host;
            _port = (port >= 1 && port <= 65535) ? port : 9000;
            lblMessage.Text = "";
            StatusBarHelper.Attach(this, tsslServer, tsslEndpoint);
        }

        private static bool IsValidGmail(string email)
        {
            if (string.IsNullOrWhiteSpace(email) || email.Length > 150) return false;
            if (!GmailRegex.IsMatch(email)) return false;
            int atIndex = email.IndexOf('@');
            string local = email.Substring(0, atIndex);
            return !local.StartsWith(".") && !local.EndsWith(".") && !local.Contains("..");
        }

        private async void btnRegister_Click(object sender, EventArgs e)
        {
            string fullName = txtFullName.Text.Trim();
            string email = txtEmail.Text.Trim().ToLowerInvariant();
            string username = txtUsername.Text.Trim();
            string password = txtPassword.Text;

            if (fullName == "" || email == "" || username == "" || password == "")
            {
                ShowMessage("Vui lòng nhập đầy đủ Họ tên, Gmail, Tên đăng nhập và Mật khẩu.", true);
                return;
            }
            if (!IsValidGmail(email))
            {
                ShowMessage("Vui lòng nhập đúng địa chỉ Gmail (ví dụ: tenban@gmail.com).", true);
                txtEmail.Focus();
                return;
            }
            if (!UsernameRegex.IsMatch(username))
            {
                ShowMessage("Tên đăng nhập dài 3-50 ký tự, không dấu cách và không chứa '@'.", true);
                txtUsername.Focus();
                return;
            }
            if (password.Length < 6)
            {
                ShowMessage("Mật khẩu phải có ít nhất 6 ký tự.", true);
                txtPassword.Focus();
                return;
            }
            if (password != txtConfirmPassword.Text)
            {
                ShowMessage("Mật khẩu nhập lại không khớp.", true);
                txtConfirmPassword.Focus();
                return;
            }

            btnRegister.Enabled = false;
            ShowMessage("Đang gửi mã xác nhận tới Gmail của bạn...", false);

            try
            {
                ClientConnection conn = await AppSession.EnsureConnectedAsync(_host, _port);
                string encodedPassword = Base64Helper.Encode(password);

                RegisterPayload payload = new RegisterPayload
                {
                    Username = username,
                    Password = encodedPassword,
                    FullName = fullName,
                    Email = email
                };

                ProtocolMessage resp = await conn.SendRequestAsync(new ProtocolMessage
                {
                    MessageType = MessageTypes.REQUEST_REGISTER_OTP,
                    Data = JObject.FromObject(payload)
                }, 25);

                ServerSession.Set(new ServerNode
                {
                    Name = string.IsNullOrEmpty(resp.ServerId) ? "Load Balancer" : resp.ServerId,
                    Host = _host,
                    Port = _port
                }, true);

                if (resp.Status != ResponseStatus.SUCCESS)
                {
                    string err = resp.Data != null ? resp.Data["Message"]?.ToString() : null;
                    ShowMessage(err ?? "Không thể gửi mã xác nhận đăng ký.", true);
                    return;
                }

                string maskedEmail = resp.Data?["MaskedEmail"]?.ToString() ?? email;
                string hintMessage = resp.Data?["Message"]?.ToString() ?? ("Đã gửi mã xác nhận tới " + maskedEmail);
                int expiresInSeconds = resp.Data?["ExpiresInSeconds"] != null
                    ? (int)resp.Data["ExpiresInSeconds"]
                    : 300;
                int resendCooldownSeconds = resp.Data?["ResendCooldownSeconds"] != null
                    ? (int)resp.Data["ResendCooldownSeconds"]
                    : 30;

                ShowMessage("Đã gửi mã xác nhận! Vui lòng nhập mã 6 chữ số.", false);

                using (FrmVerifyOtp verifyForm = new FrmVerifyOtp(
                    _host,
                    _port,
                    email,
                    maskedEmail,
                    username,
                    fullName,
                    encodedPassword,
                    expiresInSeconds,
                    resendCooldownSeconds,
                    hintMessage))
                {
                    DialogResult result = verifyForm.ShowDialog(this);
                    if (result == DialogResult.OK)
                    {
                        RegisteredUsername = string.IsNullOrWhiteSpace(verifyForm.VerifiedUsername)
                            ? username
                            : verifyForm.VerifiedUsername;

                        MessageBox.Show(
                            "Kích hoạt tài khoản thành công!\n"
                            + "Tên đăng nhập: " + RegisteredUsername + "\n"
                            + "Gmail: " + email + "\n\n"
                            + "Dữ liệu đã được lưu vào hệ thống. Lần sau bạn có thể đăng nhập bằng Tên đăng nhập hoặc Gmail này.",
                            "Đăng ký thành công",
                            MessageBoxButtons.OK,
                            MessageBoxIcon.Information);
                        Close();
                    }
                    else
                    {
                        ShowMessage("Bạn chưa hoàn tất xác thực Gmail.", true);
                    }
                }
            }
            catch (Exception ex)
            {
                AppSession.Clear();
                ServerSession.Set(null, false);
                ShowMessage("Không kết nối được Server: " + ex.Message, true);
            }
            finally
            {
                if (!IsDisposed) btnRegister.Enabled = true;
            }
        }

        private void ShowMessage(string text, bool isError)
        {
            lblMessage.ForeColor = isError
                ? Color.FromArgb(252, 165, 165)
                : Color.FromArgb(147, 197, 253);
            lblMessage.Text = text ?? string.Empty;
        }

        private void lnkLogin_LinkClicked(object sender, LinkLabelLinkClickedEventArgs e)
        {
            Close();
        }
    }
}
