# Hướng dẫn cấu hình Đăng ký Gmail OTP & Lưu tài khoản vào SQL Server

## 1. Cập nhật bảng `Users` trên SQL Server (1 lần duy nhất)
Nếu máy bạn đã cài `TicketBookingDB` từ trước, hãy mở **SQL Server Management Studio (SSMS)**, chọn database `TicketBookingDB` và chạy file:

- `Database/MIGRATE_ADD_EMAIL.sql`

Script này hoàn toàn an toàn (**không xóa hay mất dữ liệu cũ**): nó chỉ thêm cột `Email`, `IsEmailVerified` và chỉ mục duy nhất `UX_Users_Email` trên bảng `Users`.

> **Lưu ý khi khởi động `TicketBooking.Server`:** Để tài khoản đăng ký được lưu bền vững sau khi tắt/mở lại Server, hãy nhập chuỗi kết nối SQL Server vào ô **SQL Conn** (hoặc cấu hình `DefaultSqlConnectionString` trong `TicketBooking.Server/App.config`). Nếu để trống `SQL Conn`, Server chạy ở chế độ RAM tạm và sẽ mất dữ liệu khi tắt.

---

## 2. Tạo Gmail App Password (16 ký tự)
Google không cho phép ứng dụng gửi SMTP bằng mật khẩu đăng nhập Gmail thông thường. Bạn cần tạo **App Password** cho 1 tài khoản Gmail dùng để gửi mã xác nhận:

1. Truy cập tài khoản Google: `https://myaccount.google.com/security`
2. Bật **Xác minh 2 bước (2-Step Verification)** nếu chưa bật.
3. Vào mục **Mật khẩu ứng dụng (App passwords)** (hoặc truy cập trực tiếp `https://myaccount.google.com/apppasswords`).
4. Đặt tên ứng dụng (ví dụ: `TicketBookingServer`) -> bấm **Tạo (Create)**.
5. Sao chép chuỗi mật khẩu 16 ký tự Google cấp (dạng `abcd efgh ijkl mnop`).

---

## 3. Tạo file `smtp_config.txt` (không bị đẩy lên GitHub)
Tạo file tên `smtp_config.txt` đặt **cạnh `TicketBooking.Server.exe`** (thường là `TicketBooking.Server/bin/Debug/smtp_config.txt`, hoặc đặt ngay trong thư mục `TicketBooking.Server/smtp_config.txt` — Server sẽ tự tìm).

Nội dung file gồm 2 dòng (có thể có hoặc không có khoảng trắng trong App Password):

```text
Email=ten_gmail_gui_cua_ban@gmail.com
AppPassword=abcd efgh ijkl mnop
```

*(Hoặc chỉ cần ghi 2 dòng trần: dòng 1 là Gmail gửi, dòng 2 là App Password 16 ký tự.)*

> File `smtp_config.txt` đã được đưa vào `.gitignore` để tuyệt đối không bị lộ mật khẩu khi đẩy code lên Git.

---

## 4. Chế độ dự phòng khi mất mạng / Wi-Fi trường chặn SMTP
Mặc định trong `TicketBooking.Server/App.config`:

```xml
<add key="AllowDevOtpInServerLog" value="false" />
```

- Khi `false` (mặc định): Server **bắt buộc gửi Gmail thật** qua `smtp.gmail.com:587` (TLS) và không in mã OTP ra log.
- Nếu hôm bảo vệ đồ án mạng bị mất hoặc Wi-Fi phòng học chặn cổng `587`, bạn có thể đổi giá trị này thành `true` trong `TicketBooking.Server.exe.config` (hoặc `App.config` rồi build lại) và khởi động lại Server: khi đó Server sẽ tự in mã OTP 6 chữ số lên cửa sổ Log của Server với tiền tố `[OTP_DEV]` để tiếp tục demo luồng đăng ký & lưu Database mà không bị gián đoạn.
