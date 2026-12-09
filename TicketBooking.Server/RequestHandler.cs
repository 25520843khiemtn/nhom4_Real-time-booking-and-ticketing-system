using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading.Tasks;
using Newtonsoft.Json;
using TicketBooking.Shared;

namespace TicketBooking.Server
{
    public class RequestHandler
    {
        private readonly BookingService _bookingService;
        private readonly string _serverId;
        private readonly Action<string> _log;
        private readonly string _peerAuthToken;
        private readonly AiChatService _aiChatService;
        private readonly PaymentQrManager _paymentQrManager;
        private readonly Func<string> _paymentBaseUrlProvider;
        private readonly RegistrationOtpManager _registrationOtpManager;
        private readonly int _aiMinIntervalMs;
        private readonly int _aiMaxRequestsPerMinute;
        private readonly ConcurrentDictionary<string, Queue<DateTime>> _aiRateWindows =
            new ConcurrentDictionary<string, Queue<DateTime>>(StringComparer.OrdinalIgnoreCase);

        public RequestHandler(
            BookingService bookingService,
            string serverId,
            Action<string> logCallback,
            string peerAuthToken = null,
            int aiMinIntervalMs = 3000,
            int aiMaxRequestsPerMinute = 15,
            PaymentQrManager paymentQrManager = null,
            Func<string> paymentBaseUrlProvider = null,
            RegistrationOtpManager registrationOtpManager = null)
        {
            _bookingService = bookingService;
            _serverId = serverId;
            _log = logCallback;
            _peerAuthToken = peerAuthToken;
            _aiMinIntervalMs = Math.Max(0, aiMinIntervalMs);
            _aiMaxRequestsPerMinute = Math.Max(0, aiMaxRequestsPerMinute);
            _aiChatService = new AiChatService(logCallback);
            _paymentQrManager = paymentQrManager;
            _paymentBaseUrlProvider = paymentBaseUrlProvider;
            _registrationOtpManager = registrationOtpManager
                ?? new RegistrationOtpManager(bookingService, new EmailOtpService(logCallback), logCallback);
        }

        public string HandleRawMessage(string rawJson, ClientSession session)
        {
            return HandleRawMessageAsync(rawJson, session).GetAwaiter().GetResult();
        }

        public async Task<string> HandleRawMessageAsync(string rawJson, ClientSession session)
        {
            ProtocolMessage request;
            try
            {
                request = JsonConvert.DeserializeObject<ProtocolMessage>(rawJson);
                if (request == null || string.IsNullOrWhiteSpace(request.MessageType))
                {
                    return JsonConvert.SerializeObject(ProtocolMessage.CreateResponse(
                        "UNKNOWN", Guid.NewGuid().ToString(), ResponseStatus.ERROR,
                        new { Message = "Gói tin thiếu trường MessageType." }, null, _serverId));
                }

                if (string.IsNullOrWhiteSpace(request.RequestId))
                {
                    request.RequestId = Guid.NewGuid().ToString();
                }
            }
            catch (JsonException ex)
            {
                _log($"[{session?.EndPoint}] Gửi JSON không hợp lệ: {ex.Message}");
                return JsonConvert.SerializeObject(ProtocolMessage.CreateResponse(
                    "PARSE_ERROR", Guid.NewGuid().ToString(), ResponseStatus.ERROR,
                    new { Message = "Định dạng JSON không hợp lệ." }, null, _serverId));
            }

            try
            {
                ProtocolMessage response = await RouteRequestAsync(request, session).ConfigureAwait(false);
                return JsonConvert.SerializeObject(response);
            }
            catch (Exception ex) when (ex is JsonException || ex is ArgumentException || ex is InvalidCastException || ex is FormatException)
            {
                _log($"[{session?.EndPoint}] Payload không đúng định dạng cho lệnh {request.MessageType}: {ex.Message}");
                return JsonConvert.SerializeObject(ProtocolMessage.CreateResponse(
                    request.MessageType, request.RequestId, ResponseStatus.ERROR,
                    new { Message = "Dữ liệu yêu cầu không đúng định dạng." }, session?.UserId, _serverId));
            }
            catch (Exception ex)
            {
                _log($"[{session?.EndPoint}] Lỗi xử lý lệnh {request.MessageType}: {ex.Message}");
                return JsonConvert.SerializeObject(ProtocolMessage.CreateResponse(
                    request.MessageType, request.RequestId, ResponseStatus.ERROR,
                    new { Message = "Lỗi nội bộ Server khi xử lý yêu cầu." }, session?.UserId, _serverId));
            }
        }

