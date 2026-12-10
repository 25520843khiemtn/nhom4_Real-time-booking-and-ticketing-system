USE master;
GO

-- ============================================================
-- PHẦN 1: KHỞI TẠO DATABASE (AN TOÀN KHI CHẠY LẠI NHIỀU LẦN)
-- ============================================================
IF DB_ID(N'TicketBookingDB') IS NOT NULL
BEGIN
    ALTER DATABASE TicketBookingDB SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
    DROP DATABASE TicketBookingDB;
END
GO

CREATE DATABASE TicketBookingDB;
GO

USE TicketBookingDB;
GO

-- ============================================================
-- PHẦN 2: TẠO 8 BẢNG CHÍNH & RÀNG BUỘC TOÀN VẸN (PK, FK, CHECK)
-- ============================================================

-- 1. Bảng Users: Cột PasswordHash VARCHAR(100) chứa chuỗi băm 60 ký tự của bcrypt
CREATE TABLE Users (
    UserId INT IDENTITY(1,1) PRIMARY KEY,
    Username NVARCHAR(50) NOT NULL UNIQUE,
    PasswordHash VARCHAR(100) NOT NULL,
    FullName NVARCHAR(100) NULL,
    Email NVARCHAR(150) NULL,
    IsEmailVerified BIT NOT NULL CONSTRAINT DF_Users_IsEmailVerified DEFAULT 1,
    CreatedAt DATETIME NOT NULL DEFAULT GETDATE()
);
GO

-- 2. Bảng Movies: Danh sách phim (kèm thông tin chi tiết & poster)
CREATE TABLE Movies (
    MovieId INT IDENTITY(1,1) PRIMARY KEY,
    Title NVARCHAR(200) NOT NULL,
    DurationMinutes INT NOT NULL CHECK (DurationMinutes > 0),
    Genre NVARCHAR(100) NOT NULL,
    Director NVARCHAR(150) NULL,
    [Cast] NVARCHAR(400) NULL,
    ReleaseDate NVARCHAR(30) NULL,
    [Language] NVARCHAR(100) NULL,
    AgeRating NVARCHAR(20) NULL,
    AgeRatingDesc NVARCHAR(200) NULL,
    [Description] NVARCHAR(MAX) NULL,
    PosterFile NVARCHAR(255) NULL
);
GO

-- 3. Bảng Rooms: Danh sách phòng chiếu (mặc định 48 ghế = 6 hàng x 8 cột)
CREATE TABLE Rooms (
    RoomId INT IDENTITY(1,1) PRIMARY KEY,
    RoomName NVARCHAR(50) NOT NULL UNIQUE,
    TotalSeats INT NOT NULL DEFAULT 48 CHECK (TotalSeats > 0)
);
GO

-- 4. Bảng Seats: Cấu trúc ghế cố định của từng phòng (A1 -> F8)
CREATE TABLE Seats (
    RoomId INT NOT NULL,
    SeatId VARCHAR(10) NOT NULL,
    RowLabel CHAR(1) NOT NULL,
    ColNumber INT NOT NULL CHECK (ColNumber > 0),
    CONSTRAINT PK_Seats PRIMARY KEY (RoomId, SeatId),
    CONSTRAINT FK_Seats_Rooms FOREIGN KEY (RoomId) REFERENCES Rooms(RoomId)
);
GO

-- 5. Bảng Showtimes: Suất chiếu theo phim, phòng và khung giờ
CREATE TABLE Showtimes (
    ShowtimeId INT IDENTITY(1,1) PRIMARY KEY,
    MovieId INT NOT NULL,
    RoomId INT NOT NULL,
    StartTime DATETIME NOT NULL,
    TicketPrice DECIMAL(18, 0) NOT NULL CHECK (TicketPrice >= 0),
    CONSTRAINT FK_Showtimes_Movies FOREIGN KEY (MovieId) REFERENCES Movies(MovieId),
    CONSTRAINT FK_Showtimes_Rooms FOREIGN KEY (RoomId) REFERENCES Rooms(RoomId)
);
GO

