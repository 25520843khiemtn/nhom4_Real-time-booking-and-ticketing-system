using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Newtonsoft.Json;
using TicketBooking.Server;
using TicketBooking.Shared;
using Xunit;

namespace TransportTests;

public class TlsTransportTests
{
    [Fact]
    public async Task Tcp_server_tls12_handles_multiple_correlated_lines_and_disconnects_cleanly()
    {
        using var certificate = Certificate();
        var path = Path.Combine(AppContext.BaseDirectory, $"test-{Guid.NewGuid():N}.pfx");
        File.WriteAllBytes(path, certificate.Export(X509ContentType.Pfx, "test-only"));
        var server = new TcpServer();
        var counts = new System.Collections.Concurrent.ConcurrentQueue<int>();
        server.OnClientCountChanged += counts.Enqueue;
        try
        {
            server.Start("transport-test", "127.0.0.1", 0, "", null, path, "test-only");
            using (var client = await Loopback.Connect(Loopback.BoundPort(server)))
            using (var tls = new SslStream(client.GetStream(), false, (_, cert, _, _) =>
                cert != null && cert.GetCertHashString() == certificate.GetCertHashString()))
            {
                await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
                {
                    TargetHost = "localhost", EnabledSslProtocols = SslProtocols.Tls12,
                    CertificateRevocationCheckMode = X509RevocationMode.NoCheck
                }).WaitAsync(Loopback.Timeout);
                Assert.Equal(SslProtocols.Tls12, tls.SslProtocol);
                using var writer = new StreamWriter(tls, new UTF8Encoding(false), 1024, true) { AutoFlush = true };
                using var reader = new StreamReader(tls, Encoding.UTF8, false, 1024, true);
                await writer.WriteLineAsync(" ").WaitAsync(Loopback.Timeout);
                foreach (var id in new[] { "tls-1", "tls-2" })
                {
                    await writer.WriteLineAsync(JsonConvert.SerializeObject(
                        ProtocolMessage.CreateResponse(MessageTypes.PING, id, null, null))).WaitAsync(Loopback.Timeout);
                    var response = JsonConvert.DeserializeObject<ProtocolMessage>(await reader.ReadLineAsync().WaitAsync(Loopback.Timeout));
                    Assert.Equal(id, response.RequestId);
                    Assert.Equal(ResponseStatus.SUCCESS, response.Status);
                    Assert.Equal("transport-test", response.ServerId);
                }
                Assert.Contains(1, counts);
            }
            await Loopback.Until(() => counts.LastOrDefault(-1) == 0);
        }
        finally { server.Stop(); File.Delete(path); }
    }

    [Fact]
    public async Task Peer_sync_sends_real_tls_json_with_source_identity_and_payload()
    {
        using var certificate = Certificate();
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var manager = new PeerSyncManager("source-node", new[] { $"127.0.0.1:{Loopback.Port(listener)}" }, _ => { });
        var payload = new SeatUpdatedPayload { ShowtimeId = 101, Reason = "HELD", Seat = new SeatModel { SeatId = "A1", Status = SeatStatus.Held } };
        var sending = manager.SyncSeatToPeersAsync(payload);
        using var accepted = await listener.AcceptTcpClientAsync().WaitAsync(Loopback.Timeout);
        using var tls = new SslStream(accepted.GetStream());
        await tls.AuthenticateAsServerAsync(certificate, false, SslProtocols.Tls12, false).WaitAsync(Loopback.Timeout);
        using var reader = new StreamReader(tls, Encoding.UTF8, false, 1024, true);
        var message = JsonConvert.DeserializeObject<ProtocolMessage>(await reader.ReadLineAsync().WaitAsync(Loopback.Timeout));
        await sending.WaitAsync(Loopback.Timeout);
        Assert.Equal(MessageTypes.SERVER_SYNC_SEAT, message.MessageType);
        Assert.Equal("source-node", message.ServerId);
        Assert.False(string.IsNullOrWhiteSpace(message.RequestId));
        var received = message.GetData<SeatUpdatedPayload>();
        Assert.Equal(101, received.ShowtimeId);
        Assert.Equal("A1", received.Seat.SeatId);
        Assert.Equal(SeatStatus.Held, received.Seat.Status);
        Assert.Equal("HELD", received.Reason);
    }

    [Fact]
    public async Task Multi_session_disconnect_preserves_hold_until_last_session_closes_and_shutdown_keeps_seats()
    {
        using var certificate = Certificate();
        var path = Path.Combine(AppContext.BaseDirectory, $"test-{Guid.NewGuid():N}.pfx");
        File.WriteAllBytes(path, certificate.Export(X509ContentType.Pfx, "test-only"));
        var server = new TcpServer();
        var logs = new System.Collections.Concurrent.ConcurrentQueue<string>();
        server.OnLog += logs.Enqueue;
        try
        {
            server.Start("multi-session-test", "127.0.0.1", 0, "", null, path, "test-only");
            int port = Loopback.BoundPort(server);

            var secondClient = await Loopback.Connect(port);
            using var secondTls = await AuthenticateAsync(secondClient, certificate);
            using var secondWriter = new StreamWriter(secondTls, new UTF8Encoding(false), 1024, true) { AutoFlush = true };
            using var secondReader = new StreamReader(secondTls, Encoding.UTF8, false, 1024, true);

            await SendAndReadAsync(secondWriter, secondReader, MessageTypes.LOGIN, new LoginPayload { Username = "khiem", Password = Base64Helper.Encode("123456") });

            using (var firstClient = await Loopback.Connect(port))
            using (var firstTls = await AuthenticateAsync(firstClient, certificate))
            using (var firstWriter = new StreamWriter(firstTls, new UTF8Encoding(false), 1024, true) { AutoFlush = true })
            using (var firstReader = new StreamReader(firstTls, Encoding.UTF8, false, 1024, true))
            {
                await SendAndReadAsync(firstWriter, firstReader, MessageTypes.LOGIN, new LoginPayload { Username = "khiem", Password = Base64Helper.Encode("123456") });
                var holdResp = await SendAndReadAsync(firstWriter, firstReader, MessageTypes.HOLD_SEAT, new SeatActionPayload { ShowtimeId = 101, SeatId = "A1" });
                Assert.Equal(ResponseStatus.SUCCESS, holdResp.Status);
            }

            // Đợi nhẹ để Server xử lý xong đóng kết nối của phiên 1
            await Task.Delay(150);
            var seatsAfterFirstClose = await SendAndReadAsync(secondWriter, secondReader, MessageTypes.GET_SEATS, new GetSeatsPayload { ShowtimeId = 101 });
            var a1StillHeld = seatsAfterFirstClose.GetData<List<SeatModel>>().Single(s => s.SeatId == "A1");
            Assert.Equal(SeatStatus.Held, a1StillHeld.Status);
            Assert.Equal("khiem", a1StillHeld.LockedBy);
            Assert.DoesNotContain(logs, l => l.Contains("[DISCONNECT]"));

            // Đóng nốt phiên cuối -> ghế mới tự động nhả
            secondClient.Dispose();
            await Loopback.Until(() => logs.Any(l => l.Contains("[DISCONNECT]") && l.Contains("A1")));

            // Kiểm tra server.Stop() (failover shutdown) không gọi ReleaseSeatsByUser làm nhả ghế
            using var thirdClient = await Loopback.Connect(port);
            using var thirdTls = await AuthenticateAsync(thirdClient, certificate);
            using var thirdWriter = new StreamWriter(thirdTls, new UTF8Encoding(false), 1024, true) { AutoFlush = true };
            using var thirdReader = new StreamReader(thirdTls, Encoding.UTF8, false, 1024, true);
            await SendAndReadAsync(thirdWriter, thirdReader, MessageTypes.LOGIN, new LoginPayload { Username = "hanh", Password = Base64Helper.Encode("123456") });
            var holdA2 = await SendAndReadAsync(thirdWriter, thirdReader, MessageTypes.HOLD_SEAT, new SeatActionPayload { ShowtimeId = 101, SeatId = "A2" });
            Assert.Equal(ResponseStatus.SUCCESS, holdA2.Status);

            server.Stop();
            await Task.Delay(150);
            Assert.DoesNotContain(logs, l => l.Contains("[DISCONNECT]") && l.Contains("A2"));
        }
        finally
        {
            server.Stop();
            if (File.Exists(path)) File.Delete(path);
        }
    }

    private static async Task<SslStream> AuthenticateAsync(TcpClient client, X509Certificate2 certificate)
    {
        var tls = new SslStream(client.GetStream(), false, (_, cert, _, _) =>
            cert != null && cert.GetCertHashString() == certificate.GetCertHashString());
        await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
        {
            TargetHost = "localhost",
            EnabledSslProtocols = SslProtocols.Tls12,
            CertificateRevocationCheckMode = X509RevocationMode.NoCheck
        }).WaitAsync(Loopback.Timeout);
        return tls;
    }

    private static async Task<ProtocolMessage> SendAndReadAsync(StreamWriter writer, StreamReader reader, string type, object data)
    {
        var req = ProtocolMessage.CreateResponse(type, Guid.NewGuid().ToString(), null, data);
        await writer.WriteLineAsync(JsonConvert.SerializeObject(req)).WaitAsync(Loopback.Timeout);
        while (true)
        {
            string line = await reader.ReadLineAsync().WaitAsync(Loopback.Timeout);
            var msg = JsonConvert.DeserializeObject<ProtocolMessage>(line);
            if (msg != null && msg.RequestId == req.RequestId) return msg;
        }
    }

    private static X509Certificate2 Certificate()
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=localhost", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var generated = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddHours(1));
        // Reimport gives Windows Schannel a persisted key handle (ephemeral RSA is unsupported).
        return new X509Certificate2(generated.Export(X509ContentType.Pfx, "test-only"), "test-only", X509KeyStorageFlags.Exportable);
    }
}
