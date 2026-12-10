using Newtonsoft.Json.Linq;
using nhom4_Real_time_booking_and_ticketing_system.Network;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using TicketBooking.Shared;

namespace nhom4_Real_time_booking_and_ticketing_system
{
    public partial class FrmLogin : Form
    {
        private static readonly byte[] SessionEntropy = Encoding.UTF8.GetBytes("TicketBooking-Nhom4-DPAPI-v1");
        private readonly LinkLabel _lnkForgotPassword;
        private readonly CheckBox _chkRememberMe;

        public FrmLogin()
        {
            InitializeComponent();
            StatusBarHelper.Attach(this, tsslServer, tsslEndpoint);

            // Chèn link "Quên mật khẩu?" gọn đẹp góc phải trên ô Mật khẩu (không sửa Designer)
            lblPassword.Size = new Size(140, 24);
            _lnkForgotPassword = new LinkLabel
            {
                Text = "Quên mật khẩu?",
                Font = new Font("Segoe UI", 9.25F, FontStyle.Regular),
                LinkColor = Color.FromArgb(96, 165, 250),
                ActiveLinkColor = Color.FromArgb(147, 197, 253),
                VisitedLinkColor = Color.FromArgb(96, 165, 250),
                LinkBehavior = LinkBehavior.HoverUnderline,
                Location = new Point(195, 148),
                Size = new Size(150, 24),
                TextAlign = ContentAlignment.MiddleRight,
                TabStop = true
            };
            _lnkForgotPassword.LinkClicked += LnkForgotPassword_LinkClicked;
            pnlLoginCard.Controls.Add(_lnkForgotPassword);
            _lnkForgotPassword.BringToFront();

            // Bố trí IP Load Balancer và Port nằm cùng một hàng gọn đẹp (không sửa Designer)
            lblServerIp.Location = new Point(45, 211);
            txtServerIP.Location = new Point(45, 233);
            txtServerIP.Size = new Size(200, 25);

            lblServerPort.Location = new Point(257, 211);
            txtServerPort.Location = new Point(257, 233);
            txtServerPort.Size = new Size(88, 25);

            // Chèn checkbox "Ghi nhớ đăng nhập" gọn gàng bên dưới hàng IP/Port
            _chkRememberMe = new CheckBox
            {
                Text = "Ghi nhớ đăng nhập (lưu mã hóa DPAPI)",
                Font = new Font("Segoe UI", 9.25F, FontStyle.Regular),
                ForeColor = Color.FromArgb(203, 213, 225),
                BackColor = Color.Transparent,
                AutoSize = false,
                Location = new Point(45, 270),
                Size = new Size(300, 24),
                Cursor = Cursors.Hand
            };
            pnlLoginCard.Controls.Add(_chkRememberMe);
            _chkRememberMe.BringToFront();

            btnLogin.Location = new Point(45, 306);
            lblMessage.Location = new Point(45, 356);
            lblMessage.Size = new Size(300, 42);
            lnkRegister.Location = new Point(45, 406);
        }

        private void FrmLogin_Load(object sender, EventArgs e)
        {
            lblUsername.Text = "Tên đăng nhập hoặc Gmail";
            lblMessage.Text = "";
            LoadLastServerEndpoint();
            LoadSavedLoginSession();
        }

        private static string GetLastServerFilePath()
        {
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "TicketBookingClient",
                "last_server.txt");
        }

        private void LoadLastServerEndpoint()
        {
            try
            {
                string filePath = GetLastServerFilePath();
                if (!File.Exists(filePath))
                    return;

                string[] lines = File.ReadAllLines(filePath, Encoding.UTF8);
                if (lines.Length >= 2)
                {
                    string savedIp = (lines[0] ?? string.Empty).Trim();
                    int savedPort;
                    if (!string.IsNullOrWhiteSpace(savedIp) &&
                        int.TryParse((lines[1] ?? string.Empty).Trim(), out savedPort) &&
                        savedPort >= 1 && savedPort <= 65535)
                    {
                        txtServerIP.Text = savedIp;
                        txtServerPort.Text = savedPort.ToString();
                    }
                }
            }
            catch
            {
            }
        }

