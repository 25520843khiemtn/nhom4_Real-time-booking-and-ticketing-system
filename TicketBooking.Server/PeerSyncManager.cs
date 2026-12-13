using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using TicketBooking.Shared;

namespace TicketBooking.Server
{
    public class PeerNode
    {
        public string Host { get; set; }
        public int Port { get; set; }
        public bool IsOnline { get; set; }
        public long LastLatencyMs { get; set; }
        public DateTime? LastCheckedAt { get; set; }
        public long TotalSyncedPackets { get; set; }

        public PeerNode()
        {
            LastLatencyMs = -1;
        }

        public override string ToString() { return $"{Host}:{Port}"; }
    }

    public class PeerSyncManager
    {
        private readonly string _serverId;
        private readonly List<PeerNode> _peers = new List<PeerNode>();
        private readonly Action<string> _log;
        private readonly string _peerAuthToken;
        private readonly SemaphoreSlim _syncOrderLock = new SemaphoreSlim(1, 1);
        private readonly TlsValidationMode _tlsValidationMode;
        private readonly List<string> _allowedThumbprints;
        private readonly string _tlsTargetHost;

        public PeerSyncManager(
            string serverId,
            IEnumerable<string> peerEndpoints,
            Action<string> logCallback,
            string peerAuthToken = null,
            TlsValidationMode tlsValidationMode = TlsValidationMode.AnyCertificate,
            string allowedPeerThumbprintsCsv = null,
            string tlsTargetHost = "localhost")
        {
            _serverId = serverId;
            _log = logCallback;
            _peerAuthToken = peerAuthToken;
            _tlsValidationMode = tlsValidationMode;
            _allowedThumbprints = TlsValidationHelper.ParseThumbprints(allowedPeerThumbprintsCsv);
            _tlsTargetHost = string.IsNullOrWhiteSpace(tlsTargetHost) ? null : tlsTargetHost.Trim();

            if (peerEndpoints != null)
            {
                foreach (string raw in peerEndpoints)
                {
                    string item = raw.Trim();
                    if (string.IsNullOrEmpty(item)) continue;

                    string[] parts = item.Split(':');
                    int port;
                    if (parts.Length == 2 && int.TryParse(parts[1], out port))
                    {
                        _peers.Add(new PeerNode { Host = parts[0].Trim(), Port = port });
                    }
                    else if (parts.Length == 1 && int.TryParse(parts[0], out port))
                    {
                        _peers.Add(new PeerNode { Host = "127.0.0.1", Port = port });
                    }
                }
            }
        }

        public List<PeerNode> GetPeerSnapshots()
        {
            return _peers.Select(p => new PeerNode
            {
                Host = p.Host,
                Port = p.Port,
                IsOnline = p.IsOnline,
                LastLatencyMs = p.LastLatencyMs,
                LastCheckedAt = p.LastCheckedAt,
                TotalSyncedPackets = p.TotalSyncedPackets
            }).ToList();
        }

        public async Task SyncSeatToPeersAsync(SeatUpdatedPayload payload)
        {
            if (_peers.Count == 0 || payload == null) return;
            await BroadcastPeerProtocolAsync(MessageTypes.SERVER_SYNC_SEAT, payload, logError: true);
        }

        public async Task SyncChatToPeersAsync(MovieChatMessageModel chatMessage)
        {
            if (_peers.Count == 0 || chatMessage == null) return;
            await BroadcastPeerProtocolAsync(MessageTypes.SERVER_SYNC_CHAT, chatMessage, logError: false);
        }

        public async Task SyncAnnouncementToPeersAsync(AnnouncementPayload announcement)
        {
            if (_peers.Count == 0 || announcement == null) return;
            await BroadcastPeerProtocolAsync(MessageTypes.SERVER_SYNC_ANNOUNCEMENT, announcement, logError: false);
        }

        public async Task SyncWatchersToPeersAsync(PeerWatchersSyncPayload watchersSnapshot)
        {
            if (_peers.Count == 0 || watchersSnapshot == null) return;
            await BroadcastPeerProtocolAsync(MessageTypes.SERVER_SYNC_WATCHERS, watchersSnapshot, logError: false);
        }

        private async Task BroadcastPeerProtocolAsync(string messageType, object payload, bool logError)
        {
            ProtocolMessage syncMsg = ProtocolMessage.CreateResponse(
                messageType,
                Guid.NewGuid().ToString(),
                ResponseStatus.SUCCESS,
                payload,
                null,
                _serverId
            );
            syncMsg.PeerToken = _peerAuthToken;
            string json = JsonConvert.SerializeObject(syncMsg);

            await _syncOrderLock.WaitAsync();
            try
            {
                await Task.WhenAll(_peers.Select(peer => SendToPeerAsync(peer, json, logError)));
            }
            finally
            {
                _syncOrderLock.Release();
            }
        }

