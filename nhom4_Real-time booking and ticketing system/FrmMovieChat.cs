using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;
using Newtonsoft.Json.Linq;
using TicketBooking.Shared;
using nhom4_Real_time_booking_and_ticketing_system.Network;

namespace nhom4_Real_time_booking_and_ticketing_system
{
    public class FrmMovieChat : Form
    {
        private readonly MovieModel _movie;
        private readonly HashSet<string> _renderedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private FlowLayoutPanel _flpMessages;
        private TextBox _txtInput;
        private Button _btnSend;
        private Label _lblStatus;

        public FrmMovieChat(MovieModel movie)
        {
            if (movie == null) throw new ArgumentNullException("movie");
            _movie = movie;

            BuildLayout();

            if (AppSession.Connection != null)
            {
                AppSession.Connection.MessageReceived -= Connection_MessageReceived;
                AppSession.Connection.MessageReceived += Connection_MessageReceived;
            }
            AppSession.Reconnected += AppSession_Reconnected;

            Load += async (s, e) => await JoinRoomAsync();
            FormClosed += FrmMovieChat_FormClosed;
        }

        private void BuildLayout()
        {
            Text = "Phòng Thảo Luận Phim Live — " + _movie.Title;
            ClientSize = new Size(640, 560);
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            BackColor = Color.FromArgb(15, 23, 42);
            ForeColor = Color.FromArgb(241, 245, 249);
            Font = new Font("Segoe UI", 9.5F);

            Panel pnlTop = new Panel
            {
                Dock = DockStyle.Top,
                Height = 62,
                BackColor = Color.FromArgb(22, 33, 54),
                Padding = new Padding(16, 10, 16, 10)
            };

            Label lblTitle = new Label
            {
                Text = "PHÒNG THẢO LUẬN LIVE: " + _movie.Title.ToUpperInvariant(),
                Font = new Font("Segoe UI", 11.5F, FontStyle.Bold),
                ForeColor = Color.FromArgb(56, 189, 248),
                Location = new Point(16, 10),
                Size = new Size(608, 22),
                AutoEllipsis = true
            };

            _lblStatus = new Label
            {
                Text = "Đang kết nối phòng chat real-time...",
                Font = new Font("Segoe UI", 8.5F),
                ForeColor = Color.FromArgb(148, 163, 184),
                Location = new Point(16, 35),
                Size = new Size(608, 18)
            };

            pnlTop.Controls.Add(lblTitle);
            pnlTop.Controls.Add(_lblStatus);

            Panel pnlBottom = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 64,
                BackColor = Color.FromArgb(22, 33, 54),
                Padding = new Padding(12)
            };

            _txtInput = new TextBox
            {
                Location = new Point(14, 16),
                Size = new Size(504, 30),
                MaxLength = 400,
                BackColor = Color.FromArgb(30, 41, 59),
                ForeColor = Color.White,
                BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("Segoe UI", 10F)
            };
            _txtInput.KeyDown += async (s, e) =>
            {
                if (e.KeyCode == Keys.Enter)
                {
                    e.SuppressKeyPress = true;
                    await SendChatAsync();
                }
            };

            _btnSend = new Button
            {
                Text = "Gửi tin",
                Location = new Point(526, 15),
                Size = new Size(100, 32),
                BackColor = Color.FromArgb(2, 132, 199),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            _btnSend.FlatAppearance.BorderSize = 0;
            _btnSend.Click += async (s, e) => await SendChatAsync();

            pnlBottom.Controls.Add(_txtInput);
            pnlBottom.Controls.Add(_btnSend);

            _flpMessages = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoScroll = true,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                BackColor = Color.FromArgb(12, 19, 34),
                Padding = new Padding(14, 12, 14, 12)
            };

            Controls.Add(_flpMessages);
            Controls.Add(pnlBottom);
            Controls.Add(pnlTop);
        }

        private async Task JoinRoomAsync()
        {
            if (AppSession.Connection == null || !AppSession.Connection.IsConnected)
            {
                _lblStatus.Text = "Chưa kết nối Server.";
                return;
            }

            try
            {
                ProtocolMessage resp = await AppSession.Connection.SendRequestAsync(new ProtocolMessage
                {
                    MessageType = MessageTypes.JOIN_MOVIE_CHAT,
                    UserId = AppSession.UserId,
                    Data = JObject.FromObject(new MovieChatJoinPayload { MovieId = _movie.MovieId })
                });
                if (IsDisposed || Disposing) return;

                if (resp != null && resp.Status == ResponseStatus.SUCCESS)
                {
                    List<MovieChatMessageModel> history = resp.Data?["Messages"]?.ToObject<List<MovieChatMessageModel>>();
                    if (history != null)
                    {
                        foreach (MovieChatMessageModel m in history)
                            AppendMessageBubble(m);
                    }
                    _lblStatus.Text = "Đã vào phòng chat real-time • Đồng bộ đa Server (Multi-Server Pub/Sub)";
                    _lblStatus.ForeColor = Color.FromArgb(74, 222, 128);
                }
            }
            catch (Exception ex)
            {
                if (!IsDisposed && !Disposing)
                    _lblStatus.Text = "Lỗi tải lịch sử chat: " + ex.Message;
            }
        }

