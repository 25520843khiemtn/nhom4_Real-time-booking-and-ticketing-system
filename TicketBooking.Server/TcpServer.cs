using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using Newtonsoft.Json;
using TicketBooking.Shared;

namespace TicketBooking.Server
{
    public sealed class PacketTraceEntry
    {
        public DateTime Timestamp { get; set; }
        public string Direction { get; set; }
        public string MessageType { get; set; }
        public string EndPoint { get; set; }
        public string UserId { get; set; }
        public int ByteLength { get; set; }
        public string PreviewJson { get; set; }
    }

    public sealed class ClusterSnapshotModel
    {
        public string ServerId { get; set; }
        public int ListenPort { get; set; }
        public int PaymentHttpPort { get; set; }
        public bool IsRunning { get; set; }
        public bool IsSqlMode { get; set; }
        public long TotalPacketsIn { get; set; }
        public long TotalPacketsOut { get; set; }
        public List<ActiveClientSnapshot> Clients { get; set; }
        public List<PeerNode> Peers { get; set; }
        public List<PacketTraceEntry> RecentPackets { get; set; }

        public ClusterSnapshotModel()
        {
            Clients = new List<ActiveClientSnapshot>();
            Peers = new List<PeerNode>();
            RecentPackets = new List<PacketTraceEntry>();
        }
    }

    public class TcpServer
    {
        private TcpListener _listener;
        private CancellationTokenSource _cts;
        private X509Certificate2 _serverCertificate;
        private ConnectionManager _connectionManager;
        private BookingService _bookingService;
        private RequestHandler _requestHandler;
        private PeerSyncManager _peerSyncManager;
        private PaymentQrManager _paymentQrManager;
        private PaymentHttpServer _paymentHttpServer;
        private IEmailSender _emailSender;
        private RegistrationOtpManager _registrationOtpManager;
        private MovieChatHub _movieChatHub;
        private string _serverId = "Server-1";
        private string _listenIpAddress = "0.0.0.0";
        private int _listenPort;
        private bool _isSqlMode;
        private bool _isRunning;
        private readonly object _lobbyBoardCacheLock = new object();
        private DateTime _lobbyBoardCacheUtc = DateTime.MinValue;
        private List<LobbyShowtimeItemModel> _lobbyBoardCache = new List<LobbyShowtimeItemModel>();

        private sealed class RemotePeerWatchersState
        {
            public Dictionary<int, int> ShowtimeCounts = new Dictionary<int, int>();
            public Dictionary<int, int> MovieCounts = new Dictionary<int, int>();
            public DateTime UpdatedAtUtc;
        }

        private readonly Dictionary<string, RemotePeerWatchersState> _remoteWatchersByPeer =
            new Dictionary<string, RemotePeerWatchersState>(StringComparer.OrdinalIgnoreCase);
        private readonly object _remoteWatchersLock = new object();
        private static readonly TimeSpan RemoteWatchersTtl = TimeSpan.FromSeconds(30);

        public string StaffCheckInPin
        {
            get { return _paymentHttpServer != null ? _paymentHttpServer.StaffCheckInPin : null; }
        }

        private long _totalPacketsIn;
        private long _totalPacketsOut;
        private readonly Queue<PacketTraceEntry> _packetTraces = new Queue<PacketTraceEntry>();
        private readonly object _traceLock = new object();
        private readonly object _fileLock = new object();
        private bool _logFileErrorReported;

        private const string DefaultPeerAuthToken = "TicketBooking-Cluster-Sync-2026";
        private const int MaxPacketTraces = 100;

        public string ServerId { get { return _serverId; } }
        public string ListenIpAddress { get { return _listenIpAddress; } }
        public int ListenPort { get { return _listenPort; } }
        public bool IsRunning { get { return _isRunning; } }
        public bool IsSqlMode { get { return _isSqlMode; } }

        public int PaymentHttpPort
        {
            get { return _paymentHttpServer != null ? _paymentHttpServer.BoundPort : 0; }
        }

        public string PaymentBaseUrl
        {
            get { return _paymentHttpServer != null ? _paymentHttpServer.PublicBaseUrl : null; }
        }

        public BookingService BookingService
        {
            get { return _bookingService; }
        }

        public event Action<string> OnLog;
        public event Action<int> OnClientCountChanged;

