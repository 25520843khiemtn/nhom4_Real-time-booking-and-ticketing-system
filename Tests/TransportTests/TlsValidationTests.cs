using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using nhom4_Real_time_booking_and_ticketing_system.Network;
using TicketBooking.LoadBalancer;
using TicketBooking.Server;
using TicketBooking.Shared;
using Xunit;

namespace TransportTests;

public class TlsValidationTests
{
    [Fact]
    public void Thumbprint_helper_normalizes_and_parses_multiple_entries()
    {
        var parsed = TlsValidationHelper.ParseThumbprints(
            "dd:0f:92 84-8c-18",
            "AABBCCDD11223344;DD0F92848C18, ee ff 00 11");

        Assert.Equal(3, parsed.Count);
        Assert.Contains("DD0F92848C18", parsed);
        Assert.Contains("AABBCCDD11223344", parsed);
        Assert.Contains("EEFF0011", parsed);
    }

    [Fact]
    public void Validate_server_certificate_enforces_modes_and_rejects_null_cert()
    {
        using var cert = CreateSelfSignedCert("CN=localhost");
        string thumb = cert.GetCertHashString();

        Assert.False(TlsValidationHelper.ValidateServerCertificate(null, SslPolicyErrors.None, TlsValidationMode.AnyCertificate, new[] { thumb }));
        Assert.True(TlsValidationHelper.ValidateServerCertificate(cert, SslPolicyErrors.RemoteCertificateChainErrors, TlsValidationMode.AnyCertificate, Array.Empty<string>()));

        Assert.True(TlsValidationHelper.ValidateServerCertificate(cert, SslPolicyErrors.RemoteCertificateChainErrors, TlsValidationMode.Thumbprint, new[] { "OTHER123", thumb.ToLowerInvariant() }));
        Assert.False(TlsValidationHelper.ValidateServerCertificate(cert, SslPolicyErrors.RemoteCertificateChainErrors, TlsValidationMode.Thumbprint, new[] { "OTHER123" }));

        Assert.False(TlsValidationHelper.ValidateServerCertificate(cert, SslPolicyErrors.RemoteCertificateChainErrors, TlsValidationMode.Chain, new[] { thumb }));
        Assert.True(TlsValidationHelper.ValidateServerCertificate(cert, SslPolicyErrors.None, TlsValidationMode.Chain, Array.Empty<string>()));

        Assert.True(TlsValidationHelper.ValidateServerCertificate(cert, SslPolicyErrors.None, TlsValidationMode.ChainOrThumbprint, Array.Empty<string>()));
        Assert.True(TlsValidationHelper.ValidateServerCertificate(cert, SslPolicyErrors.RemoteCertificateChainErrors, TlsValidationMode.ChainOrThumbprint, new[] { thumb }));
        Assert.False(TlsValidationHelper.ValidateServerCertificate(cert, SslPolicyErrors.RemoteCertificateChainErrors, TlsValidationMode.ChainOrThumbprint, new[] { "WRONG" }));
    }

