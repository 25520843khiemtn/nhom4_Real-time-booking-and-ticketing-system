using Newtonsoft.Json.Linq;
using nhom4_Real_time_booking_and_ticketing_system.Network;
using System;
using System.Drawing;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using TicketBooking.Shared;

namespace nhom4_Real_time_booking_and_ticketing_system
{
    public class FrmForgotPassword : Form
    {
        private static readonly Regex GmailRegex = new Regex(@"^[a-zA-Z0-9._%+\-]{1,64}@gmail\.com$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private readonly string _host;
        private readonly int _port;

        private readonly TextBox _txtEmail;
        private readonly Button _btnSendOtp;
        private readonly Label _lblCountdown;
        private readonly TextBox _txtOtp;
        private readonly TextBox _txtNewPassword;
        private readonly TextBox _txtConfirmPassword;
        private readonly Label _lblStatus;
        private readonly Button _btnReset;
        private readonly Button _btnCancel;
        private readonly Timer _countdownTimer;

        private int _remainingExpirySeconds;
        private int _remainingResendSeconds;
        private bool _otpRequested;
        private bool _isBusy;

        public string ResetUsername { get; private set; }

        public FrmForgotPassword(string host, int port)
        {
            _host = string.IsNullOrWhiteSpace(host) ? "127.0.0.1" : host.Trim();
            _port = (port >= 1 && port <= 65535) ? port : 9000;

            Text = "Quên mật khẩu - Xác thực Gmail OTP";
            ClientSize = new Size(490, 495);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Color.FromArgb(16, 24, 39);
            ForeColor = Color.FromArgb(243, 244, 246);
            Font = new Font("Segoe UI", 10F, FontStyle.Regular);

            Panel card = new Panel
            {
                BackColor = Color.FromArgb(24, 36, 56),
                Location = new Point(20, 18),
                Size = new Size(450, 458)
            };

            Label lblTitle = new Label
            {
                Text = "Đặt lại mật khẩu",
                Font = new Font("Segoe UI", 16F, FontStyle.Bold),
                ForeColor = Color.White,
                Location = new Point(20, 16),
                Size = new Size(410, 34),
                TextAlign = ContentAlignment.MiddleCenter
            };

            Label lblSub = new Label
            {
                Text = "Nhập địa chỉ Gmail đã đăng ký để nhận mã xác nhận 6 chữ số.",
                ForeColor = Color.FromArgb(156, 163, 175),
                Font = new Font("Segoe UI", 9.25F, FontStyle.Regular),
                Location = new Point(20, 52),
                Size = new Size(410, 24),
                TextAlign = ContentAlignment.MiddleCenter
            };

            Label lblEmail = new Label
            {
                Text = "Gmail đã đăng ký",
                ForeColor = Color.FromArgb(203, 213, 225),
                Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
                Location = new Point(28, 86),
                Size = new Size(394, 22)
            };

            _txtEmail = new TextBox
            {
                BackColor = Color.FromArgb(16, 24, 39),
                ForeColor = Color.White,
                BorderStyle = BorderStyle.FixedSingle,
                Location = new Point(28, 110),
                Size = new Size(258, 28)
            };

            _btnSendOtp = new Button
            {
                Text = "Gửi mã OTP",
                BackColor = Color.FromArgb(37, 99, 235),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
                Cursor = Cursors.Hand,
                Location = new Point(294, 108),
                Size = new Size(128, 30)
            };
            _btnSendOtp.FlatAppearance.BorderSize = 0;
            _btnSendOtp.Click += BtnSendOtp_Click;

            _lblCountdown = new Label
            {
                Text = "Bước 1: Nhập Gmail rồi bấm Gửi mã OTP.",
                ForeColor = Color.FromArgb(251, 191, 36),
                Font = new Font("Segoe UI", 9F, FontStyle.Bold),
                Location = new Point(28, 144),
                Size = new Size(394, 22)
            };

            Label lblOtp = new Label
            {
                Text = "Mã xác nhận 6 chữ số (từ Gmail)",
                ForeColor = Color.FromArgb(203, 213, 225),
                Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
                Location = new Point(28, 174),
                Size = new Size(394, 22)
            };

            _txtOtp = new TextBox
            {
                BackColor = Color.FromArgb(16, 24, 39),
                ForeColor = Color.White,
                BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("Consolas", 14F, FontStyle.Bold),
                Location = new Point(28, 198),
                Size = new Size(394, 32),
                MaxLength = 6,
                TextAlign = HorizontalAlignment.Center
            };
            _txtOtp.KeyPress += TxtOtp_KeyPress;
            _txtOtp.TextChanged += TxtOtp_TextChanged;

            Label lblNewPass = new Label
            {
                Text = "Mật khẩu mới (tối thiểu 6 ký tự)",
                ForeColor = Color.FromArgb(203, 213, 225),
                Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
                Location = new Point(28, 238),
                Size = new Size(394, 22)
            };

            _txtNewPassword = new TextBox
            {
                BackColor = Color.FromArgb(16, 24, 39),
                ForeColor = Color.White,
                BorderStyle = BorderStyle.FixedSingle,
                Location = new Point(28, 262),
                Size = new Size(394, 28),
                UseSystemPasswordChar = true
            };

            Label lblConfirm = new Label
            {
                Text = "Xác nhận mật khẩu mới",
                ForeColor = Color.FromArgb(203, 213, 225),
                Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
                Location = new Point(28, 296),
                Size = new Size(394, 22)
            };

            _txtConfirmPassword = new TextBox
            {
                BackColor = Color.FromArgb(16, 24, 39),
                ForeColor = Color.White,
                BorderStyle = BorderStyle.FixedSingle,
                Location = new Point(28, 320),
                Size = new Size(394, 28),
                UseSystemPasswordChar = true
            };

            _lblStatus = new Label
            {
                Text = "",
                ForeColor = Color.FromArgb(147, 197, 253),
                Font = new Font("Segoe UI", 9F, FontStyle.Regular),
                Location = new Point(28, 354),
                Size = new Size(394, 42),
                TextAlign = ContentAlignment.MiddleCenter
            };

            _btnReset = new Button
            {
                Text = "Xác nhận đổi mật khẩu",
                BackColor = Color.FromArgb(22, 163, 74),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 10F, FontStyle.Bold),
                Cursor = Cursors.Hand,
                Location = new Point(28, 404),
                Size = new Size(256, 38)
            };
            _btnReset.FlatAppearance.BorderSize = 0;
            _btnReset.Click += BtnReset_Click;

            _btnCancel = new Button
            {
                Text = "Đóng",
                BackColor = Color.FromArgb(55, 65, 81),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 10F, FontStyle.Regular),
                Cursor = Cursors.Hand,
                Location = new Point(294, 404),
                Size = new Size(128, 38)
            };
            _btnCancel.FlatAppearance.BorderSize = 0;
            _btnCancel.Click += (s, e) =>
            {
                DialogResult = DialogResult.Cancel;
                Close();
            };