-- 6. Bảng SeatReservations: Quản lý trạng thái ghế thời gian thực cho từng suất chiếu
-- Quy ước Status: 0 = Available (Trống), 1 = Held (Đang giữ), 2 = Sold (Đã bán)
CREATE TABLE SeatReservations (
    ShowtimeId INT NOT NULL,
    SeatId VARCHAR(10) NOT NULL,
    Status INT NOT NULL DEFAULT 0 CHECK (Status IN (0, 1, 2)),
    LockedBy INT NULL,
    UnlockTime DATETIME NULL,
    CONSTRAINT PK_SeatReservations PRIMARY KEY (ShowtimeId, SeatId),
    CONSTRAINT FK_SeatReservations_Showtimes FOREIGN KEY (ShowtimeId) REFERENCES Showtimes(ShowtimeId),
    CONSTRAINT FK_SeatReservations_Users FOREIGN KEY (LockedBy) REFERENCES Users(UserId)
);
GO

-- 7. Bảng Transactions: Hóa đơn tổng khi khách thanh toán thành công
CREATE TABLE Transactions (
    TransactionId INT IDENTITY(1,1) PRIMARY KEY,
    UserId INT NOT NULL,
    ShowtimeId INT NOT NULL,
    BuyTime DATETIME NOT NULL DEFAULT GETDATE(),
    TotalPrice DECIMAL(18, 0) NOT NULL CHECK (TotalPrice >= 0),
    ComboSummary NVARCHAR(500) NULL,
    ComboTotal DECIMAL(18, 0) NOT NULL CONSTRAINT DF_Transactions_ComboTotal DEFAULT 0,
    VoucherCode NVARCHAR(50) NULL,
    DiscountAmount DECIMAL(18, 0) NOT NULL CONSTRAINT DF_Transactions_DiscountAmount DEFAULT 0,
    IsCheckedIn BIT NOT NULL CONSTRAINT DF_Transactions_IsCheckedIn DEFAULT 0,
    CheckedInAt DATETIME NULL,
    CheckedInBy NVARCHAR(100) NULL,
    CONSTRAINT FK_Transactions_Users FOREIGN KEY (UserId) REFERENCES Users(UserId),
    CONSTRAINT FK_Transactions_Showtimes FOREIGN KEY (ShowtimeId) REFERENCES Showtimes(ShowtimeId)
);
GO

-- 8. Bảng TransactionDetails: Chi tiết từng ghế trong hóa đơn
CREATE TABLE TransactionDetails (
    DetailId INT IDENTITY(1,1) PRIMARY KEY,
    TransactionId INT NOT NULL,
    SeatId VARCHAR(10) NOT NULL,
    UnitPrice DECIMAL(18, 0) NOT NULL CHECK (UnitPrice >= 0),
    CONSTRAINT FK_TransactionDetails_Transactions FOREIGN KEY (TransactionId) REFERENCES Transactions(TransactionId)
);
GO

-- 9. Bảng MovieReviews: Đánh giá phim & chấm điểm sao của khán giả
CREATE TABLE MovieReviews (
    ReviewId INT IDENTITY(1,1) PRIMARY KEY,
    MovieId INT NOT NULL,
    UserId INT NOT NULL,
    Username NVARCHAR(50) NOT NULL,
    FullName NVARCHAR(100) NULL,
    Rating INT NOT NULL CHECK (Rating BETWEEN 1 AND 5),
    Comment NVARCHAR(1000) NULL,
    CreatedAt DATETIME NOT NULL DEFAULT GETDATE(),
    UpdatedAt DATETIME NOT NULL DEFAULT GETDATE(),
    CONSTRAINT FK_MovieReviews_Movies FOREIGN KEY (MovieId) REFERENCES Movies(MovieId),
    CONSTRAINT FK_MovieReviews_Users FOREIGN KEY (UserId) REFERENCES Users(UserId),
    CONSTRAINT UQ_MovieReviews_Movie_User UNIQUE (MovieId, UserId)
);
GO

-- ============================================================
-- PHẦN 3: INDEX TỐI ƯU ĐA LUỒNG & MULTI-SERVER
-- ============================================================

-- 1. Tối ưu cho StartTimeoutWatcherAsync quét ghế quá hạn 5 phút mà không khóa cả bảng
CREATE INDEX IX_SeatReservations_Status_UnlockTime
ON SeatReservations (Status, UnlockTime)
INCLUDE (ShowtimeId, SeatId);
GO