        private static void SaveLastServerEndpoint(string host, int port)
        {
            try
            {
                string filePath = GetLastServerFilePath();
                string dir = Path.GetDirectoryName(filePath);
                if (!string.IsNullOrEmpty(dir))
                    Directory.CreateDirectory(dir);

                File.WriteAllLines(filePath, new[] { host.Trim(), port.ToString() }, Encoding.UTF8);
            }
            catch
            {
            }
        }

        private static string GetSavedSessionFilePath()
        {
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "TicketBookingClient",
                "saved_session.dat");
        }

        private void LoadSavedLoginSession()
        {
            try
            {
                string filePath = GetSavedSessionFilePath();
                if (!File.Exists(filePath))
                    return;

                byte[] encrypted = File.ReadAllBytes(filePath);
                byte[] plainBytes = ProtectedData.Unprotect(encrypted, SessionEntropy, DataProtectionScope.CurrentUser);
                string json = Encoding.UTF8.GetString(plainBytes);
                JObject obj = JObject.Parse(json);

                string savedUser = obj["Username"] != null ? obj["Username"].ToString() : string.Empty;
                string savedPass = obj["Password"] != null ? obj["Password"].ToString() : string.Empty;

                if (!string.IsNullOrWhiteSpace(savedUser))
                {
                    txtUsername.Text = savedUser;
                    txtPassword.Text = savedPass;
                    _chkRememberMe.Checked = true;
                    lblMessage.ForeColor = Color.FromArgb(134, 239, 172);
                    lblMessage.Text = "Đã khôi phục tài khoản đã ghi nhớ (DPAPI).";
                }
            }
            catch
            {
                ClearSavedLoginSession();
            }
        }

        private static void SaveLoginSessionEncrypted(string username, string password)
        {
            try
            {
                string filePath = GetSavedSessionFilePath();
                string dir = Path.GetDirectoryName(filePath);
                if (!string.IsNullOrEmpty(dir))
                    Directory.CreateDirectory(dir);

                JObject payload = new JObject
                {
                    ["Username"] = username ?? string.Empty,
                    ["Password"] = password ?? string.Empty,
                    ["SavedAt"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")
                };

                byte[] plainBytes = Encoding.UTF8.GetBytes(payload.ToString(Newtonsoft.Json.Formatting.None));
                byte[] encrypted = ProtectedData.Protect(plainBytes, SessionEntropy, DataProtectionScope.CurrentUser);
                File.WriteAllBytes(filePath, encrypted);
            }
            catch
            {
            }
        }

        private static void ClearSavedLoginSession()
        {
            try
            {
                string filePath = GetSavedSessionFilePath();
                if (File.Exists(filePath))
                    File.Delete(filePath);
            }
            catch
            {
            }
        }

        private async void btnLogin_Click(object sender, EventArgs e)
        {
            string username = txtUsername.Text.Trim();
            string password = txtPassword.Text;
            string ip = txtServerIP.Text.Trim();
            int port;

            if (username == "" || password == "")
            {
                lblMessage.Text = "Vui lòng nhập tên đăng nhập và mật khẩu.";
                return;
            }
            if (ip == "")
            {
                lblMessage.Text = "Vui lòng nhập IP Load Balancer.";
                return;
            }
            if (!int.TryParse(txtServerPort.Text.Trim(), out port) || port < 1 || port > 65535)
            {
                lblMessage.Text = "Port không hợp lệ.";
                return;
            }

            btnLogin.Enabled = false;

            try
            {
                lblMessage.ForeColor = Color.FromArgb(252, 165, 165);
                lblMessage.Text = "Đang kết nối " + ip + ":" + port + "...";
                await AppSession.EnsureConnectedAsync(ip, port);

                lblMessage.Text = "Đang kiểm tra Server...";
                ProtocolMessage ping = await AppSession.Connection.SendRequestAsync(
                    new ProtocolMessage { MessageType = MessageTypes.PING });

                if (ping.Status != ResponseStatus.SUCCESS)
                    throw new Exception("Server không phản hồi PING thành công.");

                string pong = ping.Data != null ? ping.Data["Message"]?.ToString() : null;
                if (pong != "PONG")
                    throw new Exception("Phản hồi PING không hợp lệ.");

                AppSession.ServerId = ping.ServerId;

                ServerSession.Set(new ServerNode
                {
                    Name = string.IsNullOrEmpty(ping.ServerId) ? "Server" : ping.ServerId,
                    Host = ip,
                    Port = port
                }, true);

                string encoded = Base64Helper.Encode(password);
                lblMessage.Text = "Đang xác thực tài khoản...";

                ProtocolMessage resp = await AppSession.Connection.SendRequestAsync(new ProtocolMessage
                {
                    MessageType = MessageTypes.LOGIN,
                    Data = JObject.FromObject(new LoginPayload { Username = username, Password = encoded })
                });

                if (resp.Status != ResponseStatus.SUCCESS)
                {
                    string err = resp.Data != null ? resp.Data["Message"]?.ToString() : null;
                    lblMessage.Text = err ?? "Đăng nhập thất bại.";
                    return;
                }

                AppSession.UserId = resp.UserId;
                AppSession.Username = resp.Data?["Username"]?.ToString() ?? username;
                AppSession.ServerId = resp.ServerId;
                if (string.IsNullOrWhiteSpace(AppSession.UserId))
                    throw new Exception("Server không trả về UserId hợp lệ.");

                AppSession.RememberLogin(username, encoded);
                SaveLastServerEndpoint(ip, port);
                if (_chkRememberMe != null && _chkRememberMe.Checked)
                    SaveLoginSessionEncrypted(username, password);
                else
                    ClearSavedLoginSession();

                lblMessage.ForeColor = Color.FromArgb(134, 239, 172);
                lblMessage.Text = "Đăng nhập thành công!";
                FrmMovieList next = new FrmMovieList();

                next.FormClosed += (s, args) =>
                {
                    AppSession.Clear();
                    ServerSession.Set(null, false);

                    if (next.LoggingOut)
                    {
                        ClearSavedLoginSession();
                        if (_chkRememberMe != null) _chkRememberMe.Checked = false;
                        txtPassword.Clear();
                        lblMessage.ForeColor = Color.FromArgb(252, 165, 165);
                        lblMessage.Text = "Đã đăng xuất và xóa phiên đăng nhập đã lưu.";
                        btnLogin.Enabled = true;
                        Show();
                    }
                    else    
                    {
                        Close();
                    }
                };

                next.Show();
                Hide();
            }
            catch (Exception ex)
            {
                AppSession.Clear();
                ServerSession.Set(null, false);
                lblMessage.Text = "Lỗi: " + ex.Message;
            }
            finally
            {
                if (!IsDisposed && Visible)
                    btnLogin.Enabled = true;
            }
        }

        private void lnkRegister_LinkClicked(object sender, LinkLabelLinkClickedEventArgs e)
        {
            int port;
            int.TryParse(txtServerPort.Text.Trim(), out port);

            using (FrmRegister reg = new FrmRegister(txtServerIP.Text.Trim(), port))
            {
                reg.ShowDialog(this);

                if (reg.RegisteredUsername != null)
                {
                    txtUsername.Text = reg.RegisteredUsername;
                    txtPassword.Clear();
                    txtPassword.Focus();
                    lblMessage.Text = "Đăng ký thành công. Hãy đăng nhập.";
                }
            }
        }

        private void LnkForgotPassword_LinkClicked(object sender, LinkLabelLinkClickedEventArgs e)
        {
            int port;
            int.TryParse(txtServerPort.Text.Trim(), out port);

            using (FrmForgotPassword forgot = new FrmForgotPassword(txtServerIP.Text.Trim(), port))
            {
                if (forgot.ShowDialog(this) == DialogResult.OK && !string.IsNullOrWhiteSpace(forgot.ResetUsername))
                {
                    ClearSavedLoginSession();
                    if (_chkRememberMe != null) _chkRememberMe.Checked = false;
                    txtUsername.Text = forgot.ResetUsername;
                    txtPassword.Clear();
                    txtPassword.Focus();
                    lblMessage.Text = "Đổi mật khẩu thành công. Hãy đăng nhập bằng mật khẩu mới.";
                }
            }
        }
    }
}