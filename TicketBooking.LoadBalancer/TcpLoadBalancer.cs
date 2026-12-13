using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using TicketBooking.Shared;

namespace TicketBooking.LoadBalancer
{
    /// <summary>
    /// Cấu hình cơ chế Self-Healing: tự động sinh Server dự phòng (Server-3, Server-4...) khi toàn bộ cụm Server sập.
    /// </summary>
    public class AutoSpawnOptions
    {
        public bool Enabled { get; set; }
        public string ServerExePath { get; set; }
        public string BindIp { get; set; } = "0.0.0.0";
        public string NodeConnectHost { get; set; } = "127.0.0.1";
        public int BasePort { get; set; } = 8003;
        /// <summary>
        /// Số Server tự sinh tối đa trong một phiên chạy LoadBalancer (<= 0 nghĩa là không giới hạn).
        /// </summary>
        public int MaxAutoSpawnedServers { get; set; } = 10;
        /// <summary>
        /// Circuit Breaker: tự tạm ngắt nếu số lần khởi chạy thất bại liên tiếp đạt ngưỡng này.
        /// </summary>
        public int MaxConsecutiveFailures { get; set; } = 3;
        public int CooldownSeconds { get; set; } = 5;
        public int StartupTimeoutMs { get; set; } = 10000;
        /// <summary>
        /// Hook tùy chọn cho Unit Test giả lập việc khởi chạy tiến trình Server mới mà không mở cửa sổ thật.
        /// Tham số: (BackendNode dự phòng, chuỗi CLI arguments) -> trả về true nếu đã khởi chạy thành công.
        /// </summary>
        public Func<BackendNode, string, bool> CustomProcessLauncher { get; set; }

