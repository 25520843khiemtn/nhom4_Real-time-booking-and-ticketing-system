using System;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;
using Newtonsoft.Json.Linq;
using TicketBooking.Shared;
using nhom4_Real_time_booking_and_ticketing_system.Network;

namespace nhom4_Real_time_booking_and_ticketing_system
{
    public partial class FrmAI : Form
    {
        private bool _isSending;

        public FrmAI()
        {
            InitializeComponent();

            AcceptButton = btnSend;
            txtMessage.MaxLength = 300;

            Load += FrmAI_Load;
            FormClosed += FrmAI_FormClosed;
            AppSession.Reconnected += AppSession_Reconnected;
            btnBack.Click += (s, e) => Close();
            btnSend.Click += async (s, e) => await SendPromptAsync(txtMessage.Text);
            btnHotMovies.Click += async (s, e) => await SendPromptAsync(btnHotMovies.Text);
            btnFamilyMovies.Click += async (s, e) => await SendPromptAsync(btnFamilyMovies.Text);
            btnTonightShowtimes.Click += async (s, e) => await SendPromptAsync(btnTonightShowtimes.Text);
        }

        private void AppSession_Reconnected()
        {
            if (IsDisposed || Disposing || !IsHandleCreated) return;
            try { BeginInvoke(new Action(UpdateConnectionStatus)); } catch { }
        }

        private void FrmAI_FormClosed(object sender, FormClosedEventArgs e)
        {
            AppSession.Reconnected -= AppSession_Reconnected;
        }

        private void FrmAI_Load(object sender, EventArgs e)
        {
            flpChatMessages.Controls.Clear();

            string userDisplay = !string.IsNullOrWhiteSpace(AppSession.Username)
                ? AppSession.Username
                : AppSession.UserId;

            if (!string.IsNullOrWhiteSpace(userDisplay))
            {
                lblWelcome.Text = "Xin chào " + userDisplay + "! Tôi có thể giúp gì cho bạn?";
            }

            UpdateConnectionStatus();

            AppendMessageBubble(
                false,
                "Xin chào! Mình là Trợ lý AI hỗ trợ đặt vé xem phim.\r\n" +
                "Bạn có thể hỏi phim đang chiếu, gợi ý theo thể loại, giá vé hoặc suất chiếu phù hợp.");

            txtMessage.Focus();
        }

        private void UpdateConnectionStatus()
        {
            bool connected = AppSession.Connection != null && AppSession.Connection.IsConnected;
            tsslStatus.Text = connected ? "Sẵn sàng" : "Chưa kết nối Server";
            tsslAIStatus.Text = connected
                ? "Trợ lý AI sẵn sàng (" + (AppSession.ServerId ?? "Server") + ")"
                : "Trợ lý AI chưa kết nối";
        }

        private void SetInputEnabled(bool enabled)
        {
            btnSend.Enabled = enabled;
            txtMessage.Enabled = enabled;
            btnHotMovies.Enabled = enabled;
            btnFamilyMovies.Enabled = enabled;
            btnTonightShowtimes.Enabled = enabled;
        }