-- 2. Tối ưu cho ReleaseSeatsByUser khi 1 Client ngắt kết nối đột ngột
CREATE INDEX IX_SeatReservations_LockedBy
ON SeatReservations (LockedBy)
WHERE Status = 1;
GO

-- 3. Tối ưu cho GET_SHOWTIMES lọc theo phim và ngày chiếu
CREATE INDEX IX_Showtimes_MovieId_StartTime
ON Showtimes (MovieId, StartTime);
GO

-- 4. Tối ưu cho GET_HISTORY lấy lịch sử mua vé mới nhất của người dùng
CREATE INDEX IX_Transactions_UserId_BuyTime
ON Transactions (UserId, BuyTime DESC);
GO

-- 5. Đảm bảo mỗi địa chỉ Email chỉ gắn với duy nhất 1 tài khoản (cho phép NULL với tài khoản mẫu cũ)
CREATE UNIQUE NONCLUSTERED INDEX UX_Users_Email
ON Users (Email)
WHERE Email IS NOT NULL;
GO

-- ============================================================
-- PHẦN 4: TRIGGER TỰ ĐỘNG KHỞI TẠO 48 GHẾ KHI THÊM SUẤT CHIẾU MỚI
-- ============================================================
CREATE TRIGGER TRG_Showtimes_AfterInsert_InitSeats
ON Showtimes
AFTER INSERT
AS
BEGIN
    SET NOCOUNT ON;

    INSERT INTO SeatReservations (ShowtimeId, SeatId, Status, LockedBy, UnlockTime)
    SELECT i.ShowtimeId, s.SeatId, 0, NULL, NULL
    FROM inserted i
    INNER JOIN Seats s ON i.RoomId = s.RoomId;
END;
GO

-- ============================================================
-- PHẦN 5: DỮ LIỆU MẪU (15 PHIM MỚI 2025 - 2026 & 25 SUẤT CHIẾU)
-- ============================================================

