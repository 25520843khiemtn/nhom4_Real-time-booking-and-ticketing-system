using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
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
}
