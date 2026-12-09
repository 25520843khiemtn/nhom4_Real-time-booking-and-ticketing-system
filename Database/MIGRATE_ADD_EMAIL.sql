-- ============================================================
-- MIGRATION AN TOÀN: BỔ SUNG CỘT EMAIL & TRẠNG THÁI XÁC THỰC CHO BẢNG Users
-- Chạy script này trực tiếp trên Database TicketBookingDB hiện có (KHÔNG xóa dữ liệu cũ).
-- ============================================================
USE TicketBookingDB;
GO

IF COL_LENGTH(N'dbo.Users', N'Email') IS NULL
BEGIN
    ALTER TABLE dbo.Users
        ADD Email NVARCHAR(150) NULL;
    PRINT N'Đã thêm cột Email vào bảng Users.';
END
ELSE
BEGIN
    PRINT N'Cột Email đã tồn tại trên bảng Users.';
END
GO

IF COL_LENGTH(N'dbo.Users', N'IsEmailVerified') IS NULL
BEGIN
    ALTER TABLE dbo.Users
        ADD IsEmailVerified BIT NOT NULL
        CONSTRAINT DF_Users_IsEmailVerified DEFAULT 1;
    PRINT N'Đã thêm cột IsEmailVerified vào bảng Users.';
END
ELSE
BEGIN
    PRINT N'Cột IsEmailVerified đã tồn tại trên bảng Users.';
END
GO

IF NOT EXISTS (
    SELECT 1
    FROM sys.indexes
    WHERE name = N'UX_Users_Email'
      AND object_id = OBJECT_ID(N'dbo.Users')
)
BEGIN
    CREATE UNIQUE NONCLUSTERED INDEX UX_Users_Email
    ON dbo.Users (Email)
    WHERE Email IS NOT NULL;
    PRINT N'Đã tạo chỉ mục duy nhất UX_Users_Email trên cột Email.';
END
ELSE
BEGIN
    PRINT N'Chỉ mục UX_Users_Email đã tồn tại.';
END
GO


 SELECT UserId, Username, FullName, Email, IsEmailVerified,
      CreatedAt FROM Users;