        public void Start(string serverId, string ipAddress, int port, string peerEndpointsCsv, string sqlConnectionString = null, string certPath = null, string certPassword = null, string peerAuthToken = null)
        {
            string resolvedCertPath = !string.IsNullOrWhiteSpace(certPath)
                ? certPath.Trim()
                : ReadServerSetting("TlsCertPath", "server.pfx");
            string resolvedCertPassword = certPassword != null
                ? certPassword
                : ReadServerSetting("TlsCertPassword", "123456");

            if (!File.Exists(resolvedCertPath))
            {
                throw new FileNotFoundException($"Không tìm thấy file chứng chỉ TLS tại: {Path.GetFullPath(resolvedCertPath)}");
            }

            _serverId = string.IsNullOrWhiteSpace(serverId) ? "Server-1" : serverId.Trim();
            _serverCertificate = new X509Certificate2(resolvedCertPath, resolvedCertPassword);
            _connectionManager = new ConnectionManager();
            string resolvedPeerToken = ResolvePeerAuthToken(peerAuthToken);

            // Nếu có chuỗi kết nối SQL Server -> dùng SqlBookingRepository (hỗ trợ Multi-Server khóa mức dòng)
            // Nếu để trống -> chạy tạm trên RAM để test nhanh
            IBookingRepository repository;
            SqlBookingRepository activeSqlRepo = null;
            bool autoRefreshEnabled = true;
            int rollingShowtimeDays = 7;

            if (!string.IsNullOrWhiteSpace(sqlConnectionString))
            {
                SqlBookingRepository sqlRepo = new SqlBookingRepository(sqlConnectionString.Trim());
                repository = sqlRepo;
                activeSqlRepo = sqlRepo;

                string autoRefreshSetting = ReadServerSetting("AutoRefreshStaleShowtimes", "true");
                if (!bool.TryParse(autoRefreshSetting, out autoRefreshEnabled))
                    autoRefreshEnabled = true;

                string rollingDaysSetting = ReadServerSetting("RollingShowtimeDays", "7");
                if (!int.TryParse(rollingDaysSetting, out rollingShowtimeDays) || rollingShowtimeDays <= 0)
                    rollingShowtimeDays = 7;

                if (autoRefreshEnabled)
                {
                    try
                    {
                        int insertedCount = sqlRepo.EnsureDailyShowtimesSchedule(rollingShowtimeDays);
                        if (insertedCount > 0)
                        {
                            WriteLog($"[SHOWTIME_AUTO_REFRESH] Đã tự động bổ sung {insertedCount} suất chiếu chuẩn ({rollingShowtimeDays} ngày tới) cho toàn bộ danh sách phim.");
                        }
                    }
                    catch (Exception ex)
                    {
                        WriteLog($"[SHOWTIME_AUTO_REFRESH] Không thể kiểm tra/làm mới lịch chiếu SQL: {ex.Message}");
                    }
                }
            }
            else
            {
                repository = new InMemoryBookingRepository();
            }

            string[] peers = string.IsNullOrWhiteSpace(peerEndpointsCsv)
                ? new string[0]
                : peerEndpointsCsv.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries);

            string allowedPeerThumbprints = ReadServerSetting("AllowedPeerThumbprints", string.Empty);
            string rawPeerTlsMode = ReadServerSetting("PeerTlsValidationMode", string.Empty);
            TlsValidationMode defaultPeerMode = string.IsNullOrWhiteSpace(allowedPeerThumbprints)
                ? TlsValidationMode.AnyCertificate
                : TlsValidationMode.ChainOrThumbprint;
            TlsValidationMode peerTlsMode = TlsValidationHelper.ParseMode(rawPeerTlsMode, defaultPeerMode);
            string peerTlsTargetHost = ReadServerSetting("PeerTlsTargetHost", "localhost");

            _peerSyncManager = new PeerSyncManager(
                _serverId,
                peers,
                WriteLog,
                resolvedPeerToken,
                peerTlsMode,
                allowedPeerThumbprints,
                peerTlsTargetHost);

            _bookingService = new BookingService(repository, WriteLog);
            _bookingService.OnLocalSeatChanged += HandleLocalSeatChanged;
            _bookingService.OnRemoteSeatSynced += BroadcastSeatUpdateToClients;
            _bookingService.OnTicketPurchased += HandleTicketPurchasedSendEmail;

            _paymentQrManager = new PaymentQrManager(_bookingService, WriteLog);
            _paymentQrManager.OnPaymentResolved += SendPaymentUpdateToClient;

            int resolvedPaymentHttpPort = ResolvePaymentHttpPort(port);
            string configuredPaymentBaseUrl = ReadServerSetting("PaymentPublicBaseUrl", string.Empty);
            string staffCheckInPin = ReadServerSetting("StaffCheckInPin", "STAFF2026");
            _paymentHttpServer = new PaymentHttpServer(
                _paymentQrManager,
                WriteLog,
                (rawCode, staffName) => _bookingService != null ? _bookingService.CheckInTicket(rawCode, staffName) : null,
                () => GetLobbyShowtimeBoard(),
                staffCheckInPin);
            _paymentHttpServer.Start(resolvedPaymentHttpPort, configuredPaymentBaseUrl, ipAddress);

            _emailSender = new EmailOtpService(WriteLog);
            _registrationOtpManager = new RegistrationOtpManager(_bookingService, _emailSender, WriteLog);
            _movieChatHub = new MovieChatHub();

            _requestHandler = new RequestHandler(
                _bookingService,
                _serverId,
                WriteLog,
                resolvedPeerToken,
                paymentQrManager: _paymentQrManager,
                paymentBaseUrlProvider: () => _paymentHttpServer != null ? _paymentHttpServer.PublicBaseUrl : null,
                registrationOtpManager: _registrationOtpManager,
                movieChatHub: _movieChatHub,
                onViewShowtimeChanged: HandleViewShowtimeChanged,
                onMovieChatPosted: HandleMovieChatPosted,
                onRemoteAnnouncementReceived: HandleRemoteAnnouncementReceived,
                onPasswordResetDisconnectUser: HandlePasswordResetDisconnectUser,
                getShowtimeViewerCount: GetTotalShowtimeViewerCount,
                onViewMovieChanged: HandleViewMovieChanged,
                getMovieViewerCount: GetTotalMovieViewerCount,
                onRemoteWatchersSynced: HandleRemoteWatchersSynced);

            IPAddress ip = string.IsNullOrWhiteSpace(ipAddress) || ipAddress == "0.0.0.0"
                ? IPAddress.Any
                : IPAddress.Parse(ipAddress);

