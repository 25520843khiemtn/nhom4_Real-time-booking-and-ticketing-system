using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Newtonsoft.Json.Linq;
using nhom4_Real_time_booking_and_ticketing_system.Network;
using TicketBooking.Server;
using TicketBooking.Shared;
using Xunit;

namespace TransportTests;

public class PaymentQrTests
{
    [Fact]
    public void Qr_encoder_produces_valid_iso_matrix_and_bch_bits()
    {
        Assert.Equal(0x5412, QrCodeEncoder.ComputeFormatBitsForLevelM(0));
        Assert.Equal(0x07C94, QrCodeEncoder.ComputeVersionBits(7));
        Assert.Equal(0x085BC, QrCodeEncoder.ComputeVersionBits(8));
        Assert.Equal(0x09A99, QrCodeEncoder.ComputeVersionBits(9));
        Assert.Equal(0x0A4D3, QrCodeEncoder.ComputeVersionBits(10));

        bool[,] matrix = QrCodeEncoder.Encode("http://192.168.1.10:9001/pay/a1b2c3d4e5f6a7b8c9d0e1f2");
        int size = matrix.GetLength(0);
        Assert.Equal(size, matrix.GetLength(1));
        Assert.True(size >= 21 && (size - 17) % 4 == 0);

        // Kiểm tra 3 Finder Patterns (tâm tối 3x3 và viền ngoài 7x7)
        AssertFinder(matrix, 0, 0);
        AssertFinder(matrix, size - 7, 0);
        AssertFinder(matrix, 0, size - 7);

        // Dark module cố định ở (8, size - 8)
        Assert.True(matrix[size - 8, 8]);
    }