        private bool IsAuthorizedPeer(ProtocolMessage req, ClientSession session)
        {
            if (session != null && session.IsPeer) return true;
            if (string.IsNullOrWhiteSpace(_peerAuthToken) || req == null) return false;
            return string.Equals(req.PeerToken, _peerAuthToken, StringComparison.Ordinal);
        }

        private bool TryGetAuthenticatedUser(ProtocolMessage req, ClientSession session, string errorMessage, out string activeUser, out ProtocolMessage errorResponse)
        {
            activeUser = session != null ? session.UserId : null;
            if (string.IsNullOrWhiteSpace(activeUser))
            {
                errorResponse = ProtocolMessage.CreateResponse(
                    req.MessageType, req.RequestId, ResponseStatus.ERROR,
                    new { Message = errorMessage }, null, _serverId);
                return false;
            }

            errorResponse = null;
            return true;
        }

        private async Task<ProtocolMessage> RouteRequestAsync(ProtocolMessage req, ClientSession session)
        {
            string sessionUserId = session != null ? session.UserId : null;

            switch (req.MessageType)
            {
                case MessageTypes.PING:
                    if (session != null && req.Data != null && req.Data.Type == Newtonsoft.Json.Linq.JTokenType.Object && (bool?)req.Data["Probe"] == true)
                    {
                        session.IsProbe = true;
                    }
                    return ProtocolMessage.CreateResponse(
                        MessageTypes.PING, req.RequestId, ResponseStatus.SUCCESS,
                        new { Message = "PONG", ServerId = _serverId, ServerTime = DateTime.Now },
                        sessionUserId, _serverId);

                case MessageTypes.SERVER_HEARTBEAT:
                    if (IsAuthorizedPeer(req, session) && session != null)
                    {
                        session.IsPeer = true;
                    }
                    return ProtocolMessage.CreateResponse(
                        MessageTypes.SERVER_HEARTBEAT, req.RequestId, ResponseStatus.SUCCESS,
                        new { Alive = true, ServerId = _serverId }, null, _serverId);

                case MessageTypes.SERVER_SYNC_SEAT:
                    if (!IsAuthorizedPeer(req, session))
                    {
                        _log($"[{session?.EndPoint}] Từ chối yêu cầu SERVER_SYNC_SEAT chưa xác thực.");
                        return ProtocolMessage.CreateResponse(
                            MessageTypes.SERVER_SYNC_SEAT, req.RequestId, ResponseStatus.ERROR,
                            new { Message = "Không có quyền đồng bộ liên Server." }, null, _serverId);
                    }

                    if (session != null) session.IsPeer = true;
                    SeatUpdatedPayload syncPayload = req.GetData<SeatUpdatedPayload>();
                    _bookingService.ApplyRemoteSeatSync(req.ServerId ?? "PeerNode", syncPayload);
                    return ProtocolMessage.CreateResponse(
                        MessageTypes.SERVER_SYNC_SEAT, req.RequestId, ResponseStatus.SUCCESS,
                        new { Synced = true }, null, _serverId);

                case MessageTypes.LOGIN:
                    return HandleLogin(req, session);

                case MessageTypes.REGISTER:
                    return HandleRegister(req, session);

                case MessageTypes.REQUEST_REGISTER_OTP:
                    return await HandleRequestRegisterOtpAsync(req, session).ConfigureAwait(false);

                case MessageTypes.VERIFY_REGISTER_OTP:
                    return HandleVerifyRegisterOtp(req, session);

                case MessageTypes.GET_MOVIES:
                    return ProtocolMessage.CreateResponse(
                        MessageTypes.GET_MOVIES, req.RequestId, ResponseStatus.SUCCESS,
                        _bookingService.GetMovies(), sessionUserId, _serverId);

                case MessageTypes.AI_CHAT:
                    return await HandleAiChatAsync(req, session).ConfigureAwait(false);

                case MessageTypes.CREATE_PAYMENT_QR:
                    return HandleCreatePaymentQr(req, session);

                case MessageTypes.GET_PAYMENT_STATUS:
                    return HandleGetPaymentStatus(req, session);

                case MessageTypes.CANCEL_PAYMENT_QR:
                    return HandleCancelPaymentQr(req, session);

                case MessageTypes.GET_SHOWTIMES:
                    GetShowtimesPayload showReq = req.GetData<GetShowtimesPayload>();
                    if (showReq == null)
                        return ProtocolMessage.CreateResponse(MessageTypes.GET_SHOWTIMES, req.RequestId, ResponseStatus.ERROR, new { Message = "Thiếu MovieId." }, sessionUserId, _serverId);
                    return ProtocolMessage.CreateResponse(
                        MessageTypes.GET_SHOWTIMES, req.RequestId, ResponseStatus.SUCCESS,
                        _bookingService.GetShowtimes(showReq.MovieId), sessionUserId, _serverId);

                case MessageTypes.GET_SEATS:
                    GetSeatsPayload seatReq = req.GetData<GetSeatsPayload>();
                    if (seatReq == null)
                        return ProtocolMessage.CreateResponse(MessageTypes.GET_SEATS, req.RequestId, ResponseStatus.ERROR, new { Message = "Thiếu ShowtimeId." }, sessionUserId, _serverId);
                    return ProtocolMessage.CreateResponse(
                        MessageTypes.GET_SEATS, req.RequestId, ResponseStatus.SUCCESS,
                        _bookingService.GetSeats(seatReq.ShowtimeId), sessionUserId, _serverId);

                case MessageTypes.HOLD_SEAT:
                    return HandleHoldSeat(req, session);

                case MessageTypes.CANCEL_HOLD:
                    return HandleCancelHold(req, session);

                case MessageTypes.BUY_TICKET:
                    return HandleBuyTicket(req, session);

                case MessageTypes.GET_HISTORY:
                    string historyUser;
                    ProtocolMessage historyErr;
                    if (!TryGetAuthenticatedUser(req, session, "Vui lòng đăng nhập.", out historyUser, out historyErr))
                        return historyErr;
                    return ProtocolMessage.CreateResponse(
                        MessageTypes.GET_HISTORY, req.RequestId, ResponseStatus.SUCCESS,
                        _bookingService.GetUserHistory(historyUser), historyUser, _serverId);

                default:
                    return ProtocolMessage.CreateResponse(
                        req.MessageType, req.RequestId, ResponseStatus.ERROR,
                        new { Message = $"Lệnh không được hỗ trợ: {req.MessageType}" },
                        sessionUserId, _serverId);
            }
        }