        public static string ResolveServerExePath(string configuredPath)
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(configuredPath))
                {
                    string trimmed = configuredPath.Trim().Trim('"');
                    if (File.Exists(trimmed))
                        return Path.GetFullPath(trimmed);

                    string relativePath = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, trimmed));
                    if (File.Exists(relativePath))
                        return relativePath;
                }

                string baseDir = AppDomain.CurrentDomain.BaseDirectory;
                string[] candidates =
                {
                    Path.Combine(baseDir, "TicketBooking.Server.exe"),
                    Path.GetFullPath(Path.Combine(baseDir, "..", "..", "..", "TicketBooking.Server", "bin", "Debug", "TicketBooking.Server.exe")),
                    Path.GetFullPath(Path.Combine(baseDir, "..", "..", "..", "TicketBooking.Server", "bin", "Release", "TicketBooking.Server.exe")),
                    Path.GetFullPath(Path.Combine(baseDir, "..", "..", "TicketBooking.Server", "bin", "Debug", "TicketBooking.Server.exe")),
                    Path.GetFullPath(Path.Combine(baseDir, "..", "..", "TicketBooking.Server", "bin", "Release", "TicketBooking.Server.exe"))
                };

                return candidates.FirstOrDefault(File.Exists);
            }
            catch
            {
                return null;
            }
        }
    }

    public class TcpLoadBalancer
    {
        private readonly int _listenPort;
        private readonly List<BackendNode> _nodes;
        private readonly int _healthCheckIntervalMs;
        private readonly bool _useTlsPingProbe;
        private readonly TlsValidationMode _tlsValidationMode;
        private readonly List<string> _allowedNodeThumbprints;
        private readonly string _tlsTargetHost;
        private readonly AutoSpawnOptions _autoSpawn;
        private readonly object _selectLock = new object();
        private readonly object _consoleLock = new object();
        private readonly SemaphoreSlim _autoSpawnSemaphore = new SemaphoreSlim(1, 1);
        private int _roundRobinIndex = 0;
        private volatile bool _everHadOnlineNode;
        private int _autoSpawnedCount;
        private int _consecutiveSpawnFailures;
        private DateTime _lastAutoSpawnUtc = DateTime.MinValue;
        private TcpListener _listener;
        private CancellationTokenSource _cts;

        public int AutoSpawnedCount
        {
            get { return Volatile.Read(ref _autoSpawnedCount); }
        }

        public int ConsecutiveSpawnFailures
        {
            get { return Volatile.Read(ref _consecutiveSpawnFailures); }
        }

        public TcpLoadBalancer(
            int listenPort,
            List<BackendNode> backendNodes,
            int healthCheckIntervalMs = 5000,
            bool useTlsPingProbe = false,
            TlsValidationMode tlsValidationMode = TlsValidationMode.AnyCertificate,
            string allowedNodeThumbprintsCsv = null,
            string tlsTargetHost = "localhost",
            AutoSpawnOptions autoSpawnOptions = null)
        {
            _listenPort = listenPort;
            _nodes = backendNodes ?? new List<BackendNode>();
            _healthCheckIntervalMs = Math.Max(500, healthCheckIntervalMs);
            _useTlsPingProbe = useTlsPingProbe;
            _tlsValidationMode = tlsValidationMode;
            _allowedNodeThumbprints = TlsValidationHelper.ParseThumbprints(allowedNodeThumbprintsCsv);
            _tlsTargetHost = string.IsNullOrWhiteSpace(tlsTargetHost) ? null : tlsTargetHost.Trim();
            _autoSpawn = autoSpawnOptions;
        }

        public List<BackendNode> GetNodesSnapshot()
        {
            lock (_selectLock)
            {
                return new List<BackendNode>(_nodes);
            }
        }

        public void Start()
        {
            _cts = new CancellationTokenSource();
            _listener = new TcpListener(IPAddress.Any, _listenPort);
            _listener.Start();

            Log($"Load Balancer đã khởi động tại 0.0.0.0:{_listenPort} (lắng nghe mọi IPv4).");
            try
            {
                List<string> lanIps = new List<string>();
                foreach (System.Net.NetworkInformation.NetworkInterface ni in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != System.Net.NetworkInformation.OperationalStatus.Up ||
                        ni.NetworkInterfaceType == System.Net.NetworkInformation.NetworkInterfaceType.Loopback)
                        continue;
                    foreach (System.Net.NetworkInformation.UnicastIPAddressInformation addr in ni.GetIPProperties().UnicastAddresses)
                    {
                        if (addr.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(addr.Address))
                        {
                            string ipStr = addr.Address.ToString();
                            if (!ipStr.StartsWith("169.254.", StringComparison.Ordinal) && !lanIps.Contains(ipStr))
                                lanIps.Add(ipStr);
                        }
                    }
                }
                if (lanIps.Count > 0)
                {
                    Log("Địa chỉ IPv4 LAN cho Client máy khác kết nối: " + string.Join(" | ", lanIps.Select(x => x + ":" + _listenPort)), ConsoleColor.Green);
                }
            }
            catch { }
            List<BackendNode> initialNodes = GetNodesSnapshot();
            Log("Danh sách Backend Server: " + string.Join(", ", initialNodes.Select(n => n.ToString())));
            if (_autoSpawn != null && _autoSpawn.Enabled)
            {
                string resolvedExe = AutoSpawnOptions.ResolveServerExePath(_autoSpawn.ServerExePath);
                string limitText = _autoSpawn.MaxAutoSpawnedServers > 0
                    ? _autoSpawn.MaxAutoSpawnedServers.ToString()
                    : "Không giới hạn";
                Log($"Chế độ Self-Healing (Auto-Spawn): BẬT | Cổng dự phòng từ {_autoSpawn.BasePort} | Giới hạn: {limitText} | Exe: {(string.IsNullOrWhiteSpace(resolvedExe) ? "CHƯA TÌM THẤY" : resolvedExe)}",
                    string.IsNullOrWhiteSpace(resolvedExe) ? ConsoleColor.Yellow : ConsoleColor.Green);
            }

            Task.Run(() => HealthCheckLoopAsync(_cts.Token));
            Task.Run(() => AcceptLoopAsync(_cts.Token));
        }

        public void Stop()
        {
            if (_cts != null) _cts.Cancel();
            if (_listener != null) _listener.Stop();
            Log("Load Balancer đã dừng.");
        }

        private async Task AcceptLoopAsync(CancellationToken token)
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    TcpClient client = await _listener.AcceptTcpClientAsync();
                    _ = Task.Run(() => HandleClientProxyAsync(client, token));
                }
                catch when (token.IsCancellationRequested) { break; }
                catch (Exception ex) { Log($"Lỗi nhận kết nối: {ex.Message}"); }
            }
        }

        private BackendNode SelectAndReserveNextNode()
        {
            lock (_selectLock)
            {
                List<BackendNode> aliveNodes = _nodes.Where(n => n.IsAlive).ToList();
                if (aliveNodes.Count == 0) return null;

                // Chọn Server đang ít kết nối nhất (Least Connections), nếu bằng nhau thì xoay vòng Round-Robin
                int minConn = aliveNodes.Min(n => n.ActiveConnections);
                List<BackendNode> candidates = aliveNodes.Where(n => n.ActiveConnections == minConn).ToList();

                BackendNode chosen = candidates[_roundRobinIndex % candidates.Count];
                _roundRobinIndex = (_roundRobinIndex + 1) % int.MaxValue;
                // Tăng bộ đếm ngay trong khóa để chống Thundering Herd khi nhiều client kết nối đồng loạt
                chosen.IncrementConnections();
                return chosen;
            }
        }

        private async Task HandleClientProxyAsync(TcpClient client, CancellationToken token)
        {
            string clientEp = "Unknown";
            try { clientEp = client.Client.RemoteEndPoint?.ToString() ?? "Unknown"; } catch { }

            BackendNode selectedNode = null;
            TcpClient backendClient = null;
            bool connectionCounted = false;

            try
            {
                // Thử kết nối tới Server sống, nếu lỗi thì tự động Failover sang Server kế tiếp.
                // Nếu toàn bộ cụm Server đều sập -> kích hoạt Self-Healing tự sinh Server dự phòng ngay lập tức.
                int attempts = Math.Max(1, GetNodesSnapshot().Count);
                bool triedAutoSpawn = false;
                while (attempts > 0)
                {
                    selectedNode = SelectAndReserveNextNode();
                    if (selectedNode == null)
                    {
                        if (!triedAutoSpawn && _autoSpawn != null && _autoSpawn.Enabled)
                        {
                            triedAutoSpawn = true;
                            BackendNode spawnedNode = await TryAutoSpawnBackupServerAsync(
                                $"Client {clientEp} kết nối nhưng toàn bộ Backend Server đều OFFLINE",
                                token);
                            if (spawnedNode != null)
                            {
                                attempts = Math.Max(attempts, 1);
                                continue;
                            }
                        }

                        Log($"[FAIL] Client {clientEp} không thể kết nối: Không có Backend Server nào hoạt động.");
                        return;
                    }
                    connectionCounted = true;

                    try
                    {
                        backendClient = new TcpClient();
                        Task connectTask = backendClient.ConnectAsync(selectedNode.Host, selectedNode.Port);
                        if (await Task.WhenAny(connectTask, Task.Delay(2000, token)) != connectTask)
                        {
                            _ = connectTask.ContinueWith(t => { Exception ignored = t.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
                            throw new TimeoutException("Timeout kết nối Backend.");
                        }
                        await connectTask;
                        break;
                    }
                    catch
                    {
                        selectedNode.IsAlive = false;
                        selectedNode.DecrementConnections();
                        connectionCounted = false;
                        try { if (backendClient != null) backendClient.Close(); } catch { }
                        backendClient = null;
                        Log($"[FAILOVER] {selectedNode} không phản hồi -> Đánh dấu OFFLINE và thử Server khác.", ConsoleColor.Red);
                        PrintStatusDashboard();
                        attempts--;

                        // Nếu đây là nỗ lực cuối mà vẫn không còn node sống nào -> thử Self-Healing sinh Server mới
                        if (attempts == 0 && !triedAutoSpawn && _autoSpawn != null && _autoSpawn.Enabled && !HasAnyAliveNode())
                        {
                            triedAutoSpawn = true;
                            BackendNode spawnedNode = await TryAutoSpawnBackupServerAsync(
                                $"Toàn bộ cụm Server vừa sập khi Client {clientEp} failover",
                                token);
                            if (spawnedNode != null)
                            {
                                attempts = 1;
                            }
                        }
                    }
                }

                if (backendClient == null) return;

                Log($"[DISPATCH] Client {clientEp} ---> {selectedNode} | Đang tải: {selectedNode.ActiveConnections} | Tổng đã chia: {selectedNode.TotalHandledConnections}", ConsoleColor.Cyan);
                PrintStatusDashboard();

                NetworkStream clientStream = client.GetStream();
                NetworkStream backendStream = backendClient.GetStream();

                // Chuyển tiếp luồng byte 2 chiều (giữ nguyên toàn vẹn phiên mã hóa TLS 1.2)
                using (CancellationTokenSource proxyCts = CancellationTokenSource.CreateLinkedTokenSource(token))
                using (token.Register(() => { try { client.Close(); } catch { } try { backendClient.Close(); } catch { } }))
                {
                    Task c2s = PipeStreamAsync(clientStream, backendStream, proxyCts.Token);
                    Task s2c = PipeStreamAsync(backendStream, clientStream, proxyCts.Token);
                    await Task.WhenAny(c2s, s2c);
                    proxyCts.Cancel();
                }
            }
            catch (Exception ex)
            {
                Log($"[PROXY_ERR] {clientEp}: {ex.Message}");
            }
            finally
            {
                if (connectionCounted && selectedNode != null)
                {
                    selectedNode.DecrementConnections();
                    Log($"[CLOSED] Client {clientEp} ngắt khỏi {selectedNode} | Còn lại: {selectedNode.ActiveConnections} Client", ConsoleColor.DarkGray);
                    PrintStatusDashboard();
                }
                try { if (backendClient != null) backendClient.Close(); } catch { }
                try { client.Close(); } catch { }
            }
        }

        private async Task PipeStreamAsync(Stream source, Stream destination, CancellationToken token)
        {
            byte[] buffer = new byte[8192];
            try
            {
                int bytesRead;
                while ((bytesRead = await source.ReadAsync(buffer, 0, buffer.Length, token)) > 0)
                {
                    await destination.WriteAsync(buffer, 0, bytesRead, token);
                    await destination.FlushAsync(token);
                }
            }
            catch (OperationCanceledException) { }
            catch (IOException) { }
            catch (ObjectDisposedException) { }
            catch (Exception ex)
            {
                if (!token.IsCancellationRequested)
                {
                    Log($"[PIPE_WARN] Lỗi chuyển tiếp luồng: {ex.Message}");
                }
            }
        }

        private async Task HealthCheckLoopAsync(CancellationToken token)
        {
            bool firstRound = true;
            while (!token.IsCancellationRequested)
            {
                try
                {
                    List<BackendNode> snapshot = GetNodesSnapshot();
                    if (snapshot.Count > 0)
                    {
                        int changedCount = 0;
                        Task[] checks = snapshot.Select(async node =>
                        {
                            bool currentlyAlive = await CheckNodeAliveAsync(node);
                            if (currentlyAlive != node.IsAlive)
                            {
                                node.IsAlive = currentlyAlive;
                                Interlocked.Increment(ref changedCount);
                                Log($"[HEALTH] {node} chuyển trạng thái -> {(currentlyAlive ? "ONLINE" : "OFFLINE")}",
                                    currentlyAlive ? ConsoleColor.Green : ConsoleColor.Red);
                            }
                        }).ToArray();

                        await Task.WhenAll(checks);

                        bool anyAlive = snapshot.Any(n => n.IsAlive);
                        if (anyAlive)
                        {
                            _everHadOnlineNode = true;
                        }

                        if (firstRound || Volatile.Read(ref changedCount) > 0)
                        {
                            firstRound = false;
                            PrintStatusDashboard();
                        }

                        // Chỉ tự động sinh Server dự phòng khi cụm ĐÃ từng chạy và nay sập toàn bộ về 0 ONLINE
                        if (!anyAlive && _everHadOnlineNode && _autoSpawn != null && _autoSpawn.Enabled)
                        {
                            await TryAutoSpawnBackupServerAsync(
                                "HealthCheck phát hiện 0 Server hoạt động (toàn bộ cụm Server đã sập)",
                                token);
                        }
                    }
                }
                catch (Exception ex)
                {
                    Log($"[HEALTH_ERR] Lỗi vòng kiểm tra sức khỏe node: {ex.Message}", ConsoleColor.Yellow);
                }

                try { await Task.Delay(_healthCheckIntervalMs, token); }
                catch (TaskCanceledException) { break; }
            }
        }

        private bool HasAnyAliveNode()
        {
            lock (_selectLock)
            {
                return _nodes.Any(n => n.IsAlive);
            }
        }

        /// <summary>
        /// Cho phép quản trị viên bấm phím tắt [H] trên console LoadBalancer để kích hoạt sinh nóng thêm 1 Server dự phòng.
        /// </summary>
        public Task<BackendNode> TriggerManualBackupSpawnAsync()
        {
            CancellationToken token = _cts != null ? _cts.Token : CancellationToken.None;
            return TryAutoSpawnBackupServerAsync("Quản trị viên kích hoạt thủ công (Scale-Out)", token, forceManual: true);
        }

        /// <summary>
        /// Cơ chế Self-Healing tự động khởi chạy 1 Server dự phòng mới (Server-3, Server-4...) khi toàn cụm sập.
        /// Bảo vệ bằng SemaphoreSlim + Cooldown + MaxAutoSpawnedServers + Circuit Breaker để chống fork-bomb.
        /// </summary>
        public async Task<BackendNode> TryAutoSpawnBackupServerAsync(string reason, CancellationToken token, bool forceManual = false)
        {
            if (_autoSpawn == null || (!_autoSpawn.Enabled && !forceManual))
                return null;

            bool lockTaken = false;
            try
            {
                await _autoSpawnSemaphore.WaitAsync(token);
                lockTaken = true;

                // Kiểm tra lại bên trong khóa: nếu luồng khác vừa kịp bật Server hoặc có Server cũ sống lại thì dùng luôn
                if (!forceManual)
                {
                    BackendNode alreadyAlive = GetNodesSnapshot().FirstOrDefault(n => n.IsAlive);
                    if (alreadyAlive != null)
                        return alreadyAlive;

                    if (_autoSpawn.MaxAutoSpawnedServers > 0 && _autoSpawnedCount >= _autoSpawn.MaxAutoSpawnedServers)
                    {
                        Log($"[AUTO-HEAL] Đã đạt giới hạn tối đa {_autoSpawn.MaxAutoSpawnedServers} Server dự phòng trong phiên này. Bấm [H] nếu muốn kích hoạt tay hoặc tăng MaxAutoSpawnedServers trong App.config.", ConsoleColor.Yellow);
                        return null;
                    }

                    if (_autoSpawn.MaxConsecutiveFailures > 0 && _consecutiveSpawnFailures >= _autoSpawn.MaxConsecutiveFailures)
                    {
                        Log($"[AUTO-HEAL CIRCUIT BREAKER] Đã tạm ngắt tự động sinh Server sau {_consecutiveSpawnFailures} lần khởi chạy thất bại liên tiếp để tránh treo máy. Bấm [H] để thử lại thủ công.", ConsoleColor.Red);
                        return null;
                    }

                    if (_autoSpawn.CooldownSeconds > 0 && _lastAutoSpawnUtc != DateTime.MinValue)
                    {
                        double elapsedSec = (DateTime.UtcNow - _lastAutoSpawnUtc).TotalSeconds;
                        if (elapsedSec < _autoSpawn.CooldownSeconds)
                        {
                            int waitMs = Math.Min(5000, Math.Max(200, (int)Math.Ceiling((_autoSpawn.CooldownSeconds - elapsedSec) * 1000)));
                            try { await Task.Delay(waitMs, token); }
                            catch (OperationCanceledException) { return null; }

                            BackendNode recoveredDuringWait = GetNodesSnapshot().FirstOrDefault(n => n.IsAlive);
                            if (recoveredDuringWait != null)
                                return recoveredDuringWait;
                        }
                    }
                }

                string exePath = null;
                if (_autoSpawn.CustomProcessLauncher == null)
                {
                    exePath = AutoSpawnOptions.ResolveServerExePath(_autoSpawn.ServerExePath);
                    if (string.IsNullOrWhiteSpace(exePath))
                    {
                        Interlocked.Increment(ref _consecutiveSpawnFailures);
                        Log("[AUTO-HEAL ERR] Không tìm thấy file TicketBooking.Server.exe để tự khởi chạy. Hãy kiểm tra khóa ServerExePath trong App.config hoặc biên dịch dự án Server.", ConsoleColor.Red);
                        return null;
                    }
                }

                List<BackendNode> existingNodes = GetNodesSnapshot();
                string nextServerName = ComputeNextBackupServerName(existingNodes);
                int nextPort = FindNextAvailablePort(existingNodes, _autoSpawn.BasePort);
                if (nextPort <= 0)
                {
                    Interlocked.Increment(ref _consecutiveSpawnFailures);
                    Log("[AUTO-HEAL ERR] Không tìm được cổng TCP trống để khởi chạy Server dự phòng.", ConsoleColor.Red);
                    return null;
                }

                string connectHost = string.IsNullOrWhiteSpace(_autoSpawn.NodeConnectHost) ? "127.0.0.1" : _autoSpawn.NodeConnectHost.Trim();
                string bindIp = string.IsNullOrWhiteSpace(_autoSpawn.BindIp) ? "0.0.0.0" : _autoSpawn.BindIp.Trim();
                string peersCsv = string.Join(",", existingNodes.Select(n => n.Host + ":" + n.Port));
                string cliArgs = string.Format("--id \"{0}\" --ip \"{1}\" --port {2} --peers \"{3}\" --autostart",
                    nextServerName,
                    bindIp,
                    nextPort,
                    peersCsv);

                BackendNode candidate = new BackendNode(nextServerName, connectHost, nextPort);
                _lastAutoSpawnUtc = DateTime.UtcNow;

                Log($"[AUTO-HEAL] {reason} -> Đang tự động sinh {nextServerName} tại cổng {nextPort} (Bind {bindIp})...", ConsoleColor.Magenta);

                bool launched;
                if (_autoSpawn.CustomProcessLauncher != null)
                {
                    launched = _autoSpawn.CustomProcessLauncher(candidate, cliArgs);
                }
                else
                {
                    launched = LaunchServerProcess(exePath, cliArgs);
                }

                if (!launched)
                {
                    Interlocked.Increment(ref _consecutiveSpawnFailures);
                    Log($"[AUTO-HEAL ERR] Không thể khởi chạy tiến trình {nextServerName} ({connectHost}:{nextPort}).", ConsoleColor.Red);
                    return null;
                }

                // Đăng ký ngay node mới vào danh sách quản lý để theo dõi tập trung và tránh cấp trùng cổng
                lock (_selectLock)
                {
                    if (!_nodes.Any(n => n.Port == candidate.Port && string.Equals(n.Host, candidate.Host, StringComparison.OrdinalIgnoreCase)))
                    {
                        _nodes.Add(candidate);
                    }
                }

                // Chờ Server mới khởi động và phản hồi probe (tối đa StartupTimeoutMs, mặc định 10 giây)
                int timeoutMs = Math.Max(1500, _autoSpawn.StartupTimeoutMs);
                Stopwatch sw = Stopwatch.StartNew();
                bool ready = false;
                while (sw.ElapsedMilliseconds < timeoutMs && !token.IsCancellationRequested)
                {
                    if (await CheckNodeAliveAsync(candidate))
                    {
                        ready = true;
                        break;
                    }

                    try { await Task.Delay(350, token); }
                    catch (OperationCanceledException) { break; }
                }

                if (ready)
                {
                    candidate.IsAlive = true;
                    _everHadOnlineNode = true;
                    Interlocked.Increment(ref _autoSpawnedCount);
                    Interlocked.Exchange(ref _consecutiveSpawnFailures, 0);
                    Log($"[AUTO-HEAL OK] {candidate} đã ONLINE sau {sw.ElapsedMilliseconds}ms! Sẵn sàng tiếp nhận toàn bộ Client.", ConsoleColor.Green);
                    PrintStatusDashboard();
                    return candidate;
                }

                Interlocked.Increment(ref _consecutiveSpawnFailures);
                Log($"[AUTO-HEAL WARN] {candidate} chưa kịp phản hồi sau {timeoutMs}ms (đã đăng ký vào danh sách — nếu lên trễ HealthCheck sẽ tự bật ONLINE).", ConsoleColor.Yellow);
                PrintStatusDashboard();
                return null;
            }
            catch (OperationCanceledException)
            {
                return null;
            }
            catch (Exception ex)
            {
                Interlocked.Increment(ref _consecutiveSpawnFailures);
                Log($"[AUTO-HEAL ERR] Lỗi khi tự động sinh Server dự phòng: {ex.Message}", ConsoleColor.Red);
                return null;
            }
            finally
            {
                if (lockTaken)
                    _autoSpawnSemaphore.Release();
            }
        }

        internal static string ComputeNextBackupServerName(IEnumerable<BackendNode> existingNodes)
        {
            int maxNum = 2;
            if (existingNodes != null)
            {
                foreach (BackendNode node in existingNodes)
                {
                    if (node == null || string.IsNullOrWhiteSpace(node.Name)) continue;
                    string name = node.Name.Trim();
                    int dashIdx = name.LastIndexOf('-');
                    int parsed;
                    if (dashIdx >= 0 && dashIdx + 1 < name.Length && int.TryParse(name.Substring(dashIdx + 1), out parsed))
                    {
                        if (parsed > maxNum) maxNum = parsed;
                    }
                }
            }
            return "Server-" + (maxNum + 1);
        }

        internal static int FindNextAvailablePort(IEnumerable<BackendNode> existingNodes, int basePort)
        {
            HashSet<int> usedPorts = new HashSet<int>();
            if (existingNodes != null)
            {
                foreach (BackendNode n in existingNodes)
                {
                    if (n != null) usedPorts.Add(n.Port);
                }
            }

            int start = Math.Max(1024, Math.Min(60000, basePort));
            for (int port = start; port <= 64500; port++)
            {
                if (usedPorts.Contains(port))
                    continue;
                if (!IsTcpPortFree(port))
                    continue;

                // Kiểm tra luôn cổng QR HTTP mặc định (port + 1000) để Server mới không bị đụng cổng QR
                int qrPort = port + 1000;
                if (qrPort <= 65535 && !IsTcpPortFree(qrPort))
                    continue;

                return port;
            }
            return -1;
        }

        private static bool IsTcpPortFree(int port)
        {
            TcpListener probe = null;
            try
            {
                probe = new TcpListener(IPAddress.Loopback, port);
                probe.Start();
                return true;
            }
            catch
            {
                return false;
            }
            finally
            {
                try { if (probe != null) probe.Stop(); } catch { }
            }
        }

        private bool LaunchServerProcess(string exePath, string arguments)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo
                {
                    FileName = exePath,
                    Arguments = arguments,
                    WorkingDirectory = Path.GetDirectoryName(exePath) ?? AppDomain.CurrentDomain.BaseDirectory,
                    UseShellExecute = true,
                    WindowStyle = ProcessWindowStyle.Normal
                };
                Process proc = Process.Start(psi);
                return proc != null;
            }
            catch (Exception ex)
            {
                Log($"[AUTO-HEAL ERR] Process.Start thất bại ({exePath}): {ex.Message}", ConsoleColor.Red);
                return false;
            }
        }

        private async Task<bool> CheckNodeAliveAsync(BackendNode node)
        {
            Stopwatch sw = Stopwatch.StartNew();
            try
            {
                using (TcpClient probe = new TcpClient())
                {
                    Task connectTask = probe.ConnectAsync(node.Host, node.Port);
                    if (await Task.WhenAny(connectTask, Task.Delay(1500)) != connectTask)
                    {
                        _ = connectTask.ContinueWith(t => { Exception ignored = t.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
                        node.RecordProbeLatency(-1);
                        return false;
                    }
                    await connectTask;

                    if (!_useTlsPingProbe)
                    {
                        sw.Stop();
                        node.RecordProbeLatency(sw.ElapsedMilliseconds);
                        return true;
                    }

                    string targetHost = _tlsTargetHost ?? node.Host;
                    using (SslStream sslStream = new SslStream(
                        probe.GetStream(),
                        false,
                        (sender, cert, chain, errors) =>
                            TlsValidationHelper.ValidateServerCertificate(
                                cert,
                                errors,
                                _tlsValidationMode,
                                _allowedNodeThumbprints)))
                    {
                        Task authTask = sslStream.AuthenticateAsClientAsync(targetHost, null, SslProtocols.Tls12, false);
                        if (await Task.WhenAny(authTask, Task.Delay(2000)) != authTask)
                        {
                            _ = authTask.ContinueWith(t => { Exception ignored = t.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
                            node.RecordProbeLatency(-1);
                            return false;
                        }
                        await authTask;

                        using (StreamWriter writer = new StreamWriter(sslStream, new UTF8Encoding(false), 1024, leaveOpen: true) { AutoFlush = true })
                        using (StreamReader reader = new StreamReader(sslStream, new UTF8Encoding(false), false, 1024, leaveOpen: true))
                        {
                            string requestId = Guid.NewGuid().ToString("N");
                            string pingJson = "{\"MessageType\":\"PING\",\"RequestId\":\"" + requestId + "\",\"Data\":{\"Probe\":true}}";
                            await writer.WriteLineAsync(pingJson);

                            Task<string> readTask = reader.ReadLineAsync();
                            if (await Task.WhenAny(readTask, Task.Delay(1500)) != readTask)
                            {
                                _ = readTask.ContinueWith(t => { Exception ignored = t.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
                                node.RecordProbeLatency(-1);
                                return false;
                            }

                            string reply = await readTask;
                            bool ok = !string.IsNullOrWhiteSpace(reply)
                                && reply.IndexOf(requestId, StringComparison.OrdinalIgnoreCase) >= 0
                                && reply.IndexOf("PONG", StringComparison.OrdinalIgnoreCase) >= 0
                                && reply.IndexOf("SUCCESS", StringComparison.OrdinalIgnoreCase) >= 0;
                            sw.Stop();
                            node.RecordProbeLatency(ok ? sw.ElapsedMilliseconds : -1);
                            return ok;
                        }
                    }
                }
            }
            catch
            {
                node.RecordProbeLatency(-1);
                return false;
            }
        }

        public void PrintStatusDashboard()
        {
            List<BackendNode> snapshot = GetNodesSnapshot();
            lock (_consoleLock)
            {
                long totalDispatched = snapshot.Sum(n => n.TotalHandledConnections);
                int totalActive = snapshot.Sum(n => n.ActiveConnections);
                int onlineCount = snapshot.Count(n => n.IsAlive);

                WriteColoredLine("┌───────────────────┬──────────────────────┬─────────┬────────┬───────┬─────────┬────────┐", ConsoleColor.DarkCyan);
                WriteColoredLine(
                    string.Format("│ {0,-17} │ {1,-20} │ {2,-7} │ {3,6} │ {4,5} │ {5,7} │ {6,6} │",
                        "SERVER NODE", "ENDPOINT", "STATUS", "ACTIVE", "TOTAL", "SHARE %", "PING"),
                    ConsoleColor.Cyan);
                WriteColoredLine("├───────────────────┼──────────────────────┼─────────┼────────┼───────┼─────────┼────────┤", ConsoleColor.DarkCyan);

                foreach (BackendNode n in snapshot)
                {
                    double share = totalDispatched > 0
                        ? Math.Round(n.TotalHandledConnections * 100.0 / totalDispatched, 1)
                        : 0.0;
                    string statusText = n.IsAlive ? "ONLINE" : "OFFLINE";
                    string endpoint = n.Host + ":" + n.Port;
                    string pingText = n.IsAlive && n.LastProbeMs >= 0 ? (n.LastProbeMs + "ms") : "--";

                    string line = string.Format("│ {0,-17} │ {1,-20} │ {2,-7} │ {3,6} │ {4,5} │ {5,6:0.0}% │ {6,6} │",
                        Truncate(n.Name, 17),
                        Truncate(endpoint, 20),
                        statusText,
                        n.ActiveConnections,
                        n.TotalHandledConnections,
                        share,
                        pingText);

                    WriteColoredLine(line, n.IsAlive ? ConsoleColor.Green : ConsoleColor.Red);
                }

                WriteColoredLine("└───────────────────┴──────────────────────┴─────────┴────────┴───────┴─────────┴────────┘", ConsoleColor.DarkCyan);
                string autoHealTag = (_autoSpawn != null && _autoSpawn.Enabled)
                    ? $" | Auto-Heal: ON (Đã sinh: {AutoSpawnedCount})"
                    : string.Empty;
                WriteColoredLine(
                    $"  Thuật toán: Least Connections + Round-Robin | Online: {onlineCount}/{snapshot.Count} | Đang phục vụ: {totalActive} Client | Tổng phiên: {totalDispatched}{autoHealTag}",
                    ConsoleColor.Yellow);
            }
        }

        private static string Truncate(string value, int maxLen)
        {
            if (string.IsNullOrEmpty(value)) return string.Empty;
            return value.Length <= maxLen ? value : value.Substring(0, maxLen - 1) + "…";
        }

        private void Log(string message, ConsoleColor? color = null)
        {
            lock (_consoleLock)
            {
                WriteColoredLine($"[{DateTime.Now:HH:mm:ss}] [LB] {message}", color);
            }
        }

        private static void WriteColoredLine(string text, ConsoleColor? color)
        {
            if (!color.HasValue)
            {
                Console.WriteLine(text);
                return;
            }

            try
            {
                ConsoleColor prev = Console.ForegroundColor;
                Console.ForegroundColor = color.Value;
                Console.WriteLine(text);
                Console.ForegroundColor = prev;
            }
            catch
            {
                Console.WriteLine(text);
            }
        }
    }
}