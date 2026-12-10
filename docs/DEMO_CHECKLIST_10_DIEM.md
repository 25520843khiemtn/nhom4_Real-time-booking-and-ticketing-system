# Kịch Bản Bảo Vệ & Checklist Chấm 10/10 — Hệ Thống Đặt Vé Xem Phim Thời Gian Thực (Nhóm 4)

Tài liệu này giúp nhóm **chuẩn bị trong 2 phút** và **trình diễn trọn vẹn cả 11 tiêu chí (thang 10 điểm)** của giảng viên mà không bỏ sót tính năng hay gặp sự cố mạng lúc demo.

---

## 1. Kiểm Tra Trước Giờ Báo Cáo (2 Phút)

1. **SQL Server:** Đảm bảo dịch vụ `MSSQLSERVER` (`localhost`) đang chạy và database `TicketBookingDB` đã chạy đủ 3 migration (`MIGRATE_ADD_EMAIL.sql`, `MIGRATE_ADD_MOVIE_DETAILS.sql`, `MIGRATE_ADD_CINEMA_PRO.sql`).
2. **Mở Firewall cho Demo LAN (chạy đúng 1 lần):**
   - Bấm chuột phải vào `scripts\open_firewall_lan.bat` → **Run as administrator**.
   - Ghi lại địa chỉ **IPv4 Wi-Fi** hiển thị trên màn hình (ví dụ `192.168.1.25`).