        private ProtocolMessage HandleLogin(ProtocolMessage req, ClientSession session)
        {
            LoginPayload login = req.GetData<LoginPayload>();
            if (login == null || string.IsNullOrWhiteSpace(login.Username) || string.IsNullOrWhiteSpace(login.Password))
                return ProtocolMessage.CreateResponse(MessageTypes.LOGIN, req.RequestId, ResponseStatus.ERROR, new { Message = "Thiếu thông tin đăng nhập." }, null, _serverId);

            string decodedPassword;
            try { decodedPassword = Base64Helper.Decode(login.Password); }
            catch (FormatException)
            {
                return ProtocolMessage.CreateResponse(MessageTypes.LOGIN, req.RequestId, ResponseStatus.ERROR, new { Message = "Mật khẩu không đúng định dạng Base64." }, null, _serverId);
            }

            string validUserId;
            string username = login.Username.Trim();
            if (!_bookingService.Login(username, decodedPassword, out validUserId))
            {
                _log($"[{session?.EndPoint}] Đăng nhập thất bại: '{username}'.");
                return ProtocolMessage.CreateResponse(MessageTypes.LOGIN, req.RequestId, ResponseStatus.ERROR, new { Message = "Sai tên đăng nhập/Gmail hoặc mật khẩu." }, null, _serverId);
            }

            if (session != null) session.UserId = validUserId;
            _log($"[{session?.EndPoint}] Đăng nhập thành công: User = {validUserId} ({username})");
            return ProtocolMessage.CreateResponse(
                MessageTypes.LOGIN, req.RequestId, ResponseStatus.SUCCESS,
                new { Message = "Đăng nhập thành công.", UserId = validUserId, Username = username, ServerId = _serverId },
                validUserId, _serverId);
        }