-- 1. Thêm 15 Phim mẫu (Phim Việt + Bom tấn quốc tế 2025 - 2026) kèm thông tin chi tiết & Poster
INSERT INTO Movies (Title, DurationMinutes, Genre, Director, [Cast], ReleaseDate, [Language], AgeRating, AgeRatingDesc, [Description], PosterFile) VALUES
(N'Lật Mặt 8: Vòng Tay Nắng', 135, N'Hành động / Gia đình', N'Lý Hải', N'NSƯT Kim Phương, Long Đẹp Trai, NSƯT Tuyết Thu, Quách Ngọc Tuyên, Đoàn Thế Vinh, Hồ Đông Quan, Tín Nguyễn, Yuno Bigboi, Anh Tú Wilson, Bảo Ngọc', N'30/04/2025', N'Tiếng Việt - Phụ đề Tiếng Anh', N'T13', N'T13 - PHIM ĐƯỢC PHỔ BIẾN ĐẾN NGƯỜI XEM TỪ ĐỦ 13 TUỔI TRỞ LÊN (13+)', N'Phim xoay quanh mâu thuẫn thế hệ giữa ba thế hệ trong một gia đình miền Trung nắng gió. Tâm (Đoàn Thế Vinh) là nam sinh 17 tuổi mang niềm đam mê nhảy múa và ước mơ trở thành nghệ sĩ âm nhạc, nhưng lại vấp phải sự phản đối gay gắt từ người cha là ông Phước (Long Đẹp Trai) – một tài xế thấm đẫm nhọc nhằn mưu sinh. Giữa hoài bão tuổi trẻ và kỳ vọng thực tế của gia đình, liệu họ có thể tìm thấy tiếng nói chung để thấu hiểu và ôm lấy nhau?', N'movie_1.jpg'),
(N'Địa Đạo: Mặt Trời Trong Bóng Tối', 128, N'Lịch sử / Chiến tranh', N'Bùi Thạc Chuyên', N'Thái Hòa, Quang Tuấn, Hồ Thu Anh, Diễm Hằng Lamoon, Anh Tú Wilson, NSƯT Cao Minh, Hoàng Minh Triết', N'04/04/2025', N'Tiếng Việt - Phụ đề Tiếng Anh', N'T16', N'T16 - PHIM ĐƯỢC PHỔ BIẾN ĐẾN NGƯỜI XEM TỪ ĐỦ 16 TUỔI TRỞ LÊN (16+)', N'Lấy bối cảnh năm 1967 tại căn cứ Bình An Đông (Củ Chi) sau trận càn khốc liệt, phim theo chân đội du kích 21 người do Bảy Theo (Thái Hòa) chỉ huy với nhiệm vụ bảo vệ nhóm tình báo chiến lược ẩn náu dưới vỏ bọc quân y. Khi tín hiệu vô tuyến bị định vị, mạng lưới địa đạo chằng chịt trở thành chiến trường sinh tử, khắc họa chân thực và bi tráng tình đồng đội cùng ý chí kiên cường bất khuất.', N'movie_2.jpg'),
(N'Thám Tử Kiên: Kỳ Án Không Đầu', 122, N'Trinh thám / Kinh dị', N'Victor Vũ', N'Quốc Huy, Đinh Ngọc Diệp, Quốc Anh, Minh Anh, Anh Phạm, NSND Mỹ Uyên, NSƯT Xuân Trang, Quốc Cường', N'30/04/2025', N'Tiếng Việt - Phụ đề Tiếng Anh', N'T16', N'T16 - PHIM ĐƯỢC PHỔ BIẾN ĐẾN NGƯỜI XEM TỪ ĐỦ 16 TUỔI TRỞ LÊN (16+)', N'Lấy bối cảnh thời nhà Nguyễn cách đây khoảng 200 năm, một ngôi làng hẻo lánh rúng động trước chuỗi án mạng mất đầu gắn với lời đồn ma da. Khi cô tiểu thư tên Nga mất tích bí ẩn chỉ để lại một chiếc hài, Hai Mẫn (Đinh Ngọc Diệp) đã nhờ đến Thám tử Kiên (Quốc Huy). Hành trình điều tra dần vén màn những bí mật đen tối ẩn sau vẻ bình yên của ngôi làng.', N'movie_3.jpg'),
(N'Bộ Tứ Báo Thủ', 132, N'Hài / Gia đình', N'Trấn Thành', N'Trấn Thành, Lê Giang, Lê Dương Bảo Lâm, Uyển Ân, Trần Tiểu Vy, Nguyễn Cao Kỳ Duyên, Quốc Anh', N'29/01/2025', N'Tiếng Việt - Phụ đề Tiếng Anh', N'T16', N'T16 - PHIM ĐƯỢC PHỔ BIẾN ĐẾN NGƯỜI XEM TỪ ĐỦ 16 TUỔI TRỞ LÊN (16+)', N'Khi tình cảm giữa Quỳnh Anh và Quốc Anh trở nên nguội lạnh vì sự xuất hiện của người thứ ba Karen (Kỳ Duyên), Quỳnh Anh cầu cứu hội "đặc nhiệm gia đình" gồm Dì Bốn (Lê Giang), Cậu Mười Một (Trấn Thành), Kiều (Uyển Ân) và Jessica (Lê Dương Bảo Lâm). Hàng loạt tình huống dở khóc dở cười liên tiếp nổ ra tại Đà Lạt, đan xen những thông điệp sâu sắc về tình yêu và gia đình.', N'movie_4.jpg'),
(N'Nhà Gia Tiên', 117, N'Gia đình / Tâm linh / Hài', N'Huỳnh Lập', N'Huỳnh Lập, Phương Mỹ Chi, NSƯT Hạnh Thúy, NSƯT Huỳnh Đông, Puka, Trung Dân, Đào Anh Tuấn, Kiều Linh', N'21/02/2025', N'Tiếng Việt - Phụ đề Tiếng Anh', N'T18', N'T18 - PHIM ĐƯỢC PHỔ BIẾN ĐẾN NGƯỜI XEM TỪ ĐỦ 18 TUỔI TRỞ LÊN (18+)', N'Mỹ Tiên (Phương Mỹ Chi) – một nhà sáng tạo nội dung Gen Z không tin vào tâm linh – trở về căn nhà thờ tổ tiên để quay video nhưng bất ngờ nhìn thấy linh hồn người anh trai đã khuất Gia Minh (Huỳnh Lập). Cả hai bất đắc dĩ hợp tác giải quyết hàng loạt bí mật gia tộc và bảo vệ căn nhà gia tiên trước những tranh chấp tài sản gay gắt của họ hàng.', N'movie_5.jpg'),
(N'Nụ Hôn Bạc Tỷ', 100, N'Tình cảm / Hài', N'Thu Trang', N'Thu Trang, Tiến Luật, Đoàn Thiên Ân, Lê Xuân Tiền, Ma Ran Đô, Võ Tấn Phát, Huy Khánh', N'29/01/2025', N'Tiếng Việt - Phụ đề Tiếng Anh', N'T13', N'T13 - PHIM ĐƯỢC PHỔ BIẾN ĐẾN NGƯỜI XEM TỪ ĐỦ 13 TUỔI TRỞ LÊN (13+)', N'Câu chuyện hài – lãng mạn xoay quanh hai chị em Kiều (Thu Trang) và Vân (Đoàn Thiên Ân – cô gái bán bánh mì nuôi ước mơ sang Pháp học làm bánh). Sau khi người chị lỡ cầm cố ngôi nhà cha mẹ để giúp bạn trai làm ăn rồi mất trắng, cả hai phải lên kế hoạch tiếp cận các chàng thiếu gia giàu có để giải cứu căn nhà, tạo nên vô số tình huống duyên dáng và ấm áp tình thân.', N'movie_6.jpg'),
(N'Avatar: Lửa và Tro Tàn', 190, N'Khoa học viễn tưởng / Phiêu lưu', N'James Cameron', N'Sam Worthington, Zoe Saldaña, Sigourney Weaver, Kate Winslet, Stephen Lang, Oona Chaplin', N'19/12/2025', N'Tiếng Anh - Phụ đề Tiếng Việt', N'T13', N'T13 - PHIM ĐƯỢC PHỔ BIẾN ĐẾN NGƯỜI XEM TỪ ĐỦ 13 TUỔI TRỞ LÊN (13+)', N'Tiếp nối các sự kiện của The Way of Water, gia đình Jake Sully và Neytiri vượt qua nỗi đau mất mát để đối mặt với mối đe dọa khắc nghiệt mới trên hành tinh Pandora: Tộc Tro (Ash People / Mangkwan) – bộ tộc Na''vi hung hãn sống quanh vùng núi lửa, phơi bày những góc khuất giận dữ và sự chia rẽ chưa từng thấy giữa các bộ tộc Pandora.', N'movie_7.jpg'),
(N'Phi Vụ Động Trời 2 (Zootopia 2)', 108, N'Hoạt hình / Hài', N'Jared Bush, Byron Howard', N'Ginnifer Goodwin, Jason Bateman, Quan Kế Huy, Idris Elba, Shakira, Fortune Feimster', N'28/11/2025', N'Tiếng Anh - Phụ đề Tiếng Việt / Lồng tiếng', N'P', N'P - PHIM ĐƯỢC PHÉP PHỔ BIẾN ĐẾN NGƯỜI XEM Ở MỌI ĐỘ TUỔI', N'Cặp đôi cảnh sát thỏ Judy Hopps và cáo Nick Wilde tái xuất sau 9 năm trong một vụ án mới đầy bất ngờ tại đô thị Zootopia. Sự xuất hiện của chú rắn hổ mang bí ẩn Gary De''Snake – loài bò sát đầu tiên đặt chân tới thành phố – làm đảo lộn mọi trật tự và đẩy cả hai vào hành trình phá án vừa hài hước, ly kỳ vừa tràn ngập cảm xúc.', N'movie_8.jpg'),
(N'Avengers: Doomsday', 155, N'Hành động / Siêu anh hùng', N'Anthony Russo, Joe Russo', N'Robert Downey Jr., Pedro Pascal, Chris Hemsworth, Vanessa Kirby, Anthony Mackie, Sebastian Stan, Paul Rudd, Tom Hiddleston', N'18/12/2026', N'Tiếng Anh - Phụ đề Tiếng Việt', N'T13', N'T13 - PHIM ĐƯỢC PHỔ BIẾN ĐẾN NGƯỜI XEM TỪ ĐỦ 13 TUỔI TRỞ LÊN (13+)', N'Sự kiện bom tấn quy tụ các biệt đội siêu anh hùng từ nhiều thực tại và vũ trụ khác nhau của MCU gồm Avengers, Fantastic Four và X-Men. Khi đa vũ trụ đứng trước bờ vực sụp đổ, tất cả buộc phải gác lại khác biệt để hợp lực đối đầu mối hiểm họa tối thượng mang trí tuệ siêu việt và ma thuật hủy diệt: Doctor Doom (Robert Downey Jr.).', N'movie_9.jpg'),
(N'Spider-Man: Brand New Day', 140, N'Hành động / Siêu anh hùng', N'Destin Daniel Cretton', N'Tom Holland, Zendaya, Sadie Sink, Jacob Batalon, Jon Bernthal, Mark Ruffalo, Michael Mando', N'31/07/2026', N'Tiếng Anh - Phụ đề Tiếng Việt', N'T13', N'T13 - PHIM ĐƯỢC PHỔ BIẾN ĐẾN NGƯỜI XEM TỪ ĐỦ 13 TUỔI TRỞ LÊN (13+)', N'Sau khi cả thế giới quên đi danh tính thật của mình, Peter Parker (Tom Holland) bước vào chương mới đầy cô độc của cuộc đời người hùng đường phố. Giữa những biến đổi thể chất bất thường và nỗi day dứt nhìn bạn bè cũ bước tiếp, Người Nhện buộc phải vượt qua giới hạn bản thân trước một kẻ thù mới đầy bí ẩn và nguy hiểm.', N'movie_10.jpg'),
(N'The Odyssey', 160, N'Sử thi / Phiêu lưu', N'Christopher Nolan', N'Matt Damon, Tom Holland, Anne Hathaway, Robert Pattinson, Lupita Nyong''o, Zendaya, Charlize Theron', N'17/07/2026', N'Tiếng Anh - Phụ đề Tiếng Việt', N'T16', N'T16 - PHIM ĐƯỢC PHỔ BIẾN ĐẾN NGƯỜI XEM TỪ ĐỦ 16 TUỔI TRỞ LÊN (16+)', N'Chuyển thể từ thiên sử thi bất hủ của đại thi hào Homer và quay hoàn toàn bằng công nghệ IMAX tối tân, tác phẩm tái hiện hành trình kéo dài hàng thập kỷ đầy giông bão của vị vua đảo quốc Ithaca – Odysseus (Matt Damon). Sau chiến thắng thành Troy, ông phải đối mặt với cơn thịnh nộ của các vị thần, quái vật biển khơi và vô vàn thử thách sinh tử để tìm đường trở về bên hoàng hậu Penelope.', N'movie_11.jpg'),
(N'Câu Chuyện Đồ Chơi 5 (Toy Story 5)', 105, N'Hoạt hình / Gia đình', N'Andrew Stanton, Kenna Harris', N'Tom Hanks, Tim Allen, Joan Cusack, Greta Lee, Conan O''Brien, Scarlett Spears', N'19/06/2026', N'Tiếng Anh - Phụ đề Tiếng Việt / Lồng tiếng', N'P', N'P - PHIM ĐƯỢC PHÉP PHỔ BIẾN ĐẾN NGƯỜI XEM Ở MỌI ĐỘ TUỔI', N'Khi cô bé Bonnie nhận được Lilypad – chiếc máy tính bảng hình chú ếch thông minh có sức hút áp đảo, nhóm đồ chơi truyền thống gồm Woody, Buzz Lightyear và Jessie phải đối mặt với thử thách lớn nhất từ trước tới nay: nguy cơ bị thế giới công nghệ thay thế và lãng quên. Một chuyến phiêu lưu mới đầy tiếng cười và cảm xúc về giá trị của tuổi thơ.', N'movie_12.jpg'),
(N'Nhiệm Vụ Bất Khả Thi: Nghiệp Báo Cuối Cùng', 165, N'Hành động / Điệp viên', N'Christopher McQuarrie', N'Tom Cruise, Hayley Atwell, Ving Rhames, Simon Pegg, Esai Morales, Pom Klementieff, Henry Czerny', N'30/05/2025', N'Tiếng Anh - Phụ đề Tiếng Việt', N'T16', N'T16 - PHIM ĐƯỢC PHỔ BIẾN ĐẾN NGƯỜI XEM TỪ ĐỦ 16 TUỔI TRỞ LÊN (16+)', N'Điệp viên kỳ cựu Ethan Hunt (Tom Cruise) cùng đội IMF bước vào nhiệm vụ cuối cùng mang tính sống còn nhằm vô hiệu hóa "Thực Thể" (The Entity) – trí tuệ nhân tạo nổi loạn đe dọa kiểm soát kho vũ khí hạt nhân toàn cầu. Để chặn thảm họa, Ethan phải truy tìm mã nguồn nằm sâu trong xác tàu ngầm Nga và đối mặt với kẻ thù truyền kiếp Gabriel.', N'movie_13.jpg'),
(N'Bộ Tứ Siêu Đẳng: Bước Đi Đầu Tiên', 125, N'Hành động / Khoa học viễn tưởng', N'Matt Shakman', N'Pedro Pascal, Vanessa Kirby, Joseph Quinn, Ebon Moss-Bachrach, Ralph Ineson, Julia Garner', N'25/07/2025', N'Tiếng Anh - Phụ đề Tiếng Việt', N'T13', N'T13 - PHIM ĐƯỢC PHỔ BIẾN ĐẾN NGƯỜI XEM TỪ ĐỦ 13 TUỔI TRỞ LÊN (13+)', N'Lấy bối cảnh thế giới tương lai mang phong cách hoài cổ thập niên 1960, gia đình siêu anh hùng đầu tiên của Marvel – Reed Richards, Sue Storm, Johnny Storm và Ben Grimm – phải đối mặt với thử thách vĩ đại nhất khi thực thể vũ trụ ăn hành tinh Galactus cùng sứ giả Silver Surfer giáng xuống Trái Đất, buộc họ chiến đấu để bảo vệ hành tinh và chính gia đình mình.', N'movie_14.jpg'),
(N'Doraemon: Nobita và Cuộc Phiêu Lưu Vào Thế Giới Trong Tranh', 105, N'Hoạt hình / Phiêu lưu', N'Yukiyo Teramoto', N'Wasabi Mizuta, Megumi Ohara, Yumi Kakazu, Subaru Kimura, Tomokazu Seki', N'23/05/2025', N'Tiếng Nhật - Phụ đề Tiếng Việt / Lồng tiếng', N'P', N'P - PHIM ĐƯỢC PHÉP PHỔ BIẾN ĐẾN NGƯỜI XEM Ở MỌI ĐỘ TUỔI', N'Kỷ niệm 45 năm điện ảnh Doraemon, nhóm bạn Nobita dùng bảo bối bước vào thế giới kỳ diệu bên trong những bức họa cổ và đặt chân tới Công quốc Artoria châu Âu thế kỷ 13. Tại đây, họ kết bạn với công chúa Claire cùng cậu họa sĩ Mairo rồi bị cuốn vào cuộc chiến bảo vệ viên ngọc huyền thoại Artoria Blue khỏi thế lực bóng tối.', N'movie_15.jpg');
GO

