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
    public class TcpLoadBalancer
    {
        private readonly int _listenPort;
        private readonly List<BackendNode> _nodes;
        private readonly int _healthCheckIntervalMs;
        private readonly bool _useTlsPingProbe;
        private readonly TlsValidationMode _tlsValidationMode;
        private readonly List<string> _allowedNodeThumbprints;
        private readonly string _tlsTargetHost;
        private readonly object _selectLock = new object();
        private readonly object _consoleLock = new object();
        private int _roundRobinIndex = 0;
        private TcpListener _listener;
        private CancellationTokenSource _cts;

        public TcpLoadBalancer(
            int listenPort,
            List<BackendNode> backendNodes,
            int healthCheckIntervalMs = 5000,
            bool useTlsPingProbe = false,
            TlsValidationMode tlsValidationMode = TlsValidationMode.AnyCertificate,
            string allowedNodeThumbprintsCsv = null,
            string tlsTargetHost = "localhost")
        {
            _listenPort = listenPort;
            _nodes = backendNodes ?? new List<BackendNode>();
            _healthCheckIntervalMs = Math.Max(500, healthCheckIntervalMs);
            _useTlsPingProbe = useTlsPingProbe;
            _tlsValidationMode = tlsValidationMode;
            _allowedNodeThumbprints = TlsValidationHelper.ParseThumbprints(allowedNodeThumbprintsCsv);
            _tlsTargetHost = string.IsNullOrWhiteSpace(tlsTargetHost) ? null : tlsTargetHost.Trim();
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
            Log("Danh sách Backend Server: " + string.Join(", ", _nodes.Select(n => n.ToString())));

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
                // Thử kết nối tới Server sống, nếu lỗi thì tự động Failover sang Server kế tiếp
                int attempts = _nodes.Count;
                while (attempts > 0)
                {
                    selectedNode = SelectAndReserveNextNode();
                    if (selectedNode == null)
                    {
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
                    if (_nodes.Count > 0)
                    {
                        int changedCount = 0;
                        Task[] checks = _nodes.Select(async node =>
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
                        if (firstRound || Volatile.Read(ref changedCount) > 0)
                        {
                            firstRound = false;
                            PrintStatusDashboard();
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
            lock (_consoleLock)
            {
                long totalDispatched = _nodes.Sum(n => n.TotalHandledConnections);
                int totalActive = _nodes.Sum(n => n.ActiveConnections);
                int onlineCount = _nodes.Count(n => n.IsAlive);

                WriteColoredLine("┌───────────────────┬──────────────────────┬─────────┬────────┬───────┬─────────┬────────┐", ConsoleColor.DarkCyan);
                WriteColoredLine(
                    string.Format("│ {0,-17} │ {1,-20} │ {2,-7} │ {3,6} │ {4,5} │ {5,7} │ {6,6} │",
                        "SERVER NODE", "ENDPOINT", "STATUS", "ACTIVE", "TOTAL", "SHARE %", "PING"),
                    ConsoleColor.Cyan);
                WriteColoredLine("├───────────────────┼──────────────────────┼─────────┼────────┼───────┼─────────┼────────┤", ConsoleColor.DarkCyan);

                foreach (BackendNode n in _nodes)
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
                WriteColoredLine(
                    $"  Thuật toán: Least Connections + Round-Robin | Online: {onlineCount}/{_nodes.Count} | Đang phục vụ: {totalActive} Client | Tổng phiên: {totalDispatched}",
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