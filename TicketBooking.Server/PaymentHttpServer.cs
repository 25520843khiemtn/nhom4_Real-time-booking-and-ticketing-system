using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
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
        private readonly Func<string, string, TicketCheckInResultModel> _checkInHandler;
        private readonly Func<List<LobbyShowtimeItemModel>> _lobbyBoardProvider;
        private readonly string _staffCheckInPin;
        private readonly SemaphoreSlim _concurrencyGate = new SemaphoreSlim(64, 64);
        private TcpListener _listener;
        private CancellationTokenSource _cts;

        public int BoundPort { get; private set; }
        public string PublicBaseUrl { get; private set; }
        public string StaffCheckInPin { get { return _staffCheckInPin; } }

        public PaymentHttpServer(
            PaymentQrManager qrManager,
            Action<string> logCallback,
            Func<string, string, TicketCheckInResultModel> checkInHandler = null,
            Func<List<LobbyShowtimeItemModel>> lobbyBoardProvider = null,
            string staffCheckInPin = null)
        {
            _qrManager = qrManager;
            _log = logCallback;
            _checkInHandler = checkInHandler;
            _lobbyBoardProvider = lobbyBoardProvider;
            _staffCheckInPin = string.IsNullOrWhiteSpace(staffCheckInPin) ? null : staffCheckInPin.Trim();
        }

        public void Start(int requestedPort, string configuredPublicBaseUrl = null, string bindIpAddress = null)
        {
            _cts = new CancellationTokenSource();

            IPAddress bindIp = IPAddress.Any;
            string explicitNonLoopbackIp = null;
            if (!string.IsNullOrWhiteSpace(bindIpAddress))
            {
                string trimmed = bindIpAddress.Trim();
                IPAddress parsed;
                if (trimmed != "0.0.0.0" && IPAddress.TryParse(trimmed, out parsed))
                {
                    bindIp = parsed;
                    if (!IPAddress.IsLoopback(parsed))
                        explicitNonLoopbackIp = parsed.ToString();
                }
            }

            try
            {
                _listener = new TcpListener(bindIp, Math.Max(0, requestedPort));
                _listener.Start();
            }
            catch (SocketException) when (requestedPort > 0)
            {
                // Nếu cổng chỉ định đang bận, tự động chọn cổng trống để không làm gián đoạn Server chính.
                _listener = new TcpListener(bindIp, 0);
                _listener.Start();
            }

            BoundPort = ((IPEndPoint)_listener.LocalEndpoint).Port;
            string effectiveBaseUrl = configuredPublicBaseUrl;
            if (string.IsNullOrWhiteSpace(effectiveBaseUrl) && !string.IsNullOrWhiteSpace(explicitNonLoopbackIp))
            {
                effectiveBaseUrl = "http://" + explicitNonLoopbackIp + ":" + BoundPort;
            }
            PublicBaseUrl = ResolvePublicBaseUrl(BoundPort, effectiveBaseUrl);

            _log?.Invoke($"[PAYMENT_HTTP] Cổng QR: {PublicBaseUrl}/pay/<token> | Soát vé: {PublicBaseUrl}/checkin | TV Sảnh: {PublicBaseUrl}/board");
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

        public static List<string> GetAvailableLocalIPv4Entries()
        {
            List<string> results = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            results.Add("0.0.0.0 (Tất cả IPv4 — LAN + Localhost)");
            seen.Add("0.0.0.0");

            try
            {
                foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up)
                        continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                        continue;

                    foreach (UnicastIPAddressInformation addr in ni.GetIPProperties().UnicastAddresses)
                    {
                        if (addr.Address.AddressFamily != AddressFamily.InterNetwork)
                            continue;
                        if (IPAddress.IsLoopback(addr.Address))
                            continue;

                        string ip = addr.Address.ToString();
                        if (ip.StartsWith("169.254.", StringComparison.Ordinal))
                            continue;

                        if (seen.Add(ip))
                        {
                            string ifaceName = string.IsNullOrWhiteSpace(ni.Name) ? "LAN" : ni.Name.Trim();
                            results.Add(ip + " (" + ifaceName + ")");
                        }
                    }
                }
            }
            catch
            {
            }

            if (seen.Add("127.0.0.1"))
                results.Add("127.0.0.1 (Localhost)");

            return results;
        }

        public static string DetectBestLanIPv4()
        {
            try
            {
                string vpnFallback = null;
                string anyFallback = null;
                foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up)
                        continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                        ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel)
                        continue;

                    string desc = ((ni.Name ?? "") + " " + (ni.Description ?? "")).ToLowerInvariant();
                    bool isVirtualHypervisor = desc.Contains("vethernet") || desc.Contains("wsl") ||
                                               desc.Contains("hyper-v") || desc.Contains("vmware") ||
                                               desc.Contains("docker") || desc.Contains("virtualbox");

                    foreach (UnicastIPAddressInformation addr in ni.GetIPProperties().UnicastAddresses)
                    {
                        if (addr.Address.AddressFamily != AddressFamily.InterNetwork)
                            continue;
                        if (IPAddress.IsLoopback(addr.Address))
                            continue;

                        string ip = addr.Address.ToString();
                        if (ip.StartsWith("169.254.", StringComparison.Ordinal))
                            continue;

                        if (!isVirtualHypervisor && (ip.StartsWith("192.168.", StringComparison.Ordinal) ||
                                                     ip.StartsWith("10.", StringComparison.Ordinal) ||
                                                     Is172Private(ip)))
                        {
                            return ip;
                        }

                        // Hỗ trợ các mạng LAN ảo phổ biến như Radmin VPN (26.*), Tailscale (100.*)
                        if (!isVirtualHypervisor && (ip.StartsWith("26.", StringComparison.Ordinal) ||
                                                     ip.StartsWith("100.", StringComparison.Ordinal)))
                        {
                            if (vpnFallback == null) vpnFallback = ip;
                        }

                        if (!isVirtualHypervisor && anyFallback == null)
                            anyFallback = ip;
                    }
                }

                if (!string.IsNullOrWhiteSpace(vpnFallback))
                    return vpnFallback;
                if (!string.IsNullOrWhiteSpace(anyFallback))
                    return anyFallback;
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
            bool acquired = false;
            using (client)
            {
                try
                {
                    acquired = await _concurrencyGate.WaitAsync(1500).ConfigureAwait(false);
                    if (!acquired)
                        return;

                    client.ReceiveTimeout = 5000;
                    client.SendTimeout = 5000;

                    NetworkStream stream = client.GetStream();
                    using (CancellationTokenSource readTimeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(5)))
                    using (readTimeoutCts.Token.Register(() => { try { client.Close(); } catch { } }))
                    {
                        BoundedLineReader reader = new BoundedLineReader(stream, maxLineBytes: 8192);
                        string requestLine = await reader.ReadLineAsync(readTimeoutCts.Token).ConfigureAwait(false);
                        if (string.IsNullOrWhiteSpace(requestLine))
                            return;

                        string headerLine;
                        int headerCount = 0;
                        int contentLength = 0;
                        string hostHeader = null;
                        string originHeader = null;
                        string refererHeader = null;
                        string secFetchSiteHeader = null;

                        while (!string.IsNullOrEmpty(headerLine = await reader.ReadLineAsync(readTimeoutCts.Token).ConfigureAwait(false)) && headerCount < 64)
                        {
                            headerCount++;
                            if (headerLine.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                            {
                                int parsedLen;
                                if (int.TryParse(headerLine.Substring("Content-Length:".Length).Trim(), out parsedLen) && parsedLen > 0)
                                    contentLength = Math.Min(parsedLen, 4096);
                            }
                            else if (headerLine.StartsWith("Host:", StringComparison.OrdinalIgnoreCase))
                            {
                                hostHeader = headerLine.Substring("Host:".Length).Trim();
                            }
                            else if (headerLine.StartsWith("Origin:", StringComparison.OrdinalIgnoreCase))
                            {
                                originHeader = headerLine.Substring("Origin:".Length).Trim();
                            }
                            else if (headerLine.StartsWith("Referer:", StringComparison.OrdinalIgnoreCase))
                            {
                                refererHeader = headerLine.Substring("Referer:".Length).Trim();
                            }
                            else if (headerLine.StartsWith("Sec-Fetch-Site:", StringComparison.OrdinalIgnoreCase))
                            {
                                secFetchSiteHeader = headerLine.Substring("Sec-Fetch-Site:".Length).Trim();
                            }
                        }

                        string requestBody = string.Empty;
                        if (contentLength > 0)
                        {
                            byte[] bodyBytes = await reader.ReadExactBytesAsync(contentLength, readTimeoutCts.Token).ConfigureAwait(false);
                            requestBody = Encoding.UTF8.GetString(bodyBytes);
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
                        string queryString = queryIdx >= 0 && queryIdx + 1 < rawPath.Length ? rawPath.Substring(queryIdx + 1) : string.Empty;

                        if (string.Equals(path, "/favicon.ico", StringComparison.OrdinalIgnoreCase))
                        {
                            await WriteEmptyResponseAsync(stream, 204, "No Content");
                            return;
                        }

                        if (method == "POST" && !IsSameOriginRequest(hostHeader, originHeader, refererHeader, secFetchSiteHeader))
                        {
                            await WriteHtmlResponseAsync(stream, 403, "Forbidden", BuildResultPage("Yêu cầu bị từ chối", "Phát hiện nguồn gửi yêu cầu không hợp lệ (CSRF Protection).", isSuccess: false));
                            return;
                        }

                        await RouteRequestAsync(stream, method, path, queryString, requestBody);
                    }
                }
                catch
                {
                }
                finally
                {
                    if (acquired)
                    {
                        try { _concurrencyGate.Release(); } catch { }
                    }
                }
            }
        }

        private static bool IsSameOriginRequest(string hostHeader, string originHeader, string refererHeader, string secFetchSiteHeader)
        {
            if (string.Equals(secFetchSiteHeader, "cross-site", StringComparison.OrdinalIgnoreCase))
                return false;

            if (string.IsNullOrWhiteSpace(hostHeader))
                return true;

            // Trình duyệt có thể gửi "Origin: null" khi chuyển hướng hoặc từ trang có Referrer-Policy nghiêm ngặt
            bool hasConcreteOrigin = !string.IsNullOrWhiteSpace(originHeader) &&
                !string.Equals(originHeader, "null", StringComparison.OrdinalIgnoreCase);

            if (hasConcreteOrigin)
            {
                Uri originUri;
                if (!Uri.TryCreate(originHeader, UriKind.Absolute, out originUri))
                    return false;
                if (!string.Equals(originUri.Authority, hostHeader, StringComparison.OrdinalIgnoreCase))
                    return false;
            }
            else if (!string.IsNullOrWhiteSpace(refererHeader))
            {
                Uri refUri;
                if (!Uri.TryCreate(refererHeader, UriKind.Absolute, out refUri))
                    return false;
                if (!string.Equals(refUri.Authority, hostHeader, StringComparison.OrdinalIgnoreCase))
                    return false;
            }

            return true;
        }

        private bool IsValidStaffPin(string suppliedPin)
        {
            if (string.IsNullOrEmpty(_staffCheckInPin))
                return true;

            if (string.IsNullOrEmpty(suppliedPin))
                return false;

            string candidate = suppliedPin.Trim();
            if (candidate.Length != _staffCheckInPin.Length)
                return false;

            int diff = 0;
            for (int i = 0; i < _staffCheckInPin.Length; i++)
            {
                diff |= _staffCheckInPin[i] ^ candidate[i];
            }
            return diff == 0;
        }

        private async Task RouteRequestAsync(NetworkStream stream, string method, string path, string queryString, string requestBody)
        {
            string[] segments = path.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);

            if (segments.Length == 1 && string.Equals(segments[0], "board", StringComparison.OrdinalIgnoreCase) && method == "GET")
            {
                await WriteHtmlResponseAsync(stream, 200, "OK", BuildLobbyShowboardPage());
                return;
            }

            if (segments.Length == 2 &&
                string.Equals(segments[0], "api", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(segments[1], "board", StringComparison.OrdinalIgnoreCase) &&
                method == "GET")
            {
                List<LobbyShowtimeItemModel> items = _lobbyBoardProvider != null
                    ? (_lobbyBoardProvider() ?? new List<LobbyShowtimeItemModel>())
                    : new List<LobbyShowtimeItemModel>();
                string json = JsonConvert.SerializeObject(new
                {
                    UpdatedAt = DateTime.Now.ToString("HH:mm:ss dd/MM/yyyy"),
                    Count = items.Count,
                    Showtimes = items
                });
                await WriteJsonResponseAsync(stream, 200, "OK", json);
                return;
            }

            if (segments.Length == 1 && string.Equals(segments[0], "checkin", StringComparison.OrdinalIgnoreCase))
            {
                if (_checkInHandler == null)
                {
                    await WriteHtmlResponseAsync(stream, 503, "Service Unavailable", BuildResultPage("Chưa bật soát vé", "Server hiện chưa kích hoạt cổng soát vé QR.", isSuccess: false));
                    return;
                }

                if (method == "GET")
                {
                    string prefillCode = ExtractFormValue(queryString, "code");
                    string prefillPin = ExtractFormValue(queryString, "pin");
                    await WriteHtmlResponseAsync(stream, 200, "OK", BuildStaffCheckInPage(prefillCode, prefillPin, null, !string.IsNullOrEmpty(_staffCheckInPin)));
                    return;
                }

                if (method == "POST")
                {
                    string code = ExtractFormValue(requestBody, "code");
                    string staff = ExtractFormValue(requestBody, "staff");
                    string suppliedPin = ExtractFormValue(requestBody, "pin");
                    if (string.IsNullOrWhiteSpace(suppliedPin))
                        suppliedPin = ExtractFormValue(queryString, "pin");

                    if (!IsValidStaffPin(suppliedPin))
                    {
                        TicketCheckInResultModel denied = new TicketCheckInResultModel
                        {
                            Status = TicketCheckInStatus.INVALID_FORMAT,
                            Message = "Mã PIN nhân viên soát vé không đúng! Vui lòng nhập đúng mã PIN được cấp trên Server."
                        };
                        await WriteHtmlResponseAsync(stream, 403, "Forbidden", BuildStaffCheckInPage(code, string.Empty, denied, true));
                        return;
                    }

                    if (string.IsNullOrWhiteSpace(staff)) staff = "Staff Mobile Web";
                    TicketCheckInResultModel result = _checkInHandler(code, staff);
                    await WriteHtmlResponseAsync(stream, 200, "OK", BuildStaffCheckInPage(string.Empty, suppliedPin, result, !string.IsNullOrEmpty(_staffCheckInPin)));
                    return;
                }
            }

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

        private static string ExtractFormValue(string formEncoded, string key)
        {
            if (string.IsNullOrWhiteSpace(formEncoded) || string.IsNullOrWhiteSpace(key))
                return string.Empty;

            string[] pairs = formEncoded.Split('&');
            foreach (string pair in pairs)
            {
                int eq = pair.IndexOf('=');
                if (eq <= 0) continue;
                try
                {
                    string k = Uri.UnescapeDataString(pair.Substring(0, eq).Replace('+', ' '));
                    if (string.Equals(k, key, StringComparison.OrdinalIgnoreCase))
                    {
                        return Uri.UnescapeDataString(pair.Substring(eq + 1).Replace('+', ' '));
                    }
                }
                catch
                {
                }
            }
            return string.Empty;
        }

        private static string BuildStaffCheckInPage(string prefillCode, string prefillPin, TicketCheckInResultModel result, bool requirePin)
        {
            string codeVal = EscapeHtml(prefillCode ?? string.Empty);
            string pinVal = EscapeHtml(prefillPin ?? string.Empty);
            StringBuilder resultHtml = new StringBuilder();
            if (result != null)
            {
                bool ok = result.Status == TicketCheckInStatus.VALID_CHECKED_IN;
                bool used = result.Status == TicketCheckInStatus.ALREADY_USED;
                string accent = ok ? "#22c55e" : (used ? "#ef4444" : "#f59e0b");
                string badgeText = ok ? "VÉ HỢP LỆ — CHO PHÉP VÀO RẠP" : (used ? "CẢNH BÁO — VÉ ĐÃ SỬ DỤNG!" : "KHÔNG HỢP LỆ");

                resultHtml.Append($"<div style='margin-top:18px;padding:16px;border-radius:12px;border:2px solid {accent};background:#0f172a;'>");
                resultHtml.Append($"<div style='font-weight:800;font-size:15px;color:{accent};margin-bottom:8px;text-align:center;'>{EscapeHtml(badgeText)}</div>");
                resultHtml.Append($"<div style='font-size:13px;color:#e2e8f0;text-align:center;margin-bottom:10px;'>{EscapeHtml(result.Message)}</div>");
                if (result.TransactionId > 0 && !string.IsNullOrWhiteSpace(result.MovieTitle))
                {
                    resultHtml.Append($"<div class='row'><span class='label'>Mã vé</span><span class='val'>#GD{result.TransactionId}</span></div>");
                    resultHtml.Append($"<div class='row'><span class='label'>Khách hàng</span><span class='val'>{EscapeHtml(result.CustomerName ?? "-")}</span></div>");
                    resultHtml.Append($"<div class='row'><span class='label'>Phim</span><span class='val'>{EscapeHtml(result.MovieTitle)}</span></div>");
                    resultHtml.Append($"<div class='row'><span class='label'>Phòng / Suất</span><span class='val'>{EscapeHtml(result.RoomName ?? "-")} • {(result.StartTime.HasValue ? result.StartTime.Value.ToString("HH:mm dd/MM") : "-")}</span></div>");
                    resultHtml.Append($"<div class='row'><span class='label'>Ghế</span><span class='val' style='color:#fbbf24;'>{EscapeHtml(result.SeatsDisplay ?? "-")}</span></div>");
                    if (!string.IsNullOrWhiteSpace(result.ComboSummary))
                    {
                        resultHtml.Append($"<div class='row'><span class='label'>Bắp nước</span><span class='val' style='color:#38bdf8;'>{EscapeHtml(result.ComboSummary)}</span></div>");
                    }
                    if (result.CheckedInAt.HasValue)
                    {
                        resultHtml.Append($"<div class='row'><span class='label'>Giờ soát</span><span class='val'>{result.CheckedInAt.Value:HH:mm:ss dd/MM/yyyy}</span></div>");
                    }
                }
                resultHtml.Append("</div>");
            }

            return "<!DOCTYPE html><html lang='vi'><head><meta charset='utf-8'>" +
                   "<meta name='viewport' content='width=device-width,initial-scale=1'>" +
                   "<title>Soát Vé QR - Nhân Viên Rạp</title>" +
                   "<style>" +
                   "body{margin:0;font-family:-apple-system,BlinkMacSystemFont,'Segoe UI',Roboto,sans-serif;background:#090d16;color:#f8fafc;display:flex;justify-content:center;align-items:center;min-height:100vh;padding:16px;box-sizing:border-box;}" +
                   ".card{width:100%;max-width:460px;background:#131c2e;border:1px solid #334155;border-radius:16px;padding:24px;box-shadow:0 12px 30px rgba(0,0,0,.45);}" +
                   "h1{margin:0 0 6px;font-size:21px;text-align:center;color:#38bdf8;}" +
                   ".sub{margin:0 0 18px;font-size:13px;text-align:center;color:#94a3b8;}" +
                   "label{display:block;font-size:13px;color:#cbd5e1;margin-bottom:6px;font-weight:600;}" +
                   "input{width:100%;box-sizing:border-box;padding:12px;border-radius:10px;border:1px solid #475569;background:#0f172a;color:#fff;font-size:15px;margin-bottom:12px;}" +
                   "button{width:100%;padding:14px;border:none;border-radius:10px;font-size:16px;font-weight:700;cursor:pointer;background:#0284c7;color:#fff;}" +
                   ".row{display:flex;justify-content:space-between;padding:7px 0;border-bottom:1px solid #1e293b;font-size:13px;gap:10px;}" +
                   ".label{color:#94a3b8;}.val{font-weight:600;text-align:right;}" +
                   "</style></head><body><div class='card'>" +
                   "<h1>CỔNG SOÁT VÉ QR (STAFF)</h1>" +
                   "<p class='sub'>Quét/dán chuỗi QR từ vé Gmail hoặc nhập mã giao dịch (#GD...)</p>" +
                   "<form method='POST' action='/checkin'>" +
                   (requirePin
                       ? "<label for='pin'>Mã PIN nhân viên soát vé</label>" +
                         $"<input id='pin' name='pin' type='password' value='{pinVal}' placeholder='Nhập mã PIN từ Server (mặc định: STAFF2026)' required />"
                       : string.Empty) +
                   "<label for='code'>Mã QR / Mã giao dịch</label>" +
                   $"<input id='code' name='code' value='{codeVal}' placeholder='VD: TICKET|GD#12|... hoặc #GD12' autofocus required />" +
                   "<label for='staff'>Nhân viên soát vé</label>" +
                   "<input id='staff' name='staff' value='Staff Mobile Web' />" +
                   "<button type='submit'>KIỂM TRA &amp; CHECK-IN</button>" +
                   "</form>" +
                   resultHtml.ToString() +
                   "</div></body></html>";
        }

        private static string BuildConfirmFormPage(PaymentQrInfoModel info)
        {
            string tokenEsc = EscapeHtml(info.PaymentToken);
            string movieEsc = EscapeHtml(info.MovieTitle ?? "Vé xem phim");
            string roomEsc = EscapeHtml(info.RoomName ?? "-");
            string timeEsc = EscapeHtml(info.StartTime.ToString("HH:mm dd/MM/yyyy"));
            string seatsEsc = EscapeHtml(string.Join(", ", info.SeatIds.Select(CinemaPricingCatalog.FormatSeatWithTier)));
            string totalEsc = EscapeHtml(info.TotalPrice.ToString("N0") + " VNĐ");

            StringBuilder extraRows = new StringBuilder();
            if (info.TicketSubtotal > 0 && (info.ComboTotal > 0 || info.DiscountAmount > 0))
            {
                extraRows.Append($"<div class='row'><span class='label'>Tiền vé</span><span class='val'>{info.TicketSubtotal:N0} VNĐ</span></div>");
            }
            if (!string.IsNullOrWhiteSpace(info.ComboSummary))
            {
                extraRows.Append($"<div class='row'><span class='label'>Bắp nước</span><span class='val' style='color:#38bdf8;'>{EscapeHtml(info.ComboSummary)} (+{info.ComboTotal:N0} đ)</span></div>");
            }
            if (!string.IsNullOrWhiteSpace(info.VoucherCode) && info.DiscountAmount > 0)
            {
                extraRows.Append($"<div class='row'><span class='label'>Voucher ({EscapeHtml(info.VoucherCode)})</span><span class='val' style='color:#4ade80;'>-{info.DiscountAmount:N0} VNĐ</span></div>");
            }

            return "<!DOCTYPE html><html lang='vi'><head><meta charset='utf-8'>" +
                   "<meta name='viewport' content='width=device-width,initial-scale=1'>" +
                   "<title>Xác nhận thanh toán vé</title>" +
                   "<style>" +
                   "body{margin:0;font-family:-apple-system,BlinkMacSystemFont,'Segoe UI',Roboto,sans-serif;background:#0f172a;color:#f8fafc;display:flex;justify-content:center;align-items:center;min-height:100vh;padding:16px;box-sizing:border-box;}" +
                   ".card{width:100%;max-width:440px;background:#1e293b;border:1px solid #334155;border-radius:16px;padding:24px;box-shadow:0 12px 30px rgba(0,0,0,.4);}" +
                   "h1{margin:0 0 6px;font-size:22px;text-align:center;color:#93c5fd;}" +
                   ".sub{margin:0 0 20px;font-size:13px;text-align:center;color:#94a3b8;}" +
                   ".row{display:flex;justify-content:space-between;padding:10px 0;border-bottom:1px solid #334155;font-size:14px;gap:12px;}" +
                   ".label{color:#94a3b8;white-space:nowrap;}.val{font-weight:600;text-align:right;}" +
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
                   extraRows.ToString() +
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

        private static string BuildLobbyShowboardPage()
        {
            return "<!DOCTYPE html><html lang='vi'><head><meta charset='utf-8'>" +
                   "<meta name='viewport' content='width=device-width,initial-scale=1'>" +
                   "<title>Lịch Chiếu Trực Tuyến — Nhóm 4 Cinema</title>" +
                   "<style>" +
                   "*{box-sizing:border-box;}body{margin:0;background:#070b14;color:#f8fafc;font-family:'Segoe UI',Roboto,sans-serif;min-height:100vh;padding:20px 28px;}" +
                   ".top{display:flex;justify-content:space-between;align-items:center;flex-wrap:wrap;gap:12px;border-bottom:2px solid #1e293b;padding-bottom:16px;margin-bottom:22px;}" +
                   ".brand{display:flex;align-items:center;gap:14px;}" +
                   ".logo{width:46px;height:46px;border-radius:12px;background:linear-gradient(135deg,#ef4444,#f59e0b);display:flex;align-items:center;justify-content:center;font-weight:900;font-size:20px;color:#fff;box-shadow:0 0 20px rgba(239,68,68,.4);}" +
                   "h1{margin:0;font-size:24px;letter-spacing:1px;color:#f8fafc;}" +
                   ".sub{font-size:13px;color:#38bdf8;margin-top:3px;}" +
                   ".clock-box{text-align:right;background:#0f172a;border:1px solid #1e293b;border-radius:12px;padding:10px 18px;}" +
                   ".clock{font-family:Consolas,monospace;font-size:24px;font-weight:800;color:#fbbf24;}" +
                   ".live-pill{display:inline-flex;align-items:center;gap:6px;font-size:12px;color:#4ade80;font-weight:700;}" +
                   ".dot{width:8px;height:8px;border-radius:50%;background:#22c55e;animation:pulse 1.4s infinite;}" +
                   "@keyframes pulse{0%,100%{opacity:1;transform:scale(1);}50%{opacity:.4;transform:scale(1.3);}}" +
                   ".grid{display:grid;grid-template-columns:repeat(auto-fill,minmax(340px,1fr));gap:16px;}" +
                   ".card{background:linear-gradient(180deg,#111b2e,#0d1526);border:1px solid #1e293b;border-radius:14px;padding:16px 18px;position:relative;overflow:hidden;}" +
                   ".card.hot{border-color:#ef4444;box-shadow:0 0 18px rgba(239,68,68,.2);}" +
                   ".card-head{display:flex;justify-content:space-between;align-items:flex-start;gap:10px;}" +
                   ".title{font-size:17px;font-weight:800;color:#fff;line-height:1.3;}" +
                   ".age{padding:3px 8px;border-radius:6px;font-size:11px;font-weight:800;background:#dc2626;color:#fff;white-space:nowrap;}" +
                   ".meta{font-size:12.5px;color:#94a3b8;margin:6px 0 12px;}" +
                   ".slot{display:flex;justify-content:space-between;align-items:center;background:#090f1d;border:1px solid #1e293b;border-radius:10px;padding:10px 12px;margin-bottom:10px;}" +
                   ".time{font-family:Consolas,monospace;font-size:20px;font-weight:800;color:#38bdf8;}" +
                   ".room{font-size:13px;font-weight:700;color:#e2e8f0;}" +
                   ".price{font-size:13px;font-weight:700;color:#fbbf24;}" +
                   ".bar-wrap{height:9px;background:#1e293b;border-radius:999px;overflow:hidden;margin:8px 0 6px;}" +
                   ".bar{height:100%;border-radius:999px;transition:width .4s ease;}" +
                   ".foot{display:flex;justify-content:space-between;align-items:center;font-size:12.5px;}" +
                   ".avail{font-weight:700;color:#4ade80;}" +
                   ".badge-hot{background:#dc2626;color:#fff;font-size:11px;font-weight:800;padding:2px 8px;border-radius:999px;animation:pulse 1.2s infinite;}" +
                   ".badge-sold{background:#475569;color:#e2e8f0;font-size:11px;font-weight:800;padding:2px 8px;border-radius:999px;}" +
                   ".empty{text-align:center;color:#94a3b8;padding:48px;font-size:16px;}" +
                   "</style></head><body>" +
                   "<div class='top'>" +
                   "<div class='brand'><div class='logo'>N4</div><div><h1>NHÓM 4 CINEMA • LỊCH CHIẾU TRỰC TUYẾN</h1><div class='sub'>Màn hình TV sảnh rạp — Tự động đồng bộ số ghế trống thời gian thực mỗi 3 giây</div></div></div>" +
                   "<div class='clock-box'><div class='clock' id='clock'>--:--:--</div><div class='live-pill'><span class='dot'></span> LIVE • Cập nhật: <span id='upd'>--</span></div></div>" +
                   "</div>" +
                   "<div class='grid' id='grid'><div class='empty'>Đang tải lịch chiếu thời gian thực...</div></div>" +
                   "<script>" +
                   "function esc(s){return (s||'').replace(/[&<>\"']/g,function(c){return {'&':'&amp;','<':'&lt;','>':'&gt;','\"':'&quot;',\"'\":'&#39;'}[c];});}" +
                   "function pad(n){return n<10?'0'+n:n;}" +
                   "function tickClock(){var d=new Date();document.getElementById('clock').textContent=pad(d.getHours())+':'+pad(d.getMinutes())+':'+pad(d.getSeconds());}" +
                   "setInterval(tickClock,1000);tickClock();" +
                   "function render(data){" +
                   "document.getElementById('upd').textContent=data.UpdatedAt||'';" +
                   "var list=data.Showtimes||[];var grid=document.getElementById('grid');" +
                   "if(!list.length){grid.innerHTML='<div class=\"empty\">Hiện chưa có suất chiếu sắp diễn ra.</div>';return;}" +
                   "var html='';for(var i=0;i<list.length;i++){var x=list[i];" +
                   "var total=Math.max(1,x.TotalSeats||48);var sold=(x.SoldSeats||0)+(x.HeldSeats||0);var avail=x.AvailableSeats||0;" +
                   "var pct=Math.min(100,Math.round(sold*100/total));" +
                   "var isSoldOut=avail<=0;var isHot=!isSoldOut&&avail<=10;" +
                   "var barColor=isSoldOut?'#64748b':(isHot?'linear-gradient(90deg,#f97316,#ef4444)':'linear-gradient(90deg,#0ea5e9,#22c55e)');" +
                   "var dt=new Date(x.StartTime);var tStr=pad(dt.getHours())+':'+pad(dt.getMinutes())+' • '+pad(dt.getDate())+'/'+pad(dt.getMonth()+1);" +
                   "var statusBadge=isSoldOut?'<span class=\"badge-sold\">HẾT VÉ</span>':(isHot?'<span class=\"badge-hot\">SẮP HẾT VÉ!</span>':'<span style=\"color:#38bdf8;font-weight:700\">Đang mở bán</span>');" +
                   "html+='<div class=\"card'+(isHot?' hot':'')+'\">';" +
                   "html+='<div class=\"card-head\"><div class=\"title\">'+esc(x.MovieTitle)+'</div><span class=\"age\">'+esc(x.AgeRating||'P')+'</span></div>';" +
                   "html+='<div class=\"meta\">'+esc(x.Genre||'')+' • '+(x.DurationMinutes||0)+' phút</div>';" +
                   "html+='<div class=\"slot\"><div><div class=\"time\">'+tStr+'</div><div class=\"room\">'+esc(x.RoomName)+'</div></div><div class=\"price\">'+Number(x.TicketPrice||0).toLocaleString('vi-VN')+' đ</div></div>';" +
                   "html+='<div class=\"bar-wrap\"><div class=\"bar\" style=\"width:'+pct+'%;background:'+barColor+'\"></div></div>';" +
                   "html+='<div class=\"foot\"><span class=\"avail\">Còn '+avail+'/'+total+' ghế trống'+(x.HeldSeats>0?' ('+x.HeldSeats+' đang giữ)':'')+'</span>'+statusBadge+'</div>';" +
                   "html+='</div>';}" +
                   "grid.innerHTML=html;}" +
                   "async function load(){try{var r=await fetch('/api/board',{cache:'no-store'});if(r.ok){render(await r.json());}}catch(e){}}" +
                   "load();setInterval(load,3000);" +
                   "</script></body></html>";
        }

        private static async Task WriteJsonResponseAsync(NetworkStream stream, int statusCode, string reason, string json)
        {
            byte[] body = Encoding.UTF8.GetBytes(json ?? "{}");
            string header =
                $"HTTP/1.1 {statusCode} {reason}\r\n" +
                "Content-Type: application/json; charset=utf-8\r\n" +
                $"Content-Length: {body.Length}\r\n" +
                "X-Content-Type-Options: nosniff\r\n" +
                "Referrer-Policy: same-origin\r\n" +
                "Cache-Control: no-store\r\n" +
                "Connection: close\r\n\r\n";
            byte[] headerBytes = Encoding.ASCII.GetBytes(header);
            await stream.WriteAsync(headerBytes, 0, headerBytes.Length);
            await stream.WriteAsync(body, 0, body.Length);
            await stream.FlushAsync();
        }

        private static async Task WriteHtmlResponseAsync(NetworkStream stream, int statusCode, string reason, string html)
        {
            byte[] body = Encoding.UTF8.GetBytes(html);
            string header =
                $"HTTP/1.1 {statusCode} {reason}\r\n" +
                "Content-Type: text/html; charset=utf-8\r\n" +
                $"Content-Length: {body.Length}\r\n" +
                "X-Frame-Options: DENY\r\n" +
                "Content-Security-Policy: frame-ancestors 'none'\r\n" +
                "X-Content-Type-Options: nosniff\r\n" +
                "Referrer-Policy: same-origin\r\n" +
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
