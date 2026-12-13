using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Text;

namespace TicketBooking.Server
{
    public class ClientSession
    {
        public string ConnectionId { get; set; }
        public string EndPoint { get; set; }
        public string UserId { get; set; }
        public bool IsPeer { get; set; }
        public bool IsProbe { get; set; }
        public int ViewingShowtimeId { get; set; }
        public int ViewingMovieId { get; set; }
        public int ViewingMovieChatId { get; set; }
        public DateTime ConnectedAt { get; set; }
        public TcpClient Client { get; set; }
        public Stream SecureStream { get; set; }
        public StreamWriter Writer { get; set; }
    }

    public sealed class ActiveClientSnapshot
    {
        public string ConnectionId { get; set; }
        public string EndPoint { get; set; }
        public string UserId { get; set; }
        public int ViewingShowtimeId { get; set; }
        public int ViewingMovieId { get; set; }
        public int ViewingMovieChatId { get; set; }
        public DateTime ConnectedAt { get; set; }
    }

    public class ConnectionManager
    {
        private readonly Dictionary<string, ClientSession> _sessions = new Dictionary<string, ClientSession>();
        private readonly object _lock = new object();

        public int ActiveCount
        {
            get
            {
                lock (_lock)
                {
                    return _sessions.Values.Count(s => !s.IsPeer && !s.IsProbe);
                }
            }
        }

        public bool HasActiveUserSession(string userId, string excludeConnectionId = null)
        {
            if (string.IsNullOrWhiteSpace(userId)) return false;

            lock (_lock)
            {
                return _sessions.Values.Any(s =>
                    !s.IsPeer &&
                    !s.IsProbe &&
                    (excludeConnectionId == null || s.ConnectionId != excludeConnectionId) &&
                    string.Equals(s.UserId, userId, StringComparison.Ordinal));
            }
        }

        public ClientSession AddClient(TcpClient tcpClient, Stream stream)
        {
            try
            {
                if (tcpClient != null)
                {
                    tcpClient.SendTimeout = 5000;
                }
            }
            catch
            {
            }

            ClientSession session = new ClientSession
            {
                ConnectionId = Guid.NewGuid().ToString("N").Substring(0, 8),
                EndPoint = tcpClient.Client.RemoteEndPoint.ToString(),
                ConnectedAt = DateTime.Now,
                Client = tcpClient,
                SecureStream = stream,
                Writer = new StreamWriter(stream, new UTF8Encoding(false), 1024, leaveOpen: true) { AutoFlush = true }
            };

            lock (_lock)
            {
                _sessions[session.ConnectionId] = session;
            }
            return session;
        }

        public void RemoveClient(string connectionId)
        {
            ClientSession removed = null;
            lock (_lock)
            {
                if (_sessions.TryGetValue(connectionId, out removed))
                {
                    _sessions.Remove(connectionId);
                }
            }

            if (removed != null)
            {
                try { removed.Writer.Dispose(); } catch { }
                try { removed.SecureStream.Close(); } catch { }
                try { removed.Client.Close(); } catch { }
            }
        }

        /// <summary>
        /// Ngắt toàn bộ kết nối TCP của một UserId (dùng sau khi đặt lại mật khẩu để thu hồi phiên cũ).
        /// </summary>
        public int DisconnectUserSessions(string userId)
        {
            if (string.IsNullOrWhiteSpace(userId))
                return 0;

            List<string> toDisconnect = new List<string>();
            lock (_lock)
            {
                foreach (ClientSession s in _sessions.Values)
                {
                    if (!s.IsPeer && !s.IsProbe && string.Equals(s.UserId, userId, StringComparison.OrdinalIgnoreCase))
                    {
                        toDisconnect.Add(s.ConnectionId);
                    }
                }
            }

            foreach (string connId in toDisconnect)
            {
                RemoveClient(connId);
            }
            return toDisconnect.Count;
        }

        public void SendToClient(ClientSession session, string jsonLine)
        {
            if (session == null || session.Writer == null) return;
            lock (session.Writer)
            {
                session.Writer.WriteLine(jsonLine);
            }
        }

        public bool SendToConnectionId(string connectionId, string jsonLine)
        {
            if (string.IsNullOrWhiteSpace(connectionId)) return false;

            ClientSession target = null;
            lock (_lock)
            {
                _sessions.TryGetValue(connectionId, out target);
            }

            if (target == null) return false;

            try
            {
                SendToClient(target, jsonLine);
                return true;
            }
            catch
            {
                RemoveClient(connectionId);
                return false;
            }
        }

        public void Broadcast(string jsonLine, string excludeConnectionId = null)
        {
            List<ClientSession> snapshot;
            lock (_lock)
            {
                snapshot = _sessions.Values.ToList();
            }

            foreach (ClientSession session in snapshot)
            {
                if (excludeConnectionId != null && session.ConnectionId == excludeConnectionId)
                {
                    continue;
                }

                try
                {
                    SendToClient(session, jsonLine);
                }
                catch
                {
                    RemoveClient(session.ConnectionId);
                }
            }
        }

        public int SetViewingShowtime(ClientSession session, int newShowtimeId, out int previousShowtimeId)
        {
            previousShowtimeId = 0;
            if (session == null) return 0;

            lock (_lock)
            {
                previousShowtimeId = session.ViewingShowtimeId;
                session.ViewingShowtimeId = Math.Max(0, newShowtimeId);
                return newShowtimeId > 0
                    ? _sessions.Values.Count(s => !s.IsPeer && !s.IsProbe && s.ViewingShowtimeId == newShowtimeId)
                    : 0;
            }
        }

