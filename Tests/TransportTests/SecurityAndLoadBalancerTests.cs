using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TicketBooking.LoadBalancer;
using TicketBooking.Server;
using TicketBooking.Shared;
using Xunit;

namespace TransportTests;

public class SecurityAndLoadBalancerTests
{
    [Fact]
    public void RequestHandler_blocks_probe_session_from_business_commands()
    {
        var repo = new InMemoryBookingRepository();
        var service = new BookingService(repo, _ => { });
        var handler = new RequestHandler(service, "srv-sec", _ => { });
        var probeSession = new ClientSession { ConnectionId = "p1", EndPoint = "127.0.0.1:9000" };

        string pingRaw = JsonConvert.SerializeObject(new ProtocolMessage
        {
            MessageType = MessageTypes.PING,
            Data = JObject.FromObject(new { Probe = true })
        });
        var pingResp = JsonConvert.DeserializeObject<ProtocolMessage>(handler.HandleRawMessage(pingRaw, probeSession));
        Assert.Equal(ResponseStatus.SUCCESS, pingResp.Status);
        Assert.True(probeSession.IsProbe);

        string moviesRaw = JsonConvert.SerializeObject(new ProtocolMessage { MessageType = MessageTypes.GET_MOVIES });
        var moviesResp = JsonConvert.DeserializeObject<ProtocolMessage>(handler.HandleRawMessage(moviesRaw, probeSession));
        Assert.Equal(ResponseStatus.ERROR, moviesResp.Status);
    }

