-- ============================================================
-- MIGRATION AN TOÀN (IDEMPOTENT): NÂNG CẤP CINEMA PRO
-- 1. Mở rộng bảng Transactions thêm Combo, Voucher và Check-in QR
-- 2. Tạo bảng mới MovieReviews để chấm sao & bình luận phim
-- KHÔNG XÓA / KHÔNG TRUNCATE BẤT KỲ DỮ LIỆU NÀO HIỆN CÓ
-- ============================================================
USE TicketBookingDB;
GO

IF COL_LENGTH('dbo.Transactions', 'ComboSummary') IS NULL
    ALTER TABLE dbo.Transactions ADD ComboSummary NVARCHAR(500) NULL;

IF COL_LENGTH('dbo.Transactions', 'ComboTotal') IS NULL
    ALTER TABLE dbo.Transactions ADD ComboTotal DECIMAL(18, 0) NOT NULL CONSTRAINT DF_Transactions_ComboTotal DEFAULT 0;

IF COL_LENGTH('dbo.Transactions', 'VoucherCode') IS NULL
    ALTER TABLE dbo.Transactions ADD VoucherCode NVARCHAR(50) NULL;

IF COL_LENGTH('dbo.Transactions', 'DiscountAmount') IS NULL
    ALTER TABLE dbo.Transactions ADD DiscountAmount DECIMAL(18, 0) NOT NULL CONSTRAINT DF_Transactions_DiscountAmount DEFAULT 0;

IF COL_LENGTH('dbo.Transactions', 'IsCheckedIn') IS NULL
    ALTER TABLE dbo.Transactions ADD IsCheckedIn BIT NOT NULL CONSTRAINT DF_Transactions_IsCheckedIn DEFAULT 0;

IF COL_LENGTH('dbo.Transactions', 'CheckedInAt') IS NULL
    ALTER TABLE dbo.Transactions ADD CheckedInAt DATETIME NULL;

IF COL_LENGTH('dbo.Transactions', 'CheckedInBy') IS NULL
    ALTER TABLE dbo.Transactions ADD CheckedInBy NVARCHAR(100) NULL;
GO

IF OBJECT_ID('dbo.MovieReviews', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.MovieReviews (
        ReviewId INT IDENTITY(1,1) PRIMARY KEY,
        MovieId INT NOT NULL,
        UserId INT NOT NULL,
        Username NVARCHAR(50) NOT NULL,
        FullName NVARCHAR(100) NULL,
        Rating INT NOT NULL CHECK (Rating BETWEEN 1 AND 5),
        Comment NVARCHAR(1000) NULL,
        CreatedAt DATETIME NOT NULL DEFAULT GETDATE(),
        UpdatedAt DATETIME NOT NULL DEFAULT GETDATE(),
        CONSTRAINT FK_MovieReviews_Movies FOREIGN KEY (MovieId) REFERENCES dbo.Movies(MovieId),
        CONSTRAINT FK_MovieReviews_Users FOREIGN KEY (UserId) REFERENCES dbo.Users(UserId),
        CONSTRAINT UQ_MovieReviews_Movie_User UNIQUE (MovieId, UserId)
    );
END
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_MovieReviews_MovieId_UpdatedAt' AND object_id = OBJECT_ID('dbo.MovieReviews'))
BEGIN
    CREATE INDEX IX_MovieReviews_MovieId_UpdatedAt
    ON dbo.MovieReviews (MovieId, UpdatedAt DESC);
END
GO

PRINT N'Migration MIGRATE_ADD_CINEMA_PRO.sql hoàn tất an toàn!';
GO
