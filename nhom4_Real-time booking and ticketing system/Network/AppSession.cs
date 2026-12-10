using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;


using TicketBooking.Shared;

namespace nhom4_Real_time_booking_and_ticketing_system.Network
{
    public static class AppSession
    {
        public static ClientConnection Connection { get; set; }
        public static string UserId { get; set; }
        public static string Username { get; set; }
        public static string ServerId { get; set; }

        // Thông tin dùng để tự đăng nhập lại khi mất kết nối
        public static string Host { get; private set; }
        public static int Port { get; private set; }
        private static string _username;
        private static string _encodedPassword;

        // Mỗi lần Clear() tăng lên 1, để dừng vòng lặp kết nối lại cũ
        private static int _generation;
        private static int _reconnecting;

        // Các sự kiện này được phát từ LUỒNG NỀN: nơi nhận phải dùng BeginInvoke
        public static event Action Reconnected;
        public static event Action ReconnectFailed;

        public static async Task<ClientConnection> EnsureConnectedAsync(string host, int port)
        {
            if (Connection != null && Connection.IsConnected && Host == host && Port == port)
                return Connection;

            Clear();

            ClientConnection c = new ClientConnection();
            await c.ConnectAsync(
                host,
                port,
                AppConfig.AllowedThumbprintsCsv,
                AppConfig.TlsValidationMode,
                AppConfig.TlsTargetHost,
                AppConfig.ConnectTimeoutMs,
                AppConfig.KeepAliveIntervalSeconds);

            c.ConnectionClosed += OnConnectionClosed;
            Connection = c;
            Host = host;
            Port = port;
            return c;
        }

        // Gọi sau khi đăng nhập thành công để có thể tự đăng nhập lại
        public static void RememberLogin(string username, string encodedPassword)
        {
            _username = username;
            _encodedPassword = encodedPassword;
        }

        public static void Clear()
        {
            _generation++;
            _username = null;
            _encodedPassword = null;

            if (Connection != null)
            {
                Connection.ConnectionClosed -= OnConnectionClosed;
                Connection.Dispose();
                Connection = null;
            }

            UserId = null;
            Username = null;
            ServerId = null;
        }

        private static async void OnConnectionClosed(Exception ex)
        {
            if (_username == null) return;   // chưa đăng nhập hoặc đã đăng xuất
            if (Interlocked.CompareExchange(ref _reconnecting, 1, 0) != 0) return;

            try
            {
                int gen = _generation;
                string user = _username;
                string pass = _encodedPassword;
                string host = Host;
                int port = Port;

                // Giữ nguyên Current, chỉ đổi thành "mất kết nối"
                ServerSession.Set(ServerSession.Current, false);

                for (int attempt = 1; attempt <= 15; attempt++)
                {
                    await Task.Delay(2000);
                    if (gen != _generation) return;   // người dùng đã đăng xuất

                    ClientConnection c = null;
                    try
                    {
                        c = new ClientConnection();
                        await c.ConnectAsync(
                            host,
                            port,
                            AppConfig.AllowedThumbprintsCsv,
                            AppConfig.TlsValidationMode,
                            AppConfig.TlsTargetHost,
                            AppConfig.ConnectTimeoutMs,
                            AppConfig.KeepAliveIntervalSeconds);

                        ProtocolMessage login = await c.SendRequestAsync(new ProtocolMessage
                        {
                            MessageType = MessageTypes.LOGIN,
                            Data = JObject.FromObject(new LoginPayload { Username = user, Password = pass })
                        });

                        if (login.Status != ResponseStatus.SUCCESS)
                        {
                            c.Dispose();
                            break;   // tài khoản không hợp lệ nữa thì dừng
                        }

                        if (gen != _generation) { c.Dispose(); return; }

                        c.ConnectionClosed += OnConnectionClosed;
                        ClientConnection old = Connection;
                        Connection = c;
                        if (old != null)
                        {
                            old.ConnectionClosed -= OnConnectionClosed;
                            old.Dispose();
                        }

                        UserId = login.UserId;
                        Username = login.Data?["Username"]?.ToString() ?? user;
                        ServerId = login.ServerId;

                        ServerSession.Set(new ServerNode
                        {
                            Name = string.IsNullOrEmpty(login.ServerId) ? "Load Balancer" : login.ServerId,
                            Host = host,
                            Port = port
                        }, true);

                        // Tách lời gọi Reconnected ra khỏi khối catch Dispose để lỗi UI subscriber không hủy kết nối mới
                        SafeInvokeEvent(Reconnected);
                        return;
                    }
                    catch
                    {
                        if (c != null && !ReferenceEquals(c, Connection))
                            c.Dispose();   // chỉ dispose nếu chưa được gán thành Connection chính thức
                    }
                }

                if (gen == _generation)
                {
                    ServerSession.Set(null, false);
                    SafeInvokeEvent(ReconnectFailed);
                }
            }
            finally
            {
                Interlocked.Exchange(ref _reconnecting, 0);
            }
        }

        private static void SafeInvokeEvent(Action handler)
        {
            if (handler == null) return;
            foreach (Delegate d in handler.GetInvocationList())
            {
                try { ((Action)d)(); } catch { }
            }
        }
    }
}