        private ProtocolMessage HandleRegister(ProtocolMessage req, ClientSession session)
        {
            RegisterPayload reg = req.GetData<RegisterPayload>();
            if (reg == null || string.IsNullOrWhiteSpace(reg.Username) || string.IsNullOrWhiteSpace(reg.Password))
                return ProtocolMessage.CreateResponse(MessageTypes.REGISTER, req.RequestId, ResponseStatus.ERROR, new { Message = "Thiếu thông tin đăng ký." }, null, _serverId);

            string decodedPassword;
            try { decodedPassword = Base64Helper.Decode(reg.Password); }
            catch (FormatException)
            {
                return ProtocolMessage.CreateResponse(MessageTypes.REGISTER, req.RequestId, ResponseStatus.ERROR, new { Message = "Mật khẩu đăng ký không đúng định dạng Base64." }, null, _serverId);
            }

            string errorMsg;
            string username = reg.Username.Trim();
            if (!_bookingService.Register(username, decodedPassword, reg.FullName, out errorMsg))
                return ProtocolMessage.CreateResponse(MessageTypes.REGISTER, req.RequestId, ResponseStatus.ERROR, new { Message = errorMsg }, null, _serverId);

            _log($"[{session?.EndPoint}] Đăng ký tài khoản mới thành công: User = {username}");
            return ProtocolMessage.CreateResponse(
                MessageTypes.REGISTER, req.RequestId, ResponseStatus.SUCCESS,
                new { Message = "Đăng ký tài khoản thành công.", Username = username },
                null, _serverId);
        }