        private void AppendMessageBubble(bool isUser, string message)
        {
            int availableWidth = flpChatMessages.ClientSize.Width > 0
                ? flpChatMessages.ClientSize.Width
                : 1060;

            int bubbleWidth = isUser
                ? Math.Min(680, Math.Max(360, availableWidth - 160))
                : Math.Min(780, Math.Max(420, availableWidth - 80));

            int leftMargin = isUser
                ? Math.Max(8, availableWidth - bubbleWidth - 24)
                : 8;

            Panel card = new Panel
            {
                BackColor = isUser
                    ? Color.FromArgb(36, 70, 106)
                    : Color.FromArgb(24, 36, 56),
                Width = bubbleWidth,
                Margin = new Padding(leftMargin, 8, 8, 4)
            };

            Label lblHeader = new Label
            {
                BackColor = Color.Transparent,
                Font = new Font("Segoe UI", 9F, FontStyle.Bold),
                ForeColor = isUser
                    ? Color.FromArgb(191, 219, 254)
                    : Color.FromArgb(147, 197, 253),
                Location = new Point(14, 8),
                Size = new Size(bubbleWidth - 28, 20),
                Text = isUser ? "BẠN" : "TRỢ LÝ AI"
            };

            Label lblBody = new Label
            {
                BackColor = Color.Transparent,
                Font = new Font("Segoe UI", 10F),
                ForeColor = isUser
                    ? Color.White
                    : Color.FromArgb(226, 232, 240),
                Location = new Point(14, 30),
                AutoSize = true,
                MaximumSize = new Size(bubbleWidth - 28, 0),
                Text = message
            };

            card.Controls.Add(lblBody);
            card.Controls.Add(lblHeader);

            // AutoSize label needs layout pass to measure wrapped height accurately.
            Size textSize = TextRenderer.MeasureText(
                message,
                lblBody.Font,
                new Size(bubbleWidth - 28, int.MaxValue),
                TextFormatFlags.WordBreak);
            lblBody.Size = new Size(bubbleWidth - 28, Math.Max(24, textSize.Height + 6));
            card.Height = Math.Max(68, lblBody.Top + lblBody.Height + 12);

            flpChatMessages.SuspendLayout();
            flpChatMessages.Controls.Add(card);
            flpChatMessages.ResumeLayout(true);
            flpChatMessages.ScrollControlIntoView(card);
        }

        private async Task SendPromptAsync(string rawPrompt)
        {
            if (_isSending)
                return;

            string prompt = (rawPrompt ?? string.Empty).Trim();
            if (prompt.Length == 0)
            {
                tsslStatus.Text = "Vui lòng nhập câu hỏi.";
                txtMessage.Focus();
                return;
            }

            if (prompt.Length > 300)
            {
                tsslStatus.Text = "Câu hỏi tối đa 300 ký tự.";
                txtMessage.Focus();
                return;
            }

            if (AppSession.Connection == null || !AppSession.Connection.IsConnected)
            {
                UpdateConnectionStatus();
                AppendMessageBubble(false, "Kết nối đến Server đã đóng. Vui lòng quay lại và đăng nhập lại.");
                return;
            }

            _isSending = true;
            SetInputEnabled(false);

            AppendMessageBubble(true, prompt);
            txtMessage.Clear();

            tsslStatus.Text = "Đang gửi yêu cầu...";
            tsslAIStatus.Text = "Đang chờ Gemini phản hồi...";

            try
            {
                ProtocolMessage request = new ProtocolMessage
                {
                    MessageType = MessageTypes.AI_CHAT,
                    UserId = AppSession.UserId,
                    Data = JObject.FromObject(new AiChatPayload { Prompt = prompt })
                };

                ProtocolMessage response = await AppSession.Connection.SendRequestAsync(request, 35);
                if (IsDisposed || Disposing)
                    return;

                if (response.Status != ResponseStatus.SUCCESS)
                {
                    string err = response.Data != null ? response.Data["Message"]?.ToString() : null;
                    AppendMessageBubble(false, err ?? "Trợ lý AI không thể xử lý yêu cầu lúc này.");
                    tsslStatus.Text = "Có lỗi";
                    tsslAIStatus.Text = "Server trả về lỗi";
                    return;
                }

                string reply = response.Data != null ? response.Data["Reply"]?.ToString() : null;
                AppendMessageBubble(false, string.IsNullOrWhiteSpace(reply) ? "(Trợ lý AI không trả về nội dung)" : reply);

                tsslStatus.Text = "Sẵn sàng";
                tsslAIStatus.Text = "Đã phản hồi (" + (response.ServerId ?? AppSession.ServerId ?? "Server") + ")";
            }
            catch (Exception ex)
            {
                if (IsDisposed || Disposing)
                    return;

                AppendMessageBubble(false, "Lỗi khi hỏi Trợ lý AI: " + ex.Message);
                tsslStatus.Text = "Lỗi kết nối";
                tsslAIStatus.Text = ex.Message;
            }
            finally
            {
                if (!IsDisposed && !Disposing)
                {
                    _isSending = false;
                    SetInputEnabled(true);
                    txtMessage.Focus();
                }
            }
        }
    }
}
