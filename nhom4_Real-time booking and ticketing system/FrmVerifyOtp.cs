using Newtonsoft.Json.Linq;
using nhom4_Real_time_booking_and_ticketing_system.Network;
using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using TicketBooking.Shared;

namespace nhom4_Real_time_booking_and_ticketing_system
{
    public class FrmVerifyOtp : Form
    {
        private readonly string _host;
        private readonly int _port;
        private readonly string _email;
        private readonly string _username;
        private readonly string _fullName;
        private readonly string _encodedPassword;

        private readonly Label _lblTitle;
        private readonly Label _lblDesc;
        private readonly Label _lblCountdown;
        private readonly TextBox _txtOtp;
        private readonly Label _lblStatus;
        private readonly Button _btnVerify;
        private readonly Button _btnResend;
        private readonly Button _btnCancel;
        private readonly Timer _countdownTimer;

        private int _remainingExpirySeconds;
        private int _remainingResendSeconds;
        private bool _isBusy;

        public string VerifiedUsername { get; private set; }

        public FrmVerifyOtp(
            string host,
            int port,
            string email,
            string maskedEmail,
            string username,
            string fullName,
            string encodedPassword,
            int expiresInSeconds,
            int resendCooldownSeconds,
            string initialMessage)
        {
            _host = host;
            _port = port;
            _email = email;
            _username = username;
            _fullName = fullName;
            _encodedPassword = encodedPassword;
            _remainingExpirySeconds = Math.Max(30, expiresInSeconds);
            _remainingResendSeconds = Math.Max(0, resendCooldownSeconds);

            Text = "Xác thực Gmail - Nhập mã OTP";
            ClientSize = new Size(460, 380);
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
                Size = new Size(420, 344)
            };

            _lblTitle = new Label
            {
                Text = "Xác nhận mã Gmail",
                Font = new Font("Segoe UI", 16F, FontStyle.Bold),
                ForeColor = Color.White,
                Location = new Point(20, 18),
                Size = new Size(380, 34),
                TextAlign = ContentAlignment.MiddleCenter
            };

            _lblDesc = new Label
            {
                Text = string.IsNullOrWhiteSpace(initialMessage)
                    ? ("Mã xác nhận 6 chữ số đã được gửi tới " + maskedEmail + ".")
                    : initialMessage,
                ForeColor = Color.FromArgb(209, 213, 219),
                Location = new Point(24, 58),
                Size = new Size(372, 54),
                TextAlign = ContentAlignment.MiddleCenter
            };

            _lblCountdown = new Label
            {
                ForeColor = Color.FromArgb(251, 191, 36),
                Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
                Location = new Point(24, 114),
                Size = new Size(372, 22),
                TextAlign = ContentAlignment.MiddleCenter
            };

            _txtOtp = new TextBox
            {
                BackColor = Color.FromArgb(16, 24, 39),
                ForeColor = Color.White,
                BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("Consolas", 22F, FontStyle.Bold),
                Location = new Point(100, 144),
                Size = new Size(220, 44),
                MaxLength = 6,
                TextAlign = HorizontalAlignment.Center
            };
            _txtOtp.KeyPress += TxtOtp_KeyPress;
            _txtOtp.TextChanged += TxtOtp_TextChanged;

            _lblStatus = new Label
            {
                Text = "Nhập 6 chữ số từ hộp thư Gmail rồi bấm Xác nhận.",
                ForeColor = Color.FromArgb(147, 197, 253),
                Location = new Point(20, 196),
                Size = new Size(380, 42),
                TextAlign = ContentAlignment.MiddleCenter
            };

            _btnVerify = new Button
            {
                Text = "Xác nhận kích hoạt",
                BackColor = Color.FromArgb(22, 163, 74),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 10F, FontStyle.Bold),
                Cursor = Cursors.Hand,
                Location = new Point(40, 246),
                Size = new Size(340, 40)
            };
            _btnVerify.FlatAppearance.BorderSize = 0;
            _btnVerify.Click += BtnVerify_Click;

            _btnResend = new Button
            {
                Text = "Gửi lại mã",
                BackColor = Color.FromArgb(37, 99, 235),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
                Cursor = Cursors.Hand,
                Location = new Point(40, 294),
                Size = new Size(195, 34)
            };
            _btnResend.FlatAppearance.BorderSize = 0;
            _btnResend.Click += BtnResend_Click;