    [Fact]
    public async Task Qr_payment_end_to_end_confirm_completes_purchase_and_pushes_paid_to_client()
    {
        using var cert = CreateTestCert();
        string certPath = Path.Combine(AppContext.BaseDirectory, $"qr-ok-{Guid.NewGuid():N}.pfx");
        File.WriteAllBytes(certPath, cert.Export(X509ContentType.Pfx, "test-only"));

        var server = new TcpServer();
        try
        {
            server.Start("qr-node-1", "127.0.0.1", 0, "", null, certPath, "test-only");
            int tcpPort = Loopback.BoundPort(server);
            int httpPort = server.PaymentHttpPort;
            Assert.True(httpPort > 0);

            using var client = new ClientConnection();
            var pushed = new TaskCompletionSource<ProtocolMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
            client.MessageReceived += msg =>
            {
                if (msg != null && msg.MessageType == MessageTypes.PAYMENT_UPDATED)
                    pushed.TrySetResult(msg);
            };

            await client.ConnectAsync("127.0.0.1", tcpPort, cert.GetCertHashString(), TlsValidationMode.Thumbprint, "localhost", 5000, 0);

            var loginResp = await client.SendRequestAsync(new ProtocolMessage
            {
                MessageType = MessageTypes.LOGIN,
                Data = JObject.FromObject(new LoginPayload { Username = "khiem", Password = Base64Helper.Encode("123456") })
            });
            Assert.Equal(ResponseStatus.SUCCESS, loginResp.Status);

            foreach (string seatId in new[] { "A1", "A2" })
            {
                var holdResp = await client.SendRequestAsync(new ProtocolMessage
                {
                    MessageType = MessageTypes.HOLD_SEAT,
                    Data = JObject.FromObject(new SeatActionPayload { ShowtimeId = 101, SeatId = seatId })
                });
                Assert.Equal(ResponseStatus.SUCCESS, holdResp.Status);
            }

            var createResp = await client.SendRequestAsync(new ProtocolMessage
            {
                MessageType = MessageTypes.CREATE_PAYMENT_QR,
                Data = JObject.FromObject(new CreatePaymentQrPayload { ShowtimeId = 101, SeatIds = new List<string> { "A2", "A1" } })
            });
            Assert.Equal(ResponseStatus.SUCCESS, createResp.Status);

            var qrInfo = createResp.GetData<PaymentQrInfoModel>();
            Assert.NotNull(qrInfo);
            Assert.Equal(PaymentQrStatus.PENDING, qrInfo.Status);
            Assert.Equal(170000m, qrInfo.TotalPrice);
            Assert.Contains("/pay/" + qrInfo.PaymentToken, qrInfo.PaymentUrl);

            using var http = new HttpClient();
            string getUrl = $"http://127.0.0.1:{httpPort}/pay/{qrInfo.PaymentToken}";
            string formHtml = await http.GetStringAsync(getUrl).WaitAsync(Loopback.Timeout);
            Assert.Contains("Lật Mặt 8", formHtml);
            Assert.Contains("A1, A2", formHtml);
            Assert.Contains("Xác nhận thanh toán", formHtml);
            Assert.Contains("Hủy thanh toán", formHtml);

            var confirmResp = await http.PostAsync($"http://127.0.0.1:{httpPort}/pay/{qrInfo.PaymentToken}/confirm", new StringContent("")).WaitAsync(Loopback.Timeout);
            Assert.Equal(HttpStatusCode.OK, confirmResp.StatusCode);
            string confirmHtml = await confirmResp.Content.ReadAsStringAsync();
            Assert.Contains("Thanh toán thành công", confirmHtml);

            // Client WinForms nhận push real-time PAYMENT_UPDATED
            ProtocolMessage pushMsg = await pushed.Task.WaitAsync(Loopback.Timeout);
            var paidInfo = pushMsg.GetData<PaymentQrInfoModel>();
            Assert.Equal(PaymentQrStatus.PAID, paidInfo.Status);
            Assert.NotNull(paidInfo.Transaction);
            Assert.Equal(170000m, paidInfo.Transaction.TotalPrice);
            Assert.Equal(2, paidInfo.Seats.Count);
            Assert.All(paidInfo.Seats, s => Assert.Equal(SeatStatus.Sold, s.Status));

            // Chống bấm đúp confirm lần 2: lịch sử vẫn chỉ có đúng 1 giao dịch
            var dupConfirm = await http.PostAsync($"http://127.0.0.1:{httpPort}/pay/{qrInfo.PaymentToken}/confirm", new StringContent("")).WaitAsync(Loopback.Timeout);
            Assert.Equal(HttpStatusCode.OK, dupConfirm.StatusCode);

            var historyResp = await client.SendRequestAsync(new ProtocolMessage { MessageType = MessageTypes.GET_HISTORY });
            var txs = historyResp.GetData<List<TransactionModel>>();
            Assert.Single(txs);
        }
        finally
        {
            server.Stop();
            if (File.Exists(certPath)) File.Delete(certPath);
        }
    }