        private async Task<ProtocolMessage> HandleRequestRegisterOtpAsync(ProtocolMessage req, ClientSession session)
        {
            RegisterPayload reg = req.GetData<RegisterPayload>();
            if (reg == null ||
                string.IsNullOrWhiteSpace(reg.Username) ||
                string.IsNullOrWhiteSpace(reg.Password) ||
                string.IsNullOrWhiteSpace(reg.Email))
            {
                return ProtocolMessage.CreateResponse(
                    MessageTypes.REQUEST_REGISTER_OTP, req.RequestId, ResponseStatus.ERROR,
                    new { Message = "Vui lòng nhập đầy đủ Gmail, tên đăng nhập và mật khẩu." },
                    null, _serverId);
            }

            string decodedPassword;
            try { decodedPassword = Base64Helper.Decode(reg.Password); }
            catch (FormatException)
            {
                return ProtocolMessage.CreateResponse(
                    MessageTypes.REQUEST_REGISTER_OTP, req.RequestId, ResponseStatus.ERROR,
                    new { Message = "Mật khẩu đăng ký không đúng định dạng Base64." },
                    null, _serverId);
            }

            OtpRequestResult result = await _registrationOtpManager
                .RequestOtpAsync(reg.Username, decodedPassword, reg.FullName, reg.Email)
                .ConfigureAwait(false);

            if (!result.Success)
            {
                _log($"[{session?.EndPoint}] Yêu cầu OTP đăng ký bị từ chối ({reg.Email}): {result.Message}");
                return ProtocolMessage.CreateResponse(
                    MessageTypes.REQUEST_REGISTER_OTP, req.RequestId, ResponseStatus.ERROR,
                    new { Message = result.Message },
                    null, _serverId);
            }

            return ProtocolMessage.CreateResponse(
                MessageTypes.REQUEST_REGISTER_OTP, req.RequestId, ResponseStatus.SUCCESS,
                new
                {
                    Message = result.Message,
                    MaskedEmail = result.MaskedEmail,
                    ExpiresInSeconds = result.ExpiresInSeconds,
                    ResendCooldownSeconds = result.ResendCooldownSeconds,
                    UsedDevLogFallback = result.UsedDevLogFallback
                },
                null, _serverId);
        }

        private ProtocolMessage HandleVerifyRegisterOtp(ProtocolMessage req, ClientSession session)
        {
            VerifyRegisterOtpPayload payload = req.GetData<VerifyRegisterOtpPayload>();
            if (payload == null ||
                string.IsNullOrWhiteSpace(payload.Email) ||
                string.IsNullOrWhiteSpace(payload.OtpCode))
            {
                return ProtocolMessage.CreateResponse(
                    MessageTypes.VERIFY_REGISTER_OTP, req.RequestId, ResponseStatus.ERROR,
                    new { Message = "Vui lòng nhập địa chỉ Gmail và mã xác nhận 6 chữ số." },
                    null, _serverId);
            }

            OtpVerifyResult result = _registrationOtpManager.VerifyOtpAndRegister(payload.Email, payload.OtpCode);
            if (!result.Success)
            {
                _log($"[{session?.EndPoint}] Xác thực OTP thất bại ({payload.Email}): {result.Message}");
                return ProtocolMessage.CreateResponse(
                    MessageTypes.VERIFY_REGISTER_OTP, req.RequestId, ResponseStatus.ERROR,
                    new { Message = result.Message },
                    null, _serverId);
            }

            return ProtocolMessage.CreateResponse(
                MessageTypes.VERIFY_REGISTER_OTP, req.RequestId, ResponseStatus.SUCCESS,
                new
                {
                    Message = result.Message,
                    Username = result.Username,
                    Email = result.Email
                },
                null, _serverId);
        }

        private ProtocolMessage HandleHoldSeat(ProtocolMessage req, ClientSession session)
        {
            string activeUser;
            ProtocolMessage authErr;
            if (!TryGetAuthenticatedUser(req, session, "Vui lòng đăng nhập trước khi giữ ghế.", out activeUser, out authErr))
                return authErr;

            SeatActionPayload payload = req.GetData<SeatActionPayload>();
            if (payload == null || string.IsNullOrWhiteSpace(payload.SeatId))
                return ProtocolMessage.CreateResponse(MessageTypes.HOLD_SEAT, req.RequestId, ResponseStatus.ERROR, new { Message = "Thiếu thông tin suất chiếu hoặc mã ghế." }, activeUser, _serverId);

            SeatModel updatedSeat;
            string message;
            bool ok = _bookingService.HoldSeat(activeUser, payload.ShowtimeId, payload.SeatId, out updatedSeat, out message);

            return ProtocolMessage.CreateResponse(
                MessageTypes.HOLD_SEAT, req.RequestId, ok ? ResponseStatus.SUCCESS : ResponseStatus.ERROR,
                new { Message = message, Seat = updatedSeat }, activeUser, _serverId);
        }