    [Fact]
    public async Task Peer_sync_enforces_allowed_thumbprints_when_configured()
    {
        using var cert = CreateSelfSignedCert("CN=localhost");
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = Loopback.Port(listener);

        var logs = new System.Collections.Concurrent.ConcurrentQueue<string>();
        var mismatchMgr = new PeerSyncManager(
            "node-1",
            new[] { $"127.0.0.1:{port}" },
            logs.Enqueue,
            "secret",
            TlsValidationMode.Thumbprint,
            "00112233445566778899",
            "localhost");

        var payload = new SeatUpdatedPayload { ShowtimeId = 101, Reason = "HELD", Seat = new SeatModel { SeatId = "A1", Status = SeatStatus.Held } };

        var acceptMismatch = listener.AcceptTcpClientAsync();
        var sendMismatch = mismatchMgr.SyncSeatToPeersAsync(payload);
        string unexpectedPayload = null;
        using (var accepted = await acceptMismatch.WaitAsync(Loopback.Timeout))
        using (var tls = new SslStream(accepted.GetStream()))
        {
            try
            {
                await tls.AuthenticateAsServerAsync(cert, false, SslProtocols.Tls12, false).WaitAsync(Loopback.Timeout);
                using var reader = new StreamReader(tls, Encoding.UTF8, false, 1024, true);
                unexpectedPayload = await reader.ReadLineAsync().WaitAsync(Loopback.Timeout);
            }
            catch (Exception ex) when (ex is IOException || ex is AuthenticationException)
            {
            }
        }
        await sendMismatch.WaitAsync(Loopback.Timeout);
        Assert.Null(unexpectedPayload);
        Assert.Contains(logs, l => l.Contains("[PEER_SYNC]"));

        var matchMgr = new PeerSyncManager(
            "node-1",
            new[] { $"127.0.0.1:{port}" },
            _ => { },
            "secret",
            TlsValidationMode.Thumbprint,
            $"DEADBEAF;{cert.GetCertHashString()}",
            "localhost");

        var acceptMatch = listener.AcceptTcpClientAsync();
        var sendMatch = matchMgr.SyncSeatToPeersAsync(payload);
        using (var accepted = await acceptMatch.WaitAsync(Loopback.Timeout))
        using (var tls = new SslStream(accepted.GetStream()))
        {
            await tls.AuthenticateAsServerAsync(cert, false, SslProtocols.Tls12, false).WaitAsync(Loopback.Timeout);
            using var reader = new StreamReader(tls, Encoding.UTF8, false, 1024, true);
            string line = await reader.ReadLineAsync().WaitAsync(Loopback.Timeout);
            Assert.False(string.IsNullOrWhiteSpace(line));
        }
        await sendMatch.WaitAsync(Loopback.Timeout);
    }

    [Fact]
    public async Task Load_balancer_tls_ping_respects_allowed_node_thumbprints()
    {
        using var cert = CreateSelfSignedCert("CN=localhost");
        var certPath = Path.Combine(AppContext.BaseDirectory, $"lb-pin-{Guid.NewGuid():N}.pfx");
        File.WriteAllBytes(certPath, cert.Export(X509ContentType.Pfx, "test-only"));

        var server = new TcpServer();
        TcpLoadBalancer rejectingLb = null;
        TcpLoadBalancer matchingLb = null;
        try
        {
            server.Start("node-pin", "127.0.0.1", 0, "", null, certPath, "test-only");
            int port = Loopback.BoundPort(server);

            var deadNode = new BackendNode("node-pin", "127.0.0.1", port);
            rejectingLb = new TcpLoadBalancer(
                0,
                new() { deadNode },
                healthCheckIntervalMs: 500,
                useTlsPingProbe: true,
                tlsValidationMode: TlsValidationMode.Thumbprint,
                allowedNodeThumbprintsCsv: "FFFFFFFFFFFFFFFFFFFF",
                tlsTargetHost: "localhost");
            rejectingLb.Start();
            await Loopback.Until(() => !deadNode.IsAlive);
            rejectingLb.Stop();

            var okNode = new BackendNode("node-pin", "127.0.0.1", port);
            okNode.IsAlive = false;
            matchingLb = new TcpLoadBalancer(
                0,
                new() { okNode },
                healthCheckIntervalMs: 500,
                useTlsPingProbe: true,
                tlsValidationMode: TlsValidationMode.Thumbprint,
                allowedNodeThumbprintsCsv: $"AAAA;{cert.GetCertHashString()}",
                tlsTargetHost: "localhost");
            matchingLb.Start();
            await Loopback.Until(() => okNode.IsAlive);
        }
        finally
        {
            rejectingLb?.Stop();
            matchingLb?.Stop();
            server.Stop();
            if (File.Exists(certPath)) File.Delete(certPath);
        }
    }