    [Fact]
    public async Task Qr_payment_end_to_end_cancel_pushes_cancelled_and_keeps_held_seats()
    {
        using var cert = CreateTestCert();
        string certPath = Path.Combine(AppContext.BaseDirectory, $"qr-cancel-{Guid.NewGuid():N}.pfx");
        File.WriteAllBytes(certPath, cert.Export(X509ContentType.Pfx, "test-only"));

        var server = new TcpServer();
        try
        {
            server.Start("qr-node-2", "127.0.0.1", 0, "", null, certPath, "test-only");
            int tcpPort = Loopback.BoundPort(server);
            int httpPort = server.PaymentHttpPort;

            using var client = new ClientConnection();
            var pushed = new TaskCompletionSource<ProtocolMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
            client.MessageReceived += msg =>
            {
                if (msg != null && msg.MessageType == MessageTypes.PAYMENT_UPDATED)
                    pushed.TrySetResult(msg);
            };

            await client.ConnectAsync("127.0.0.1", tcpPort, cert.GetCertHashString(), TlsValidationMode.Thumbprint, "localhost", 5000, 0);

            await client.SendRequestAsync(new ProtocolMessage
            {
                MessageType = MessageTypes.LOGIN,
                Data = JObject.FromObject(new LoginPayload { Username = "hanh", Password = Base64Helper.Encode("123456") })
            });

            await client.SendRequestAsync(new ProtocolMessage
            {
                MessageType = MessageTypes.HOLD_SEAT,
                Data = JObject.FromObject(new SeatActionPayload { ShowtimeId = 101, SeatId = "B1" })
            });

            var createResp = await client.SendRequestAsync(new ProtocolMessage
            {
                MessageType = MessageTypes.CREATE_PAYMENT_QR,
                Data = JObject.FromObject(new CreatePaymentQrPayload { ShowtimeId = 101, SeatIds = new List<string> { "B1" } })
            });
            var qrInfo = createResp.GetData<PaymentQrInfoModel>();

            using var http = new HttpClient();
            var cancelResp = await http.PostAsync($"http://127.0.0.1:{httpPort}/pay/{qrInfo.PaymentToken}/cancel", new StringContent("")).WaitAsync(Loopback.Timeout);
            Assert.Equal(HttpStatusCode.OK, cancelResp.StatusCode);

            ProtocolMessage pushMsg = await pushed.Task.WaitAsync(Loopback.Timeout);
            var cancelledInfo = pushMsg.GetData<PaymentQrInfoModel>();
            Assert.Equal(PaymentQrStatus.CANCELLED, cancelledInfo.Status);

            // Phương án A: Ghế B1 vẫn đang được giữ bởi hanh
            var seatsResp = await client.SendRequestAsync(new ProtocolMessage
            {
                MessageType = MessageTypes.GET_SEATS,
                Data = JObject.FromObject(new GetSeatsPayload { ShowtimeId = 101 })
            });
            var seatB1 = seatsResp.GetData<List<SeatModel>>().Single(s => s.SeatId == "B1");
            Assert.Equal(SeatStatus.Held, seatB1.Status);
            Assert.Equal("hanh", seatB1.LockedBy);
        }
        finally
        {
            server.Stop();
            if (File.Exists(certPath)) File.Delete(certPath);
        }
    }

    [Fact]
    public async Task Qr_payment_rejects_unauthenticated_and_unheld_seats()
    {
        var repo = new InMemoryBookingRepository();
        var service = new BookingService(repo, _ => { });
        var qrMgr = new PaymentQrManager(service, _ => { });
        var handler = new RequestHandler(service, "test-node", _ => { }, null, 0, 0, qrMgr, () => "http://127.0.0.1:9001");

        var anonReq = ProtocolMessage.CreateResponse(
            MessageTypes.CREATE_PAYMENT_QR,
            "req-1",
            null,
            new CreatePaymentQrPayload { ShowtimeId = 101, SeatIds = new List<string> { "A1" } });
        var anonResp = Newtonsoft.Json.JsonConvert.DeserializeObject<ProtocolMessage>(
            await handler.HandleRawMessageAsync(Newtonsoft.Json.JsonConvert.SerializeObject(anonReq), new ClientSession()));
        Assert.Equal(ResponseStatus.ERROR, anonResp.Status);

        var unheldResp = Newtonsoft.Json.JsonConvert.DeserializeObject<ProtocolMessage>(
            await handler.HandleRawMessageAsync(Newtonsoft.Json.JsonConvert.SerializeObject(anonReq), new ClientSession { UserId = "khiem", ConnectionId = "c1" }));
        Assert.Equal(ResponseStatus.ERROR, unheldResp.Status);
    }

    private static void AssertFinder(bool[,] m, int x0, int y0)
    {
        for (int dy = 0; dy < 7; dy++)
        {
            for (int dx = 0; dx < 7; dx++)
            {
                bool expectedDark = dx == 0 || dx == 6 || dy == 0 || dy == 6 || (dx >= 2 && dx <= 4 && dy >= 2 && dy <= 4);
                Assert.Equal(expectedDark, m[y0 + dy, x0 + dx]);
            }
        }
    }

    private static X509Certificate2 CreateTestCert()
    {
        using var rsa = RSA.Create(2048);
        var req = new CertificateRequest("CN=localhost", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var generated = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddHours(1));
        return new X509Certificate2(generated.Export(X509ContentType.Pfx, "test-only"), "test-only", X509KeyStorageFlags.Exportable);
    }
}