            card.Controls.Add(lblTitle);
            card.Controls.Add(lblSub);
            card.Controls.Add(lblEmail);
            card.Controls.Add(_txtEmail);
            card.Controls.Add(_btnSendOtp);
            card.Controls.Add(_lblCountdown);
            card.Controls.Add(lblOtp);
            card.Controls.Add(_txtOtp);
            card.Controls.Add(lblNewPass);
            card.Controls.Add(_txtNewPassword);
            card.Controls.Add(lblConfirm);
            card.Controls.Add(_txtConfirmPassword);
            card.Controls.Add(_lblStatus);
            card.Controls.Add(_btnReset);
            card.Controls.Add(_btnCancel);
            Controls.Add(card);

            CancelButton = _btnCancel;

            _countdownTimer = new Timer { Interval = 1000 };
            _countdownTimer.Tick += CountdownTimer_Tick;
            _countdownTimer.Start();

            Shown += (s, e) => _txtEmail.Focus();
        }

        private static bool IsValidGmail(string email)
        {
            if (string.IsNullOrWhiteSpace(email) || email.Length > 150) return false;
            if (!GmailRegex.IsMatch(email)) return false;
            int atIndex = email.IndexOf('@');
            string local = email.Substring(0, atIndex);
            return !local.StartsWith(".") && !local.EndsWith(".") && !local.Contains("..");
        }