3. **File bí mật cục bộ (cùng thư mục `TicketBooking.Server\bin\Debug\`):**
   - `server.pfx` (chứng chỉ TLS 1.2)
   - `smtp_config.txt` (Gmail + App Password 16 ký tự để gửi OTP & Vé điện tử QR)
   - `gemini_key.txt` (Gemini API Key cho trợ lý AI)
4. **Bật toàn bộ cụm trong 1 cú click:**
   - Bấm đúp `scripts\start_cluster_demo.bat` → tự khởi chạy **Server-1 (`:8001`) + Server-2 (`:8002`) + Load Balancer (`:9000`) + 2 cửa sổ Client**.

---

## 2. Kịch Bản Trình Diễn 6 Phút Khớp Đúng 11 Tiêu Chí

### Phút 1 — Multi-Server (0,5đ) + Load Balancing (1,0đ) + Thread (0,5đ)
1. Chỉ vào cửa sổ **Load Balancer (`:9000`)**: nhấn phím **`S`** để hiện **bảng phân tải có màu** (`Server-1 ONLINE`, `Server-2 ONLINE`, `PING ms`, thuật toán **Least Connections + Round-Robin**).
2. Đăng nhập lần lượt **Client 1** và **Client 2** (cùng nhập `127.0.0.1 : 9000`):
   - Thanh trạng thái góc dưới của Client 1 hiện kết nối `Server-1`, Client 2 hiện `Server-2`!
   - Trên cửa sổ **Load Balancer**, bảng thống kê lập tức cập nhật: **`Server-1: 1 active (50.0%) | Server-2: 1 active (50.0%)`**.
3. **Demo Failover trực tiếp (ăn điểm tuyệt đối Load Balancing & Multi-Server):**
   - Bấm **Dừng Server** trên `Server-1`.
   - Load Balancer đổi `Server-1` sang **OFFLINE (đỏ)**; Client 1 tự động kết nối lại qua Load Balancer sang **`Server-2`** và tự đăng nhập lại không mất dữ liệu!
   - Bấm **Khởi động Server** lại trên `Server-1` → Load Balancer tự phát hiện `ONLINE (xanh)` sau 5 giây.

### Phút 2 — Sign up / Sign in (0,5đ) + Cryptography (0,5đ) + Database (0,5đ)
1. **Đăng ký Gmail OTP:** Bấm *"Chưa có tài khoản? Đăng ký"* → nhập Gmail thật → Server gửi **mã OTP 6 chữ số** qua Gmail SMTP TLS → nhập mã để kích hoạt & lưu tài khoản băm **BCrypt** vào SQL Server `Users`.
2. **Quên mật khẩu OTP:** Chỉ nhanh link *"Quên mật khẩu?"* trên màn hình đăng nhập.
3. **Lưu trữ trạng thái mã hóa DPAPI:** Tick ô **"Ghi nhớ đăng nhập (lưu mã hóa DPAPI)"** → đăng nhập → đóng Client rồi mở lại → tự động khôi phục tài khoản từ file mã hóa `%LocalAppData%\TicketBookingClient\saved_session.dat` (chỉ ra điểm Cryptography gồm **TLS 1.2 + Pinning**, **BCrypt**, **CSPRNG**, **DPAPI**).

### Phút 3 — Multi Client (0,5đ) + App Logic & Socket Logic (5,0đ)
1. Trên **Client 1**, xem giao diện **Danh sách 15 phim có Poster thật**, lọc phim theo tên không dấu / thể loại / độ tuổi → bấm vào 1 phim mở **Nội Dung Phim** (Đạo diễn, Diễn viên, Rated, Tóm tắt, **Đánh giá sao `★` + bình luận có huy hiệu `✓ Đã mua vé`**).
2. Mở cùng 1 suất chiếu trên cả **Client 1** và **Client 2**:
   - Trên Client 1 bấm chọn **ghế VIP (hàng C–E, màu vàng `+15k`)** và **ghế Couple (hàng F, màu hồng tím `+25k/ghế`, bấm `F1` tự động giữ cả cặp `F1–F2`)**.
   - Ngay lập tức màn hình **Client 2** đổi các ghế đó sang **màu vàng (đang bị giữ bởi người khác)** thông qua broadcast `SEAT_UPDATED` & đồng bộ `SERVER_SYNC_SEAT` giữa 2 Server!
   - Giải thích khóa mức dòng `WITH (UPDLOCK, ROWLOCK)` trên SQL Server chống đặt trùng ghế và bộ quét `StartTimeoutWatcherAsync` tự nhả ghế sau 5 phút.

### Phút 4 — Thanh Toán QR, Combo Bắp Nước, Voucher, Email Vé & Soát Vé QR (App Logic + I/O 0,5đ)
1. Bấm **Thanh toán** trên Client 1 → hiện **Menu 10 món Bắp Nước** (CGV/Lotte/Galaxy Style) → chọn 1 *Couple Sweet Combo* + bấm chip mã giảm giá **`NHOM4`** → Server tính lại toàn bộ giá trị đơn hàng.
2. Màn hình **Mã QR thanh toán** hiện ra → dùng **điện thoại (cùng Wi-Fi)** quét mã QR → bấm **Xác nhận thanh toán** trên điện thoại (hoặc thử bấm **Hủy thanh toán** trước để chứng minh giữ nguyên ghế).
3. Client 1 báo **Thanh toán thành công**, đổi ghế sang **Đã bán (cam)** trên mọi Client, tự lưu biên nhận `.txt` (File I/O), và **tự động gửi Email Vé Điện Tử HTML có ảnh mã QR check-in** về Gmail!
4. Trên **Server Control Center (Cyber NOC)** bấm:
   - **`Soát vé QR`**: dán chuỗi QR từ vé Gmail (hoặc gõ `#GD...`) → lần 1 hiện khung **XANH LÁ (Hợp lệ + nhắc combo bắp nước)**, quét lại lần 2 hiện khung **ĐỎ CẢNH BÁO (Vé đã sử dụng!)** — có cả mã QR mở cổng Staff trên điện thoại (`/checkin`).
   - **`Thống kê doanh thu`**: xem 4 thẻ KPI, biểu đồ GDI+ Top phim & Doanh thu 7 ngày (Vé vs Combo), bấm **`Xuất báo cáo CSV`** (File I/O).
5. Mở nhanh **Trợ lý AI Chatbot** hỏi gợi ý phim/suất chiếu đang bán chạy và thử 1 câu prompt injection để thấy lớp bảo vệ AI Guard chặn lại và ghi log trên Server.

### Phút 5 — Demo via LAN (0,5đ)
1. Dùng laptop thứ 2 (hoặc điện thoại) kết nối **chung Wi-Fi** (hoặc phát Hotspot từ điện thoại).
2. Trên máy Client thứ 2, nhập **IP LAN của máy Server** (lấy từ `open_firewall_lan.bat`, ví dụ `192.168.1.25`) và Port **`9000`** → đăng nhập và giữ ghế → cả 2 máy đồng bộ real-time qua mạng LAN!
3. Điện thoại quét QR thanh toán trực tiếp qua IP LAN `:9001` cũng chính là minh chứng LAN trực quan.

### Phút 6 — Demo via Internet (0,5đ)
1. Trên máy chạy Load Balancer (`:9000`), bấm đúp **`scripts\start_internet_tunnel.bat`**.
2. Cửa sổ hiện ngay địa chỉ công cộng miễn phí dạng `tcp://<ten-mien>.a.free.pinggy.link:<port>` (KHÔNG cần cài phần mềm, KHÔNG cần thẻ Visa!).
3. Trên **máy thứ 2 đang kết nối mạng 4G riêng** (khác hoàn toàn mạng Wi-Fi của máy Server):
   - Mở Client → nhập `<ten-mien>.a.free.pinggy.link` vào ô **IP Load Balancer** và `<port>` vào ô **Port**.
   - Bấm **Đăng nhập** → chọn ghế, đặt vé real-time xuyên Internet!
   - *(Mẹo kiểm tra)*: Cho giảng viên xem rõ 2 máy dùng 2 mạng khác nhau (1 máy Wi-Fi, 1 máy 4G) mà ghế vẫn cập nhật tức thì qua đường hầm TLS 1.2!

*(Tùy chọn mở QR qua Internet 4G nếu giảng viên hỏi thêm)*: Tải `cloudflared.exe` và chạy `cloudflared tunnel --url http://127.0.0.1:9001`, dán URL `https://xxx.trycloudflare.com` vào khóa `PaymentPublicBaseUrl` trong `TicketBooking.Server.exe.config` rồi khởi động lại Server.

---

## 3. Bộ Câu Hỏi Vấn Đáp Hay Gặp & Cách Trả Lời Gọn

| Câu hỏi của giảng viên | Trả lời ngắn gọn, đúng trọng tâm |
|---|---|
| **1. Em dùng giao thức gì giữa Client và Server?** | TCP Socket (`TcpClient`/`TcpListener`) bọc **TLS 1.2 (`SslStream`)**, đóng khung bản tin bằng **JSON newline framing (`\n`)**, mỗi gói mang `RequestId` để ghép đúng request–response bất đồng bộ mà không bị lẫn với gói push `SEAT_UPDATED` / `PAYMENT_UPDATED`. |
| **2. Hai người bấm giữ cùng 1 ghế trong cùng mili-giây xử lý thế nào?** | Server dùng `SqlTransaction` với khóa mức dòng **`WITH (UPDLOCK, ROWLOCK)`** trên bảng `SeatReservations`. Chỉ đúng 1 luồng (kể cả khi 2 khách nối vào 2 Server khác nhau) lấy được khóa dòng và chuyển trạng thái sang `Held`, người thứ 2 nhận thông báo ghế đã bị giữ. |
| **3. Làm sao đồng bộ giữa Server-1 và Server-2?** | Hai lớp: (1) dùng chung 1 **SQL Server** làm nguồn chân lý, và (2) **`PeerSyncManager`** gửi gói `SERVER_SYNC_SEAT` qua kết nối TLS ngang hàng có xác thực `PeerAuthToken` để Server còn lại broadcast `SEAT_UPDATED` lập tức tới các Client của nó. |
| **4. Load Balancer chia tải theo thuật toán nào? Nếu 1 Server sập thì sao?** | Thuật toán **Least Connections kết hợp Round-Robin** (chọn Server ít Client nhất; nếu bằng nhau thì xoay vòng) kèm vòng lặp **Health Check `TlsPing`** mỗi 5 giây. Khi Server-1 sập, Load Balancer đánh dấu `OFFLINE`, còn Client tự kích hoạt **Auto-Reconnect + ReLogin** sang Server-2. |
| **5. Mã hóa bảo mật em áp dụng ở đâu?** | 4 lớp: **TLS 1.2 + Certificate Thumbprint Pinning** trên đường truyền mạng, **BCrypt** (có salt) băm mật khẩu trong DB, **CSPRNG** sinh OTP 6 số & token QR 96-bit, và **Windows DPAPI** mã hóa phiên "Ghi nhớ đăng nhập" trên máy Client. |
| **6. Khách giữ ghế rồi tắt app đột ngột hoặc không thanh toán thì sao?** | Khi socket Client đóng đột ngột, `TcpServer` gọi `ReleaseSeatsByUser` nhả ngay các ghế đang giữ. Nếu mạng treo ngầm, `StartTimeoutWatcherAsync` quét mỗi giây bằng lệnh nguyên tử `UPDATE ... OUTPUT WHERE UnlockTime <= GETDATE()` để tự mở lại ghế sau 5 phút. |
| **7. Làm sao chống khách dùng 1 mã QR vé điện tử đi qua cổng 2 lần?** | `CheckInTicket` thực thi lệnh SQL nguyên tử `UPDATE Transactions SET IsCheckedIn = 1, CheckedInAt = GETDATE() WHERE TransactionId = @TxId AND ISNULL(IsCheckedIn, 0) = 0`. Dù 2 nhân viên quét cùng lúc cũng chỉ đúng 1 lần hợp lệ, lần sau lập tức báo đỏ `ALREADY_USED` kèm giờ soát trước đó. |
| **8. Em chứng minh hệ thống ổn định bằng cách nào?** | Nhóm viết bộ kiểm thử tự động **125 unit tests** (`BookingTests` 61 tests + `TransportTests` 64 tests) và tích hợp sẵn công cụ **Stress Test 50 Bot TLS** bắn trực tiếp qua Load Balancer `:9000` chứng minh **0 Double-Booking** ngay trước mắt giảng viên. |

---

## 4. Màn Biểu Diễn "Chốt Hạ" 5 Tính Năng Showstopper (Ăn Trọn 5đ Độ Khó & Sáng Tạo)

1. **⚡ Stress Test 50 Bot TLS (`⚡ Stress Test 50 Bot` trên Server):** Chọn ghế `C4` → giữ đích `127.0.0.1:9000` (qua Load Balancer) → bấm **Bắn Stress Test** → chỉ vào kết quả **1 Bot thắng, 49 Bot bị chặn, 0 Double-Booking**, tỷ lệ chia tải `~50% Server-1 / ~50% Server-2` rồi bấm **Nhả ghế Bot** để dọn sạch.
2. **👁️ Live Presence & 📢 Push Thông Báo Flash Sale:** Mở cùng 1 suất chiếu trên 2 Client thấy badge **`● HOT: Đang có 2 người cùng xem suất này`** → trên Server bấm **`Gửi thông báo đẩy`** → chọn *"Mẫu Flash Sale"* → bấm Phát → Toast Banner nổi đồng loạt trên mọi màn hình Client (xuyên 2 Server)!
3. **📺 Màn hình TV Sảnh Rạp (`TV Sảnh (/board)` trên Server):** Mở trang `/board` trên trình duyệt/điện thoại → đặt vé trên Client → thấy số ghế trống trên bảng TV tụt xuống tự động sau 3 giây!
4. **💬 Phòng Thảo Luận Phim Live:** Vào Chi tiết phim trên 2 Client → bấm **`Thảo luận phim (Live)`** → chat qua lại tức thì, người đã mua vé phim đó tự có huy hiệu xanh **`✓ Đã mua vé`**.
5. **🛰️ Sơ Đồ Cụm Mạng & Soi Gói Tin (`Cụm Mạng & Gói Tin` trên Server):** Cho giảng viên xem sơ đồ sống động có hạt sáng chạy dọc dây TLS ↔ Server ↔ Peer/SQL và bảng JSON gói tin thực tế (đã tự ẩn mật khẩu/OTP).