-- 2. Thêm 3 Phòng chiếu
INSERT INTO Rooms (RoomName, TotalSeats) VALUES
(N'Phòng 01', 48),
(N'Phòng 02', 48),
(N'Phòng IMAX', 48);
GO

-- 3. Tự động sinh 48 ghế (Hàng A -> F, Cột 1 -> 8) cho cả 3 phòng
DECLARE @r INT = 1;
WHILE @r <= 3
BEGIN
    DECLARE @rowIdx INT = 0;
    WHILE @rowIdx < 6
    BEGIN
        DECLARE @rowChar CHAR(1) = CHAR(65 + @rowIdx);
        DECLARE @col INT = 1;
        WHILE @col <= 8
        BEGIN
            INSERT INTO Seats (RoomId, SeatId, RowLabel, ColNumber)
            VALUES (@r, @rowChar + CAST(@col AS VARCHAR(2)), @rowChar, @col);
            SET @col = @col + 1;
        END
        SET @rowIdx = @rowIdx + 1;
    END
    SET @r = @r + 1;
END
GO

-- 4. Thêm 25 Suất chiếu cho HÔM NAY, NGÀY MAI và NGÀY KIA
-- (Trigger sẽ tự động sinh 48 ghế cho từng suất -> tổng 1.200 ghế)
DECLARE @today DATE = CAST(GETDATE() AS DATE);
DECLARE @tomorrow DATE = DATEADD(DAY, 1, @today);
DECLARE @dayAfter DATE = DATEADD(DAY, 2, @today);

