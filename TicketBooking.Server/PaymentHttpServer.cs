using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using TicketBooking.Shared;

namespace TicketBooking.Server
{
    /// <summary>
    /// Mini HTTP/1.1 Server viết thuần bằng TcpListener (không cần quyền Administrator trên Windows)
    /// để điện thoại quét mã QR mở form xác nhận hoặc hủy thanh toán.
    /// </summary>
    public class PaymentHttpServer
    {
        private readonly PaymentQrManager _qrManager;
        private readonly Action<string> _log;
        private TcpListener _listener;
        private CancellationTokenSource _cts;

        public int BoundPort { get; private set; }
        public string PublicBaseUrl { get; private set; }

        public PaymentHttpServer(PaymentQrManager qrManager, Action<string> logCallback)
        {
            _qrManager = qrManager;
            _log = logCallback;
        }

        public void Start(int requestedPort, string configuredPublicBaseUrl = null)
        {
            _cts = new CancellationTokenSource();

            try
            {
                _listener = new TcpListener(IPAddress.Any, Math.Max(0, requestedPort));
                _listener.Start();
            }
            catch (SocketException) when (requestedPort > 0)
            {
                // Nếu cổng chỉ định đang bận, tự động chọn cổng trống để không làm gián đoạn Server chính.
                _listener = new TcpListener(IPAddress.Any, 0);
                _listener.Start();
            }

            BoundPort = ((IPEndPoint)_listener.LocalEndpoint).Port;
            PublicBaseUrl = ResolvePublicBaseUrl(BoundPort, configuredPublicBaseUrl);

            _log?.Invoke($"[PAYMENT_HTTP] Cổng xác nhận QR sẵn sàng tại: {PublicBaseUrl}/pay/<token>");
            Task.Run(() => AcceptLoopAsync(_cts.Token));
        }

        public void Stop()
        {
            try { if (_cts != null) _cts.Cancel(); } catch { }
            try { if (_listener != null) _listener.Stop(); } catch { }
        }

        public static string ResolvePublicBaseUrl(int port, string configuredPublicBaseUrl)
        {
            if (!string.IsNullOrWhiteSpace(configuredPublicBaseUrl))
                return configuredPublicBaseUrl.Trim().TrimEnd('/');

            string lanIp = DetectBestLanIPv4();
            return $"http://{lanIp}:{port}";
        }

        private static string DetectBestLanIPv4()
        {
            try
            {
                string fallback = null;
                foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up)
                        continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                        ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel)
                        continue;

                    string desc = ((ni.Name ?? "") + " " + (ni.Description ?? "")).ToLowerInvariant();
                    bool isVirtual = desc.Contains("vethernet") || desc.Contains("wsl") ||
                                     desc.Contains("hyper-v") || desc.Contains("virtual") ||
                                     desc.Contains("vmware") || desc.Contains("docker") ||
                                     desc.Contains("virtualbox");

                    foreach (UnicastIPAddressInformation addr in ni.GetIPProperties().UnicastAddresses)
                    {
                        if (addr.Address.AddressFamily != AddressFamily.InterNetwork)
                            continue;
                        if (IPAddress.IsLoopback(addr.Address))
                            continue;

                        string ip = addr.Address.ToString();
                        if (ip.StartsWith("169.254.", StringComparison.Ordinal))
                            continue;

                        if (!isVirtual && (ip.StartsWith("192.168.", StringComparison.Ordinal) ||
                                           ip.StartsWith("10.", StringComparison.Ordinal) ||
                                           Is172Private(ip)))
                        {
                            return ip;
                        }

                        if (!isVirtual && fallback == null)
                            fallback = ip;
                    }
                }