        private void TxtOtp_KeyPress(object sender, KeyPressEventArgs e)
        {
            if (!char.IsControl(e.KeyChar) && !char.IsDigit(e.KeyChar))
                e.Handled = true;
        }

        private void TxtOtp_TextChanged(object sender, EventArgs e)
        {
            string digits = new string(_txtOtp.Text.Where(char.IsDigit).Take(6).ToArray());
            if (_txtOtp.Text != digits)
            {
                _txtOtp.Text = digits;
                _txtOtp.SelectionStart = digits.Length;
            }
        }

        private void CountdownTimer_Tick(object sender, EventArgs e)
        {
            if (_remainingExpirySeconds > 0) _remainingExpirySeconds--;
            if (_remainingResendSeconds > 0) _remainingResendSeconds--;
            UpdateCountdownUi();
        }

        private void UpdateCountdownUi()
        {
            if (_otpRequested)
            {
                if (_remainingExpirySeconds > 0)
                {
                    TimeSpan ts = TimeSpan.FromSeconds(_remainingExpirySeconds);
                    _lblCountdown.ForeColor = Color.FromArgb(251, 191, 36);
                    _lblCountdown.Text = string.Format("Mã OTP còn hiệu lực: {0:D2}:{1:D2}", (int)ts.TotalMinutes, ts.Seconds);
                }
                else
                {
                    _lblCountdown.ForeColor = Color.FromArgb(248, 113, 113);
                    _lblCountdown.Text = "Mã OTP đã hết hạn. Vui lòng bấm Gửi lại mã.";
                }
            }

            if (_isBusy)
            {
                _btnSendOtp.Enabled = false;
                return;
            }

            if (_remainingResendSeconds > 0)
            {
                _btnSendOtp.Enabled = false;
                _btnSendOtp.Text = string.Format("Gửi lại ({0}s)", _remainingResendSeconds);
            }
            else
            {
                _btnSendOtp.Enabled = true;
                _btnSendOtp.Text = _otpRequested ? "Gửi lại mã" : "Gửi mã OTP";
            }
        }

        private void SetBusy(bool busy)
        {
            _isBusy = busy;
            _btnReset.Enabled = !busy;
            _btnCancel.Enabled = !busy;
            _txtEmail.Enabled = !busy;
            _txtOtp.Enabled = !busy;
            _txtNewPassword.Enabled = !busy;
            _txtConfirmPassword.Enabled = !busy;
            UpdateCountdownUi();
        }

        private void ShowStatus(string message, bool isError)
        {
            _lblStatus.ForeColor = isError
                ? Color.FromArgb(252, 165, 165)
                : Color.FromArgb(147, 197, 253);
            _lblStatus.Text = message ?? string.Empty;
        }