        private async Task SendChatAsync()
        {
            string text = _txtInput.Text != null ? _txtInput.Text.Trim() : string.Empty;
            if (string.IsNullOrEmpty(text)) return;

            if (AppSession.Connection == null || !AppSession.Connection.IsConnected)
            {
                _lblStatus.Text = "Mất kết nối Server.";
                return;
            }

            _btnSend.Enabled = false;
            try
            {
                ProtocolMessage resp = await AppSession.Connection.SendRequestAsync(new ProtocolMessage
                {
                    MessageType = MessageTypes.SEND_MOVIE_CHAT,
                    UserId = AppSession.UserId,
                    Data = JObject.FromObject(new SendMovieChatPayload
                    {
                        MovieId = _movie.MovieId,
                        Message = text
                    })
                });
                if (IsDisposed || Disposing) return;

                if (resp != null && resp.Status == ResponseStatus.SUCCESS)
                {
                    _txtInput.Clear();
                    MovieChatMessageModel created = resp.GetData<MovieChatMessageModel>();
                    if (created != null)
                        AppendMessageBubble(created);
                }
                else
                {
                    string err = resp != null ? resp.Data?["Message"]?.ToString() : null;
                    _lblStatus.Text = err ?? "Không thể gửi tin nhắn.";
                    _lblStatus.ForeColor = Color.FromArgb(248, 113, 113);
                }
            }
            catch (Exception ex)
            {
                if (!IsDisposed && !Disposing)
                    _lblStatus.Text = "Lỗi gửi tin: " + ex.Message;
            }
            finally
            {
                if (!IsDisposed && !Disposing)
                {
                    _btnSend.Enabled = true;
                    _txtInput.Focus();
                }
            }
        }

        private void Connection_MessageReceived(ProtocolMessage message)
        {
            if (message == null || message.MessageType != MessageTypes.MOVIE_CHAT_MESSAGE)
                return;

            if (IsDisposed || Disposing || !IsHandleCreated) return;

            MovieChatMessageModel chat = null;
            try { chat = message.GetData<MovieChatMessageModel>(); } catch { }
            if (chat == null || chat.MovieId != _movie.MovieId)
                return;

            try
            {
                BeginInvoke(new Action(() =>
                {
                    if (!IsDisposed && !Disposing)
                        AppendMessageBubble(chat);
                }));
            }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        private void AppendMessageBubble(MovieChatMessageModel msg)
        {
            if (msg == null) return;
            if (!string.IsNullOrWhiteSpace(msg.MessageId) && !_renderedIds.Add(msg.MessageId))
                return;

            bool isMe = string.Equals(msg.Username, AppSession.Username, StringComparison.OrdinalIgnoreCase);

            Panel card = new Panel
            {
                Width = 588,
                BackColor = isMe ? Color.FromArgb(23, 52, 92) : Color.FromArgb(24, 36, 56),
                Margin = new Padding(0, 0, 0, 8),
                Padding = new Padding(12, 8, 12, 8)
            };

            string senderName = string.IsNullOrWhiteSpace(msg.FullName) ? msg.Username : msg.FullName;
            Label lblSender = new Label
            {
                Text = (isMe ? "Bạn (" + senderName + ")" : senderName) + "  •  " + msg.SentAt.ToString("HH:mm:ss"),
                Font = new Font("Segoe UI", 8.5F, FontStyle.Bold),
                ForeColor = isMe ? Color.FromArgb(147, 197, 253) : Color.FromArgb(251, 191, 36),
                Location = new Point(12, 7),
                AutoSize = true
            };
            card.Controls.Add(lblSender);

            if (msg.HasPurchasedTicket)
            {
                Label badge = new Label
                {
                    Text = "✓ Đã mua vé",
                    BackColor = Color.FromArgb(20, 83, 45),
                    ForeColor = Color.FromArgb(134, 239, 172),
                    Font = new Font("Segoe UI", 7.5F, FontStyle.Bold),
                    TextAlign = ContentAlignment.MiddleCenter,
                    Location = new Point(lblSender.Right + 10, 6),
                    Size = new Size(80, 18)
                };
                card.Controls.Add(badge);
            }

            Label lblBody = new Label
            {
                Text = msg.Message,
                Font = new Font("Segoe UI", 9.5F),
                ForeColor = Color.White,
                Location = new Point(12, 28),
                MaximumSize = new Size(564, 0),
                AutoSize = true
            };
            card.Controls.Add(lblBody);
            card.Height = Math.Max(56, lblBody.Bottom + 10);

            _flpMessages.Controls.Add(card);
            _flpMessages.ScrollControlIntoView(card);
        }

        private void AppSession_Reconnected()
        {
            if (IsDisposed || Disposing || !IsHandleCreated) return;
            try
            {
                BeginInvoke(new Action(async () =>
                {
                    if (IsDisposed || Disposing) return;
                    if (AppSession.Connection != null)
                    {
                        AppSession.Connection.MessageReceived -= Connection_MessageReceived;
                        AppSession.Connection.MessageReceived += Connection_MessageReceived;
                    }
                    await JoinRoomAsync();
                }));
            }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        private void FrmMovieChat_FormClosed(object sender, FormClosedEventArgs e)
        {
            AppSession.Reconnected -= AppSession_Reconnected;
            ClientConnection conn = AppSession.Connection;
            string userId = AppSession.UserId;
            if (conn != null)
            {
                conn.MessageReceived -= Connection_MessageReceived;
                if (conn.IsConnected)
                {
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            await conn.SendRequestAsync(new ProtocolMessage
                            {
                                MessageType = MessageTypes.JOIN_MOVIE_CHAT,
                                UserId = userId,
                                Data = JObject.FromObject(new MovieChatJoinPayload { MovieId = 0 })
                            });
                        }
                        catch { }
                    });
                }
            }
        }
    }
}
