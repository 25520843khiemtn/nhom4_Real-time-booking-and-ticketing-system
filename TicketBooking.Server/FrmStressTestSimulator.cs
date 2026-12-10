using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TicketBooking.Shared;

namespace TicketBooking.Server
{
    public class FrmStressTestSimulator : Form
    {
        private sealed class ShowtimeChoice
        {
            public int ShowtimeId { get; set; }
            public string Display { get; set; }
            public override string ToString() { return Display; }
        }

        private sealed class BotOutcome
        {
            public string BotName { get; set; }
            public string ServerId { get; set; }
            public string UserId { get; set; }
            public bool WonHold { get; set; }
            public bool CleanRejection { get; set; }
            public long HoldLatencyMs { get; set; }
            public string Message { get; set; }
        }

        private readonly Func<BookingService> _serviceProvider;
        private TextBox _txtHost;
        private TextBox _txtPort;
        private ComboBox _cboShowtime;
        private TextBox _txtSeatId;
        private ComboBox _cboBotCount;
        private Button _btnRun;
        private Button _btnReleaseBots;

        private Label _lblKpiWinners;
        private Label _lblKpiBlocked;
        private Label _lblKpiDoubleBook;
        private Label _lblKpiLatency;
        private Label _lblLbSplit;
        private ProgressBar _progress;
        private DataGridView _dgvResults;

        private bool _isRunning;
        private int _lastShowtimeId;
        private string _lastSeatId;
        private readonly List<string> _lastWinnerUserIds = new List<string>();
        private readonly List<IDisposable> _heldWinnerConnections = new List<IDisposable>();

        public FrmStressTestSimulator(Func<BookingService> serviceProvider)
        {
            _serviceProvider = serviceProvider;
            BuildLayout();
            Load += (s, e) => LoadShowtimes();
        }

