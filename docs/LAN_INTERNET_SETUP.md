# Hướng dẫn triển khai Multi-Server qua LAN & Internet

Tài liệu này hướng dẫn nhóm tạo chứng chỉ TLS `server.pfx` và cấu hình file `App.config` để chạy hệ thống trên nhiều máy trong **mạng LAN** hoặc qua **Internet** mà không cần sửa lại mã nguồn C#.

---

## 1. Tạo chứng chỉ TLS self-signed (`server.pfx`) khi triển khai mới

> File `*.pfx` không được commit lên Git (`.gitignore` đã chặn `*.pfx`). Mỗi máy chạy Server cần có `server.pfx` nằm cạnh `TicketBooking.Server.exe` (ví dụ `TicketBooking.Server\bin\Debug\server.pfx`).

Mở **PowerShell** trên máy Server và chạy:

```powershell
$cert = New-SelfSignedCertificate `
  -DnsName "localhost", "192.168.1.10" `
  -CertStoreLocation "Cert:\CurrentUser\My" `
  -NotAfter (Get-Date).AddYears(2)

$pwd = ConvertTo-SecureString -String "123456" -Force -AsPlainText
Export-PfxCertificate -Cert $cert -FilePath ".\server.pfx" -Password $pwd

Write-Host "Thumbprint:" $cert.Thumbprint
```

*Lưu ý:*
- Có thể thay `-DnsName` bằng tên miền hoặc IP LAN thực tế của máy Server.
- Copy file `server.pfx` vào thư mục chạy của `TicketBooking.Server.exe` (hoặc chỉnh `TlsCertPath` / `TlsCertPassword` trong `TicketBooking.Server.exe.config`).
- Ngoài ra, khi nhấn **Start Server**, dòng log đầu tiên của `Form1` cũng tự in ra chính xác **`TLS Thumbprint: ...`** để copy nhanh.

---

## 2. Cấu hình chạy nhiều máy trong mạng LAN

Giả sử sơ đồ mẫu:
- **SQL Server dùng chung:** `192.168.1.5` (nhớ bật TCP/IP port `1433` và mở Firewall).
- **Server-1:** `192.168.1.10:8001`
- **Server-2:** `192.168.1.11:8002`
- **Load Balancer:** `192.168.1.20:9000`
- **Client WinForms:** máy bất kỳ trong LAN nhập `192.168.1.20` : `9000`

### A. Trên mỗi `TicketBooking.Server` (`App.config` / `TicketBooking.Server.exe.config`)
- Giữ chung `PeerAuthToken` giữa các Server (`TicketBooking-Cluster-Sync-2026` hoặc chuỗi bí mật nhóm chọn).
- Nếu 2 Server dùng cùng 1 file `server.pfx`, có thể giữ nguyên hoặc dán thumbprint vào `AllowedPeerThumbprints`; nếu dùng 2 file `server.pfx` khác nhau, điền cả 2 thumbprint cách nhau bằng dấu `;`:
  ```xml
  <add key="PeerTlsValidationMode" value="ChainOrThumbprint" />
  <add key="AllowedPeerThumbprints" value="THUMB_SERVER_1;THUMB_SERVER_2" />
  ```
- Nhập IP peer khi chạy (`Server-1` nhập `192.168.1.11:8002`, `Server-2` nhập `192.168.1.10:8001`) và điền **cùng chuỗi SQL Connection String** trỏ tới `192.168.1.5`.

### B. Trên `TicketBooking.LoadBalancer` (`App.config` / `TicketBooking.LoadBalancer.exe.config`)
```xml
<appSettings>
    <add key="ListenPort" value="9000" />
    <add key="HealthCheckIntervalMs" value="5000" />
    <add key="HealthCheckMode" value="TlsPing" />
    <add key="BackendNodes" value="Server-1=192.168.1.10:8001;Server-2=192.168.1.11:8002" />
    <add key="NodeTlsValidationMode" value="ChainOrThumbprint" />
    <add key="AllowedNodeThumbprints" value="THUMB_SERVER_1;THUMB_SERVER_2" />
    <add key="NodeTlsTargetHost" value="localhost" />
</appSettings>
```
Hoặc chạy bằng dòng lệnh:
```bash
TicketBooking.LoadBalancer.exe --port 9000 --nodes "Server-1=192.168.1.10:8001;Server-2=192.168.1.11:8002" --mode TlsPing
```

### C. Trên Client WinForms (`nhom4_Real-time booking and ticketing system.exe.config`)
- Nếu các Server dùng nhiều thumbprint khác nhau trong LAN, thêm vào `AllowedThumbprints`:
  ```xml
  <add key="ServerThumbprint" value="THUMB_SERVER_1" />
  <add key="AllowedThumbprints" value="THUMB_SERVER_2" />
  <add key="TlsValidationMode" value="ChainOrThumbprint" />
  <add key="TlsTargetHost" value="localhost" />
  <add key="ConnectTimeoutMs" value="5000" />
  <add key="KeepAliveIntervalSeconds" value="30" />
  ```

---

## 3. Cấu hình chạy qua Internet (Tunnel / Domain thật)

- **Trường hợp 1 — TCP Tunnel (`ngrok tcp 9000`, `frp`, Port Forwarding router):**
  - Tunnel chuyển tiếp nguyên luồng TLS từ Server về Client -> giữ `TlsValidationMode="ChainOrThumbprint"`, `TlsTargetHost="localhost"`, và giữ `AllowedThumbprints` khớp cert của Server.
  - Bật `KeepAliveIntervalSeconds="30"` (mặc định) giúp Client tự gửi `PING` chống NAT/tunnel cắt kết nối đứng yên.

- **Trường hợp 2 — Reverse Proxy / Domain có chứng chỉ CA hợp lệ (Let's Encrypt, Cloudflare):**
  - Đặt `TlsValidationMode="Chain"` (hoặc `"ChainOrThumbprint"`) và đặt `TlsTargetHost=""` (để rỗng cho Client tự lấy đúng tên miền người dùng nhập ở màn hình Đăng nhập làm SNI).