        private ProtocolMessage HandleCancelHold(ProtocolMessage req, ClientSession session)
        {
            string activeUser;
            ProtocolMessage authErr;
            if (!TryGetAuthenticatedUser(req, session, "Vui lòng đăng nhập.", out activeUser, out authErr))
                return authErr;

            SeatActionPayload payload = req.GetData<SeatActionPayload>();
            if (payload == null || string.IsNullOrWhiteSpace(payload.SeatId))
                return ProtocolMessage.CreateResponse(MessageTypes.CANCEL_HOLD, req.RequestId, ResponseStatus.ERROR, new { Message = "Thiếu thông tin suất chiếu hoặc mã ghế." }, activeUser, _serverId);

            SeatModel updatedSeat;
            string message;
            bool ok = _bookingService.CancelHold(activeUser, payload.ShowtimeId, payload.SeatId, out updatedSeat, out message);

            return ProtocolMessage.CreateResponse(
                MessageTypes.CANCEL_HOLD, req.RequestId, ok ? ResponseStatus.SUCCESS : ResponseStatus.ERROR,
                new { Message = message, Seat = updatedSeat }, activeUser, _serverId);
        }

        private ProtocolMessage HandleBuyTicket(ProtocolMessage req, ClientSession session)
        {
            string activeUser;
            ProtocolMessage authErr;
            if (!TryGetAuthenticatedUser(req, session, "Vui lòng đăng nhập trước khi thanh toán.", out activeUser, out authErr))
                return authErr;

            BuyTicketPayload payload = req.GetData<BuyTicketPayload>();
            if (payload == null)
                return ProtocolMessage.CreateResponse(MessageTypes.BUY_TICKET, req.RequestId, ResponseStatus.ERROR, new { Message = "Dữ liệu thanh toán không hợp lệ." }, activeUser, _serverId);

            List<string> targetSeats = new List<string>();
            if (payload.SeatIds != null && payload.SeatIds.Count > 0) targetSeats.AddRange(payload.SeatIds);
            else if (!string.IsNullOrWhiteSpace(payload.SeatId)) targetSeats.Add(payload.SeatId);

            TransactionModel transaction;
            List<SeatModel> soldSeats;
            string message;
            bool ok = _bookingService.BuyTickets(activeUser, payload.ShowtimeId, targetSeats, out transaction, out soldSeats, out message);

            return ProtocolMessage.CreateResponse(
                MessageTypes.BUY_TICKET, req.RequestId, ok ? ResponseStatus.SUCCESS : ResponseStatus.ERROR,
                new { Message = message, Transaction = transaction, Seats = soldSeats }, activeUser, _serverId);
        }

        private bool TryConsumeAiRateLimit(string userId, out string errorMessage)
        {
            errorMessage = null;
            if (_aiMinIntervalMs == 0 && _aiMaxRequestsPerMinute == 0)
                return true;

            Queue<DateTime> history = _aiRateWindows.GetOrAdd(userId, _ => new Queue<DateTime>());
            DateTime now = DateTime.UtcNow;

            lock (history)
            {
                while (history.Count > 0 && (now - history.Peek()).TotalSeconds >= 60)
                {
                    history.Dequeue();
                }

                if (_aiMinIntervalMs > 0 && history.Count > 0)
                {
                    DateTime last = DateTime.MinValue;
                    foreach (DateTime ts in history) last = ts;

                    double elapsedMs = (now - last).TotalMilliseconds;
                    if (elapsedMs < _aiMinIntervalMs)
                    {
                        int waitSec = Math.Max(1, (int)Math.Ceiling((_aiMinIntervalMs - elapsedMs) / 1000.0));
                        errorMessage = $"Bạn thao tác hơi nhanh, vui lòng đợi {waitSec} giây rồi gửi câu hỏi tiếp theo nhé.";
                        return false;
                    }
                }

                if (_aiMaxRequestsPerMinute > 0 && history.Count >= _aiMaxRequestsPerMinute)
                {
                    errorMessage = $"Bạn đã đạt giới hạn {_aiMaxRequestsPerMinute} câu hỏi/phút. Vui lòng thử lại sau ít giây.";
                    return false;
                }

                history.Enqueue(now);
                return true;
            }
        }

