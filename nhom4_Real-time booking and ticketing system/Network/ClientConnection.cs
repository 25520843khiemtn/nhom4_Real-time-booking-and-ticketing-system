using Newtonsoft.Json;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using TicketBooking.Shared;

namespace nhom4_Real_time_booking_and_ticketing_system.Network
{
    public class ClientConnection : IDisposable
    {
        private TcpClient _tcpClient;
        private SslStream _sslStream;

        private StreamReader _reader;
        private StreamWriter _writer;

        private CancellationTokenSource _cts;
        private Task _readTask;
        private Task _keepAliveTask;

        private int _disposed;
        private int _connectionClosedFired;
        private long _lastActivityTicks;

        // Ngăn nhiều yêu cầu ghi dữ liệu cùng lúc vào một StreamWriter.
        private readonly SemaphoreSlim _writeLock =
            new SemaphoreSlim(1, 1);

        // Lưu các yêu cầu đang chờ Server phản hồi.
        // Key là RequestId.
        private readonly ConcurrentDictionary<
            string,
            TaskCompletionSource<ProtocolMessage>
        > _pendingRequests =
            new ConcurrentDictionary<
                string,
                TaskCompletionSource<ProtocolMessage>
            >();

        private bool IsDisposed
        {
            get { return Volatile.Read(ref _disposed) != 0; }
        }

        public bool IsConnected
        {
            get
            {
                return !IsDisposed
                    && _tcpClient != null
                    && _tcpClient.Connected
                    && _sslStream != null
                    && _sslStream.IsAuthenticated;
            }
        }

        public string ServerId { get; private set; }

        // Nhận thông báo từ Server về trạng thái ghế.
        public event Action<ProtocolMessage>
            MessageReceived;

        // Thông báo khi kết nối bị đóng hoặc gặp lỗi.
        public event Action<Exception>
            ConnectionClosed;

        // Thông báo khi nhận được ServerId.
        public event Action<string>
            ServerIdChanged;

        // Kết nối đến Load Balancer/Server và thiết lập TLS 1.2 (tương thích chữ ký cũ).
        public Task ConnectAsync(
            string host,
            int port,
            string expectedThumbprint)
        {
            return ConnectAsync(
                host,
                port,
                expectedThumbprint,
                TlsValidationMode.ChainOrThumbprint,
                "localhost",
                5000,
                0);
        }

        // Kết nối đến Load Balancer/Server với cấu hình TLS, timeout và keepalive đầy đủ.
        public async Task ConnectAsync(
            string host,
            int port,
            string allowedThumbprintsCsv,
            TlsValidationMode validationMode,
            string tlsTargetHost = null,
            int connectTimeoutMs = 5000,
            int keepAliveIntervalSeconds = 0)
        {
            if (IsDisposed)
                throw new ObjectDisposedException(nameof(ClientConnection));

            if (IsConnected)
                throw new InvalidOperationException(
                    "Client đã kết nối."
                );

            if (string.IsNullOrWhiteSpace(host))
                throw new ArgumentException("IP không hợp lệ.");

            if (port <= 0 || port > 65535)
                throw new ArgumentException("Port không hợp lệ.");

            List<string> allowedThumbprints =
                TlsValidationHelper.ParseThumbprints(allowedThumbprintsCsv);

            if (validationMode == TlsValidationMode.Thumbprint && allowedThumbprints.Count == 0)
                throw new ArgumentException(
                    "Chưa có Thumbprint của chứng chỉ Server."
                );

            int effectiveTimeoutMs = connectTimeoutMs > 0 ? connectTimeoutMs : 5000;
            string effectiveTargetHost = string.IsNullOrWhiteSpace(tlsTargetHost)
                ? host.Trim()
                : tlsTargetHost.Trim();

            try
            {
                // 1. Tạo TCP Client và kết nối có giới hạn timeout.
                _tcpClient = new TcpClient();

                await RunWithTimeoutAsync(
                    _tcpClient.ConnectAsync(host.Trim(), port),
                    effectiveTimeoutMs,
                    "Hết thời gian kết nối TCP tới " + host + ":" + port + ".");

                // 2. Thiết lập SslStream dùng bộ kiểm tra TLS thống nhất.
                _sslStream = new SslStream(
                    _tcpClient.GetStream(),
                    false,
                    (sender, certificate, chain, errors) =>
                        TlsValidationHelper.ValidateServerCertificate(
                            certificate,
                            errors,
                            validationMode,
                            allowedThumbprints)
                );

                // 3. TLS Handshake có timeout.
                await RunWithTimeoutAsync(
                    _sslStream.AuthenticateAsClientAsync(
                        effectiveTargetHost,
                        null,
                        SslProtocols.Tls12,
                        false),
                    effectiveTimeoutMs,
                    "Hết thời gian bắt tay TLS 1.2 với Server.");

                // 4. Tạo Reader và Writer.
                _reader = new StreamReader(
                    _sslStream,
                    new UTF8Encoding(false),
                    false,
                    1024,
                    true
                );

                _writer = new StreamWriter(
                    _sslStream,
                    new UTF8Encoding(false),
                    1024,
                    true
                )
                {
                    AutoFlush = true
                };

                Interlocked.Exchange(ref _connectionClosedFired, 0);
                TouchActivity();

                // 5. Bắt đầu luồng đọc dữ liệu và luồng keepalive nếu được bật.
                _cts = new CancellationTokenSource();

                _readTask = ReadLoopAsync(_cts.Token);
                if (keepAliveIntervalSeconds > 0)
                {
                    _keepAliveTask = KeepAliveLoopAsync(keepAliveIntervalSeconds, _cts.Token);
                }
            }
            catch
            {
                // Nếu TCP hoặc TLS thất bại, giải phóng tài nguyên.
                Dispose();

                throw;
            }
        }