        private async void BtnSendOtp_Click(object sender, EventArgs e)
        {
            string email = _txtEmail.Text.Trim().ToLowerInvariant();
            if (!IsValidGmail(email))
            {
                ShowStatus("Vui lòng nhập đúng địa chỉ Gmail (ví dụ: tenban@gmail.com).", true);
                _txtEmail.Focus();
                return;
            }

            SetBusy(true);
            ShowStatus("Đang gửi mã xác nhận đặt lại mật khẩu tới Gmail...", false);

            try
            {
                ClientConnection conn = await AppSession.EnsureConnectedAsync(_host, _port);
                ProtocolMessage resp = await conn.SendRequestAsync(new ProtocolMessage
                {
                    MessageType = MessageTypes.REQUEST_RESET_PASSWORD_OTP,
                    Data = JObject.FromObject(new RequestResetPasswordOtpPayload { Email = email })
                }, 25);

                if (resp.Status != ResponseStatus.SUCCESS)
                {
                    string err = resp.Data != null ? resp.Data["Message"]?.ToString() : null;
                    ShowStatus(err ?? "Không thể gửi mã xác nhận.", true);
                    return;
                }

                _otpRequested = true;
                _remainingExpirySeconds = resp.Data?["ExpiresInSeconds"] != null ? (int)resp.Data["ExpiresInSeconds"] : 300;
                _remainingResendSeconds = resp.Data?["ResendCooldownSeconds"] != null ? (int)resp.Data["ResendCooldownSeconds"] : 30;
                string msg = resp.Data?["Message"]?.ToString() ?? "Đã gửi mã OTP 6 chữ số tới Gmail.";
                ShowStatus(msg, false);
                UpdateCountdownUi();
                _txtOtp.Focus();
            }
            catch (Exception ex)
            {
                AppSession.Clear();
                ServerSession.Set(null, false);
                ShowStatus("Lỗi kết nối Server: " + ex.Message, true);
            }
            finally
            {
                if (!IsDisposed) SetBusy(false);
            }
        }

        private async void BtnReset_Click(object sender, EventArgs e)
        {
            string email = _txtEmail.Text.Trim().ToLowerInvariant();
            string otp = _txtOtp.Text.Trim();
            string newPass = _txtNewPassword.Text;

            if (!IsValidGmail(email))
            {
                ShowStatus("Vui lòng nhập địa chỉ Gmail hợp lệ.", true);
                _txtEmail.Focus();
                return;
            }
            if (otp.Length != 6)
            {
                ShowStatus("Vui lòng nhập đủ 6 chữ số mã OTP đã gửi về Gmail.", true);
                _txtOtp.Focus();
                return;
            }
            if (newPass.Length < 6)
            {
                ShowStatus("Mật khẩu mới phải có ít nhất 6 ký tự.", true);
                _txtNewPassword.Focus();
                return;
            }
            if (newPass != _txtConfirmPassword.Text)
            {
                ShowStatus("Mật khẩu xác nhận không khớp.", true);
                _txtConfirmPassword.Focus();
                return;
            }

            SetBusy(true);
            ShowStatus("Đang xác thực mã OTP và cập nhật mật khẩu mới...", false);

            try
            {
                ClientConnection conn = await AppSession.EnsureConnectedAsync(_host, _port);
                ProtocolMessage resp = await conn.SendRequestAsync(new ProtocolMessage
                {
                    MessageType = MessageTypes.RESET_PASSWORD_WITH_OTP,
                    Data = JObject.FromObject(new ResetPasswordWithOtpPayload
                    {
                        Email = email,
                        OtpCode = otp,
                        NewPassword = Base64Helper.Encode(newPass)
                    })
                }, 15);

                if (resp.Status != ResponseStatus.SUCCESS)
                {
                    string err = resp.Data != null ? resp.Data["Message"]?.ToString() : null;
                    ShowStatus(err ?? "Không thể đặt lại mật khẩu.", true);
                    return;
                }

                ResetUsername = resp.Data?["Username"]?.ToString() ?? email;
                MessageBox.Show(
                    "Đổi mật khẩu thành công!\nTài khoản: " + ResetUsername + "\n\nBạn có thể đăng nhập ngay bằng mật khẩu mới.",
                    "Thành công",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);

                DialogResult = DialogResult.OK;
                Close();
            }
            catch (Exception ex)
            {
                AppSession.Clear();
                ServerSession.Set(null, false);
                ShowStatus("Lỗi kết nối Server: " + ex.Message, true);
            }
            finally
            {
                if (!IsDisposed) SetBusy(false);
            }
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            if (_countdownTimer != null)
            {
                _countdownTimer.Stop();
                _countdownTimer.Dispose();
            }
            base.OnFormClosed(e);
        }
    }
}