            _cts = new CancellationTokenSource();
            _listener = new TcpListener(ip, port);
            _listener.Start();
            _listenIpAddress = ip.ToString();
            _listenPort = port;
            _isSqlMode = !string.IsNullOrWhiteSpace(sqlConnectionString);
            _isRunning = true;

            string dbMode = !string.IsNullOrWhiteSpace(sqlConnectionString) ? "SQL Server (Shared DB)" : "In-Memory RAM";
            string clientConnectIp = ip.Equals(IPAddress.Any) ? PaymentHttpServer.DetectBestLanIPv4() : ip.ToString();
            WriteLog($"Node khởi động thành công tại {ip}:{port} | IP LAN cho Client máy khác: {clientConnectIp}:{port} | DB: {dbMode} | TLS Thumbprint: {_serverCertificate.Thumbprint} | Peers: {(peers.Length > 0 ? string.Join(", ", peers) : "None")}");

            Task.Run(() => AcceptLoopAsync(_cts.Token));
            Task.Run(() => _bookingService.StartTimeoutWatcherAsync(_cts.Token));
            Task.Run(() => _peerSyncManager.StartHeartbeatLoopAsync(_cts.Token, BuildLocalWatchersSnapshot));
            Task.Run(() => StartRemoteWatchersCleanupLoopAsync(_cts.Token));
            if (activeSqlRepo != null && autoRefreshEnabled)
            {
                Task.Run(() => StartDailyScheduleWatcherAsync(activeSqlRepo, rollingShowtimeDays, _cts.Token));
            }
        }

        private async Task StartDailyScheduleWatcherAsync(SqlBookingRepository sqlRepo, int rollingDays, CancellationToken token)
        {
            DateTime lastCheckedDate = DateTime.Today;
            while (!token.IsCancellationRequested)
            {
                try
                {
                    await Task.Delay(TimeSpan.FromMinutes(1), token);
                    DateTime currentDate = DateTime.Today;
                    if (currentDate > lastCheckedDate)
                    {
                        int insertedCount = sqlRepo.EnsureDailyShowtimesSchedule(rollingDays);
                        lastCheckedDate = currentDate;
                        WriteLog($"[SHOWTIME_AUTO_REFRESH] Qua ngày mới ({currentDate:dd/MM/yyyy}) -> tự động bổ sung {insertedCount} suất chiếu cho {rollingDays} ngày tới.");
                    }
                }
                catch (TaskCanceledException) { break; }
                catch (Exception ex)
                {
                    WriteLog($"[SHOWTIME_AUTO_REFRESH] Lỗi kiểm tra lịch chiếu qua ngày mới: {ex.Message}");
                }
            }
        }

        public void Stop()
        {
            _isRunning = false;
            if (_cts != null) _cts.Cancel();
            if (_paymentHttpServer != null) _paymentHttpServer.Stop();
            if (_listener != null) _listener.Stop();
            if (_connectionManager != null) _connectionManager.ClearAll();
            OnClientCountChanged?.Invoke(0);
            WriteLog("Server Node đã dừng hoạt động.");
        }