        private static async Task RunWithTimeoutAsync(Task task, int timeoutMs, string timeoutMessage)
        {
            using (CancellationTokenSource timeoutCts = new CancellationTokenSource())
            {
                Task delayTask = Task.Delay(timeoutMs, timeoutCts.Token);
                if (await Task.WhenAny(task, delayTask) != task)
                {
                    _ = task.ContinueWith(
                        t => { Exception ignored = t.Exception; },
                        TaskContinuationOptions.OnlyOnFaulted);
                    throw new TimeoutException(timeoutMessage);
                }
                timeoutCts.Cancel();
            }

            await task;
        }

        private void TouchActivity()
        {
            Interlocked.Exchange(ref _lastActivityTicks, DateTime.UtcNow.Ticks);
        }

        private void RaiseConnectionClosed(Exception error)
        {
            if (Interlocked.Exchange(ref _connectionClosedFired, 1) == 0)
            {
                ConnectionClosed?.Invoke(error);
            }
        }

        private async Task KeepAliveLoopAsync(int intervalSeconds, CancellationToken token)
        {
            int pollDelayMs = Math.Min(5000, Math.Max(1000, (intervalSeconds * 1000) / 3));

            while (!token.IsCancellationRequested && !IsDisposed)
            {
                try
                {
                    await Task.Delay(pollDelayMs, token);
                }
                catch (OperationCanceledException)
                {
                    break;
                }

                if (token.IsCancellationRequested || IsDisposed || !IsConnected)
                    break;

                DateTime lastActivity = new DateTime(Interlocked.Read(ref _lastActivityTicks), DateTimeKind.Utc);
                if ((DateTime.UtcNow - lastActivity).TotalSeconds < intervalSeconds)
                    continue;

                try
                {
                    // Gửi PING giữ kết nối (không đặt Probe=true để Server giữ nguyên ActiveCount).
                    await SendRequestAsync(new ProtocolMessage { MessageType = MessageTypes.PING }, 5);
                }
                catch (Exception ex)
                {
                    if (!token.IsCancellationRequested && !IsDisposed)
                    {
                        foreach (var item in _pendingRequests)
                        {
                            item.Value.TrySetException(ex);
                        }

                        try { if (_sslStream != null) _sslStream.Dispose(); } catch { }
                        try { if (_tcpClient != null) _tcpClient.Close(); } catch { }
                        RaiseConnectionClosed(ex);
                    }
                    break;
                }
            }
        }

