-- ============================================================
-- LÀM MỚI LỊCH CHIẾU QUÁ HẠN SANG HÔM NAY / NGÀY MAI / NGÀY KIA
-- An toàn tuyệt đối: KHÔNG xóa dữ liệu Users, Movies, Transactions hay SeatReservations.
-- ============================================================
USE TicketBookingDB;
GO

DECLARE @today DATE = CAST(GETDATE() AS DATE);
DECLARE @minDate DATE;
DECLARE @maxDate DATE;

SELECT @minDate = MIN(CAST(StartTime AS DATE)),
       @maxDate = MAX(CAST(StartTime AS DATE))
FROM dbo.Showtimes;

IF @maxDate IS NULL
BEGIN
    PRINT N'Bảng Showtimes hiện chưa có suất chiếu nào.';
END
ELSE IF @maxDate >= @today
BEGIN
    PRINT N'Đã có suất chiếu từ hôm nay trở đi, không cần tịnh tiến ngày chiếu.';
END
ELSE
BEGIN
    DECLARE @shiftDays INT = DATEDIFF(DAY, @minDate, @today);
    IF @shiftDays > 0
    BEGIN
        UPDATE dbo.Showtimes
        SET StartTime = DATEADD(DAY, @shiftDays, StartTime);
        PRINT N'Đã tịnh tiến ' + CAST(@@ROWCOUNT AS NVARCHAR(20)) + N' suất chiếu lên lịch hiện tại.';
    END
END
GO

SELECT TOP 15 st.ShowtimeId, m.Title, r.RoomName, st.StartTime, st.TicketPrice
FROM dbo.Showtimes st
JOIN dbo.Movies m ON st.MovieId = m.MovieId
JOIN dbo.Rooms r ON st.RoomId = r.RoomId
ORDER BY st.StartTime ASC;
GO