            _btnCancel = new Button
            {
                Text = "Quay lại",
                BackColor = Color.FromArgb(55, 65, 81),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 9.5F, FontStyle.Regular),
                Cursor = Cursors.Hand,
                Location = new Point(245, 294),
                Size = new Size(135, 34)
            };
            _btnCancel.FlatAppearance.BorderSize = 0;
            _btnCancel.Click += (s, e) =>
            {
                DialogResult = DialogResult.Cancel;
                Close();
            };

            card.Controls.Add(_lblTitle);
            card.Controls.Add(_lblDesc);
            card.Controls.Add(_lblCountdown);
            card.Controls.Add(_txtOtp);
            card.Controls.Add(_lblStatus);
            card.Controls.Add(_btnVerify);
            card.Controls.Add(_btnResend);
            card.Controls.Add(_btnCancel);
            Controls.Add(card);

            AcceptButton = _btnVerify;
            CancelButton = _btnCancel;

            _countdownTimer = new Timer { Interval = 1000 };
            _countdownTimer.Tick += CountdownTimer_Tick;
            UpdateCountdownLabels();
            _countdownTimer.Start();

            Shown += (s, e) => _txtOtp.Focus();
        }

        private void TxtOtp_KeyPress(object sender, KeyPressEventArgs e)
        {
            if (!char.IsControl(e.KeyChar) && !char.IsDigit(e.KeyChar))
            {
                e.Handled = true;
            }
        }

        private void TxtOtp_TextChanged(object sender, EventArgs e)
        {
            string digitsOnly = new string(_txtOtp.Text.Where(char.IsDigit).Take(6).ToArray());
            if (_txtOtp.Text != digitsOnly)
            {
                _txtOtp.Text = digitsOnly;
                _txtOtp.SelectionStart = digitsOnly.Length;
            }
        }

        private void CountdownTimer_Tick(object sender, EventArgs e)
        {
            if (_remainingExpirySeconds > 0) _remainingExpirySeconds--;
            if (_remainingResendSeconds > 0) _remainingResendSeconds--;
            UpdateCountdownLabels();
        }

        private void UpdateCountdownLabels()
        {
            if (_remainingExpirySeconds > 0)
            {
                TimeSpan ts = TimeSpan.FromSeconds(_remainingExpirySeconds);
                _lblCountdown.ForeColor = Color.FromArgb(251, 191, 36);
                _lblCountdown.Text = string.Format("Mã còn hiệu lực: {0:D2}:{1:D2}", (int)ts.TotalMinutes, ts.Seconds);
            }
            else
            {
                _lblCountdown.ForeColor = Color.FromArgb(248, 113, 113);
                _lblCountdown.Text = "Mã xác nhận đã hết hạn. Vui lòng bấm Gửi lại mã.";
            }

            if (_isBusy)
            {
                _btnResend.Enabled = false;
                return;
            }

            if (_remainingResendSeconds > 0)
            {
                _btnResend.Enabled = false;
                _btnResend.Text = string.Format("Gửi lại mã ({0}s)", _remainingResendSeconds);
            }
            else
            {
                _btnResend.Enabled = true;
                _btnResend.Text = "Gửi lại mã";
            }
        }

        private void SetBusy(bool busy)
        {
            _isBusy = busy;
            _btnVerify.Enabled = !busy;
            _btnCancel.Enabled = !busy;
            _txtOtp.Enabled = !busy;
            UpdateCountdownLabels();
        }

        private void ShowStatus(string message, bool isError)
        {
            _lblStatus.ForeColor = isError
                ? Color.FromArgb(252, 165, 165)
                : Color.FromArgb(147, 197, 253);
            _lblStatus.Text = message ?? string.Empty;
        }

        private async void BtnVerify_Click(object sender, EventArgs e)
        {
            string otp = _txtOtp.Text.Trim();
            if (otp.Length != 6)
            {
                ShowStatus("Vui lòng nhập đủ 6 chữ số của mã xác nhận.", true);
                _txtOtp.Focus();
                return;
            }

            SetBusy(true);
            ShowStatus("Đang xác thực mã và lưu tài khoản vào Database...", false);

            try
            {
                ClientConnection conn = await AppSession.EnsureConnectedAsync(_host, _port);

                VerifyRegisterOtpPayload payload = new VerifyRegisterOtpPayload
                {
                    Email = _email,
                    OtpCode = otp
                };

                ProtocolMessage resp = await conn.SendRequestAsync(new ProtocolMessage
                {
                    MessageType = MessageTypes.VERIFY_REGISTER_OTP,
                    Data = JObject.FromObject(payload)
                }, 15);

                if (resp.Status != ResponseStatus.SUCCESS)
                {
                    string err = resp.Data != null ? resp.Data["Message"]?.ToString() : null;
                    ShowStatus(err ?? "Mã xác nhận không đúng hoặc đã hết hạn.", true);
                    _txtOtp.SelectAll();
                    _txtOtp.Focus();
                    return;
                }

                VerifiedUsername = resp.Data?["Username"]?.ToString() ?? _username;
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

        private async void BtnResend_Click(object sender, EventArgs e)
        {
            SetBusy(true);
            ShowStatus("Đang gửi lại mã xác nhận mới tới Gmail...", false);

            try
            {
                ClientConnection conn = await AppSession.EnsureConnectedAsync(_host, _port);

                RegisterPayload payload = new RegisterPayload
                {
                    Username = _username,
                    Password = _encodedPassword,
                    FullName = _fullName,
                    Email = _email
                };

                ProtocolMessage resp = await conn.SendRequestAsync(new ProtocolMessage
                {
                    MessageType = MessageTypes.REQUEST_REGISTER_OTP,
                    Data = JObject.FromObject(payload)
                }, 25);

                if (resp.Status != ResponseStatus.SUCCESS)
                {
                    string err = resp.Data != null ? resp.Data["Message"]?.ToString() : null;
                    ShowStatus(err ?? "Không thể gửi lại mã xác nhận.", true);
                    return;
                }

                _remainingExpirySeconds = resp.Data?["ExpiresInSeconds"] != null
                    ? (int)resp.Data["ExpiresInSeconds"]
                    : 300;
                _remainingResendSeconds = resp.Data?["ResendCooldownSeconds"] != null
                    ? (int)resp.Data["ResendCooldownSeconds"]
                    : 30;

                string msg = resp.Data?["Message"]?.ToString() ?? "Đã gửi lại mã xác nhận mới!";
                _lblDesc.Text = msg;
                ShowStatus("Đã gửi mã mới! Vui lòng kiểm tra hộp thư Gmail.", false);
                _txtOtp.Clear();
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
