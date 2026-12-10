# 🎬 Hệ Thống Đặt Vé Xem Phim Thời Gian Thực (Real-Time Booking & Ticketing System)

> **Đồ án môn học:** Lập Trình Mạng Căn Bản (NT106) — **Nhóm 4**  
> Ứng dụng đặt vé xem phim đa máy khách (WinForms) kết hợp cụm đa máy chủ (**Multi-Server Cluster**), **TCP Load Balancer** hỗ trợ **Auto-Failover**, mã hóa **TLS 1.2**, khóa ghế mức dòng trên **SQL Server**, thanh toán & soát vé **QR Real-time**, **Gmail OTP / E-Ticket** và **Trợ lý AI**.

![.NET Framework](https://img.shields.io/badge/.NET%20Framework-4.7.2-512BD4?style=flat-square&logo=dotnet)
![C#](https://img.shields.io/badge/C%23-7.3-239120?style=flat-square&logo=csharp)
![SQL Server](https://img.shields.io/badge/SQL%20Server-Row--Level%20Locking-CC2927?style=flat-square&logo=microsoftsqlserver)
![TLS 1.2](https://img.shields.io/badge/Security-TLS%201.2%20%2B%20BCrypt%20%2B%20DPAPI-0EA5E9?style=flat-square)
![Tests](https://img.shields.io/badge/xUnit%20Tests-100%25%20Pass%20(.NET%208)-22C55E?style=flat-square)

---

## 👥 Thành Viên Nhóm 4

| STT | Họ và Tên | MSSV |
| :-: | :--- | :---: |
| 1 | **Trà Ngô Vĩnh Khiêm** | `25520843` |
| 2 | **Nguyễn Lê Hồng Hạnh** | `25520497` |
| 3 | **Bùi Thị Giang** | `25520461` |

---

## 📑 Mục Lục

1. [Kiến trúc hệ thống](#-kiến-trúc-hệ-thống)
2. [Cấu trúc thư mục dự án](#-cấu-trúc-thư-mục-dự-án)
3. [Tính năng nổi bật từ đầu tới cuối](#-tính-năng-nổi-bật-từ-đầu-tới-cuối)
4. [Các lớp bảo mật đã triển khai](#-các-lớp-bảo-mật-đã-triển-khai)
5. [Hướng dẫn cài đặt cho thành viên mới pull code](#-hướng-dẫn-cài-đặt-cho-thành-viên-mới-pull-code)
6. [Cách chạy Demo (1 máy & Nhiều máy LAN / Internet)](#-cách-chạy-demo-1-máy--nhiều-máy-lan--internet)
7. [Bảng tra nhanh: Cổng mạng, Voucher, Mã PIN & Đường dẫn Web](#-bảng-tra-nhanh-cổng-mạng-voucher-mã-pin--đường-dẫn-web)
8. [Kiểm thử tự động (Unit Tests)](#-kiểm-thử-tự-động-unit-tests)
9. [Xử lý sự cố thường gặp (Troubleshooting)](#-xử-lý-sự-cố-thường-gặp-troubleshooting)
10. [Lưu ý bảo mật khi Push GitHub / Nộp bài](#-lưu-ý-bảo-mật-khi-push-github--nộp-bài)

---

## 🏛 Kiến Trúc Hệ Thống

```mermaid
flowchart LR
    C1["WinForms Client 1"] -->|TCP + TLS 1.2| LB["TCP Load Balancer (:9000)<br/>Least Connections + Health Check"]
    C2["WinForms Client 2..N"] -->|TCP + TLS 1.2| LB

    LB -->|Forward TLS| S1["Server Node 1 (:8001)<br/>HTTP QR/Board/CheckIn (:9001)"]
    LB -->|Failover / Forward TLS| S2["Server Node 2 (:8002)<br/>HTTP QR/Board/CheckIn (:9002)"]

    S1 <-->|"PeerSync (TLS + PeerToken)<br/>Seat / Chat / Announcement"| S2

    S1 --> DB[("SQL Server<br/>TicketBookingDB<br/>UPDLOCK + ROWLOCK")]
    S2 --> DB

    S1 --> SMTP["Gmail SMTP<br/>OTP & Vé điện tử QR"]
    S1 --> AI["Gemini AI API<br/>Tư vấn phim & lịch chiếu"]
    PHONE["Điện thoại / Trình duyệt LAN"] -->|"HTTP /pay, /checkin, /board"| S1
```

### Luồng hoạt động chính
- **Client** kết nối qua **Load Balancer (`:9000`)** bằng phiên mã hóa **TLS 1.2** (Load Balancer chuyển tiếp trực tiếp luồng byte TLS — *TLS Passthrough*).
- **Load Balancer** phân tải theo thuật toán **Least Connections + Round-Robin**, tự động kiểm tra sức khỏe bằng gói `PING (Probe=true)` định kỳ. Khi **Server-1** tắt hoặc gặp sự cố, Client tự động **Auto-Failover** sang **Server-2**, tự đăng nhập lại và khôi phục trạng thái ghế đang giữ mà không văng ứng dụng.
- **Cụm Server** dùng chung cơ sở dữ liệu **SQL Server (`TicketBookingDB`)** với khóa mức dòng nguyên tử (`UPDATE ... WITH (UPDLOCK, ROWLOCK)` + retry deadlock `1205`) để đảm bảo **không bao giờ bán trùng ghế (Zero Double-Booking)** kể cả khi 50 bot cùng tranh 1 ghế qua 2 Server khác nhau.
- Các sự kiện ghế (`SEAT_UPDATED`), phòng chat phim (`MOVIE_CHAT_MESSAGE`) và thông báo hệ thống (`SYSTEM_ANNOUNCEMENT`) được đồng bộ tức thì giữa các Node qua **PeerSync** và phát broadcast xuống mọi Client.

---

## 📁 Cấu Trúc Thư Mục Dự Án

```text
nhom4_Real-time booking and ticketing system/
├── nhom4_Real-time booking and ticketing system.slnx   # Solution chính (.NET Framework 4.7.2)
├── nhom4_Real-time booking and ticketing system/       # WinForms Client (13 màn hình người dùng)
│   ├── Network/                                        # ClientConnection (TLS 1.2), AppSession (Auto-Failover)
│   ├── Posters/                                        # Poster 15 bộ phim (movie_1.jpg .. movie_15.jpg)
│   └── Frm*.cs                                         # Login, Register, OTP, MovieList, SeatBooking, QR, Chat, AI...
├── TicketBooking.Server/                               # Server Node + Giao diện quản trị Cyber Dark
│   ├── TcpServer.cs & RequestHandler.cs                # Xử lý TCP/TLS, định tuyến giao thức JSON
│   ├── BookingService.cs & SqlBookingRepository.cs     # Nghiệp vụ đặt vé, khóa dòng SQL, lịch chiếu 7 ngày
│   ├── PaymentHttpServer.cs & PaymentQrManager.cs      # Mini HTTP Server (/pay, /checkin, /board)
│   ├── EmailOtpService.cs & RegistrationOtpManager.cs  # Gửi Gmail OTP & Vé điện tử đính kèm ảnh QR
│   ├── PeerSyncManager.cs & MovieChatHub.cs            # Đồng bộ Multi-Server & Chat phòng phim
│   ├── AiChatService.cs                                # Trợ lý AI Gemini (có phòng thủ Prompt Injection)
│   └── Frm*.cs                                         # Admin: Suất chiếu, Doanh thu, Soát vé, Cluster, Stress Test
├── TicketBooking.LoadBalancer/                         # TCP Load Balancer độc lập (Least Connections + Failover)
├── TicketBooking.Shared/                               # Giao thức chung, bảng giá VIP/Couple/Combo/Voucher, QR Encoder
├── Database/                                           # Script khởi tạo SQL Server & các script migration
│   ├── TicketBookingDB.sql                             # Script tổng đầy đủ nhất (chạy 1 lần cho máy mới)
│   ├── MIGRATE_ADD_EMAIL.sql                           # Nâng cấp DB cũ: thêm cột Email
│   ├── MIGRATE_ADD_MOVIE_DETAILS.sql                   # Nâng cấp DB cũ: thêm chi tiết phim & Poster
│   └── MIGRATE_ADD_CINEMA_PRO.sql                      # Nâng cấp DB cũ: thêm Combo, Voucher, Check-in, Reviews
├── Tests/                                              # Bộ kiểm thử tự động xUnit (.NET 8)
│   ├── BookingTests/                                   # Test nghiệp vụ đặt vé, giá vé, voucher, soát vé, bảo mật
│   └── TransportTests/                                 # Test TLS 1.2, LoadBalancer, RequestHandler, HTTP QR/CheckIn
├── scripts/                                            # Script chạy nhanh cho demo & mạng LAN/Internet
│   ├── start_cluster_demo.bat                          # 1-Click bật 2 Server + 1 Load Balancer + 2 Client
│   ├── open_firewall_lan.bat                           # Mở 5 cổng Firewall để chơi nhiều máy chung Wi-Fi
│   └── start_internet_tunnel.bat                       # Mở đường hầm TCP qua Internet (ngrok)
└── docs/                                               # Tài liệu hướng dẫn chi tiết
    ├── DEMO_CHECKLIST_10_DIEM.md                       # Kịch bản thuyết trình & demo 10 điểm
    ├── GMAIL_OTP_SETUP.md                              # Hướng dẫn tạo Gmail App Password
    ├── LAN_INTERNET_SETUP.md                           # Hướng dẫn chạy đa máy LAN & Internet
    └── report.md                                       # Báo cáo kiểm thử nền tảng
```

---

## ✨ Tính Năng Nổi Bật Từ Đầu Tới Cuối

### 1. Phía Khách Hàng (Client WinForms)
- **Tài khoản & Bảo mật phiên:**
  - Đăng nhập bằng **Tên đăng nhập hoặc Gmail**, có tùy chọn **Ghi nhớ đăng nhập** (mã hóa bằng **Windows DPAPI** theo từng máy).
  - **Đăng ký tài khoản** xác thực bằng mã **OTP 6 chữ số gửi về Gmail** thật (hết hạn 5 phút, chống gửi spam).
  - **Quên mật khẩu** khôi phục qua Gmail OTP (tự động thu hồi các phiên đăng nhập cũ sau khi đổi mật khẩu).
- **Danh sách phim & Chi tiết chuẩn rạp CGV / Lotte:**
  - Tách 2 tab trực quan: **`PHIM ĐANG CHIẾU (12)`** và **`PHIM SẮP CHIẾU (3)`** (có badge `SẮP CHIẾU` và khóa nút mua vé).
  - Đầy đủ Poster, Đạo diễn, Diễn viên, Thể loại, Thời lượng, Rated độ tuổi (`P / T13 / T16 / T18`), Ngôn ngữ và Nội dung tóm tắt.
  - Tìm kiếm không dấu tiếng Việt, lọc theo **Thể loại** và **Độ tuổi**.
  - **Đánh giá sao & Bình luận khán giả** (gắn huy hiệu `✓ Đã mua vé` với khách đã mua vé thật) + **Phòng Chat thảo luận phim Live**.
- **Lịch chiếu tự động lặp lại hằng ngày (Rolling 7 ngày):**
  - Server tự động duy trì sẵn **6 khung giờ cố định mỗi ngày** (`09:30`, `12:15`, `15:00`, `17:45`, `20:15`, `22:45`) cho toàn bộ 12 phim đang chiếu trong **7 ngày liên tiếp** tính từ ngày hiện tại (tự sinh thêm khi qua `00:00` đêm hoặc mỗi khi mở lại Server dù sau 1 tháng).
  - Các suất đã qua giờ trong ngày hôm nay hiển thị làm xám `(Đã qua giờ)` và bị khóa bấm ở cả Client lẫn Server.
- **Sơ đồ 48 ghế Real-time (`A1–F8`):**
  - 3 hạng ghế với bảng giá chuẩn rạp: **Thường** (`A–B`), **VIP** (`C–E`, `+15.000đ`), **Couple** (`F`, `+25.000đ/ghế`, tự động chọn/hủy và kiểm soát bắt buộc đi theo cặp `F1–F2`, `F3–F4`, `F5–F6`, `F7–F8`).
  - Giữ ghế đồng hồ đếm ngược **5 phút**, tự động nhả ghế khi hết giờ; cập nhật màu ghế tức thì cho tất cả máy khác đang xem.
  - **Live Presence:** Hiển thị số người đang cùng xem suất chiếu theo thời gian thực (`● Đang có X người xem suất chiếu này`).
- **Combo Bắp Nước, Voucher & Thanh toán QR:**
  - Menu **10 món Combo Bắp Nước** theo nhóm + áp dụng **4 mã giảm giá Voucher** có kiểm tra điều kiện thực tế tại Server.
  - Tạo **mã QR thanh toán** để quét bằng điện thoại mở form web *Xác nhận / Hủy thanh toán* (có nút dự phòng mở ngay trên trình duyệt máy tính).
  - Thanh toán thành công tự động **gửi Vé Điện Tử kèm hình ảnh mã QR về Gmail** và lưu vào **Lịch sử mua vé** (hỗ trợ xuất file biên nhận `.txt`).
- **Trợ lý AI tư vấn phim (`FrmAI`):** Tích hợp Gemini AI trả lời gợi ý phim, giờ chiếu và hỗ trợ khách hàng trực tiếp trong app.

### 2. Phía Server & Công Cụ Quản Trị (Admin Tools)
- **Server Dashboard (Cyber Dark Theme):** Theo dõi kết nối, log phân màu theo sự kiện, chọn chế độ chạy **SQL Server** hoặc **RAM Mode**.
- **Quản lý Suất chiếu (`FrmShowtimeAdmin`):** Thêm / Sửa / Xóa suất chiếu, kiểm tra trùng lịch phòng, bảo vệ không cho sửa giá/phòng khi đã có ghế giữ hoặc đã bán.
- **Báo cáo Doanh thu & Xuất CSV (`FrmRevenueDashboard`):** Biểu đồ doanh thu 7 ngày, KPI vé/combo/voucher/tỷ lệ check-in, xuất báo cáo `.csv` (UTF-8 BOM, chống CSV Injection).
- **Soát Vé QR Chống Dùng Lại 2 Lần (`FrmTicketCheckin` & `/checkin`):** Quét mã QR từ vé Gmail hoặc nhập mã `#GD...`; quét lần 1 xác nhận hợp lệ, quét lần 2 lập tức cảnh báo `ALREADY_USED`. Cổng web `/checkin` trên điện thoại nhân viên được bảo vệ bằng mã PIN.
- **Màn hình TV Sảnh Rạp Live (`/board`):** Trang web hiển thị bảng lịch chiếu & số ghế trống tự làm mới mỗi 3 giây như màn hình TV ngoài sảnh rạp.
- **Giám sát Cụm & Soi Gói Tin (`FrmClusterMonitor`):** Vẽ sơ đồ mạng Topology trực tiếp (GDI+) + Live Packet Inspector (tự động che mật khẩu/OTP/PeerToken thành `***`).
- **Stress Test 50 Bot Tranh 1 Ghế (`FrmStressTestSimulator`):** Bắn đồng loạt tối đa 50 kết nối TLS thật qua Load Balancer vào cùng 1 ghế tại 1 thời điểm (Barrier) để chứng minh trực quan **đúng 1 bot thắng — 49 bot bị từ chối sạch (0% Double-Booking)**.
- **Phát Thông Báo Đẩy (`SYSTEM_ANNOUNCEMENT`):** Gửi banner thông báo từ Server đẩy ngay lên mọi cửa sổ Client đang mở (kèm PeerSync sang các Node khác).

---

## 🛡 Các Lớp Bảo Mật Đã Triển Khai

| Lớp bảo mật | Cơ chế áp dụng |
| :--- | :--- |
| **Mã hóa đường truyền** | **TLS 1.2** (`SslStream`) + **Certificate Thumbprint Pinning** trên Client (`ChainOrThumbprint`). |
| **Mật khẩu & Phiên cục bộ** | Hash mật khẩu bằng **BCrypt** (salt ngẫu nhiên); lưu phiên *Ghi nhớ đăng nhập* bằng **Windows DPAPI** (`ProtectedData`). |
| **Chống SQL Injection** | **100% Parameterized Query** trên toàn bộ `SqlBookingRepository.cs`. |
| **Chống giả mạo danh tính (IDOR)** | Server luôn dùng `session.UserId` đã xác thực (bỏ qua `req.UserId` từ Client); chặn phiên `IsProbe` gọi lệnh nghiệp vụ; thu hồi phiên cũ khi đổi mật khẩu OTP. |
| **Chống Brute-Force & Spam OTP** | Rate-limit đăng nhập (khóa tạm 30s sau 8 lần sai/phút); khóa chống race condition gửi mail OTP và giữ cooldown độc lập ngay cả khi nhập sai 5 lần. |
| **Chống DoS (OOM & Slowloris)** | `BoundedLineReader` giới hạn **64 KB/dòng** cho TCP JSON và **8 KB/dòng** cho HTTP; timeout bắt tay TLS 10s; timeout đọc HTTP 5s + `SemaphoreSlim(64)` + cache 2s cho `/api/board`. |
| **Bảo mật Cổng Web HTTP** | Bảo vệ `/checkin` bằng **Staff PIN** (`StaffCheckInPin`), thêm Security Headers (`X-Frame-Options: DENY`, `CSP: frame-ancestors 'none'`, `X-Content-Type-Options: nosniff`, `Referrer-Policy: same-origin`), chống **CSRF** (`Origin` + `Sec-Fetch-Site`), escape HTML chống XSS. |
| **Chống CSV & Prompt Injection** | `SanitizeCsvCell` trung hòa công thức Excel (`=`, `+`, `-`, `@`); AI giới hạn 300 ký tự, rate-limit, tách XML `<user_question>`, Canary Token & Output Filter. |

---

## 💻 Hướng Dẫn Cài Đặt Cho Thành Viên Mới Pull Code

### Yêu cầu môi trường (Windows 10 / 11)
- **Visual Studio 2022** (chọn workload *.NET desktop development* có sẵn **.NET Framework 4.7.2 Developer Pack**).
- **.NET 8 SDK** (chỉ cần nếu muốn chạy lệnh `dotnet test` cho bộ kiểm thử tự động).
- **SQL Server** (SQL Server Express / Developer) + **SSMS** (SQL Server Management Studio).

### Bước 1: Clone dự án về máy
```powershell
git clone https://github.com/25520843khiemtn/nhom4_Real-time-booking-and-ticketing-system.git
cd nhom4_Real-time-booking-and-ticketing-system
```
*(Nếu nhóm đang làm việc trên nhánh `fix/agent-audit`, chạy thêm `git checkout fix/agent-audit` nếu chưa merge về `main`).*

### Bước 2: Tạo Cơ sở dữ liệu SQL Server (`TicketBookingDB`)
1. Mở **SSMS**, kết nối vào SQL Server máy bạn (`localhost` — Windows Authentication).
2. Mở file `Database/TicketBookingDB.sql` và nhấn **Execute (`F5`)**.
   - Script này đã gộp sẵn **toàn bộ cấu trúc mới nhất** (Users + Email, 15 Movies + Poster + Mô tả, 3 Rooms + 48 ghế/phòng, Showtimes + Trigger tự khởi tạo 48 ghế, Transactions + Combo/Voucher/Check-in, MovieReviews).
   - **Không cần** chạy thêm các file `MIGRATE_*.sql` nếu tạo mới từ đầu (các file `MIGRATE_*.sql` chỉ dành cho máy đã cài DB phiên bản cũ).
3. Nếu SQL Server của bạn dùng instance khác `localhost` (ví dụ `.\SQLEXPRESS`), chỉ cần sửa `DefaultSqlConnectionString` trong `TicketBooking.Server/App.config` hoặc nhập trực tiếp vào ô **SQL Conn** trên giao diện Server.

### Bước 3: (Tuỳ chọn) Cấu hình Gmail OTP & Trợ lý AI Gemini
> *Không bắt buộc để chạy đặt vé cơ bản. Nếu muốn gửi Gmail OTP / Vé điện tử thật hoặc chat AI Gemini:*
- **Gmail OTP & E-Ticket:** Xem hướng dẫn tại `docs/GMAIL_OTP_SETUP.md`, tạo file `TicketBooking.Server\bin\Debug\smtp_config.txt` gồm 2 dòng:
  ```text
  email_cua_ban@gmail.com
  mat_khau_ung_dung_16_ky_tu
  ```
- **Gemini AI:** Tạo file `TicketBooking.Server\bin\Debug\gemini_key.txt` dán API Key của Google AI Studio vào dòng đầu tiên.
- **Chứng chỉ TLS (`server.pfx`):** Nếu chưa có file `TicketBooking.Server\server.pfx`, tạo chứng chỉ tự ký hoặc lấy file `server.pfx` nội bộ của nhóm đặt vào `TicketBooking.Server\` (mật khẩu mặc định `123456`).

### Bước 4: Build Solution
Mở file `nhom4_Real-time booking and ticketing system.slnx` bằng **Visual Studio** và nhấn **`Ctrl + Shift + B`**, **hoặc** chạy PowerShell tại thư mục gốc:
```powershell
dotnet build "nhom4_Real-time booking and ticketing system.slnx"
```

---

## 🚀 Cách Chạy Demo (1 Máy & Nhiều Máy LAN / Internet)

### Cách 1: Chạy 1-Click trên cùng 1 máy (Khuyên dùng khi test & demo)
1. Nháy đúp file **`scripts\start_cluster_demo.bat`**.
2. Script tự động bật trọn bộ **5 cửa sổ**:
   - **Server-1** (TCP `:8001` | HTTP QR/Board/CheckIn `:9001`)
   - **Server-2** (TCP `:8002` | HTTP QR/Board/CheckIn `:9002`)
   - **Load Balancer** (TCP `:9000` phân tải sang Server-1 & Server-2)
   - **2 cửa sổ Client WinForms** sẵn sàng đăng nhập 2 tài khoản khác nhau để test real-time & Failover.
3. Khi Server-1 khởi động lần đầu trong ngày, hệ thống tự động bổ sung đủ **6 khung giờ × 7 ngày** cho 12 phim Đang chiếu.

### Cách 2: Chạy Server máy A — Client máy B (Chung Wi-Fi / Hotspot)
1. **Trên máy chạy Server (Máy A):**
   - Bấm chuột phải **`scripts\open_firewall_lan.bat`** → chọn **Run as administrator** để mở 5 cổng `9000, 8001, 8002, 9001, 9002` và lấy địa chỉ **IPv4** của máy A (ví dụ `192.168.1.15`).
   - Chạy **`scripts\start_cluster_demo.bat`**.
2. **Trên máy Client khác (Máy B — không cần cài SQL Server hay Visual Studio):**
   - Copy nguyên thư mục `nhom4_Real-time booking and ticketing system\bin\Debug\` sang máy B.
   - Chạy `nhom4_Real-time booking and ticketing system.exe`.
   - Đổi ô **IP Load Balancer** thành **IPv4 của máy A** (ví dụ `192.168.1.15`), giữ nguyên **Port `9000`**, rồi đăng nhập.
   - *(Mẹo khi báo cáo trên lớp: phát Hotspot 4G từ điện thoại cho các máy cùng bắt vào để tránh Wi-Fi trường chặn LAN).*

### Cách 3: Hai máy khác mạng qua Internet
- Chạy **`scripts\start_internet_tunnel.bat`** (cần `ngrok` — chi tiết xem thêm tại `docs/LAN_INTERNET_SETUP.md`) hoặc dùng **Radmin VPN / ZeroTier** rồi kết nối như Cách 2.

---

## 📋 Bảng Tra Nhanh: Cổng Mạng, Voucher, Mã PIN & Đường Dẫn Web

### Cổng mạng mặc định
| Thành phần | Cổng mặc định | Chức năng |
| :--- | :---: | :--- |
| **Load Balancer** | `9000` | Điểm kết nối chính của tất cả Client (`TCP + TLS Passthrough`) |
| **Server-1 (TCP / HTTP)** | `8001` / `9001` | Xử lý đặt vé TLS & cổng Web QR / Soát vé / TV Sảnh |
| **Server-2 (TCP / HTTP)** | `8002` / `9002` | Node dự phòng Active-Active (PeerSync với Server-1) |

### Đường dẫn Web nội bộ (mở trên trình duyệt / điện thoại cùng Wi-Fi)
- **Màn hình TV Sảnh Rạp:** `http://<IP_SERVER>:9001/board`
- **Cổng Soát Vé Nhân Viên:** `http://<IP_SERVER>:9001/checkin` — Mã PIN mặc định: **`STAFF2026`** *(có thể đổi trong `TicketBooking.Server/App.config` khóa `StaffCheckInPin`; quét QR trong cửa sổ `Soát Vé QR` trên Server sẽ tự điền sẵn PIN)*.
- **Trang Xác Nhận Thanh Toán QR:** `http://<IP_SERVER>:9001/pay/<token>` *(tự sinh theo từng đơn hàng)*.

### Danh sách Mã giảm giá (Voucher)
| Mã Voucher | Ưu đãi | Điều kiện áp dụng |
| :--- | :--- | :--- |
| **`NHOM4`** | Giảm **15%** (tối đa `50.000đ`) | Đơn hàng từ `80.000đ` |
| **`SINHVIEN20`** | Giảm thẳng **`20.000đ`** | Đơn hàng từ `70.000đ` |
| **`VIP10`** | Giảm **10%** (tối đa `40.000đ`) | Đơn từ `100.000đ` và **có ít nhất 1 ghế VIP hoặc Couple** |
| **`GIAM30K`** | Giảm thẳng **`30.000đ`** | Đơn từ `180.000đ` và **có kèm ít nhất 1 Combo bắp nước** |

### Tài khoản mẫu (chế độ RAM Mode test nhanh không cần SQL)
- `khiem` / `123456` | `hanh` / `123456` | `giang` / `123456`  
*(Khi chạy SQL Mode, có thể đăng ký mới trực tiếp từ màn hình Đăng ký của Client).*

---

## 🧪 Kiểm Thử Tự Động (Unit Tests)

Bộ kiểm thử nằm trong `Tests/TicketBooking.Tests.sln` (sử dụng **xUnit** trên **.NET 8**, liên kết trực tiếp mã nguồn production):

```powershell
dotnet test "Tests/TicketBooking.Tests.sln"
```

Phạm vi bao phủ:
- **`BookingTests`**: Giữ/hủy/mua ghế, hết hạn 5 phút, tranh chấp đa luồng, phụ thu VIP/Couple, chặn mua lẻ ghế Couple ở Server, kiểm tra điều kiện Voucher & Combo, soát vé QR đa luồng chống dùng 2 lần, `IsComingSoonMovie`, chống CSV Injection, `BoundedLineReader` chống OOM DoS.
- **`TransportTests`**: Bắt tay TLS 1.2, chứng thực Thumbprint, LoadBalancer Least Connections & Failover & chống giảm âm bộ đếm, `RequestHandler` (chặn giả mạo `UserId`, chặn `IsProbe`, rate-limit `LOGIN`, bắt buộc login cho Watchers/Chat, xác thực `PeerToken`), `RegistrationOtpManager`, `PaymentHttpServer` (QR confirm/cancel, Staff PIN `/checkin`, Security Headers, chống CSRF cross-origin), `MaskSensitiveJson`.

> Xem thêm kịch bản trình diễn chi tiết từng bước để báo cáo tại [`docs/DEMO_CHECKLIST_10_DIEM.md`](docs/DEMO_CHECKLIST_10_DIEM.md).

---

## 🛠 Xử Lý Sự Cố Thường Gặp (Troubleshooting)

1. **Build báo lỗi không ghi đè được file `.exe` (`The process cannot access the file`):**
   - Đóng hết các cửa sổ `TicketBooking.Server`, `TicketBooking.LoadBalancer` và Client cũ đang chạy rồi build lại.
2. **Server báo không kết nối được SQL Server:**
   - Kiểm tra dịch vụ `SQL Server (MSSQLSERVER)` đang chạy và đã thực thi file `Database/TicketBookingDB.sql`. Nếu dùng `SQLEXPRESS`, sửa `Server=localhost` thành `Server=.\SQLEXPRESS` trong ô `SQL Conn`.
3. **Điện thoại quét QR hoặc máy bạn cùng Wi-Fi không kết nối được:**
   - Chạy `scripts\open_firewall_lan.bat` bằng quyền **Administrator**; nếu Wi-Fi trường chặn kết nối ngang hàng, hãy dùng Hotspot phát từ điện thoại.
4. **Không thấy mã OTP Gmail khi chưa cấu hình `smtp_config.txt`:**
   - Có thể bật tạm `<add key="AllowDevOtpInServerLog" value="true" />` trong `TicketBooking.Server/App.config` để xem mã OTP 6 số trực tiếp trên cửa sổ Log của Server khi demo offline.

---

## 🔒 Lưu Ý Bảo Mật Khi Push GitHub / Nộp Bài

- File `.gitignore` đã tự động chặn các file nhạy cảm (`smtp_config.txt`, `gemini_key.txt`, `*.pfx`, `bin/`, `obj/`, `.archify/`).
- **Trước khi nén `.zip` nộp bài trực tiếp cho giảng viên**, nhớ **xóa sạch thư mục `bin/` và `obj/`** trong các project để tránh đính kèm nhầm mật khẩu ứng dụng Gmail (`smtp_config.txt`) hoặc API Key (`gemini_key.txt`) đang lưu ở máy cá nhân.