        private async Task<ProtocolMessage> HandleAiChatAsync(ProtocolMessage req, ClientSession session)
        {
            string activeUser;
            ProtocolMessage authErr;
            if (!TryGetAuthenticatedUser(req, session, "Vui lòng đăng nhập trước khi sử dụng trợ lý AI.", out activeUser, out authErr))
                return authErr;

            AiChatPayload payload = req.GetData<AiChatPayload>();
            string prompt = payload != null && payload.Prompt != null ? payload.Prompt.Trim() : string.Empty;

            if (string.IsNullOrWhiteSpace(prompt))
            {
                return ProtocolMessage.CreateResponse(
                    MessageTypes.AI_CHAT, req.RequestId, ResponseStatus.ERROR,
                    new { Message = "Vui lòng nhập nội dung câu hỏi cho trợ lý AI." },
                    activeUser, _serverId);
            }

            if (prompt.Length > AiChatService.MaxPromptLength)
            {
                _log?.Invoke($"[AI_GUARD][LENGTH_BLOCK] User '{activeUser}' gửi prompt dài {prompt.Length} ký tự (vượt giới hạn {AiChatService.MaxPromptLength}).");
                return ProtocolMessage.CreateResponse(
                    MessageTypes.AI_CHAT, req.RequestId, ResponseStatus.ERROR,
                    new { Message = $"Câu hỏi quá dài (tối đa {AiChatService.MaxPromptLength} ký tự). Vui lòng nhập ngắn gọn hơn." },
                    activeUser, _serverId);
            }

            string rateLimitErr;
            if (!TryConsumeAiRateLimit(activeUser, out rateLimitErr))
            {
                _log?.Invoke($"[AI_GUARD][RATE_LIMIT] User '{activeUser}' vượt giới hạn tần suất hỏi AI.");
                return ProtocolMessage.CreateResponse(
                    MessageTypes.AI_CHAT, req.RequestId, ResponseStatus.ERROR,
                    new { Message = rateLimitErr },
                    activeUser, _serverId);
            }

            _log?.Invoke($"[{session?.EndPoint}] Hỏi AI: {prompt}");
            string movieContext = _bookingService.GetMovieContextForAi();
            string reply = await _aiChatService.AskAsync(prompt, movieContext).ConfigureAwait(false);

            return ProtocolMessage.CreateResponse(
                MessageTypes.AI_CHAT, req.RequestId, ResponseStatus.SUCCESS,
                new { Reply = reply },
                activeUser, _serverId);
        }

        private ProtocolMessage HandleCreatePaymentQr(ProtocolMessage req, ClientSession session)
        {
            string activeUser;
            ProtocolMessage authErr;
            if (!TryGetAuthenticatedUser(req, session, "Vui lòng đăng nhập trước khi tạo mã QR thanh toán.", out activeUser, out authErr))
                return authErr;

            if (_paymentQrManager == null)
            {
                return ProtocolMessage.CreateResponse(
                    MessageTypes.CREATE_PAYMENT_QR, req.RequestId, ResponseStatus.ERROR,
                    new { Message = "Server chưa bật cổng thanh toán QR." },
                    activeUser, _serverId);
            }

            CreatePaymentQrPayload payload = req.GetData<CreatePaymentQrPayload>();
            if (payload == null)
            {
                return ProtocolMessage.CreateResponse(
                    MessageTypes.CREATE_PAYMENT_QR, req.RequestId, ResponseStatus.ERROR,
                    new { Message = "Dữ liệu tạo mã QR không hợp lệ." },
                    activeUser, _serverId);
            }

            string baseUrl = _paymentBaseUrlProvider != null ? _paymentBaseUrlProvider() : null;
            PaymentQrInfoModel info;
            string errorMsg;
            bool ok = _paymentQrManager.CreateSession(
                activeUser,
                session != null ? session.ConnectionId : null,
                payload.ShowtimeId,
                payload.SeatIds,
                baseUrl,
                out info,
                out errorMsg);

            if (!ok)
            {
                return ProtocolMessage.CreateResponse(
                    MessageTypes.CREATE_PAYMENT_QR, req.RequestId, ResponseStatus.ERROR,
                    new { Message = errorMsg ?? "Không thể tạo mã QR thanh toán." },
                    activeUser, _serverId);
            }

            return ProtocolMessage.CreateResponse(
                MessageTypes.CREATE_PAYMENT_QR, req.RequestId, ResponseStatus.SUCCESS,
                info,
                activeUser, _serverId);
        }