        private void BuildLayout()
        {
            Text = "Stress Test Đa Luồng TLS — Giả Lập 50 Bot Cùng Tranh 1 Ghế";
            ClientSize = new Size(1060, 690);
            MinimumSize = new Size(960, 620);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = ServerTheme.BgCanvas;
            ForeColor = ServerTheme.TextPrimary;
            Font = new Font("Segoe UI", 9.5F);
            DoubleBuffered = true;

            CyberHeaderBanner header = new CyberHeaderBanner
            {
                Size = new Size(1060, 68),
                Dock = DockStyle.Top
            };

            Label lblTitle = new Label
            {
                Text = "CONCURRENCY STRESS TEST — 50 BOT TLS TRANH 1 GHẾ QUA LOAD BALANCER",
                Font = new Font("Segoe UI", 13.5F, FontStyle.Bold),
                ForeColor = ServerTheme.TextPrimary,
                BackColor = Color.Transparent,
                Location = new Point(82, 11),
                AutoSize = true
            };

            Label lblSub = new Label
            {
                Text = "Phóng N kết nối TLS 1.2 thật song song vào cùng 1 mili-giây -> Chứng minh 0 Double-Booking (UPDLOCK) & chia tải Load Balancer",
                Font = new Font("Segoe UI", 8.6F),
                ForeColor = ServerTheme.AccentCyan,
                BackColor = Color.Transparent,
                Location = new Point(84, 38),
                AutoSize = true
            };

            header.Controls.Add(lblTitle);
            header.Controls.Add(lblSub);

            // Thanh cấu hình test
            Panel pnlConfigHost = new Panel
            {
                Dock = DockStyle.Top,
                Height = 112,
                Padding = new Padding(16, 10, 16, 6),
                BackColor = ServerTheme.BgCanvas
            };

            RoundedCardPanel cardCfg = new RoundedCardPanel
            {
                Dock = DockStyle.Fill,
                CardBackColor = ServerTheme.BgSurface,
                BorderColor = ServerTheme.BorderSubtle,
                CornerRadius = 12
            };

            AddFieldLabel(cardCfg, "TARGET HOST", 14, 10);
            _txtHost = new TextBox { Text = "127.0.0.1", Location = new Point(14, 28), Size = new Size(118, 26) };
            ServerTheme.StyleDarkTextBox(_txtHost);

            AddFieldLabel(cardCfg, "PORT", 142, 10);
            _txtPort = new TextBox { Text = "9000", Location = new Point(142, 28), Size = new Size(66, 26) };
            ServerTheme.StyleDarkTextBox(_txtPort);

            AddFieldLabel(cardCfg, "SUẤT CHIẾU MỤC TIÊU", 218, 10);
            _cboShowtime = new ComboBox
            {
                Location = new Point(218, 28),
                Size = new Size(286, 26),
                DropDownStyle = ComboBoxStyle.DropDownList,
                BackColor = ServerTheme.BgInput,
                ForeColor = ServerTheme.TextPrimary,
                FlatStyle = FlatStyle.Flat
            };

            AddFieldLabel(cardCfg, "GHẾ TRANH", 514, 10);
            _txtSeatId = new TextBox { Text = "C4", Location = new Point(514, 28), Size = new Size(64, 26), CharacterCasing = CharacterCasing.Upper };
            ServerTheme.StyleDarkTextBox(_txtSeatId);

            AddFieldLabel(cardCfg, "SỐ BOT TLS", 588, 10);
            _cboBotCount = new ComboBox
            {
                Location = new Point(588, 28),
                Size = new Size(80, 26),
                DropDownStyle = ComboBoxStyle.DropDownList,
                BackColor = ServerTheme.BgInput,
                ForeColor = ServerTheme.TextPrimary,
                FlatStyle = FlatStyle.Flat
            };
            _cboBotCount.Items.AddRange(new object[] { "10", "25", "50" });
            _cboBotCount.SelectedIndex = 2; // Mặc định 50 Bot

            _btnRun = new Button
            {
                Text = "⚡ BẮN STRESS TEST",
                Location = new Point(682, 22),
                Size = new Size(176, 36),
                Font = new Font("Segoe UI", 9.5F, FontStyle.Bold)
            };
            ServerTheme.StyleCyberButton(_btnRun, ServerTheme.AccentAmber, Color.FromArgb(217, 119, 6));
            _btnRun.Click += async (s, e) => await RunStressTestAsync();

            _btnReleaseBots = new Button
            {
                Text = "Nhả ghế Bot",
                Location = new Point(868, 22),
                Size = new Size(142, 36),
                Font = new Font("Segoe UI", 9F, FontStyle.Bold),
                Enabled = false
            };
            ServerTheme.StyleCyberButton(_btnReleaseBots, Color.FromArgb(51, 65, 85), Color.FromArgb(71, 85, 105));
            _btnReleaseBots.Click += BtnReleaseBots_Click;

            _progress = new ProgressBar
            {
                Location = new Point(14, 68),
                Size = new Size(460, 14),
                Style = ProgressBarStyle.Continuous
            };

            _lblLbSplit = new Label
            {
                Text = "Phân bổ Load Balancer: Chưa chạy — Hãy bật Load Balancer (:9000) + Server-1 & Server-2 rồi bấm Bắn!",
                Font = new Font("Segoe UI", 8.8F, FontStyle.Bold),
                ForeColor = ServerTheme.AccentCyan,
                BackColor = Color.Transparent,
                Location = new Point(488, 64),
                Size = new Size(524, 22),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                AutoEllipsis = true
            };

            cardCfg.Controls.Add(_txtHost);
            cardCfg.Controls.Add(_txtPort);
            cardCfg.Controls.Add(_cboShowtime);
            cardCfg.Controls.Add(_txtSeatId);
            cardCfg.Controls.Add(_cboBotCount);
            cardCfg.Controls.Add(_btnRun);
            cardCfg.Controls.Add(_btnReleaseBots);
            cardCfg.Controls.Add(_progress);
            cardCfg.Controls.Add(_lblLbSplit);
            pnlConfigHost.Controls.Add(cardCfg);

            // Hàng 4 thẻ KPI kết quả
            Panel pnlKpi = new Panel
            {
                Dock = DockStyle.Top,
                Height = 96,
                Padding = new Padding(16, 4, 16, 6),
                BackColor = ServerTheme.BgCanvas
            };

            TableLayoutPanel tblKpi = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 4,
                RowCount = 1,
                BackColor = Color.Transparent
            };
            for (int i = 0; i < 4; i++)
                tblKpi.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25F));
            tblKpi.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            tblKpi.Controls.Add(CreateKpi("BOT THẮNG GIỮ GHẾ", ServerTheme.AccentEmerald, out _lblKpiWinners), 0, 0);
            tblKpi.Controls.Add(CreateKpi("BỊ CHẶN AN TOÀN", ServerTheme.AccentCyan, out _lblKpiBlocked), 1, 0);
            tblKpi.Controls.Add(CreateKpi("TRÙNG GHẾ (DOUBLE-BOOK)", ServerTheme.AccentEmerald, out _lblKpiDoubleBook), 2, 0);
            tblKpi.Controls.Add(CreateKpi("ĐỘ TRỄ TB / TỐC ĐỘ", ServerTheme.AccentAmber, out _lblKpiLatency), 3, 0);
            pnlKpi.Controls.Add(tblKpi);

            // Bảng kết quả chi tiết từng Bot
            Panel pnlGrid = new Panel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(16, 2, 16, 14),
                BackColor = ServerTheme.BgCanvas
            };

            RoundedCardPanel cardGrid = new RoundedCardPanel
            {
                Dock = DockStyle.Fill,
                CardBackColor = ServerTheme.BgSurface,
                BorderColor = ServerTheme.BorderSubtle,
                CornerRadius = 12,
                Padding = new Padding(12)
            };

            _dgvResults = new DataGridView
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                RowHeadersVisible = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                BackgroundColor = ServerTheme.BgTerminal,
                GridColor = ServerTheme.BorderSubtle,
                BorderStyle = BorderStyle.None,
                EnableHeadersVisualStyles = false
            };
            _dgvResults.ColumnHeadersDefaultCellStyle.BackColor = ServerTheme.BgCard;
            _dgvResults.ColumnHeadersDefaultCellStyle.ForeColor = ServerTheme.AccentCyan;
            _dgvResults.ColumnHeadersDefaultCellStyle.Font = new Font("Segoe UI", 8.8F, FontStyle.Bold);
            _dgvResults.ColumnHeadersHeight = 30;
            _dgvResults.DefaultCellStyle.BackColor = ServerTheme.BgTerminal;
            _dgvResults.DefaultCellStyle.ForeColor = ServerTheme.TextPrimary;
            _dgvResults.DefaultCellStyle.SelectionBackColor = Color.FromArgb(30, 58, 138);
            _dgvResults.DefaultCellStyle.Font = new Font("Consolas", 8.8F);
            _dgvResults.RowTemplate.Height = 24;

            _dgvResults.Columns.Add("Bot", "Bot ID");
            _dgvResults.Columns.Add("Node", "Server Node (LB chia)");
            _dgvResults.Columns.Add("Result", "Kết quả HOLD_SEAT");
            _dgvResults.Columns.Add("Latency", "Độ trễ");
            _dgvResults.Columns.Add("Msg", "Phản hồi từ Server");
            _dgvResults.Columns[0].FillWeight = 68;
            _dgvResults.Columns[1].FillWeight = 86;
            _dgvResults.Columns[2].FillWeight = 95;
            _dgvResults.Columns[3].FillWeight = 55;
            _dgvResults.Columns[4].FillWeight = 180;

            cardGrid.Controls.Add(_dgvResults);
            pnlGrid.Controls.Add(cardGrid);

            Controls.Add(pnlGrid);
            Controls.Add(pnlKpi);
            Controls.Add(pnlConfigHost);
            Controls.Add(header);
        }

        private static void AddFieldLabel(Control host, string text, int x, int y)
        {
            host.Controls.Add(new Label
            {
                Text = text,
                Font = new Font("Segoe UI", 7.6F, FontStyle.Bold),
                ForeColor = ServerTheme.TextSecondary,
                BackColor = Color.Transparent,
                Location = new Point(x, y),
                AutoSize = true
            });
        }

        private static RoundedCardPanel CreateKpi(string title, Color accent, out Label lblVal)
        {
            RoundedCardPanel card = new RoundedCardPanel
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(4, 0, 4, 0),
                CardBackColor = ServerTheme.BgCard,
                BorderColor = ServerTheme.BorderSubtle,
                ShowLeftAccentBar = true,
                AccentBarColor = accent,
                CornerRadius = 10
            };

            card.Controls.Add(new Label
            {
                Text = title,
                Font = new Font("Segoe UI", 7.6F, FontStyle.Bold),
                ForeColor = ServerTheme.TextSecondary,
                BackColor = Color.Transparent,
                Location = new Point(14, 10),
                AutoSize = true
            });

            lblVal = new Label
            {
                Text = "—",
                Font = new Font("Segoe UI", 16.5F, FontStyle.Bold),
                ForeColor = accent,
                BackColor = Color.Transparent,
                Location = new Point(14, 32),
                Size = new Size(210, 32),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            };
            card.Controls.Add(lblVal);
            return card;
        }

        private void LoadShowtimes()
        {
            _cboShowtime.Items.Clear();
            BookingService service = _serviceProvider != null ? _serviceProvider() : null;
            if (service == null) return;

            try
            {
                DateTime now = DateTime.Now;
                List<Tuple<DateTime, ShowtimeChoice>> upcoming = new List<Tuple<DateTime, ShowtimeChoice>>();
                List<MovieModel> movies = service.GetMovies() ?? new List<MovieModel>();
                foreach (MovieModel m in movies)
                {
                    if (m == null || CinemaPricingCatalog.IsComingSoonMovie(m))
                        continue;

                    List<ShowtimeModel> shows = service.GetShowtimes(m.MovieId) ?? new List<ShowtimeModel>();
                    foreach (ShowtimeModel st in shows)
                    {
                        if (st == null || st.StartTime <= now)
                            continue;

                        upcoming.Add(Tuple.Create(st.StartTime, new ShowtimeChoice
                        {
                            ShowtimeId = st.ShowtimeId,
                            Display = string.Format("#{0} | {1} ({2} • {3:HH:mm dd/MM})", st.ShowtimeId, m.Title, st.RoomName, st.StartTime)
                        }));
                    }
                }

                foreach (Tuple<DateTime, ShowtimeChoice> item in upcoming.OrderBy(x => x.Item1))
                {
                    _cboShowtime.Items.Add(item.Item2);
                }

                if (_cboShowtime.Items.Count > 0)
                    _cboShowtime.SelectedIndex = 0;
            }
            catch { }
        }

        private async Task RunStressTestAsync()
        {
            if (_isRunning) return;

            string host = _txtHost.Text.Trim();
            int port;
            if (string.IsNullOrWhiteSpace(host) || !int.TryParse(_txtPort.Text.Trim(), out port) || port < 1 || port > 65535)
            {
                MessageBox.Show("Host hoặc Port không hợp lệ.", "Cảnh báo", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            ShowtimeChoice chosenShow = _cboShowtime.SelectedItem as ShowtimeChoice;
            if (chosenShow == null)
            {
                MessageBox.Show("Chưa có suất chiếu nào. Hãy khởi động Server rồi mở lại cửa sổ này.", "Cảnh báo", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            string seatId = (_txtSeatId.Text ?? "C4").Trim().ToUpperInvariant();
            if (string.IsNullOrWhiteSpace(seatId)) seatId = "C4";

            int botCount = 50;
            int.TryParse(_cboBotCount.SelectedItem != null ? _cboBotCount.SelectedItem.ToString() : "50", out botCount);

            BookingService service = _serviceProvider != null ? _serviceProvider() : null;
            if (service == null)
            {
                MessageBox.Show("Hãy khởi động Server trước khi chạy Stress Test.", "Cảnh báo", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            _isRunning = true;
            _btnRun.Enabled = false;
            _btnReleaseBots.Enabled = false;
            _dgvResults.Rows.Clear();
            ReleaseWinnerConnections();
            _lastWinnerUserIds.Clear();
            _lastShowtimeId = chosenShow.ShowtimeId;
            _lastSeatId = seatId;

            _progress.Minimum = 0;
            _progress.Maximum = botCount;
            _progress.Value = 0;
            _lblLbSplit.Text = "Đang chuẩn bị " + botCount + " tài khoản bot & bắt tay TLS 1.2 song song...";

            try
            {
                // 1. Đảm bảo có đủ tài khoản stressbot01..N trong DB/RAM (chạy song song có giới hạn luồng)
                using (SemaphoreSlim regGate = new SemaphoreSlim(8, 8))
                {
                    Task[] regTasks = Enumerable.Range(1, botCount).Select(i => Task.Run(async () =>
                    {
                        await regGate.WaitAsync();
                        try
                        {
                            string botUser = string.Format("stressbot{0:D2}", i);
                            string dummyErr;
                            service.Register(botUser, "123456", "Stress Bot " + i, out dummyErr);
                        }
                        finally
                        {
                            regGate.Release();
                        }
                    })).ToArray();
                    await Task.WhenAll(regTasks);
                }

                // 2. Phóng N kết nối TLS thật, chờ barrier rồi đồng loạt bắn HOLD_SEAT cùng 1 mili-giây!
                int readyCount = 0;
                int finishedCount = 0;
                TaskCompletionSource<bool> goSignal = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                ConcurrentBag<BotOutcome> outcomes = new ConcurrentBag<BotOutcome>();
                Stopwatch waveSw = new Stopwatch();

                Task[] botTasks = Enumerable.Range(1, botCount).Select(idx => Task.Run(async () =>
                {
                    string botUser = string.Format("stressbot{0:D2}", idx);
                    BotOutcome result = new BotOutcome { BotName = botUser, ServerId = "-" };
                    TcpClient tcp = null;
                    SslStream ssl = null;
                    StreamWriter writer = null;
                    StreamReader reader = null;
                    bool keepAliveForWinner = false;

                    try
                    {
                        tcp = new TcpClient();
                        Task connTask = tcp.ConnectAsync(host, port);
                        if (await Task.WhenAny(connTask, Task.Delay(8000)) != connTask)
                            throw new TimeoutException("Timeout kết nối TCP.");
                        await connTask;

                        ssl = new SslStream(tcp.GetStream(), false, (s, c, ch, err) => true);
                        await ssl.AuthenticateAsClientAsync("localhost", null, SslProtocols.Tls12, false);
                        writer = new StreamWriter(ssl, new UTF8Encoding(false), 1024, leaveOpen: true) { AutoFlush = true };
                        reader = new StreamReader(ssl, new UTF8Encoding(false), false, 1024, leaveOpen: true);

                        // Đăng nhập bot
                        ProtocolMessage loginReq = new ProtocolMessage
                        {
                            MessageType = MessageTypes.LOGIN,
                            Data = JObject.FromObject(new LoginPayload
                            {
                                Username = botUser,
                                Password = Base64Helper.Encode("123456")
                            })
                        };
                        bool countedAtBarrier = false;
                        Action markBarrierOnce = () =>
                        {
                            if (!countedAtBarrier)
                            {
                                countedAtBarrier = true;
                                if (Interlocked.Increment(ref readyCount) == botCount)
                                {
                                    waveSw.Start();
                                    goSignal.TrySetResult(true);
                                }
                            }
                        };

                        await writer.WriteLineAsync(JsonConvert.SerializeObject(loginReq));
                        ProtocolMessage loginResp = await ReadMatchingResponseAsync(reader, loginReq.RequestId, 12000);
                        if (loginResp == null || loginResp.Status != ResponseStatus.SUCCESS)
                        {
                            markBarrierOnce();
                            result.Message = "Đăng nhập bot thất bại";
                            return;
                        }
                        result.ServerId = loginResp.ServerId ?? "Server";
                        result.UserId = loginResp.UserId;

                        // Đợi tất cả bot sẵn sàng tại barrier
                        markBarrierOnce();
                        await Task.WhenAny(goSignal.Task, Task.Delay(12000));

                        // Bắn HOLD_SEAT đồng thời!
                        Stopwatch sw = Stopwatch.StartNew();
                        ProtocolMessage holdReq = new ProtocolMessage
                        {
                            MessageType = MessageTypes.HOLD_SEAT,
                            UserId = result.UserId,
                            Data = JObject.FromObject(new SeatActionPayload
                            {
                                ShowtimeId = chosenShow.ShowtimeId,
                                SeatId = seatId
                            })
                        };
                        await writer.WriteLineAsync(JsonConvert.SerializeObject(holdReq));
                        ProtocolMessage holdResp = await ReadMatchingResponseAsync(reader, holdReq.RequestId, 15000);
                        sw.Stop();
                        result.HoldLatencyMs = sw.ElapsedMilliseconds;

                        if (holdResp != null)
                        {
                            result.ServerId = holdResp.ServerId ?? result.ServerId;
                            result.Message = holdResp.Data != null && holdResp.Data["Message"] != null
                                ? holdResp.Data["Message"].ToString()
                                : holdResp.Status;
                            if (holdResp.Status == ResponseStatus.SUCCESS)
                            {
                                result.WonHold = true;
                                if (!IsDisposed && !Disposing)
                                {
                                    keepAliveForWinner = true;
                                    lock (_heldWinnerConnections)
                                    {
                                        _heldWinnerConnections.Add(reader);
                                        _heldWinnerConnections.Add(writer);
                                        _heldWinnerConnections.Add(ssl);
                                        _heldWinnerConnections.Add(tcp);
                                    }
                                }
                            }
                            else
                            {
                                result.CleanRejection = true;
                            }
                        }
                        else
                        {
                            result.Message = "Timeout phản hồi HOLD_SEAT";
                        }
                    }
                    catch (Exception ex)
                    {
                        if (!IsDisposed)
                        {
                            if (Interlocked.Increment(ref readyCount) >= botCount)
                            {
                                if (!waveSw.IsRunning) waveSw.Start();
                                goSignal.TrySetResult(true);
                            }
                        }
                        result.Message = "Lỗi mạng: " + ex.Message;
                    }
                    finally
                    {
                        if (!keepAliveForWinner)
                        {
                            try { if (reader != null) reader.Dispose(); } catch { }
                            try { if (writer != null) writer.Dispose(); } catch { }
                            try { if (ssl != null) ssl.Dispose(); } catch { }
                            try { if (tcp != null) tcp.Close(); } catch { }
                        }

                        outcomes.Add(result);
                        int done = Interlocked.Increment(ref finishedCount);
                        if (!IsDisposed && !Disposing && IsHandleCreated)
                        {
                            try
                            {
                                BeginInvoke(new Action(() =>
                                {
                                    if (!IsDisposed && !Disposing)
                                        _progress.Value = Math.Min(_progress.Maximum, done);
                                }));
                            }
                            catch (ObjectDisposedException) { }
                            catch (InvalidOperationException) { }
                        }
                    }
                })).ToArray();

                await Task.WhenAll(botTasks);
                if (waveSw.IsRunning) waveSw.Stop();
                if (IsDisposed || Disposing) return;

                List<BotOutcome> ordered = outcomes
                    .OrderByDescending(x => x.WonHold)
                    .ThenBy(x => x.BotName, StringComparer.OrdinalIgnoreCase)
                    .ToList();

                int winners = ordered.Count(x => x.WonHold);
                int blocked = ordered.Count(x => x.CleanRejection);
                int doubleBookings = Math.Max(0, winners - 1);
                double avgLatency = ordered.Any(x => x.HoldLatencyMs > 0)
                    ? Math.Round(ordered.Where(x => x.HoldLatencyMs > 0).Average(x => x.HoldLatencyMs), 1)
                    : 0;
                double rps = waveSw.Elapsed.TotalSeconds > 0.01
                    ? Math.Round(ordered.Count / waveSw.Elapsed.TotalSeconds, 1)
                    : ordered.Count;

                foreach (BotOutcome w in ordered.Where(x => x.WonHold && !string.IsNullOrWhiteSpace(x.UserId)))
                    _lastWinnerUserIds.Add(w.UserId);

                _lblKpiWinners.Text = winners + " / " + botCount + " Bot";
                _lblKpiBlocked.Text = blocked + " Bot";
                _lblKpiDoubleBook.Text = doubleBookings == 0 ? "0 (AN TOÀN 100%)" : doubleBookings + " LỖI!";
                _lblKpiDoubleBook.ForeColor = doubleBookings == 0 ? ServerTheme.AccentEmerald : ServerTheme.AccentRed;
                _lblKpiLatency.Text = string.Format("{0:0.0} ms ({1:0.#} req/s)", avgLatency, rps);

                var split = ordered
                    .Where(x => !string.IsNullOrWhiteSpace(x.ServerId) && x.ServerId != "-")
                    .GroupBy(x => x.ServerId)
                    .OrderBy(g => g.Key)
                    .Select(g => g.Key + ": " + g.Count() + " Bot (" + Math.Round(g.Count() * 100.0 / ordered.Count, 1) + "%)")
                    .ToList();
                _lblLbSplit.Text = split.Count > 0
                    ? "Phân bổ Load Balancer: " + string.Join("   |   ", split)
                    : "Không nhận được phản hồi ServerId (kiểm tra lại cổng đích).";

                foreach (BotOutcome item in ordered)
                {
                    string statusText = item.WonHold ? "★ THẮNG GIỮ GHẾ" : (item.CleanRejection ? "✓ CHẶN TRÙNG" : "✕ LỖI");
                    int rIdx = _dgvResults.Rows.Add(
                        item.BotName,
                        item.ServerId,
                        statusText,
                        item.HoldLatencyMs + " ms",
                        item.Message);
                    _dgvResults.Rows[rIdx].Cells[2].Style.ForeColor = item.WonHold
                        ? ServerTheme.AccentEmerald
                        : (item.CleanRejection ? ServerTheme.AccentCyan : ServerTheme.AccentRed);
                }

                _btnReleaseBots.Enabled = _lastWinnerUserIds.Count > 0;
            }
            catch (Exception ex)
            {
                MessageBox.Show("Lỗi chạy Stress Test: " + ex.Message, "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                _isRunning = false;
                _btnRun.Enabled = true;
            }
        }

        private static async Task<ProtocolMessage> ReadMatchingResponseAsync(StreamReader reader, string requestId, int timeoutMs)
        {
            DateTime deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            while (DateTime.UtcNow < deadline)
            {
                int rem = Math.Max(50, (int)(deadline - DateTime.UtcNow).TotalMilliseconds);
                Task<string> readTask = reader.ReadLineAsync();
                if (await Task.WhenAny(readTask, Task.Delay(rem)) != readTask)
                    return null;

                string line = await readTask;
                if (line == null) return null;
                if (string.IsNullOrWhiteSpace(line)) continue;

                try
                {
                    ProtocolMessage msg = JsonConvert.DeserializeObject<ProtocolMessage>(line);
                    if (msg != null && string.Equals(msg.RequestId, requestId, StringComparison.OrdinalIgnoreCase))
                        return msg;
                }
                catch { }
            }
            return null;
        }

        private void ReleaseWinnerConnections()
        {
            lock (_heldWinnerConnections)
            {
                foreach (IDisposable item in _heldWinnerConnections)
                {
                    try { item.Dispose(); } catch { }
                }
                _heldWinnerConnections.Clear();
            }
        }

        private void BtnReleaseBots_Click(object sender, EventArgs e)
        {
            BookingService service = _serviceProvider != null ? _serviceProvider() : null;
            int released = 0;
            if (service != null)
            {
                foreach (string uid in _lastWinnerUserIds)
                {
                    SeatModel seat;
                    string msg;
                    if (service.CancelHold(uid, _lastShowtimeId, _lastSeatId, out seat, out msg))
                        released++;
                }
            }

            ReleaseWinnerConnections();
            _lastWinnerUserIds.Clear();
            _btnReleaseBots.Enabled = false;
            MessageBox.Show("Đã nhả sạch ghế " + _lastSeatId + " (" + released + " bot). Bạn có thể chạy lại Stress Test ngay!", "Đã dọn ghế", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            ReleaseWinnerConnections();
            base.OnFormClosed(e);
        }
    }
}