INSERT INTO Showtimes (MovieId, RoomId, StartTime, TicketPrice) VALUES
-- HÔM NAY
(1, 1, DATEADD(HOUR, 18, CAST(@today AS DATETIME)), 85000),
(1, 2, DATEADD(HOUR, 20, CAST(@today AS DATETIME)), 95000),
(2, 3, DATEADD(HOUR, 19, CAST(@today AS DATETIME)), 120000),
(3, 1, DATEADD(HOUR, 21, CAST(@today AS DATETIME)), 90000),
(4, 2, DATEADD(HOUR, 17, CAST(@today AS DATETIME)), 80000),
(5, 1, DATEADD(HOUR, 15, CAST(@today AS DATETIME)), 85000),
(6, 2, DATEADD(HOUR, 14, CAST(@today AS DATETIME)), 80000),
(7, 3, DATEADD(HOUR, 21, CAST(@today AS DATETIME)), 135000),
(8, 1, DATEADD(HOUR, 10, CAST(@today AS DATETIME)), 75000),
(9, 3, DATEADD(HOUR, 16, CAST(@today AS DATETIME)), 130000),
(10, 2, DATEADD(HOUR, 22, CAST(@today AS DATETIME)), 110000),

-- NGÀY MAI
(1, 1, DATEADD(HOUR, 19, CAST(@tomorrow AS DATETIME)), 85000),
(2, 3, DATEADD(HOUR, 20, CAST(@tomorrow AS DATETIME)), 120000),
(4, 2, DATEADD(HOUR, 18, CAST(@tomorrow AS DATETIME)), 85000),
(7, 3, DATEADD(HOUR, 17, CAST(@tomorrow AS DATETIME)), 135000),
(9, 3, DATEADD(HOUR, 21, CAST(@tomorrow AS DATETIME)), 130000),
(11, 3, DATEADD(HOUR, 14, CAST(@tomorrow AS DATETIME)), 125000),
(12, 1, DATEADD(HOUR, 10, CAST(@tomorrow AS DATETIME)), 75000),
(13, 2, DATEADD(HOUR, 20, CAST(@tomorrow AS DATETIME)), 105000),
(14, 1, DATEADD(HOUR, 16, CAST(@tomorrow AS DATETIME)), 100000),
(15, 2, DATEADD(HOUR, 11, CAST(@tomorrow AS DATETIME)), 75000),

-- NGÀY KIA
(5, 1, DATEADD(HOUR, 19, CAST(@dayAfter AS DATETIME)), 85000),
(10, 3, DATEADD(HOUR, 20, CAST(@dayAfter AS DATETIME)), 125000),
(11, 3, DATEADD(HOUR, 17, CAST(@dayAfter AS DATETIME)), 125000),
(13, 2, DATEADD(HOUR, 21, CAST(@dayAfter AS DATETIME)), 105000);
GO

-- ============================================================
-- PHẦN 6: KIỂM TRA NHANH DỮ LIỆU VỪA TẠO
-- ============================================================
SELECT * FROM Movies;
SELECT * FROM Rooms;
SELECT st.ShowtimeId, m.Title, r.RoomName, st.StartTime, st.TicketPrice
FROM Showtimes st
JOIN Movies m ON st.MovieId = m.MovieId
JOIN Rooms r ON st.RoomId = r.RoomId
ORDER BY st.StartTime;

SELECT ShowtimeId, COUNT(*) AS TongSoGheDaKhoiTao
FROM SeatReservations
GROUP BY ShowtimeId
ORDER BY ShowtimeId;
GO