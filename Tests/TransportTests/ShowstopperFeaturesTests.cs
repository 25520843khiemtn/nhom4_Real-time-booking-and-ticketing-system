using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TicketBooking.Server;
using TicketBooking.Shared;
using Xunit;

namespace TransportTests;

public class ShowstopperFeaturesTests
{
    [Fact]
    public void MovieChatHub_stores_bounded_history_deduplicates_remote_and_rejects_empty()
    {
        var hub = new MovieChatHub();

        Assert.False(hub.TryAddLocalMessage(1, "khiem", "Khiêm", "   ", true, out _, out var err));
        Assert.NotNull(err);

        for (int i = 1; i <= 55; i++)
        {
            Assert.True(hub.TryAddLocalMessage(1, "khiem", "Khiêm", "Tin số " + i, true, out var created, out _));
            Assert.True(created.HasPurchasedTicket);
        }

        var history = hub.GetHistory(1);
        Assert.Equal(50, history.Count);
        Assert.Equal("Tin số 55", history.Last().Message);

        // Không nhân đôi tin sync trùng MessageId
        var dup = history.Last();
        Assert.False(hub.TryAddRemoteMessage(dup));
    }

    [Fact]
    public void RequestHandler_handles_view_showtime_and_movie_chat_room()
    {
        var repo = new InMemoryBookingRepository();
        var service = new BookingService(repo, _ => { });
        var chatHub = new MovieChatHub();
        int? lastViewedShowtime = null;
        MovieChatMessageModel broadcastedChat = null;

        var handler = new RequestHandler(
            service,
            "srv-test",
            _ => { },
            movieChatHub: chatHub,
            onViewShowtimeChanged: (s, showId) => lastViewedShowtime = showId,
            onMovieChatPosted: (m, local) => broadcastedChat = m);

        var session = new ClientSession { ConnectionId = "c1", EndPoint = "127.0.0.1:1111", UserId = "khiem" };

        // 1. Live Presence VIEW_SHOWTIME
        string viewReq = JsonConvert.SerializeObject(new ProtocolMessage
        {
            MessageType = MessageTypes.VIEW_SHOWTIME,
            Data = JObject.FromObject(new ViewShowtimePayload { ShowtimeId = 101 })
        });
        var viewResp = JsonConvert.DeserializeObject<ProtocolMessage>(handler.HandleRawMessage(viewReq, session));
        Assert.Equal(ResponseStatus.SUCCESS, viewResp.Status);
        Assert.Equal(101, lastViewedShowtime);

        // 2. Mua vé phim 1 để kiểm tra huy hiệu HasPurchasedTicket khi chat
        Assert.True(service.HoldSeat("khiem", 101, "A1", out _, out _));
        Assert.True(service.BuyTickets("khiem", 101, new List<string> { "A1" }, out _, out _, out _));

        // 3. Gửi tin chat phim 1
        string chatReq = JsonConvert.SerializeObject(new ProtocolMessage
        {
            MessageType = MessageTypes.SEND_MOVIE_CHAT,
            Data = JObject.FromObject(new SendMovieChatPayload { MovieId = 1, Message = "Phim này hay quá!" })
        });
        var chatResp = JsonConvert.DeserializeObject<ProtocolMessage>(handler.HandleRawMessage(chatReq, session));
        Assert.Equal(ResponseStatus.SUCCESS, chatResp.Status);
        Assert.NotNull(broadcastedChat);
        Assert.True(broadcastedChat.HasPurchasedTicket);
        Assert.Equal("Phim này hay quá!", broadcastedChat.Message);

        // 4. JOIN_MOVIE_CHAT trả lại lịch sử chứa tin vừa gửi
        string joinReq = JsonConvert.SerializeObject(new ProtocolMessage
        {
            MessageType = MessageTypes.JOIN_MOVIE_CHAT,
            Data = JObject.FromObject(new MovieChatJoinPayload { MovieId = 1 })
        });
        var joinResp = JsonConvert.DeserializeObject<ProtocolMessage>(handler.HandleRawMessage(joinReq, session));
        Assert.Equal(ResponseStatus.SUCCESS, joinResp.Status);
        var msgs = joinResp.Data?["Messages"]?.ToObject<List<MovieChatMessageModel>>();
        Assert.Single(msgs);
        Assert.Equal("Phim này hay quá!", msgs[0].Message);
    }

    [Fact]
    public async Task PaymentHttpServer_serves_live_lobby_showboard_html_and_json_api()
    {
        var repo = new InMemoryBookingRepository();
        var service = new BookingService(repo, _ => { });
        var qrManager = new PaymentQrManager(service, _ => { });

        var sampleBoard = new List<LobbyShowtimeItemModel>
        {
            new LobbyShowtimeItemModel
            {
                ShowtimeId = 101,
                MovieId = 1,
                MovieTitle = "Lật Mặt 8: Vòng Tay Nắng",
                Genre = "Hành động / Gia đình",
                AgeRating = "T13",
                DurationMinutes = 135,
                RoomName = "Phòng 01",
                StartTime = DateTime.Today.AddHours(19),
                TicketPrice = 85000m,
                TotalSeats = 48,
                AvailableSeats = 8,
                HeldSeats = 2,
                SoldSeats = 38
            }
        };

        var http = new PaymentHttpServer(qrManager, _ => { }, null, () => sampleBoard);
        http.Start(0);
        try
        {
            using var client = new HttpClient();
            string baseUrl = "http://127.0.0.1:" + http.BoundPort;

            var htmlResp = await client.GetAsync(baseUrl + "/board");
            Assert.True(htmlResp.IsSuccessStatusCode);
            string html = await htmlResp.Content.ReadAsStringAsync();
            Assert.Contains("LỊCH CHIẾU TRỰC TUYẾN", html);
            Assert.Contains("/api/board", html);

            var apiResp = await client.GetAsync(baseUrl + "/api/board");
            Assert.True(apiResp.IsSuccessStatusCode);
            string json = await apiResp.Content.ReadAsStringAsync();
            Assert.Contains("Lật Mặt 8", json);
            Assert.Contains("\"AvailableSeats\":8", json);
        }
        finally
        {
            http.Stop();
        }
    }

    [Fact]
    public void TcpServer_packet_trace_masks_passwords_otp_and_peer_tokens()
    {
        string raw = "{\"MessageType\":\"LOGIN\",\"PeerToken\":\"secret-cluster\",\"Data\":{\"Username\":\"khiem\",\"Password\":\"MTIzNDU2\",\"OtpCode\":\"654321\"}}";
        string masked = TcpServer.MaskSensitiveJson(raw);

        Assert.DoesNotContain("MTIzNDU2", masked);
        Assert.DoesNotContain("654321", masked);
        Assert.DoesNotContain("secret-cluster", masked);
        Assert.Contains("\"Username\":\"khiem\"", masked);
        Assert.Contains("\"Password\":\"***\"", masked);
    }
}