    [Fact]
    public void RequestHandler_rate_limits_repeated_failed_logins()
    {
        var repo = new InMemoryBookingRepository();
        var service = new BookingService(repo, _ => { });
        var handler = new RequestHandler(service, "srv-sec", _ => { }, maxLoginFailuresPerMinute: 3, loginLockoutSeconds: 30);
        var session = new ClientSession { ConnectionId = "c1", EndPoint = "127.0.0.1:1234" };

        string badLogin = JsonConvert.SerializeObject(new ProtocolMessage
        {
            MessageType = MessageTypes.LOGIN,
            Data = JObject.FromObject(new LoginPayload
            {
                Username = "khiem",
                Password = Base64Helper.Encode("wrong-password")
            })
        });

        for (int i = 0; i < 3; i++)
        {
            var r = JsonConvert.DeserializeObject<ProtocolMessage>(handler.HandleRawMessage(badLogin, session));
            Assert.Equal(ResponseStatus.ERROR, r.Status);
        }

        // Lần thứ 4 dù đúng mật khẩu vẫn bị khóa tạm thời
        string goodLogin = JsonConvert.SerializeObject(new ProtocolMessage
        {
            MessageType = MessageTypes.LOGIN,
            Data = JObject.FromObject(new LoginPayload
            {
                Username = "khiem",
                Password = Base64Helper.Encode("123456")
            })
        });
        var lockedResp = JsonConvert.DeserializeObject<ProtocolMessage>(handler.HandleRawMessage(goodLogin, session));
        Assert.Equal(ResponseStatus.ERROR, lockedResp.Status);
        Assert.Contains("tạm khóa", lockedResp.Data?["Message"]?.ToString() ?? string.Empty, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void RequestHandler_requires_login_for_view_showtime_and_join_chat()
    {
        var repo = new InMemoryBookingRepository();
        var service = new BookingService(repo, _ => { });
        var handler = new RequestHandler(service, "srv-sec", _ => { });
        var unauthSession = new ClientSession { ConnectionId = "anon", EndPoint = "127.0.0.1:2222" };

        string viewReq = JsonConvert.SerializeObject(new ProtocolMessage
        {
            MessageType = MessageTypes.VIEW_SHOWTIME,
            Data = JObject.FromObject(new ViewShowtimePayload { ShowtimeId = 101 })
        });
        var viewResp = JsonConvert.DeserializeObject<ProtocolMessage>(handler.HandleRawMessage(viewReq, unauthSession));
        Assert.Equal(ResponseStatus.ERROR, viewResp.Status);

        string joinReq = JsonConvert.SerializeObject(new ProtocolMessage
        {
            MessageType = MessageTypes.JOIN_MOVIE_CHAT,
            Data = JObject.FromObject(new MovieChatJoinPayload { MovieId = 1 })
        });
        var joinResp = JsonConvert.DeserializeObject<ProtocolMessage>(handler.HandleRawMessage(joinReq, unauthSession));
        Assert.Equal(ResponseStatus.ERROR, joinResp.Status);
    }

    [Fact]
    public void RequestHandler_rejects_peer_sync_chat_and_announcement_with_wrong_token()
    {
        var repo = new InMemoryBookingRepository();
        var service = new BookingService(repo, _ => { });
        var handler = new RequestHandler(service, "srv-sec", _ => { }, peerAuthToken: "REAL-SECRET-TOKEN");
        var session = new ClientSession { ConnectionId = "attacker", EndPoint = "10.0.0.9:5555" };

        string fakeAnnounce = JsonConvert.SerializeObject(new ProtocolMessage
        {
            MessageType = MessageTypes.SERVER_SYNC_ANNOUNCEMENT,
            PeerToken = "WRONG-TOKEN",
            Data = JObject.FromObject(new AnnouncementPayload { Title = "Fake", Message = "Hack" })
        });
        var resp = JsonConvert.DeserializeObject<ProtocolMessage>(handler.HandleRawMessage(fakeAnnounce, session));
        Assert.Equal(ResponseStatus.ERROR, resp.Status);
    }

    [Fact]
    public void MaskSensitiveJson_masks_escaped_quotes_inside_passwords()
    {
        string raw = "{\"MessageType\":\"LOGIN\",\"Data\":{\"Username\":\"u\",\"Password\":\"abc\\\"def123\",\"PeerToken\":\"tok\\\"99\"}}";
        string masked = TcpServer.MaskSensitiveJson(raw);

        Assert.DoesNotContain("def123", masked);
        Assert.DoesNotContain("tok", masked);
        Assert.Contains("\"Password\":\"***\"", masked);
        Assert.Contains("\"PeerToken\":\"***\"", masked);
    }

    [Fact]
    public void BackendNode_decrement_never_goes_negative()
    {
        var node = new BackendNode("Server-1", "127.0.0.1", 8001);
        node.DecrementConnections();
        node.DecrementConnections();
        Assert.Equal(0, node.ActiveConnections);

        node.IncrementConnections();
        Assert.Equal(1, node.ActiveConnections);
        node.DecrementConnections();
        node.DecrementConnections();
        Assert.Equal(0, node.ActiveConnections);
    }

    [Fact]
    public async Task PaymentHttpServer_enforces_staff_pin_on_checkin_and_adds_security_headers()
    {
        var repo = new InMemoryBookingRepository();
        var service = new BookingService(repo, _ => { });
        var qrManager = new PaymentQrManager(service, _ => { });

        Assert.True(service.HoldSeat("khiem", 101, "A1", out _, out _));
        Assert.True(service.BuyTickets("khiem", 101, new List<string> { "A1" }, out var tx, out _, out _));

        var httpServer = new PaymentHttpServer(
            qrManager,
            _ => { },
            (code, staff) => service.CheckInTicket(code, staff),
            () => new List<LobbyShowtimeItemModel>(),
            staffCheckInPin: "SECRET99");

        httpServer.Start(0, null);
        try
        {
            using var http = new HttpClient();
            string checkinUrl = $"http://127.0.0.1:{httpServer.BoundPort}/checkin";

            // Không có PIN -> 403 Forbidden
            var deniedResp = await http.PostAsync(checkinUrl, new StringContent($"code=#GD{tx.TransactionId}&staff=Hacker")).WaitAsync(Loopback.Timeout);
            Assert.Equal(HttpStatusCode.Forbidden, deniedResp.StatusCode);
            Assert.True(deniedResp.Headers.Contains("X-Frame-Options"));
            Assert.True(deniedResp.Headers.Contains("X-Content-Type-Options"));

            // Đúng PIN -> 200 OK và check-in thành công
            var okResp = await http.PostAsync(checkinUrl, new StringContent($"pin=SECRET99&code=#GD{tx.TransactionId}&staff=Gate1")).WaitAsync(Loopback.Timeout);
            Assert.Equal(HttpStatusCode.OK, okResp.StatusCode);
            string body = await okResp.Content.ReadAsStringAsync().WaitAsync(Loopback.Timeout);
            Assert.Contains("VÉ HỢP LỆ", body);
        }
        finally
        {
            httpServer.Stop();
        }
    }

    [Fact]
    public async Task PaymentHttpServer_blocks_cross_origin_csrf_post()
    {
        var repo = new InMemoryBookingRepository();
        var service = new BookingService(repo, _ => { });
        var qrManager = new PaymentQrManager(service, _ => { });
        var httpServer = new PaymentHttpServer(qrManager, _ => { });
        httpServer.Start(0, null);

        try
        {
            using var http = new HttpClient();
            using var req = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{httpServer.BoundPort}/pay/fake-token/confirm");
            req.Headers.Add("Origin", "https://evil-attacker.example");
            req.Content = new StringContent("");

            var resp = await http.SendAsync(req).WaitAsync(Loopback.Timeout);
            Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
        }
        finally
        {
            httpServer.Stop();
        }
    }

    [Fact]
    public void QrCodeEncoder_outputs_valid_rgb24_png_for_gmail_compatibility()
    {
        byte[] png = QrCodeEncoder.EncodeToPngBytes("TICKET|GD#99|SHOW#101|SEATS:A1,A2|USER:khiem|TIME:2026-12-12 20:15");
        Assert.NotNull(png);
        Assert.True(png.Length > 100);

        // Chữ ký PNG chuẩn: 89 50 4E 47 0D 0A 1A 0A
        byte[] expectedSig = { 137, 80, 78, 71, 13, 10, 26, 10 };
        Assert.Equal(expectedSig, png.Take(8).ToArray());

        // Chunk IHDR bắt đầu ở byte 12 ("IHDR"), BitDepth ở byte 24 (=8), ColorType ở byte 25 (=2 RGB 24-bit)
        Assert.Equal((byte)'I', png[12]);
        Assert.Equal((byte)'H', png[13]);
        Assert.Equal((byte)'D', png[14]);
        Assert.Equal((byte)'R', png[15]);
        Assert.Equal((byte)8, png[24]);
        Assert.Equal((byte)2, png[25]);
    }

    [Fact]
    public void ElectronicTicketEmail_renders_plain_text_and_unique_cid_html()
    {
        var ticket = new TicketEmailModel
        {
            ToEmail = "khach@gmail.com",
            CustomerName = "Nguyễn Văn A",
            Username = "khach01",
            TransactionId = 456,
            MovieTitle = "Dune: Part Two",
            RoomName = "Phòng IMAX 01",
            StartTime = new DateTime(2026, 12, 20, 20, 15, 0),
            BuyTime = new DateTime(2026, 12, 12, 10, 30, 0),
            SeatIds = new List<string> { "D5", "D6" },
            TotalPrice = 240000m,
            QrPayload = "TICKET|GD#456|SHOW#101|SEATS:D5,D6",
            QrPngBytes = QrCodeEncoder.EncodeToPngBytes("TICKET|GD#456|SHOW#101|SEATS:D5,D6")
        };

        string uniqueCid = "qr-gd456-ab12cd34@ticketbooking.local";
        string plain = EmailOtpService.BuildElectronicTicketPlainText(ticket);
        string html = EmailOtpService.BuildElectronicTicketHtmlBody(ticket, uniqueCid);

        Assert.Contains("#GD456", plain);
        Assert.Contains("Dune: Part Two", plain);
        Assert.Contains("cid:" + uniqueCid, html);
        Assert.Contains("VeDienTu_GD456.png", html);
    }

    [Fact]
    public void BuildTicketEmailModel_truncates_oversized_qr_payload_without_failing()
    {
        var repo = new InMemoryBookingRepository();
        var service = new BookingService(repo, _ => { });
        Assert.True(service.RegisterVerifiedUserWithHash("vipbuyer_longname", BCrypt.Net.BCrypt.HashPassword("123456"), "Khách Mua Nhiều Ghế", "vipbuyer@gmail.com", out _));
        Assert.True(service.Login("vipbuyer_longname", "123456", out string userId, out _));

        // Giả lập hóa đơn mua tới 60 ghế (nếu nối hết mã ghế sẽ vượt quá 213 byte UTF-8 của QR Version 10)
        var manyDetails = Enumerable.Range(1, 60)
            .Select(i => new TransactionDetailModel { SeatId = "VIP_" + i.ToString("D2"), Price = 100000m })
            .ToList();
        var tx = new TransactionModel
        {
            TransactionId = 999,
            ShowtimeId = 101,
            MovieTitle = "Avengers",
            RoomName = "Phòng 1",
            StartTime = DateTime.Now.AddHours(3),
            BuyTime = DateTime.Now,
            TotalPrice = 6000000m,
            Details = manyDetails
        };

        TicketEmailModel model = TcpServer.BuildTicketEmailModel(service, userId, tx);
        Assert.NotNull(model);
        Assert.NotNull(model.QrPngBytes);
        Assert.True(model.QrPngBytes.Length > 100);
        Assert.Contains("COUNT:60", model.QrPayload);
    }

    [Fact]
    public async Task LoadBalancer_auto_spawns_server3_then_server4_sequentially_and_deduplicates_concurrent_calls()
    {
        var spawnedListeners = new List<TcpListener>();
        int launchCallCount = 0;

        try
        {
            var initialNodes = new List<BackendNode>
            {
                new BackendNode("Server-1", "127.0.0.1", 49101) { IsAlive = false },
                new BackendNode("Server-2", "127.0.0.1", 49102) { IsAlive = false }
            };

            var options = new AutoSpawnOptions
            {
                Enabled = true,
                BasePort = 49200,
                MaxAutoSpawnedServers = 5,
                MaxConsecutiveFailures = 3,
                CooldownSeconds = 0,
                StartupTimeoutMs = 3000,
                CustomProcessLauncher = (node, cliArgs) =>
                {
                    Interlocked.Increment(ref launchCallCount);
                    Assert.Contains("--autostart", cliArgs);
                    Assert.Contains("--id \"" + node.Name + "\"", cliArgs);

                    // Mở TcpListener thật tại cổng vừa được cấp để CheckNodeAliveAsync (TcpConnect) xác nhận ONLINE
                    var listener = new TcpListener(IPAddress.Loopback, node.Port);
                    listener.Start();
                    lock (spawnedListeners) spawnedListeners.Add(listener);
                    return true;
                }
            };

            var lb = new TcpLoadBalancer(0, initialNodes, healthCheckIntervalMs: 60000, useTlsPingProbe: false, autoSpawnOptions: options);

            // 1. Gọi đồng thời 8 luồng -> khóa SemaphoreSlim đảm bảo chỉ sinh ĐÚNG 1 Server-3
            Task<BackendNode>[] concurrentTasks = Enumerable.Range(0, 8)
                .Select(_ => lb.TryAutoSpawnBackupServerAsync("Test sập toàn cụm", CancellationToken.None))
                .ToArray();
            BackendNode[] results = await Task.WhenAll(concurrentTasks).WaitAsync(Loopback.Timeout);

            Assert.Equal(1, Volatile.Read(ref launchCallCount));
            Assert.Equal(1, lb.AutoSpawnedCount);
            Assert.All(results, n => Assert.NotNull(n));
            BackendNode server3 = results[0];
            Assert.Equal("Server-3", server3.Name);
            Assert.True(server3.IsAlive);

            // 2. Giả lập Server-3 cũng sập -> tự sinh tiếp Server-4 ở cổng kế tiếp
            server3.IsAlive = false;
            lock (spawnedListeners)
            {
                foreach (var l in spawnedListeners) { try { l.Stop(); } catch { } }
                spawnedListeners.Clear();
            }

            BackendNode server4 = await lb.TryAutoSpawnBackupServerAsync("Test Server-3 sập tiếp", CancellationToken.None).WaitAsync(Loopback.Timeout);
            Assert.NotNull(server4);
            Assert.Equal("Server-4", server4.Name);
            Assert.NotEqual(server3.Port, server4.Port);
            Assert.True(server4.IsAlive);
            Assert.Equal(2, lb.AutoSpawnedCount);
        }
        finally
        {
            lock (spawnedListeners)
            {
                foreach (var l in spawnedListeners) { try { l.Stop(); } catch { } }
            }
        }
    }

    [Fact]
    public async Task LoadBalancer_auto_spawn_circuit_breaker_stops_after_consecutive_failures()
    {
        int launchAttempts = 0;
        var nodes = new List<BackendNode>
        {
            new BackendNode("Server-1", "127.0.0.1", 49301) { IsAlive = false }
        };
        var options = new AutoSpawnOptions
        {
            Enabled = true,
            BasePort = 49310,
            MaxAutoSpawnedServers = 10,
            MaxConsecutiveFailures = 2,
            CooldownSeconds = 0,
            StartupTimeoutMs = 1500,
            CustomProcessLauncher = (node, cliArgs) =>
            {
                Interlocked.Increment(ref launchAttempts);
                return false; // Giả lập khởi chạy lỗi
            }
        };

        var lb = new TcpLoadBalancer(0, nodes, healthCheckIntervalMs: 60000, useTlsPingProbe: false, autoSpawnOptions: options);

        Assert.Null(await lb.TryAutoSpawnBackupServerAsync("Lỗi 1", CancellationToken.None).WaitAsync(Loopback.Timeout));
        Assert.Null(await lb.TryAutoSpawnBackupServerAsync("Lỗi 2", CancellationToken.None).WaitAsync(Loopback.Timeout));
        // Lần 3 phải bị Circuit Breaker chặn ngay mà không gọi launcher nữa
        Assert.Null(await lb.TryAutoSpawnBackupServerAsync("Lỗi 3 bị chặn", CancellationToken.None).WaitAsync(Loopback.Timeout));

        Assert.Equal(2, launchAttempts);
        Assert.Equal(2, lb.ConsecutiveSpawnFailures);
    }

    [Fact]
    public void RequestHandler_view_showtime_and_view_movie_return_cluster_viewer_counts()
    {
        var repo = new InMemoryBookingRepository();
        var service = new BookingService(repo, _ => { });
        var connMgr = new ConnectionManager();
        var tcpSrv = new TcpServer();

        var s1 = new ClientSession { ConnectionId = "c1", EndPoint = "127.0.0.1:1001", UserId = "u1" };
        var s2 = new ClientSession { ConnectionId = "c2", EndPoint = "127.0.0.1:1002", UserId = "u2" };
        int localShowtimeViewers = 0;
        int localMovieViewers = 0;

        var handler = new RequestHandler(
            service,
            "Server-1",
            _ => { },
            peerAuthToken: "CLUSTER-TOK",
            onViewShowtimeChanged: (sess, sid) => { sess.ViewingShowtimeId = sid; localShowtimeViewers = (s1.ViewingShowtimeId == 101 ? 1 : 0) + (s2.ViewingShowtimeId == 101 ? 1 : 0); },
            getShowtimeViewerCount: sid => (sid == 101 ? localShowtimeViewers : 0) + tcpSrv.GetTotalShowtimeViewerCount(sid),
            onViewMovieChanged: (sess, mid) => { sess.ViewingMovieId = mid; localMovieViewers = (s1.ViewingMovieId == 5 ? 1 : 0) + (s2.ViewingMovieId == 5 ? 1 : 0); },
            getMovieViewerCount: mid => (mid == 5 ? localMovieViewers : 0) + tcpSrv.GetTotalMovieViewerCount(mid),
            onRemoteWatchersSynced: remote => tcpSrv.HandleRemoteWatchersSynced(remote));

        // 1. Client 1 xem suất 101 & phim 5 -> count = 1
        string reqSt1 = JsonConvert.SerializeObject(new ProtocolMessage { MessageType = MessageTypes.VIEW_SHOWTIME, Data = JObject.FromObject(new ViewShowtimePayload { ShowtimeId = 101 }) });
        var respSt1 = JsonConvert.DeserializeObject<ProtocolMessage>(handler.HandleRawMessage(reqSt1, s1));
        Assert.Equal(ResponseStatus.SUCCESS, respSt1.Status);
        Assert.Equal(1, respSt1.GetData<ShowtimeWatchersPayload>().ViewerCount);

        string reqMv1 = JsonConvert.SerializeObject(new ProtocolMessage { MessageType = MessageTypes.VIEW_MOVIE, Data = JObject.FromObject(new ViewMoviePayload { MovieId = 5 }) });
        var respMv1 = JsonConvert.DeserializeObject<ProtocolMessage>(handler.HandleRawMessage(reqMv1, s1));
        Assert.Equal(ResponseStatus.SUCCESS, respMv1.Status);
        Assert.Equal(1, respMv1.GetData<MovieWatchersPayload>().ViewerCount);

        // 2. Client 2 từ Server-2 đồng bộ sang qua SERVER_SYNC_WATCHERS -> count tăng lên 2
        var badSync = JsonConvert.SerializeObject(new ProtocolMessage
        {
            MessageType = MessageTypes.SERVER_SYNC_WATCHERS,
            PeerToken = "WRONG-TOK",
            Data = JObject.FromObject(new PeerWatchersSyncPayload
            {
                SourceServerId = "Server-2",
                ShowtimeCounts = new Dictionary<int, int> { { 101, 1 } },
                MovieCounts = new Dictionary<int, int> { { 5, 1 } }
            })
        });
        var badResp = JsonConvert.DeserializeObject<ProtocolMessage>(handler.HandleRawMessage(badSync, new ClientSession { ConnectionId = "pbad", EndPoint = "127.0.0.1:8002" }));
        Assert.Equal(ResponseStatus.ERROR, badResp.Status);

        var goodSync = JsonConvert.SerializeObject(new ProtocolMessage
        {
            MessageType = MessageTypes.SERVER_SYNC_WATCHERS,
            PeerToken = "CLUSTER-TOK",
            Data = JObject.FromObject(new PeerWatchersSyncPayload
            {
                SourceServerId = "Server-2",
                ShowtimeCounts = new Dictionary<int, int> { { 101, 1 } },
                MovieCounts = new Dictionary<int, int> { { 5, 1 } }
            })
        });
        var goodResp = JsonConvert.DeserializeObject<ProtocolMessage>(handler.HandleRawMessage(goodSync, new ClientSession { ConnectionId = "pgood", EndPoint = "127.0.0.1:8002" }));
        Assert.Equal(ResponseStatus.SUCCESS, goodResp.Status);

        // Client 2 cục bộ cũng vào xem -> tổng toàn cụm = 2 local + 1 remote = 3
        var respSt2 = JsonConvert.DeserializeObject<ProtocolMessage>(handler.HandleRawMessage(reqSt1, s2));
        Assert.Equal(3, respSt2.GetData<ShowtimeWatchersPayload>().ViewerCount);
        var respMv2 = JsonConvert.DeserializeObject<ProtocolMessage>(handler.HandleRawMessage(reqMv1, s2));
        Assert.Equal(3, respMv2.GetData<MovieWatchersPayload>().ViewerCount);

        // Server-2 gửi snapshot trống (Client bên Server-2 đã thoát) -> giảm về 2
        tcpSrv.HandleRemoteWatchersSynced(new PeerWatchersSyncPayload { SourceServerId = "Server-2" });
        Assert.Equal(0, tcpSrv.GetTotalShowtimeViewerCount(101));
        Assert.Equal(0, tcpSrv.GetTotalMovieViewerCount(5));
        Assert.NotNull(connMgr);
    }
}