        public async Task StartHeartbeatLoopAsync(CancellationToken token, Func<PeerWatchersSyncPayload> watchersSnapshotProvider = null)
        {
            if (_peers.Count == 0) return;

            bool firstBeat = true;
            while (!token.IsCancellationRequested)
            {
                try
                {
                    await Task.Delay(firstBeat ? 1500 : 10000, token);
                    firstBeat = false;
                }
                catch (TaskCanceledException)
                {
                    break;
                }

                ProtocolMessage hb = ProtocolMessage.CreateResponse(
                    MessageTypes.SERVER_HEARTBEAT,
                    Guid.NewGuid().ToString(),
                    ResponseStatus.SUCCESS,
                    new { Timestamp = DateTime.Now },
                    null,
                    _serverId
                );
                hb.PeerToken = _peerAuthToken;
                string json = JsonConvert.SerializeObject(hb);

                await Task.WhenAll(_peers.Select(peer => SendToPeerAsync(peer, json, logError: false)));

                // Đồng bộ định kỳ snapshot số người đang xem suất chiếu/phim để tự hội tụ khi Server mới khởi động lại
                if (watchersSnapshotProvider != null && !token.IsCancellationRequested)
                {
                    try
                    {
                        PeerWatchersSyncPayload snapshot = watchersSnapshotProvider();
                        if (snapshot != null)
                        {
                            await SyncWatchersToPeersAsync(snapshot);
                        }
                    }
                    catch
                    {
                    }
                }
            }
        }

        private async Task SendToPeerAsync(PeerNode peer, string jsonLine, bool logError)
        {
            Stopwatch sw = Stopwatch.StartNew();
            try
            {
                using (TcpClient client = new TcpClient())
                {
                    Task connectTask = client.ConnectAsync(peer.Host, peer.Port);
                    if (await Task.WhenAny(connectTask, Task.Delay(1500)) != connectTask)
                    {
                        _ = connectTask.ContinueWith(t => { Exception ignored = t.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
                        peer.IsOnline = false;
                        peer.LastLatencyMs = -1;
                        peer.LastCheckedAt = DateTime.Now;
                        if (logError) _log($"[PEER_SYNC] Timeout khi đồng bộ sang Node {peer}.");
                        return;
                    }
                    await connectTask;

                    string targetHost = _tlsTargetHost ?? peer.Host;
                    using (SslStream sslStream = new SslStream(
                        client.GetStream(),
                        false,
                        (sender, cert, chain, errors) =>
                            TlsValidationHelper.ValidateServerCertificate(
                                cert,
                                errors,
                                _tlsValidationMode,
                                _allowedThumbprints)))
                    {
                        Task authTask = sslStream.AuthenticateAsClientAsync(targetHost, null, SslProtocols.Tls12, false);
                        if (await Task.WhenAny(authTask, Task.Delay(2000)) != authTask)
                        {
                            _ = authTask.ContinueWith(t => { Exception ignored = t.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
                            peer.IsOnline = false;
                            peer.LastLatencyMs = -1;
                            peer.LastCheckedAt = DateTime.Now;
                            if (logError) _log($"[PEER_SYNC] Timeout bắt tay TLS với Node {peer}.");
                            return;
                        }
                        await authTask;

                        using (StreamWriter writer = new StreamWriter(sslStream, new UTF8Encoding(false), 1024, leaveOpen: true) { AutoFlush = true })
                        using (StreamReader reader = new StreamReader(sslStream, new UTF8Encoding(false), false, 1024, leaveOpen: true))
                        {
                            await writer.WriteLineAsync(jsonLine);

                            // Đọc ACK ngắn gọn nếu Server đích phản hồi để tránh IOException phía nhận
                            try
                            {
                                Task<string> readTask = reader.ReadLineAsync();
                                await Task.WhenAny(readTask, Task.Delay(300));
                            }
                            catch
                            {
                            }
                        }

                        sw.Stop();
                        peer.IsOnline = true;
                        peer.LastLatencyMs = sw.ElapsedMilliseconds;
                        peer.LastCheckedAt = DateTime.Now;
                        peer.TotalSyncedPackets++;
                    }
                }
            }
            catch (Exception ex)
            {
                peer.IsOnline = false;
                peer.LastLatencyMs = -1;
                peer.LastCheckedAt = DateTime.Now;
                if (logError)
                {
                    _log($"[PEER_SYNC] Không thể gửi đồng bộ tới Node {peer} (Node có thể đang tắt): {ex.Message}");
                }
            }
        }
    }
}