    [Fact]
    public async Task Client_connection_supports_multi_thumbprint_ping_and_rejects_wrong_thumbprint()
    {
        using var cert = CreateSelfSignedCert("CN=localhost");
        var certPath = Path.Combine(AppContext.BaseDirectory, $"cli-test-{Guid.NewGuid():N}.pfx");
        File.WriteAllBytes(certPath, cert.Export(X509ContentType.Pfx, "test-only"));

        var server = new TcpServer();
        try
        {
            server.Start("cli-node", "127.0.0.1", 0, "", null, certPath, "test-only");
            int port = Loopback.BoundPort(server);

            using (var badClient = new ClientConnection())
            {
                await Assert.ThrowsAnyAsync<AuthenticationException>(() =>
                    badClient.ConnectAsync("127.0.0.1", port, "0000111122223333", TlsValidationMode.Thumbprint, "localhost", 3000, 0));
                Assert.False(badClient.IsConnected);
            }

            using var goodClient = new ClientConnection();
            await goodClient.ConnectAsync(
                "127.0.0.1",
                port,
                $"DEAD0000; {cert.GetCertHashString()}",
                TlsValidationMode.ChainOrThumbprint,
                "localhost",
                3000,
                10);
            Assert.True(goodClient.IsConnected);

            var pong = await goodClient.SendRequestAsync(new ProtocolMessage { MessageType = MessageTypes.PING }, 5);
            Assert.Equal(ResponseStatus.SUCCESS, pong.Status);
            Assert.Equal("cli-node", pong.ServerId);

            goodClient.Dispose();
            await Assert.ThrowsAsync<ObjectDisposedException>(() =>
                goodClient.SendRequestAsync(new ProtocolMessage { MessageType = MessageTypes.PING }));
        }
        finally
        {
            server.Stop();
            if (File.Exists(certPath)) File.Delete(certPath);
        }
    }

    [Fact]
    public async Task Client_connection_times_out_when_tls_handshake_stalls()
    {
        using var silentListener = new TcpListener(IPAddress.Loopback, 0);
        silentListener.Start();
        int port = Loopback.Port(silentListener);

        using var serverHoldTask = silentListener.AcceptTcpClientAsync();
        using var client = new ClientConnection();

        var ex = await Assert.ThrowsAsync<TimeoutException>(() =>
            client.ConnectAsync("127.0.0.1", port, "DD0F92848C18C81BFFDF225F3D35B253ED88EB8E", TlsValidationMode.Thumbprint, "localhost", 500, 0));

        Assert.False(client.IsConnected);
        Assert.Contains("TLS", ex.Message);

        using var accepted = await serverHoldTask.WaitAsync(Loopback.Timeout);
    }

    [Fact]
    public void BackendNode_tracks_active_total_connections_and_probe_latency_safely()
    {
        var n1 = new BackendNode("Server-1", "127.0.0.1", 8001);
        var n2 = new BackendNode("Server-2", "127.0.0.1", 8002) { IsAlive = false };

        n1.IncrementConnections();
        n1.IncrementConnections();
        n1.DecrementConnections();
        n1.RecordProbeLatency(14);
        n2.RecordProbeLatency(-1);

        Assert.Equal(1, n1.ActiveConnections);
        Assert.Equal(2, n1.TotalHandledConnections);
        Assert.Equal(14, n1.LastProbeMs);
        Assert.Equal(-1, n2.LastProbeMs);

        var lb = new TcpLoadBalancer(0, new List<BackendNode> { n1, n2 });
        lb.PrintStatusDashboard();
    }

    private static X509Certificate2 CreateSelfSignedCert(string subjectName)
    {
        using var rsa = RSA.Create(2048);
        var req = new CertificateRequest(subjectName, rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var generated = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddHours(1));
        return new X509Certificate2(generated.Export(X509ContentType.Pfx, "test-only"), "test-only", X509KeyStorageFlags.Exportable);
    }
}