                if (!string.IsNullOrWhiteSpace(fallback))
                    return fallback;
            }
            catch
            {
            }

            return "127.0.0.1";
        }

        private static bool Is172Private(string ip)
        {
            string[] parts = ip.Split('.');
            int second;
            return parts.Length == 4 && parts[0] == "172" && int.TryParse(parts[1], out second) && second >= 16 && second <= 31;
        }

        private async Task AcceptLoopAsync(CancellationToken token)
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    TcpClient client = await _listener.AcceptTcpClientAsync();
                    _ = Task.Run(() => HandleHttpClientAsync(client));
                }
                catch when (token.IsCancellationRequested) { break; }
                catch (ObjectDisposedException) { break; }
                catch (Exception ex)
                {
                    _log?.Invoke($"[PAYMENT_HTTP] Lỗi chấp nhận kết nối HTTP: {ex.Message}");
                }
            }
        }

        private async Task HandleHttpClientAsync(TcpClient client)
        {
            using (client)
            {
                try
                {
                    client.ReceiveTimeout = 5000;
                    client.SendTimeout = 5000;

                    NetworkStream stream = client.GetStream();
                    using (StreamReader reader = new StreamReader(stream, Encoding.ASCII, false, 1024, leaveOpen: true))
                    {
                        string requestLine = await reader.ReadLineAsync();
                        if (string.IsNullOrWhiteSpace(requestLine))
                            return;

                        // Đọc bỏ phần headers
                        string headerLine;
                        int headerCount = 0;
                        while (!string.IsNullOrEmpty(headerLine = await reader.ReadLineAsync()) && headerCount < 64)
                        {
                            headerCount++;
                        }

                        string[] parts = requestLine.Split(' ');
                        if (parts.Length < 2)
                        {
                            await WriteHtmlResponseAsync(stream, 400, "Bad Request", BuildResultPage("Yêu cầu không hợp lệ", "Đường dẫn thanh toán không đúng định dạng.", isSuccess: false));
                            return;
                        }

                        string method = parts[0].Trim().ToUpperInvariant();
                        string rawPath = parts[1].Trim();
                        int queryIdx = rawPath.IndexOf('?');
                        string path = queryIdx >= 0 ? rawPath.Substring(0, queryIdx) : rawPath;

                        if (string.Equals(path, "/favicon.ico", StringComparison.OrdinalIgnoreCase))
                        {
                            await WriteEmptyResponseAsync(stream, 204, "No Content");
                            return;
                        }

                        await RouteRequestAsync(stream, method, path);
                    }
                }
                catch
                {
                }
            }
        }

        private async Task RouteRequestAsync(NetworkStream stream, string method, string path)
        {
            string[] segments = path.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);

            if (segments.Length == 2 && string.Equals(segments[0], "pay", StringComparison.OrdinalIgnoreCase) && method == "GET")
            {
                string token = segments[1];
                PaymentQrInfoModel info = _qrManager.GetSessionInfo(token);
                if (info == null)
                {
                    await WriteHtmlResponseAsync(stream, 404, "Not Found", BuildResultPage("Mã QR không tồn tại", "Phiên thanh toán này không tồn tại hoặc đã hết hạn.", isSuccess: false));
                    return;
                }

                if (info.Status == PaymentQrStatus.PENDING)
                {
                    await WriteHtmlResponseAsync(stream, 200, "OK", BuildConfirmFormPage(info));
                }
                else
                {
                    bool ok = info.Status == PaymentQrStatus.PAID;
                    string heading = ok ? "Thanh toán thành công!" : "Phiên thanh toán đã kết thúc";
                    await WriteHtmlResponseAsync(stream, 200, "OK", BuildResultPage(heading, info.Message, ok));
                }
                return;
            }

            if (segments.Length == 3 && string.Equals(segments[0], "pay", StringComparison.OrdinalIgnoreCase) && method == "POST")
            {
                string token = segments[1];
                string action = segments[2].ToLowerInvariant();

                if (action == "confirm")
                {
                    PaymentQrInfoModel result = _qrManager.ConfirmPayment(token);
                    if (result == null)
                    {
                        await WriteHtmlResponseAsync(stream, 404, "Not Found", BuildResultPage("Mã QR không tồn tại", "Phiên thanh toán này không tồn tại hoặc đã hết hạn.", isSuccess: false));
                        return;
                    }

                    bool ok = result.Status == PaymentQrStatus.PAID;
                    string heading = ok ? "Thanh toán thành công!" : "Thanh toán thất bại";
                    await WriteHtmlResponseAsync(stream, 200, "OK", BuildResultPage(heading, result.Message, ok));
                    return;
                }

                if (action == "cancel")
                {
                    PaymentQrInfoModel result = _qrManager.CancelPayment(token, expectedUserId: null, notifyClient: true);
                    if (result == null)
                    {
                        await WriteHtmlResponseAsync(stream, 404, "Not Found", BuildResultPage("Mã QR không tồn tại", "Phiên thanh toán này không tồn tại hoặc đã hết hạn.", isSuccess: false));
                        return;
                    }

                    bool ok = result.Status == PaymentQrStatus.PAID;
                    string heading = ok ? "Giao dịch đã được thanh toán trước đó" : "Đã hủy thanh toán";
                    await WriteHtmlResponseAsync(stream, 200, "OK", BuildResultPage(heading, result.Message, ok));
                    return;
                }
            }

            await WriteHtmlResponseAsync(stream, 404, "Not Found", BuildResultPage("Không tìm thấy trang", "Vui lòng quét lại mã QR từ màn hình đặt vé.", isSuccess: false));
        }

        private static string EscapeHtml(string text)
        {
            if (string.IsNullOrEmpty(text))
                return string.Empty;

            return text
                .Replace("&", "&amp;")
                .Replace("<", "&lt;")
                .Replace(">", "&gt;")
                .Replace("\"", "&quot;")
                .Replace("'", "&#39;");
        }

        private static string BuildConfirmFormPage(PaymentQrInfoModel info)
        {
            string tokenEsc = EscapeHtml(info.PaymentToken);
            string movieEsc = EscapeHtml(info.MovieTitle ?? "Vé xem phim");
            string roomEsc = EscapeHtml(info.RoomName ?? "-");
            string timeEsc = EscapeHtml(info.StartTime.ToString("HH:mm dd/MM/yyyy"));
            string seatsEsc = EscapeHtml(string.Join(", ", info.SeatIds));
            string totalEsc = EscapeHtml(info.TotalPrice.ToString("N0") + " VNĐ");

            return "<!DOCTYPE html><html lang='vi'><head><meta charset='utf-8'>" +
                   "<meta name='viewport' content='width=device-width,initial-scale=1'>" +
                   "<title>Xác nhận thanh toán vé</title>" +
                   "<style>" +
                   "body{margin:0;font-family:-apple-system,BlinkMacSystemFont,'Segoe UI',Roboto,sans-serif;background:#0f172a;color:#f8fafc;display:flex;justify-content:center;align-items:center;min-height:100vh;padding:16px;box-sizing:border-box;}" +
                   ".card{width:100%;max-width:420px;background:#1e293b;border:1px solid #334155;border-radius:16px;padding:24px;box-shadow:0 12px 30px rgba(0,0,0,.4);}" +
                   "h1{margin:0 0 6px;font-size:22px;text-align:center;color:#93c5fd;}" +
                   ".sub{margin:0 0 20px;font-size:13px;text-align:center;color:#94a3b8;}" +
                   ".row{display:flex;justify-content:space-between;padding:10px 0;border-bottom:1px solid #334155;font-size:15px;gap:12px;}" +
                   ".label{color:#94a3b8;}.val{font-weight:600;text-align:right;}" +
                   ".total{font-size:19px;color:#fbbf24;}" +
                   ".actions{display:flex;flex-direction:column;gap:12px;margin-top:24px;}" +
                   "button{width:100%;padding:14px;border:none;border-radius:10px;font-size:16px;font-weight:700;cursor:pointer;}" +
                   ".btn-ok{background:#16a34a;color:#fff;}.btn-ok:active{background:#15803d;}" +
                   ".btn-cancel{background:#dc2626;color:#fff;}.btn-cancel:active{background:#b91c1c;}" +
                   "button:disabled{opacity:.6;cursor:not-allowed;}" +
                   "</style></head><body><div class='card'>" +
                   "<h1>XÁC NHẬN THANH TOÁN</h1>" +
                   "<p class='sub'>Hệ thống đặt vé xem phim real-time (Demo QR)</p>" +
                   $"<div class='row'><span class='label'>Phim</span><span class='val'>{movieEsc}</span></div>" +
                   $"<div class='row'><span class='label'>Phòng chiếu</span><span class='val'>{roomEsc}</span></div>" +
                   $"<div class='row'><span class='label'>Suất chiếu</span><span class='val'>{timeEsc}</span></div>" +
                   $"<div class='row'><span class='label'>Ghế đã chọn</span><span class='val'>{seatsEsc}</span></div>" +
                   $"<div class='row'><span class='label'>Tổng tiền</span><span class='val total'>{totalEsc}</span></div>" +
                   "<div class='actions'>" +
                   $"<form method='POST' action='/pay/{tokenEsc}/confirm' onsubmit='lockBtns()'>" +
                   "<button type='submit' class='btn-ok'>Xác nhận thanh toán</button></form>" +
                   $"<form method='POST' action='/pay/{tokenEsc}/cancel' onsubmit='lockBtns()'>" +
                   "<button type='submit' class='btn-cancel'>Hủy thanh toán</button></form>" +
                   "</div></div>" +
                   "<script>function lockBtns(){document.querySelectorAll('button').forEach(function(b){b.disabled=true;});}</script>" +
                   "</body></html>";
        }

        private static string BuildResultPage(string title, string detail, bool isSuccess)
        {
            string titleEsc = EscapeHtml(title ?? "");
            string detailEsc = EscapeHtml(detail ?? "");
            string color = isSuccess ? "#22c55e" : "#ef4444";
            string badge = isSuccess ? "✓" : "✕";

            return "<!DOCTYPE html><html lang='vi'><head><meta charset='utf-8'>" +
                   "<meta name='viewport' content='width=device-width,initial-scale=1'>" +
                   $"<title>{titleEsc}</title>" +
                   "<style>" +
                   "body{margin:0;font-family:-apple-system,BlinkMacSystemFont,'Segoe UI',Roboto,sans-serif;background:#0f172a;color:#f8fafc;display:flex;justify-content:center;align-items:center;min-height:100vh;padding:16px;box-sizing:border-box;}" +
                   ".card{width:100%;max-width:420px;background:#1e293b;border:1px solid #334155;border-radius:16px;padding:28px 24px;text-align:center;box-shadow:0 12px 30px rgba(0,0,0,.4);}" +
                   $".badge{{width:64px;height:64px;line-height:64px;border-radius:50%;margin:0 auto 16px;font-size:32px;font-weight:700;background:{color};color:#fff;}}" +
                   $"h1{{margin:0 0 10px;font-size:22px;color:{color};}}" +
                   "p{margin:0;font-size:15px;line-height:1.5;color:#cbd5e1;}" +
                   ".hint{margin-top:18px;font-size:13px;color:#94a3b8;}" +
                   "</style></head><body><div class='card'>" +
                   $"<div class='badge'>{badge}</div>" +
                   $"<h1>{titleEsc}</h1>" +
                   $"<p>{detailEsc}</p>" +
                   "<p class='hint'>Bạn có thể đóng trang này và xem kết quả trên ứng dụng máy tính.</p>" +
                   "</div></body></html>";
        }

        private static async Task WriteHtmlResponseAsync(NetworkStream stream, int statusCode, string reason, string html)
        {
            byte[] body = Encoding.UTF8.GetBytes(html);
            string header =
                $"HTTP/1.1 {statusCode} {reason}\r\n" +
                "Content-Type: text/html; charset=utf-8\r\n" +
                $"Content-Length: {body.Length}\r\n" +
                "Cache-Control: no-store\r\n" +
                "Connection: close\r\n\r\n";
            byte[] headerBytes = Encoding.ASCII.GetBytes(header);

            await stream.WriteAsync(headerBytes, 0, headerBytes.Length);
            await stream.WriteAsync(body, 0, body.Length);
            await stream.FlushAsync();
        }

        private static async Task WriteEmptyResponseAsync(NetworkStream stream, int statusCode, string reason)
        {
            string header = $"HTTP/1.1 {statusCode} {reason}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n";
            byte[] headerBytes = Encoding.ASCII.GetBytes(header);
            await stream.WriteAsync(headerBytes, 0, headerBytes.Length);
            await stream.FlushAsync();
        }
    }
}