        public int GetShowtimeViewerCount(int showtimeId)
        {
            if (showtimeId <= 0) return 0;
            lock (_lock)
            {
                return _sessions.Values.Count(s => !s.IsPeer && !s.IsProbe && s.ViewingShowtimeId == showtimeId);
            }
        }

        public Dictionary<int, int> GetAllShowtimeViewerCounts()
        {
            Dictionary<int, int> counts = new Dictionary<int, int>();
            lock (_lock)
            {
                foreach (ClientSession s in _sessions.Values)
                {
                    if (s.IsPeer || s.IsProbe || s.ViewingShowtimeId <= 0)
                        continue;

                    int existing;
                    counts.TryGetValue(s.ViewingShowtimeId, out existing);
                    counts[s.ViewingShowtimeId] = existing + 1;
                }
            }
            return counts;
        }

        public int SetViewingMovie(ClientSession session, int newMovieId, out int previousMovieId)
        {
            previousMovieId = 0;
            if (session == null) return 0;

            lock (_lock)
            {
                previousMovieId = session.ViewingMovieId;
                session.ViewingMovieId = Math.Max(0, newMovieId);
                return newMovieId > 0
                    ? _sessions.Values.Count(s => !s.IsPeer && !s.IsProbe && s.ViewingMovieId == newMovieId)
                    : 0;
            }
        }

        public int GetMovieViewerCount(int movieId)
        {
            if (movieId <= 0) return 0;
            lock (_lock)
            {
                return _sessions.Values.Count(s => !s.IsPeer && !s.IsProbe && s.ViewingMovieId == movieId);
            }
        }

        public Dictionary<int, int> GetAllMovieViewerCounts()
        {
            Dictionary<int, int> counts = new Dictionary<int, int>();
            lock (_lock)
            {
                foreach (ClientSession s in _sessions.Values)
                {
                    if (s.IsPeer || s.IsProbe || s.ViewingMovieId <= 0)
                        continue;

                    int existing;
                    counts.TryGetValue(s.ViewingMovieId, out existing);
                    counts[s.ViewingMovieId] = existing + 1;
                }
            }
            return counts;
        }

        public void BroadcastToMovieViewers(int movieId, string jsonLine)
        {
            if (movieId <= 0) return;
            List<ClientSession> snapshot;
            lock (_lock)
            {
                snapshot = _sessions.Values
                    .Where(s => !s.IsPeer && !s.IsProbe && s.ViewingMovieId == movieId)
                    .ToList();
            }
            SendBatch(snapshot, jsonLine);
        }

        public void SetViewingMovieChat(ClientSession session, int movieId)
        {
            if (session == null) return;
            lock (_lock)
            {
                session.ViewingMovieChatId = Math.Max(0, movieId);
            }
        }

        public void BroadcastToShowtimeViewers(int showtimeId, string jsonLine)
        {
            if (showtimeId <= 0) return;
            List<ClientSession> snapshot;
            lock (_lock)
            {
                snapshot = _sessions.Values
                    .Where(s => !s.IsPeer && !s.IsProbe && s.ViewingShowtimeId == showtimeId)
                    .ToList();
            }
            SendBatch(snapshot, jsonLine);
        }

        public void BroadcastToMovieChat(int movieId, string jsonLine)
        {
            if (movieId <= 0) return;
            List<ClientSession> snapshot;
            lock (_lock)
            {
                snapshot = _sessions.Values
                    .Where(s => !s.IsPeer && !s.IsProbe && s.ViewingMovieChatId == movieId)
                    .ToList();
            }
            SendBatch(snapshot, jsonLine);
        }

        public void BroadcastToClientsOnly(string jsonLine)
        {
            List<ClientSession> snapshot;
            lock (_lock)
            {
                snapshot = _sessions.Values
                    .Where(s => !s.IsPeer && !s.IsProbe)
                    .ToList();
            }
            SendBatch(snapshot, jsonLine);
        }

        public List<ActiveClientSnapshot> GetActiveClientSnapshots()
        {
            lock (_lock)
            {
                return _sessions.Values
                    .Where(s => !s.IsPeer && !s.IsProbe)
                    .Select(s => new ActiveClientSnapshot
                    {
                        ConnectionId = s.ConnectionId,
                        EndPoint = s.EndPoint,
                        UserId = s.UserId,
                        ViewingShowtimeId = s.ViewingShowtimeId,
                        ViewingMovieId = s.ViewingMovieId,
                        ViewingMovieChatId = s.ViewingMovieChatId,
                        ConnectedAt = s.ConnectedAt
                    })
                    .ToList();
            }
        }

        private void SendBatch(List<ClientSession> targets, string jsonLine)
        {
            foreach (ClientSession session in targets)
            {
                try
                {
                    SendToClient(session, jsonLine);
                }
                catch
                {
                    RemoveClient(session.ConnectionId);
                }
            }
        }

        public void ClearAll()
        {
            List<string> ids;
            lock (_lock)
            {
                ids = _sessions.Keys.ToList();
            }

            foreach (string id in ids)
            {
                RemoveClient(id);
            }
        }
    }
}