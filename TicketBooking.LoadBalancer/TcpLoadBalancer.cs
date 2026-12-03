using System;
using System.Collections.Generic;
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

            Log($"Load Balancer đã khởi động tại cổng {_listenPort}.");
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

        private BackendNode SelectNextNode()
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
                return chosen;
            }
        }

        private async Task HandleClientProxyAsync(TcpClient client, CancellationToken token)
        {
            string clientEp = client.Client.RemoteEndPoint?.ToString() ?? "Unknown";
            BackendNode selectedNode = null;
            TcpClient backendClient = null;

            try
            {
                // Thử kết nối tới Server sống, nếu lỗi thì tự động Failover sang Server kế tiếp
                int attempts = _nodes.Count;
                while (attempts > 0)
                {
                    selectedNode = SelectNextNode();
                    if (selectedNode == null)
                    {
                        Log($"[FAIL] Client {clientEp} không thể kết nối: Không có Backend Server nào hoạt động.");
                        return;
                    }

                    try
                    {
                        backendClient = new TcpClient();
                        Task connectTask = backendClient.ConnectAsync(selectedNode.Host, selectedNode.Port);
                        if (await Task.WhenAny(connectTask, Task.Delay(2000, token)) != connectTask)
                        {
                            throw new TimeoutException("Timeout kết nối Backend.");
                        }
                        await connectTask;
                        break;
                    }
                    catch
                    {
                        selectedNode.IsAlive = false;
                        if (backendClient != null) { backendClient.Close(); backendClient = null; }
                        Log($"[FAILOVER] {selectedNode} không phản hồi -> Đánh dấu OFFLINE và thử Server khác.");
                        attempts--;
                    }
                }

                if (backendClient == null) return;

                selectedNode.IncrementConnections();
                Log($"[DISPATCH] Client {clientEp} ---> {selectedNode} | Đang tải: {selectedNode.ActiveConnections} Client");

                NetworkStream clientStream = client.GetStream();
                NetworkStream backendStream = backendClient.GetStream();

                // Chuyển tiếp luồng byte 2 chiều (giữ nguyên toàn vẹn phiên mã hóa TLS 1.2)
                using (CancellationTokenSource proxyCts = CancellationTokenSource.CreateLinkedTokenSource(token))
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
                if (selectedNode != null && backendClient != null)
                {
                    selectedNode.DecrementConnections();
                    Log($"[CLOSED] Client {clientEp} ngắt khỏi {selectedNode} | Còn lại: {selectedNode.ActiveConnections} Client");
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
            while (!token.IsCancellationRequested)
            {
                if (_nodes.Count > 0)
                {
                    Task[] checks = _nodes.Select(async node =>
                    {
                        bool currentlyAlive = await CheckNodeAliveAsync(node);
                        if (currentlyAlive != node.IsAlive)
                        {
                            node.IsAlive = currentlyAlive;
                            Log($"[HEALTH] {node} chuyển trạng thái -> {(currentlyAlive ? "ONLINE" : "OFFLINE")}");
                        }
                    }).ToArray();

                    await Task.WhenAll(checks);
                }

                try { await Task.Delay(_healthCheckIntervalMs, token); }
                catch (TaskCanceledException) { break; }
            }
        }

        private async Task<bool> CheckNodeAliveAsync(BackendNode node)
        {
            try
            {
                using (TcpClient probe = new TcpClient())
                {
                    Task connectTask = probe.ConnectAsync(node.Host, node.Port);
                    if (await Task.WhenAny(connectTask, Task.Delay(1500)) != connectTask)
                    {
                        _ = connectTask.ContinueWith(t => { Exception ignored = t.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
                        return false;
                    }
                    await connectTask;

                    if (!_useTlsPingProbe)
                        return true;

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
                            return false;
                        }
                        await authTask;

                        using (StreamWriter writer = new StreamWriter(sslStream, new UTF8Encoding(false), 1024, leaveOpen: true) { AutoFlush = true })
                        using (StreamReader reader = new StreamReader(sslStream, new UTF8Encoding(false), false, 1024, leaveOpen: true))
                        {
                            string pingJson = "{\"MessageType\":\"PING\",\"RequestId\":\"" + Guid.NewGuid().ToString("N") + "\",\"Data\":{\"Probe\":true}}";
                            await writer.WriteLineAsync(pingJson);

                            Task<string> readTask = reader.ReadLineAsync();
                            if (await Task.WhenAny(readTask, Task.Delay(1500)) != readTask)
                                return false;

                            string reply = await readTask;
                            return !string.IsNullOrWhiteSpace(reply)
                                && reply.IndexOf("PONG", StringComparison.OrdinalIgnoreCase) >= 0
                                && reply.IndexOf("SUCCESS", StringComparison.OrdinalIgnoreCase) >= 0;
                        }
                    }
                }
            }
            catch
            {
                return false;
            }
        }

        private void Log(string message)
        {
            Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] [LB] {message}");
        }
    }
}