using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using Newtonsoft.Json;
using TicketBooking.Shared;

namespace TicketBooking.Server
{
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
        private RegistrationOtpManager _registrationOtpManager;
        private string _serverId = "Server-1";
        private readonly object _fileLock = new object();
        private bool _logFileErrorReported;

        private const string DefaultPeerAuthToken = "TicketBooking-Cluster-Sync-2026";

        public int PaymentHttpPort
        {
            get { return _paymentHttpServer != null ? _paymentHttpServer.BoundPort : 0; }
        }

        public string PaymentBaseUrl
        {
            get { return _paymentHttpServer != null ? _paymentHttpServer.PublicBaseUrl : null; }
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
            if (!string.IsNullOrWhiteSpace(sqlConnectionString))
            {
                SqlBookingRepository sqlRepo = new SqlBookingRepository(sqlConnectionString.Trim());
                repository = sqlRepo;

                string autoRefreshSetting = ReadServerSetting("AutoRefreshStaleShowtimes", "true");
                bool autoRefreshEnabled;
                if (!bool.TryParse(autoRefreshSetting, out autoRefreshEnabled))
                    autoRefreshEnabled = true;

                if (autoRefreshEnabled)
                {
                    try
                    {
                        int refreshedCount = sqlRepo.RefreshStaleShowtimesToToday();
                        if (refreshedCount > 0)
                        {
                            WriteLog($"[SHOWTIME_AUTO_REFRESH] Phát hiện toàn bộ suất chiếu đã qua ngày cũ -> đã tự động cập nhật {refreshedCount} suất chiếu sang lịch hôm nay/ngày mai/ngày kia.");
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

            _paymentQrManager = new PaymentQrManager(_bookingService, WriteLog);
            _paymentQrManager.OnPaymentResolved += SendPaymentUpdateToClient;

            int resolvedPaymentHttpPort = ResolvePaymentHttpPort(port);
            string configuredPaymentBaseUrl = ReadServerSetting("PaymentPublicBaseUrl", string.Empty);
            _paymentHttpServer = new PaymentHttpServer(_paymentQrManager, WriteLog);
            _paymentHttpServer.Start(resolvedPaymentHttpPort, configuredPaymentBaseUrl);

            _registrationOtpManager = new RegistrationOtpManager(_bookingService, new EmailOtpService(WriteLog), WriteLog);

            _requestHandler = new RequestHandler(
                _bookingService,
                _serverId,
                WriteLog,
                resolvedPeerToken,
                paymentQrManager: _paymentQrManager,
                paymentBaseUrlProvider: () => _paymentHttpServer != null ? _paymentHttpServer.PublicBaseUrl : null,
                registrationOtpManager: _registrationOtpManager);

            IPAddress ip = string.IsNullOrWhiteSpace(ipAddress) || ipAddress == "0.0.0.0"
                ? IPAddress.Any
                : IPAddress.Parse(ipAddress);

            _cts = new CancellationTokenSource();
            _listener = new TcpListener(ip, port);
            _listener.Start();

            string dbMode = !string.IsNullOrWhiteSpace(sqlConnectionString) ? "SQL Server (Shared DB)" : "In-Memory RAM";
            WriteLog($"Node khởi động thành công tại {ip}:{port} | DB: {dbMode} | TLS Thumbprint: {_serverCertificate.Thumbprint} | Peers: {(peers.Length > 0 ? string.Join(", ", peers) : "None")}");

            Task.Run(() => AcceptLoopAsync(_cts.Token));
            Task.Run(() => _bookingService.StartTimeoutWatcherAsync(_cts.Token));
            Task.Run(() => _peerSyncManager.StartHeartbeatLoopAsync(_cts.Token));
        }

        public void Stop()
        {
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

        private async Task HandleClientAsync(TcpClient tcpClient, CancellationToken token)
        {
            ClientSession session = null;
            string remoteEndPoint = tcpClient.Client.RemoteEndPoint?.ToString() ?? "Unknown";

            try
            {
                SslStream sslStream = new SslStream(tcpClient.GetStream(), false);
                await sslStream.AuthenticateAsServerAsync(
                    _serverCertificate,
                    clientCertificateRequired: false,
                    enabledSslProtocols: SslProtocols.Tls12,
                    checkCertificateRevocation: false
                );

                session = _connectionManager.AddClient(tcpClient, sslStream);
                OnClientCountChanged?.Invoke(_connectionManager.ActiveCount);
                bool connectionLogged = false;

                using (StreamReader reader = new StreamReader(sslStream, new UTF8Encoding(false), false, 1024, leaveOpen: true))
                {
                    while (!token.IsCancellationRequested && tcpClient.Connected)
                    {
                        string line = await reader.ReadLineAsync();
                        if (line == null) break;
                        if (string.IsNullOrWhiteSpace(line)) continue;

                        bool wasClient = !session.IsPeer && !session.IsProbe;
                        string responseJson = await _requestHandler.HandleRawMessageAsync(line, session);
                        _connectionManager.SendToClient(session, responseJson);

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

                    _connectionManager.RemoveClient(disconnectedConnectionId);

                    // Chỉ giải phóng ghế nếu Server KHÔNG đang tắt (failover) và User không còn phiên nào khác hoạt động
                    if (!isServerShuttingDown
                        && !string.IsNullOrWhiteSpace(disconnectedUserId)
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
            BroadcastSeatUpdateToClients(payload);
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
            _connectionManager.Broadcast(json);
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
            string logLine = $"[{DateTime.Now:HH:mm:ss}] [{_serverId}] {message}";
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