        private ProtocolMessage HandleGetPaymentStatus(ProtocolMessage req, ClientSession session)
        {
            string activeUser;
            ProtocolMessage authErr;
            if (!TryGetAuthenticatedUser(req, session, "Vui lòng đăng nhập trước khi kiểm tra trạng thái thanh toán.", out activeUser, out authErr))
                return authErr;

            if (_paymentQrManager == null)
            {
                return ProtocolMessage.CreateResponse(
                    MessageTypes.GET_PAYMENT_STATUS, req.RequestId, ResponseStatus.ERROR,
                    new { Message = "Server chưa bật cổng thanh toán QR." },
                    activeUser, _serverId);
            }

            PaymentQrActionPayload payload = req.GetData<PaymentQrActionPayload>();
            PaymentQrInfoModel info;
            string errorMsg;
            bool ok = _paymentQrManager.TryGetSessionInfoForUser(
                payload != null ? payload.PaymentToken : null,
                activeUser,
                out info,
                out errorMsg);

            if (!ok)
            {
                return ProtocolMessage.CreateResponse(
                    MessageTypes.GET_PAYMENT_STATUS, req.RequestId, ResponseStatus.ERROR,
                    new { Message = errorMsg ?? "Không tìm thấy phiên thanh toán QR." },
                    activeUser, _serverId);
            }

            return ProtocolMessage.CreateResponse(
                MessageTypes.GET_PAYMENT_STATUS, req.RequestId, ResponseStatus.SUCCESS,
                info,
                activeUser, _serverId);
        }

        private ProtocolMessage HandleCancelPaymentQr(ProtocolMessage req, ClientSession session)
        {
            string activeUser;
            ProtocolMessage authErr;
            if (!TryGetAuthenticatedUser(req, session, "Vui lòng đăng nhập trước khi hủy phiên thanh toán QR.", out activeUser, out authErr))
                return authErr;

            if (_paymentQrManager == null)
            {
                return ProtocolMessage.CreateResponse(
                    MessageTypes.CANCEL_PAYMENT_QR, req.RequestId, ResponseStatus.ERROR,
                    new { Message = "Server chưa bật cổng thanh toán QR." },
                    activeUser, _serverId);
            }

            PaymentQrActionPayload payload = req.GetData<PaymentQrActionPayload>();
            PaymentQrInfoModel info = _paymentQrManager.CancelPayment(
                payload != null ? payload.PaymentToken : null,
                expectedUserId: activeUser,
                notifyClient: false);

            if (info == null)
            {
                return ProtocolMessage.CreateResponse(
                    MessageTypes.CANCEL_PAYMENT_QR, req.RequestId, ResponseStatus.ERROR,
                    new { Message = "Không tìm thấy phiên thanh toán QR hợp lệ." },
                    activeUser, _serverId);
            }

            return ProtocolMessage.CreateResponse(
                MessageTypes.CANCEL_PAYMENT_QR, req.RequestId, ResponseStatus.SUCCESS,
                info,
                activeUser, _serverId);
        }
    }
}