        private async Task AcceptLoopAsync(CancellationToken token)
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    TcpClient tcpClient = await _listener.AcceptTcpClientAsync();
                    _ = Task.Run(() => HandleClientAsync(tcpClient, token));
                }
                catch when (token.IsCancellationRequested) { break; }
                catch (ObjectDisposedException) { break; }
                catch (Exception ex) { WriteLog($"Lỗi chấp nhận kết nối: {ex.Message}"); }
            }
        }

        private void HandlePasswordResetDisconnectUser(string username)
        {
            if (string.IsNullOrWhiteSpace(username) || _connectionManager == null)
                return;

            int disconnected = _connectionManager.DisconnectUserSessions(username);
            if (disconnected > 0)
            {
                WriteLog($"[SECURITY] Đã thu hồi {disconnected} phiên TCP cũ của tài khoản '{username}' sau khi đặt lại mật khẩu.");
                OnClientCountChanged?.Invoke(_connectionManager.ActiveCount);
            }
        }

        private async Task HandleClientAsync(TcpClient tcpClient, CancellationToken token)
        {
            ClientSession session = null;
            string remoteEndPoint = "Unknown";
            try { remoteEndPoint = tcpClient.Client.RemoteEndPoint?.ToString() ?? "Unknown"; } catch { }

            try
            {
                SslStream sslStream = new SslStream(tcpClient.GetStream(), false);
                Task authTask = sslStream.AuthenticateAsServerAsync(
                    _serverCertificate,
                    clientCertificateRequired: false,
                    enabledSslProtocols: SslProtocols.Tls12,
                    checkCertificateRevocation: false
                );
                Task authTimeout = Task.Delay(TimeSpan.FromSeconds(10), token);
                Task finishedAuth = await Task.WhenAny(authTask, authTimeout).ConfigureAwait(false);
                if (finishedAuth != authTask)
                {
                    _ = authTask.ContinueWith(t => { var _ = t.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
                    throw new TimeoutException("Hết thời gian bắt tay TLS (10 giây).");
                }
                await authTask.ConfigureAwait(false);

                session = _connectionManager.AddClient(tcpClient, sslStream);
                OnClientCountChanged?.Invoke(_connectionManager.ActiveCount);
                bool connectionLogged = false;

                BoundedLineReader reader = new BoundedLineReader(sslStream, maxLineBytes: 65536);
                while (!token.IsCancellationRequested && tcpClient.Connected)
                {
                    string line = await reader.ReadLineAsync(token).ConfigureAwait(false);
                    if (line == null) break;
                    if (string.IsNullOrWhiteSpace(line)) continue;

                    bool wasClient = !session.IsPeer && !session.IsProbe;
                    RecordPacketTrace("IN", line, session.EndPoint, session.UserId);
                    string responseJson = await _requestHandler.HandleRawMessageAsync(line, session);
                    _connectionManager.SendToClient(session, responseJson);
                    RecordPacketTrace("OUT", responseJson, session.EndPoint, session.UserId);

                    if (!connectionLogged && !session.IsPeer && !session.IsProbe)
                    {
                        WriteLog($"Kết nối TLS mới: {session.EndPoint} (ID: {session.ConnectionId})");
                        connectionLogged = true;
                    }

                    if (wasClient && (session.IsPeer || session.IsProbe))
                    {
                        OnClientCountChanged?.Invoke(_connectionManager.ActiveCount);
                    }
                }
            }
            catch (AuthenticationException ex)
            {
                WriteLog($"[{remoteEndPoint}] Bắt tay TLS thất bại: {ex.Message}");
            }
            catch (ObjectDisposedException) when (token.IsCancellationRequested)
            {
                // Server đang chủ động dừng -> bỏ qua lỗi đóng SslStream dự kiến.
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                // Server đang chủ động dừng.
            }
            catch (IOException)
            {
                if (!token.IsCancellationRequested && (session == null || (!session.IsPeer && !session.IsProbe)))
                {
                    WriteLog($"Kết nối {remoteEndPoint} đã đóng.");
                }
            }
            catch (Exception ex)
            {
                WriteLog($"Lỗi xử lý {remoteEndPoint}: {ex.Message}");
            }
            finally
            {
                if (session != null)
                {
                    bool isServerShuttingDown = token.IsCancellationRequested;
                    string disconnectedUserId = session.UserId;
                    string disconnectedConnectionId = session.ConnectionId;
                    int previousViewingShowtime = session.ViewingShowtimeId;
                    int previousViewingMovie = session.ViewingMovieId;

                    _connectionManager.RemoveClient(disconnectedConnectionId);

                    if (!isServerShuttingDown)
                    {
                        if (previousViewingShowtime > 0)
                        {
                            BroadcastWatchersCount(previousViewingShowtime);
                        }
                        if (previousViewingMovie > 0)
                        {
                            BroadcastMovieWatchersCount(previousViewingMovie);
                        }
                        if (previousViewingShowtime > 0 || previousViewingMovie > 0)
                        {
                            SyncLocalWatchersToPeersAsync();
                        }
                    }

                    // Chỉ giải phóng ghế nếu Server KHÔNG đang tắt (failover), User không còn phiên nào khác hoạt động,
                    // và KHÔNG đang có phiên thanh toán QR chờ quét từ điện thoại (tránh Wi-Fi PC chập chờn làm hủy ghế đang thanh toán).
                    bool hasActiveQr = _paymentQrManager != null && _paymentQrManager.HasActivePendingSession(disconnectedUserId);
                    if (!isServerShuttingDown
                        && !string.IsNullOrWhiteSpace(disconnectedUserId)
                        && !hasActiveQr
                        && !_connectionManager.HasActiveUserSession(disconnectedUserId))
                    {
                        _bookingService.ReleaseSeatsByUser(disconnectedUserId);
                    }

                    OnClientCountChanged?.Invoke(_connectionManager.ActiveCount);
                }
                else
                {
                    try { tcpClient.Close(); } catch { }
                }
            }
        }

        private void HandleLocalSeatChanged(SeatUpdatedPayload payload)
        {
            _ = Task.Run(() =>
            {
                try
                {
                    BroadcastSeatUpdateToClients(payload);
                }
                catch { }
            });
            _ = Task.Run(async () =>
            {
                try
                {
                    await _peerSyncManager.SyncSeatToPeersAsync(payload);
                }
                catch (Exception ex)
                {
                    WriteLog($"[PEER_SYNC] Lỗi đồng bộ bất đồng bộ: {ex.Message}");
                }
            });
        }

        internal static TicketEmailModel BuildTicketEmailModel(BookingService bookingService, string userId, TransactionModel transaction)
        {
            if (bookingService == null || transaction == null || string.IsNullOrWhiteSpace(userId))
                return null;

            string username;
            string fullName;
            string email;
            if (!bookingService.TryGetUserContactById(userId, out username, out fullName, out email) ||
                string.IsNullOrWhiteSpace(email))
            {
                return null;
            }

            List<string> seatIds = transaction.Details != null
                ? transaction.Details.Select(d => d.SeatId).Where(s => !string.IsNullOrWhiteSpace(s)).ToList()
                : new List<string>();

            DateTime startTime = transaction.StartTime ?? DateTime.Now;
            string qrPayload = string.Format(
                "TICKET|GD#{0}|SHOW#{1}|SEATS:{2}|USER:{3}|TIME:{4:yyyy-MM-dd HH:mm}",
                transaction.TransactionId,
                transaction.ShowtimeId,
                string.Join(",", seatIds),
                username,
                startTime);

            // Đảm bảo độ dài QR luôn nằm gọn trong dung lượng Version 10 (<= 213 byte UTF-8) ngay cả khi đặt rất nhiều ghế
            if (Encoding.UTF8.GetByteCount(qrPayload) > 200)
            {
                qrPayload = string.Format(
                    "TICKET|GD#{0}|SHOW#{1}|COUNT:{2}|TIME:{3:yyyy-MM-dd HH:mm}",
                    transaction.TransactionId,
                    transaction.ShowtimeId,
                    seatIds.Count,
                    startTime);
            }

            byte[] qrPngBytes;
            try
            {
                qrPngBytes = QrCodeEncoder.EncodeToPngBytes(qrPayload, pixelsPerModule: 6, quietZoneModules: 4);
            }
            catch
            {
                qrPayload = "TICKET|GD#" + transaction.TransactionId;
                qrPngBytes = QrCodeEncoder.EncodeToPngBytes(qrPayload, pixelsPerModule: 6, quietZoneModules: 4);
            }

            return new TicketEmailModel
            {
                ToEmail = email.Trim(),
                CustomerName = string.IsNullOrWhiteSpace(fullName) ? username : fullName,
                Username = username,
                TransactionId = transaction.TransactionId,
                MovieTitle = transaction.MovieTitle,
                RoomName = transaction.RoomName,
                StartTime = startTime,
                BuyTime = transaction.BuyTime == default(DateTime) ? DateTime.Now : transaction.BuyTime,
                SeatIds = seatIds,
                ComboSummary = transaction.ComboSummary,
                ComboTotal = transaction.ComboTotal,
                VoucherCode = transaction.VoucherCode,
                DiscountAmount = transaction.DiscountAmount,
                TotalPrice = transaction.TotalPrice,
                QrPayload = qrPayload,
                QrPngBytes = qrPngBytes
            };
        }

        private void HandleTicketPurchasedSendEmail(string userId, TransactionModel transaction)
        {
            if (_emailSender == null || _bookingService == null || transaction == null)
                return;

            _ = Task.Run(async () =>
            {
                try
                {
                    TicketEmailModel ticketModel = BuildTicketEmailModel(_bookingService, userId, transaction);
                    if (ticketModel == null)
                        return;

                    await _emailSender.SendElectronicTicketAsync(ticketModel).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    WriteLog($"[TICKET_MAIL] Lỗi nền khi tạo/gửi vé điện tử Mã GD #{transaction.TransactionId}: {ex.Message}");
                }
            });
        }

        private void HandleViewShowtimeChanged(ClientSession session, int newShowtimeId)
        {
            if (_connectionManager == null || session == null) return;
            int prevShowtimeId;
            _connectionManager.SetViewingShowtime(session, newShowtimeId, out prevShowtimeId);
            if (prevShowtimeId > 0 && prevShowtimeId != newShowtimeId)
            {
                BroadcastWatchersCount(prevShowtimeId);
            }
            if (newShowtimeId > 0)
            {
                BroadcastWatchersCount(newShowtimeId);
            }
            if (prevShowtimeId != newShowtimeId)
            {
                SyncLocalWatchersToPeersAsync();
            }
        }

        private void HandleViewMovieChanged(ClientSession session, int newMovieId)
        {
            if (_connectionManager == null || session == null) return;
            int prevMovieId;
            _connectionManager.SetViewingMovie(session, newMovieId, out prevMovieId);
            if (prevMovieId > 0 && prevMovieId != newMovieId)
            {
                BroadcastMovieWatchersCount(prevMovieId);
            }
            if (newMovieId > 0)
            {
                BroadcastMovieWatchersCount(newMovieId);
            }
            if (prevMovieId != newMovieId)
            {
                SyncLocalWatchersToPeersAsync();
            }
        }

        internal int GetTotalShowtimeViewerCount(int showtimeId)
        {
            if (showtimeId <= 0) return 0;
            int total = _connectionManager != null ? _connectionManager.GetShowtimeViewerCount(showtimeId) : 0;
            DateTime nowUtc = DateTime.UtcNow;

            lock (_remoteWatchersLock)
            {
                foreach (KeyValuePair<string, RemotePeerWatchersState> kv in _remoteWatchersByPeer)
                {
                    if ((nowUtc - kv.Value.UpdatedAtUtc) > RemoteWatchersTtl)
                        continue;

                    int peerCount;
                    if (kv.Value.ShowtimeCounts.TryGetValue(showtimeId, out peerCount) && peerCount > 0)
                    {
                        total += peerCount;
                    }
                }
            }
            return total;
        }

        internal int GetTotalMovieViewerCount(int movieId)
        {
            if (movieId <= 0) return 0;
            int total = _connectionManager != null ? _connectionManager.GetMovieViewerCount(movieId) : 0;
            DateTime nowUtc = DateTime.UtcNow;

            lock (_remoteWatchersLock)
            {
                foreach (KeyValuePair<string, RemotePeerWatchersState> kv in _remoteWatchersByPeer)
                {
                    if ((nowUtc - kv.Value.UpdatedAtUtc) > RemoteWatchersTtl)
                        continue;

                    int peerCount;
                    if (kv.Value.MovieCounts.TryGetValue(movieId, out peerCount) && peerCount > 0)
                    {
                        total += peerCount;
                    }
                }
            }
            return total;
        }

        private PeerWatchersSyncPayload BuildLocalWatchersSnapshot()
        {
            return new PeerWatchersSyncPayload
            {
                SourceServerId = _serverId,
                ShowtimeCounts = _connectionManager != null ? _connectionManager.GetAllShowtimeViewerCounts() : new Dictionary<int, int>(),
                MovieCounts = _connectionManager != null ? _connectionManager.GetAllMovieViewerCounts() : new Dictionary<int, int>()
            };
        }

        private void SyncLocalWatchersToPeersAsync()
        {
            if (_peerSyncManager == null) return;
            PeerWatchersSyncPayload snapshot = BuildLocalWatchersSnapshot();
            _ = Task.Run(async () =>
            {
                try { await _peerSyncManager.SyncWatchersToPeersAsync(snapshot); }
                catch { }
            });
        }

        internal void HandleRemoteWatchersSynced(PeerWatchersSyncPayload remote)
        {
            if (remote == null || string.IsNullOrWhiteSpace(remote.SourceServerId))
                return;

            string sourceId = remote.SourceServerId.Trim();
            if (string.Equals(sourceId, _serverId, StringComparison.OrdinalIgnoreCase))
                return;

            Dictionary<int, int> newShowtimes = new Dictionary<int, int>();
            if (remote.ShowtimeCounts != null)
            {
                foreach (KeyValuePair<int, int> kv in remote.ShowtimeCounts)
                {
                    if (kv.Key > 0 && kv.Value > 0)
                        newShowtimes[kv.Key] = kv.Value;
                }
            }

            Dictionary<int, int> newMovies = new Dictionary<int, int>();
            if (remote.MovieCounts != null)
            {
                foreach (KeyValuePair<int, int> kv in remote.MovieCounts)
                {
                    if (kv.Key > 0 && kv.Value > 0)
                        newMovies[kv.Key] = kv.Value;
                }
            }

            HashSet<int> affectedShowtimes = new HashSet<int>(newShowtimes.Keys);
            HashSet<int> affectedMovies = new HashSet<int>(newMovies.Keys);

            lock (_remoteWatchersLock)
            {
                RemotePeerWatchersState prev;
                if (_remoteWatchersByPeer.TryGetValue(sourceId, out prev))
                {
                    foreach (int id in prev.ShowtimeCounts.Keys) affectedShowtimes.Add(id);
                    foreach (int id in prev.MovieCounts.Keys) affectedMovies.Add(id);
                }

                _remoteWatchersByPeer[sourceId] = new RemotePeerWatchersState
                {
                    ShowtimeCounts = newShowtimes,
                    MovieCounts = newMovies,
                    UpdatedAtUtc = DateTime.UtcNow
                };
            }

            foreach (int showtimeId in affectedShowtimes)
            {
                BroadcastWatchersCount(showtimeId);
            }
            foreach (int movieId in affectedMovies)
            {
                BroadcastMovieWatchersCount(movieId);
            }
        }

        private async Task StartRemoteWatchersCleanupLoopAsync(CancellationToken token)
        {
            while (!token.IsCancellationRequested)
            {
                try { await Task.Delay(10000, token); }
                catch (TaskCanceledException) { break; }

                DateTime nowUtc = DateTime.UtcNow;
                HashSet<int> affectedShowtimes = new HashSet<int>();
                HashSet<int> affectedMovies = new HashSet<int>();

                lock (_remoteWatchersLock)
                {
                    List<string> expiredPeers = new List<string>();
                    foreach (KeyValuePair<string, RemotePeerWatchersState> kv in _remoteWatchersByPeer)
                    {
                        if ((nowUtc - kv.Value.UpdatedAtUtc) > RemoteWatchersTtl)
                        {
                            expiredPeers.Add(kv.Key);
                            foreach (int id in kv.Value.ShowtimeCounts.Keys) affectedShowtimes.Add(id);
                            foreach (int id in kv.Value.MovieCounts.Keys) affectedMovies.Add(id);
                        }
                    }

                    foreach (string peerId in expiredPeers)
                    {
                        _remoteWatchersByPeer.Remove(peerId);
                    }
                }

                foreach (int showtimeId in affectedShowtimes)
                    BroadcastWatchersCount(showtimeId);
                foreach (int movieId in affectedMovies)
                    BroadcastMovieWatchersCount(movieId);
            }
        }

        private void BroadcastWatchersCount(int showtimeId)
        {
            if (_connectionManager == null || showtimeId <= 0) return;
            int count = GetTotalShowtimeViewerCount(showtimeId);
            ProtocolMessage push = ProtocolMessage.CreateResponse(
                MessageTypes.WATCHERS_UPDATED,
                Guid.NewGuid().ToString(),
                ResponseStatus.SUCCESS,
                new ShowtimeWatchersPayload { ShowtimeId = showtimeId, ViewerCount = count },
                null,
                _serverId);
            string json = JsonConvert.SerializeObject(push);
            _connectionManager.BroadcastToShowtimeViewers(showtimeId, json);
            RecordPacketTrace("PUSH", json, "Showtime#" + showtimeId, null);
        }

        private void BroadcastMovieWatchersCount(int movieId)
        {
            if (_connectionManager == null || movieId <= 0) return;
            int count = GetTotalMovieViewerCount(movieId);
            ProtocolMessage push = ProtocolMessage.CreateResponse(
                MessageTypes.MOVIE_WATCHERS_UPDATED,
                Guid.NewGuid().ToString(),
                ResponseStatus.SUCCESS,
                new MovieWatchersPayload { MovieId = movieId, ViewerCount = count },
                null,
                _serverId);
            string json = JsonConvert.SerializeObject(push);
            _connectionManager.BroadcastToMovieViewers(movieId, json);
            RecordPacketTrace("PUSH", json, "Movie#" + movieId, null);
        }

        private void HandleMovieChatPosted(MovieChatMessageModel chatMsg, bool syncToPeers)
        {
            if (chatMsg == null || _connectionManager == null) return;

            ProtocolMessage push = ProtocolMessage.CreateResponse(
                MessageTypes.MOVIE_CHAT_MESSAGE,
                Guid.NewGuid().ToString(),
                ResponseStatus.SUCCESS,
                chatMsg,
                null,
                _serverId);
            string json = JsonConvert.SerializeObject(push);
            _connectionManager.BroadcastToMovieChat(chatMsg.MovieId, json);
            RecordPacketTrace(syncToPeers ? "PUSH" : "SYNC", json, "MovieChat#" + chatMsg.MovieId, chatMsg.Username);

            if (syncToPeers && _peerSyncManager != null)
            {
                _ = Task.Run(async () =>
                {
                    try { await _peerSyncManager.SyncChatToPeersAsync(chatMsg); }
                    catch { }
                });
            }
        }

        private void HandleRemoteAnnouncementReceived(AnnouncementPayload announcement)
        {
            if (announcement == null || _connectionManager == null) return;
            PushAnnouncementToLocalClients(announcement);
            WriteLog($"[ANNOUNCE][SYNC] Nhận thông báo đẩy từ cụm ({announcement.Sender}): {announcement.Title} - {announcement.Message}");
        }

        public int BroadcastAnnouncement(string title, string message, string severity = "INFO")
        {
            if (string.IsNullOrWhiteSpace(message)) return 0;

            AnnouncementPayload payload = new AnnouncementPayload
            {
                Title = string.IsNullOrWhiteSpace(title) ? "Thông báo từ Rạp Chiếu Phim" : title.Trim(),
                Message = message.Trim(),
                Severity = string.IsNullOrWhiteSpace(severity) ? "INFO" : severity.Trim().ToUpperInvariant(),
                Sender = _serverId,
                SentAt = DateTime.Now
            };

            int delivered = PushAnnouncementToLocalClients(payload);
            WriteLog($"[ANNOUNCE] Đã phát thông báo '{payload.Title}' tới {delivered} Client đang kết nối.");

            if (_peerSyncManager != null)
            {
                _ = Task.Run(async () =>
                {
                    try { await _peerSyncManager.SyncAnnouncementToPeersAsync(payload); }
                    catch { }
                });
            }

            return delivered;
        }

        private int PushAnnouncementToLocalClients(AnnouncementPayload payload)
        {
            if (_connectionManager == null) return 0;
            int active = _connectionManager.ActiveCount;
            ProtocolMessage push = ProtocolMessage.CreateResponse(
                MessageTypes.SYSTEM_ANNOUNCEMENT,
                Guid.NewGuid().ToString(),
                ResponseStatus.SUCCESS,
                payload,
                null,
                _serverId);
            string json = JsonConvert.SerializeObject(push);
            _connectionManager.BroadcastToClientsOnly(json);
            RecordPacketTrace("PUSH", json, "ALL_CLIENTS", null);
            return active;
        }

        public List<LobbyShowtimeItemModel> GetLobbyShowtimeBoard()
        {
            if (_bookingService == null) return new List<LobbyShowtimeItemModel>();

            lock (_lobbyBoardCacheLock)
            {
                if ((DateTime.UtcNow - _lobbyBoardCacheUtc).TotalSeconds < 2.0 && _lobbyBoardCache != null)
                {
                    return new List<LobbyShowtimeItemModel>(_lobbyBoardCache);
                }
            }

            List<LobbyShowtimeItemModel> result = new List<LobbyShowtimeItemModel>();
            try
            {
                List<MovieModel> movies = _bookingService.GetMovies() ?? new List<MovieModel>();
                DateTime now = DateTime.Now;

                foreach (MovieModel m in movies)
                {
                    if (m == null || CinemaPricingCatalog.IsComingSoonMovie(m)) continue;

                    List<ShowtimeModel> shows = _bookingService.GetShowtimes(m.MovieId) ?? new List<ShowtimeModel>();
                    foreach (ShowtimeModel st in shows)
                    {
                        if (st.StartTime <= now) continue;

                        List<SeatModel> seats = _bookingService.GetSeats(st.ShowtimeId) ?? new List<SeatModel>();
                        int total = seats.Count;
                        int avail = seats.Count(s => s.Status == SeatStatus.Available);
                        int held = seats.Count(s => s.Status == SeatStatus.Held);
                        int sold = seats.Count(s => s.Status == SeatStatus.Sold);

                        result.Add(new LobbyShowtimeItemModel
                        {
                            ShowtimeId = st.ShowtimeId,
                            MovieId = m.MovieId,
                            MovieTitle = m.Title,
                            Genre = m.Genre,
                            AgeRating = string.IsNullOrWhiteSpace(m.AgeRating) ? "P" : m.AgeRating,
                            DurationMinutes = m.DurationMinutes,
                            RoomName = st.RoomName,
                            StartTime = st.StartTime,
                            TicketPrice = st.TicketPrice,
                            TotalSeats = total,
                            AvailableSeats = avail,
                            HeldSeats = held,
                            SoldSeats = sold
                        });
                    }
                }

                List<LobbyShowtimeItemModel> ordered = result.OrderBy(x => x.StartTime).ThenBy(x => x.MovieTitle).Take(24).ToList();
                lock (_lobbyBoardCacheLock)
                {
                    _lobbyBoardCache = ordered;
                    _lobbyBoardCacheUtc = DateTime.UtcNow;
                }
                return new List<LobbyShowtimeItemModel>(ordered);
            }
            catch
            {
                return result;
            }
        }

        public ClusterSnapshotModel GetClusterSnapshot()
        {
            ClusterSnapshotModel snap = new ClusterSnapshotModel
            {
                ServerId = _serverId,
                ListenPort = _listenPort,
                PaymentHttpPort = PaymentHttpPort,
                IsRunning = _isRunning,
                IsSqlMode = _isSqlMode,
                TotalPacketsIn = Interlocked.Read(ref _totalPacketsIn),
                TotalPacketsOut = Interlocked.Read(ref _totalPacketsOut)
            };

            if (_connectionManager != null)
                snap.Clients = _connectionManager.GetActiveClientSnapshots();

            if (_peerSyncManager != null)
                snap.Peers = _peerSyncManager.GetPeerSnapshots();

            lock (_traceLock)
            {
                snap.RecentPackets = _packetTraces.Reverse().ToList();
            }

            return snap;
        }

        internal static string MaskSensitiveJson(string rawJson)
        {
            if (string.IsNullOrWhiteSpace(rawJson)) return string.Empty;
            string masked = Regex.Replace(
                rawJson,
                "(\"(?:Password|NewPassword|OtpCode|PeerToken)\"\\s*:\\s*\")((?:\\\\.|[^\"\\\\])*)(\")",
                "$1***$3",
                RegexOptions.IgnoreCase);
            return masked.Length > 360 ? masked.Substring(0, 360) + "…" : masked;
        }

        private static string ExtractMessageType(string rawJson)
        {
            if (string.IsNullOrWhiteSpace(rawJson)) return "UNKNOWN";
            Match m = Regex.Match(rawJson, "\"MessageType\"\\s*:\\s*\"([^\"]+)\"");
            return m.Success ? m.Groups[1].Value : "RAW";
        }

        private void RecordPacketTrace(string direction, string rawJson, string endpoint, string userId)
        {
            if (string.IsNullOrWhiteSpace(rawJson)) return;
            string msgType = ExtractMessageType(rawJson);
            if (msgType == MessageTypes.PING && rawJson.IndexOf("\"Probe\":true", StringComparison.OrdinalIgnoreCase) >= 0)
                return;

            if (direction == "IN") Interlocked.Increment(ref _totalPacketsIn);
            else Interlocked.Increment(ref _totalPacketsOut);

            PacketTraceEntry entry = new PacketTraceEntry
            {
                Timestamp = DateTime.Now,
                Direction = direction,
                MessageType = msgType,
                EndPoint = endpoint ?? "-",
                UserId = string.IsNullOrWhiteSpace(userId) ? "-" : userId,
                ByteLength = Encoding.UTF8.GetByteCount(rawJson),
                PreviewJson = MaskSensitiveJson(rawJson)
            };

            lock (_traceLock)
            {
                _packetTraces.Enqueue(entry);
                while (_packetTraces.Count > MaxPacketTraces)
                    _packetTraces.Dequeue();
            }
        }

        private void BroadcastSeatUpdateToClients(SeatUpdatedPayload payload)
        {
            ProtocolMessage broadcastMsg = ProtocolMessage.CreateResponse(
                MessageTypes.SEAT_UPDATED,
                Guid.NewGuid().ToString(),
                ResponseStatus.SUCCESS,
                payload,
                null,
                _serverId
            );
            string json = JsonConvert.SerializeObject(broadcastMsg);
            // Chỉ gửi xuống Client thường, TUYỆT ĐỐI không bắn vào socket Health-Check Probe của LoadBalancer
            _connectionManager.BroadcastToClientsOnly(json);
        }

        private void SendPaymentUpdateToClient(string connectionId, PaymentQrInfoModel result)
        {
            if (string.IsNullOrWhiteSpace(connectionId) || result == null || _connectionManager == null)
                return;

            ProtocolMessage pushMsg = ProtocolMessage.CreateResponse(
                MessageTypes.PAYMENT_UPDATED,
                Guid.NewGuid().ToString(),
                ResponseStatus.SUCCESS,
                result,
                null,
                _serverId
            );
            string json = JsonConvert.SerializeObject(pushMsg);
            _connectionManager.SendToConnectionId(connectionId, json);
        }

        private static int ResolvePaymentHttpPort(int tcpPort)
        {
            if (tcpPort <= 0)
                return 0;

            string configured = ReadServerSetting("PaymentHttpPort", "0");
            int parsed;
            if (int.TryParse(configured, out parsed) && parsed > 0 && parsed <= 65535)
                return parsed;

            int derived = tcpPort + 1000;
            return derived <= 65535 ? derived : 0;
        }

        private static string ResolvePeerAuthToken(string explicitToken)
        {
            if (!string.IsNullOrWhiteSpace(explicitToken)) return explicitToken.Trim();
            return ReadServerSetting("PeerAuthToken", DefaultPeerAuthToken);
        }

        private static string ReadServerSetting(string key, string fallback)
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

        private void WriteLog(string message)
        {
            string safeMessage = string.IsNullOrEmpty(message)
                ? string.Empty
                : message.Replace("\r", " ").Replace("\n", " ");
            string logLine = $"[{DateTime.Now:HH:mm:ss}] [{_serverId}] {safeMessage}";
            OnLog?.Invoke(logLine);

            try
            {
                lock (_fileLock)
                {
                    string logPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, $"log_{_serverId}.txt");
                    File.AppendAllText(logPath, logLine + Environment.NewLine, Encoding.UTF8);
                }
            }
            catch (Exception ex)
            {
                if (!_logFileErrorReported)
                {
                    _logFileErrorReported = true;
                    OnLog?.Invoke($"[{DateTime.Now:HH:mm:ss}] [{_serverId}] [WARN] Không thể ghi file log: {ex.Message}");
                }
            }
        }
    }
}