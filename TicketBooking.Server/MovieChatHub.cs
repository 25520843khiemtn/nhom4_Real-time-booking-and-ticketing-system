using System;
using System.Collections.Generic;
using System.Linq;
using TicketBooking.Shared;

namespace TicketBooking.Server
{
    /// <summary>
    /// Quản lý phòng chat cộng đồng thời gian thực theo từng bộ phim (Pub/Sub theo MovieId, hỗ trợ đồng bộ đa Server).
    /// </summary>
    public class MovieChatHub
    {
        private const int MaxMessagesPerMovie = 50;
        private const int MaxMessageLength = 400;

        private readonly Dictionary<int, List<MovieChatMessageModel>> _rooms = new Dictionary<int, List<MovieChatMessageModel>>();
        private readonly HashSet<string> _seenMessageIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly object _lock = new object();

        public List<MovieChatMessageModel> GetHistory(int movieId)
        {
            if (movieId <= 0) return new List<MovieChatMessageModel>();
            lock (_lock)
            {
                List<MovieChatMessageModel> list;
                if (!_rooms.TryGetValue(movieId, out list))
                    return new List<MovieChatMessageModel>();

                return list.ToList();
            }
        }

        public bool TryAddLocalMessage(
            int movieId,
            string username,
            string fullName,
            string rawMessage,
            bool hasPurchasedTicket,
            out MovieChatMessageModel created,
            out string errorMessage)
        {
            created = null;
            errorMessage = null;

            if (movieId <= 0)
            {
                errorMessage = "Mã phim không hợp lệ.";
                return false;
            }

            string clean = string.IsNullOrWhiteSpace(rawMessage) ? string.Empty : rawMessage.Trim();
            if (string.IsNullOrEmpty(clean))
            {
                errorMessage = "Vui lòng nhập nội dung tin nhắn.";
                return false;
            }

            if (clean.Length > MaxMessageLength)
                clean = clean.Substring(0, MaxMessageLength);

            MovieChatMessageModel msg = new MovieChatMessageModel
            {
                MessageId = Guid.NewGuid().ToString("N").Substring(0, 12),
                MovieId = movieId,
                Username = string.IsNullOrWhiteSpace(username) ? "Khách" : username.Trim(),
                FullName = string.IsNullOrWhiteSpace(fullName) ? (string.IsNullOrWhiteSpace(username) ? "Khách" : username.Trim()) : fullName.Trim(),
                Message = clean,
                HasPurchasedTicket = hasPurchasedTicket,
                SentAt = DateTime.Now
            };

            StoreMessage(msg);
            created = msg;
            return true;
        }

        public bool TryAddRemoteMessage(MovieChatMessageModel msg)
        {
            if (msg == null || msg.MovieId <= 0 || string.IsNullOrWhiteSpace(msg.Message))
                return false;

            if (string.IsNullOrWhiteSpace(msg.MessageId))
                msg.MessageId = Guid.NewGuid().ToString("N").Substring(0, 12);

            return StoreMessage(msg);
        }

        private bool StoreMessage(MovieChatMessageModel msg)
        {
            lock (_lock)
            {
                if (_seenMessageIds.Contains(msg.MessageId))
                    return false;

                _seenMessageIds.Add(msg.MessageId);
                if (_seenMessageIds.Count > 2000)
                {
                    _seenMessageIds.Clear();
                    _seenMessageIds.Add(msg.MessageId);
                }

                List<MovieChatMessageModel> list;
                if (!_rooms.TryGetValue(msg.MovieId, out list))
                {
                    list = new List<MovieChatMessageModel>();
                    _rooms[msg.MovieId] = list;
                }

                list.Add(msg);
                if (list.Count > MaxMessagesPerMovie)
                {
                    list.RemoveRange(0, list.Count - MaxMessagesPerMovie);
                }
                return true;
            }
        }
    }
}