        // Gửi một yêu cầu và chờ phản hồi tương ứng.
        public async Task<ProtocolMessage> SendRequestAsync(
            ProtocolMessage request,
            int timeoutSeconds = 15)
        {
            if (IsDisposed)
                throw new ObjectDisposedException(nameof(ClientConnection));

            if (!IsConnected)
                throw new InvalidOperationException(
                    "Client chưa kết nối Server."
                );

            if (request == null)
                throw new ArgumentNullException("request");

            if (string.IsNullOrWhiteSpace(request.RequestId))
                request.RequestId = Guid.NewGuid().ToString();

            var completion =
                new TaskCompletionSource<ProtocolMessage>(
                    TaskCreationOptions.RunContinuationsAsynchronously
                );

            if (!_pendingRequests.TryAdd(
                request.RequestId,
                completion))
            {
                throw new InvalidOperationException(
                    "RequestId đã tồn tại."
                );
            }

            try
            {
                if (IsDisposed)
                    throw new IOException("Client đã đóng kết nối.");

                string json = JsonConvert.SerializeObject(request);

                // Chỉ cho phép một thao tác ghi tại một thời điểm.
                bool lockAcquired = false;
                try
                {
                    await _writeLock.WaitAsync();
                    lockAcquired = true;

                    StreamWriter writer = _writer;
                    if (IsDisposed || writer == null || !IsConnected)
                        throw new IOException("Client đã đóng kết nối.");

                    await writer.WriteLineAsync(json);
                    TouchActivity();
                }
                catch (ObjectDisposedException ex)
                {
                    throw new IOException("Client đã đóng kết nối.", ex);
                }
                finally
                {
                    if (lockAcquired)
                    {
                        try
                        {
                            _writeLock.Release();
                        }
                        catch (ObjectDisposedException)
                        {
                        }
                    }
                }

                // Chờ Server phản hồi hoặc hết thời gian.
                using (CancellationTokenSource delayCts = new CancellationTokenSource())
                {
                    Task delayTask = Task.Delay(TimeSpan.FromSeconds(timeoutSeconds), delayCts.Token);
                    Task completedTask = await Task.WhenAny(
                        completion.Task,
                        delayTask
                    );

                    if (completedTask != completion.Task)
                    {
                        throw new TimeoutException(
                            "Server không phản hồi trong thời gian quy định."
                        );
                    }

                    delayCts.Cancel();
                }

                return await completion.Task;
            }
            finally
            {
                TaskCompletionSource<ProtocolMessage> removed;

                _pendingRequests.TryRemove(
                    request.RequestId,
                    out removed
                );
            }
        }

        // Chỉ có một luồng duy nhất đọc dữ liệu từ Server.
        private async Task ReadLoopAsync(
            CancellationToken cancellationToken)
        {
            Exception connectionError = null;

            try
            {
                while (!cancellationToken.IsCancellationRequested)
                {
                    string line = await _reader.ReadLineAsync();
                    if (line == null)
                        break;

                    TouchActivity();

                    if (string.IsNullOrWhiteSpace(line))
                        continue;

                    ProtocolMessage message;

                    try
                    {
                        message =
                            JsonConvert.DeserializeObject<ProtocolMessage>(
                                line
                            );
                    }
                    catch (JsonException)
                    {
                        continue;
                    }

                    if (message == null)
                        continue;

                    // Cập nhật ServerId nếu Server có gửi (cô lập lỗi subscriber để không đánh sập ReadLoop).
                    if (!string.IsNullOrWhiteSpace(message.ServerId))
                    {
                        ServerId = message.ServerId;
                        try { ServerIdChanged?.Invoke(ServerId); } catch { }
                    }

                    // Tìm yêu cầu đang chờ theo RequestId.
                    TaskCompletionSource<ProtocolMessage> completion;

                    if (!string.IsNullOrWhiteSpace(message.RequestId)
                        && _pendingRequests.TryGetValue(
                            message.RequestId,
                            out completion))
                    {
                        completion.TrySetResult(message);
                    }
                    else
                    {
                        // Thông điệp không phải phản hồi đang chờ (cô lập lỗi UI subscriber).
                        try { MessageReceived?.Invoke(message); } catch { }
                    }
                }
            }
            catch (Exception ex)
            {
                if (!cancellationToken.IsCancellationRequested)
                    connectionError = ex;
            }
            finally
            {
                if (!cancellationToken.IsCancellationRequested)
                {
                    var error = connectionError
                        ?? new IOException("Server đã đóng kết nối.");

                    foreach (var item in _pendingRequests)
                    {
                        item.Value.TrySetException(error);
                    }

                    RaiseConnectionClosed(error);
                }
            }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
                return;

            try
            {
                if (_cts != null)
                    _cts.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }

            try
            {
                if (_reader != null)
                    _reader.Dispose();
            }
            catch { }

            try
            {
                if (_writer != null)
                    _writer.Dispose();
            }
            catch { }

            try
            {
                if (_sslStream != null)
                    _sslStream.Dispose();
            }
            catch { }

            try
            {
                if (_tcpClient != null)
                    _tcpClient.Close();
            }
            catch { }

            foreach (var item in _pendingRequests)
            {
                item.Value.TrySetException(
                    new IOException("Client đã đóng kết nối.")
                );
            }

            try
            {
                if (_cts != null)
                    _cts.Dispose();
            }
            catch (ObjectDisposedException)
            {
            }

            try
            {
                _writeLock.Dispose();
            }
            catch (ObjectDisposedException)
            {
            }

            _tcpClient = null;
            _sslStream = null;
            _reader = null;
            _writer = null;
        }
    }
}