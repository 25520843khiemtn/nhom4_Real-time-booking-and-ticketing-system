-- ============================================================
-- MIGRATION AN TOÀN: BỔ SUNG THÔNG TIN CHI TIẾT & POSTER CHO BẢNG Movies
-- Chạy trực tiếp trên Database TicketBookingDB hiện có (KHÔNG xóa dữ liệu Users/Vé cũ).
-- ============================================================
USE TicketBookingDB;
GO

IF COL_LENGTH(N'dbo.Movies', N'Director') IS NULL
    ALTER TABLE dbo.Movies ADD Director NVARCHAR(150) NULL;
IF COL_LENGTH(N'dbo.Movies', N'Cast') IS NULL
    ALTER TABLE dbo.Movies ADD [Cast] NVARCHAR(400) NULL;
IF COL_LENGTH(N'dbo.Movies', N'ReleaseDate') IS NULL
    ALTER TABLE dbo.Movies ADD ReleaseDate NVARCHAR(30) NULL;
IF COL_LENGTH(N'dbo.Movies', N'Language') IS NULL
    ALTER TABLE dbo.Movies ADD [Language] NVARCHAR(100) NULL;
IF COL_LENGTH(N'dbo.Movies', N'AgeRating') IS NULL
    ALTER TABLE dbo.Movies ADD AgeRating NVARCHAR(20) NULL;
IF COL_LENGTH(N'dbo.Movies', N'AgeRatingDesc') IS NULL
    ALTER TABLE dbo.Movies ADD AgeRatingDesc NVARCHAR(200) NULL;
IF COL_LENGTH(N'dbo.Movies', N'Description') IS NULL
    ALTER TABLE dbo.Movies ADD [Description] NVARCHAR(MAX) NULL;
IF COL_LENGTH(N'dbo.Movies', N'PosterFile') IS NULL
    ALTER TABLE dbo.Movies ADD PosterFile NVARCHAR(255) NULL;
GO

-- Cập nhật đầy đủ thông tin thật và tên file poster cho 15 phim mẫu
UPDATE dbo.Movies
SET Director = N'Lý Hải',
    [Cast] = N'NSƯT Kim Phương, Long Đẹp Trai, NSƯT Tuyết Thu, Quách Ngọc Tuyên, Đoàn Thế Vinh, Hồ Đông Quan, Tín Nguyễn, Yuno Bigboi, Anh Tú Wilson, Bảo Ngọc',
    ReleaseDate = N'30/04/2025',
    [Language] = N'Tiếng Việt - Phụ đề Tiếng Anh',
    AgeRating = N'T13',
    AgeRatingDesc = N'T13 - PHIM ĐƯỢC PHỔ BIẾN ĐẾN NGƯỜI XEM TỪ ĐỦ 13 TUỔI TRỞ LÊN (13+)',
    [Description] = N'Phim xoay quanh mâu thuẫn thế hệ giữa ba thế hệ trong một gia đình miền Trung nắng gió. Tâm (Đoàn Thế Vinh) là nam sinh 17 tuổi mang niềm đam mê nhảy múa và ước mơ trở thành nghệ sĩ âm nhạc, nhưng lại vấp phải sự phản đối gay gắt từ người cha là ông Phước (Long Đẹp Trai) – một tài xế thấm đẫm nhọc nhằn mưu sinh. Giữa hoài bão tuổi trẻ và kỳ vọng thực tế của gia đình, liệu họ có thể tìm thấy tiếng nói chung để thấu hiểu và ôm lấy nhau?',
    PosterFile = N'movie_1.jpg'
WHERE MovieId = 1;

UPDATE dbo.Movies
SET Director = N'Bùi Thạc Chuyên',
    [Cast] = N'Thái Hòa, Quang Tuấn, Hồ Thu Anh, Diễm Hằng Lamoon, Anh Tú Wilson, NSƯT Cao Minh, Hoàng Minh Triết',
    ReleaseDate = N'04/04/2025',
    [Language] = N'Tiếng Việt - Phụ đề Tiếng Anh',
    AgeRating = N'T16',
    AgeRatingDesc = N'T16 - PHIM ĐƯỢC PHỔ BIẾN ĐẾN NGƯỜI XEM TỪ ĐỦ 16 TUỔI TRỞ LÊN (16+)',
    [Description] = N'Lấy bối cảnh năm 1967 tại căn cứ Bình An Đông (Củ Chi) sau trận càn khốc liệt, phim theo chân đội du kích 21 người do Bảy Theo (Thái Hòa) chỉ huy với nhiệm vụ bảo vệ nhóm tình báo chiến lược ẩn náu dưới vỏ bọc quân y. Khi tín hiệu vô tuyến bị định vị, mạng lưới địa đạo chằng chịt trở thành chiến trường sinh tử, khắc họa chân thực và bi tráng tình đồng đội cùng ý chí kiên cường bất khuất.',
    PosterFile = N'movie_2.jpg'
WHERE MovieId = 2;

UPDATE dbo.Movies
SET Director = N'Victor Vũ',
    [Cast] = N'Quốc Huy, Đinh Ngọc Diệp, Quốc Anh, Minh Anh, Anh Phạm, NSND Mỹ Uyên, NSƯT Xuân Trang, Quốc Cường',
    ReleaseDate = N'30/04/2025',
    [Language] = N'Tiếng Việt - Phụ đề Tiếng Anh',
    AgeRating = N'T16',
    AgeRatingDesc = N'T16 - PHIM ĐƯỢC PHỔ BIẾN ĐẾN NGƯỜI XEM TỪ ĐỦ 16 TUỔI TRỞ LÊN (16+)',
    [Description] = N'Lấy bối cảnh thời nhà Nguyễn cách đây khoảng 200 năm, một ngôi làng hẻo lánh rúng động trước chuỗi án mạng mất đầu gắn với lời đồn ma da. Khi cô tiểu thư tên Nga mất tích bí ẩn chỉ để lại một chiếc hài, Hai Mẫn (Đinh Ngọc Diệp) đã nhờ đến Thám tử Kiên (Quốc Huy). Hành trình điều tra dần vén màn những bí mật đen tối ẩn sau vẻ bình yên của ngôi làng.',
    PosterFile = N'movie_3.jpg'
WHERE MovieId = 3;

UPDATE dbo.Movies
SET Director = N'Trấn Thành',
    [Cast] = N'Trấn Thành, Lê Giang, Lê Dương Bảo Lâm, Uyển Ân, Trần Tiểu Vy, Nguyễn Cao Kỳ Duyên, Quốc Anh',
    ReleaseDate = N'29/01/2025',
    [Language] = N'Tiếng Việt - Phụ đề Tiếng Anh',
    AgeRating = N'T16',
    AgeRatingDesc = N'T16 - PHIM ĐƯỢC PHỔ BIẾN ĐẾN NGƯỜI XEM TỪ ĐỦ 16 TUỔI TRỞ LÊN (16+)',
    [Description] = N'Khi tình cảm giữa Quỳnh Anh và Quốc Anh trở nên nguội lạnh vì sự xuất hiện của người thứ ba Karen (Kỳ Duyên), Quỳnh Anh cầu cứu hội "đặc nhiệm gia đình" gồm Dì Bốn (Lê Giang), Cậu Mười Một (Trấn Thành), Kiều (Uyển Ân) và Jessica (Lê Dương Bảo Lâm). Hàng loạt tình huống dở khóc dở cười liên tiếp nổ ra tại Đà Lạt, đan xen những thông điệp sâu sắc về tình yêu và gia đình.',
    PosterFile = N'movie_4.jpg'
WHERE MovieId = 4;

UPDATE dbo.Movies
SET Director = N'Huỳnh Lập',
    [Cast] = N'Huỳnh Lập, Phương Mỹ Chi, NSƯT Hạnh Thúy, NSƯT Huỳnh Đông, Puka, Trung Dân, Đào Anh Tuấn, Kiều Linh',
    ReleaseDate = N'21/02/2025',
    [Language] = N'Tiếng Việt - Phụ đề Tiếng Anh',
    AgeRating = N'T18',
    AgeRatingDesc = N'T18 - PHIM ĐƯỢC PHỔ BIẾN ĐẾN NGƯỜI XEM TỪ ĐỦ 18 TUỔI TRỞ LÊN (18+)',
    [Description] = N'Mỹ Tiên (Phương Mỹ Chi) – một nhà sáng tạo nội dung Gen Z không tin vào tâm linh – trở về căn nhà thờ tổ tiên để quay video nhưng bất ngờ nhìn thấy linh hồn người anh trai đã khuất Gia Minh (Huỳnh Lập). Cả hai bất đắc dĩ hợp tác giải quyết hàng loạt bí mật gia tộc và bảo vệ căn nhà gia tiên trước những tranh chấp tài sản gay gắt của họ hàng.',
    PosterFile = N'movie_5.jpg'
WHERE MovieId = 5;

UPDATE dbo.Movies
SET Director = N'Thu Trang',
    [Cast] = N'Thu Trang, Tiến Luật, Đoàn Thiên Ân, Lê Xuân Tiền, Ma Ran Đô, Võ Tấn Phát, Huy Khánh',
    ReleaseDate = N'29/01/2025',
    [Language] = N'Tiếng Việt - Phụ đề Tiếng Anh',
    AgeRating = N'T13',
    AgeRatingDesc = N'T13 - PHIM ĐƯỢC PHỔ BIẾN ĐẾN NGƯỜI XEM TỪ ĐỦ 13 TUỔI TRỞ LÊN (13+)',
    [Description] = N'Câu chuyện hài – lãng mạn xoay quanh hai chị em Kiều (Thu Trang) và Vân (Đoàn Thiên Ân – cô gái bán bánh mì nuôi ước mơ sang Pháp học làm bánh). Sau khi người chị lỡ cầm cố ngôi nhà cha mẹ để giúp bạn trai làm ăn rồi mất trắng, cả hai phải lên kế hoạch tiếp cận các chàng thiếu gia giàu có để giải cứu căn nhà, tạo nên vô số tình huống duyên dáng và ấm áp tình thân.',
    PosterFile = N'movie_6.jpg'
WHERE MovieId = 6;

UPDATE dbo.Movies
SET Director = N'James Cameron',
    [Cast] = N'Sam Worthington, Zoe Saldaña, Sigourney Weaver, Kate Winslet, Stephen Lang, Oona Chaplin',
    ReleaseDate = N'19/12/2025',
    [Language] = N'Tiếng Anh - Phụ đề Tiếng Việt',
    AgeRating = N'T13',
    AgeRatingDesc = N'T13 - PHIM ĐƯỢC PHỔ BIẾN ĐẾN NGƯỜI XEM TỪ ĐỦ 13 TUỔI TRỞ LÊN (13+)',
    [Description] = N'Tiếp nối các sự kiện của The Way of Water, gia đình Jake Sully và Neytiri vượt qua nỗi đau mất mát để đối mặt với mối đe dọa khắc nghiệt mới trên hành tinh Pandora: Tộc Tro (Ash People / Mangkwan) – bộ tộc Na''vi hung hãn sống quanh vùng núi lửa, phơi bày những góc khuất giận dữ và sự chia rẽ chưa từng thấy giữa các bộ tộc Pandora.',
    PosterFile = N'movie_7.jpg'
WHERE MovieId = 7;

UPDATE dbo.Movies
SET Director = N'Jared Bush, Byron Howard',
    [Cast] = N'Ginnifer Goodwin, Jason Bateman, Quan Kế Huy, Idris Elba, Shakira, Fortune Feimster',
    ReleaseDate = N'28/11/2025',
    [Language] = N'Tiếng Anh - Phụ đề Tiếng Việt / Lồng tiếng',
    AgeRating = N'P',
    AgeRatingDesc = N'P - PHIM ĐƯỢC PHÉP PHỔ BIẾN ĐẾN NGƯỜI XEM Ở MỌI ĐỘ TUỔI',
    [Description] = N'Cặp đôi cảnh sát thỏ Judy Hopps và cáo Nick Wilde tái xuất sau 9 năm trong một vụ án mới đầy bất ngờ tại đô thị Zootopia. Sự xuất hiện của chú rắn hổ mang bí ẩn Gary De''Snake – loài bò sát đầu tiên đặt chân tới thành phố – làm đảo lộn mọi trật tự và đẩy cả hai vào hành trình phá án vừa hài hước, ly kỳ vừa tràn ngập cảm xúc.',
    PosterFile = N'movie_8.jpg'
WHERE MovieId = 8;

UPDATE dbo.Movies
SET Director = N'Anthony Russo, Joe Russo',
    [Cast] = N'Robert Downey Jr., Pedro Pascal, Chris Hemsworth, Vanessa Kirby, Anthony Mackie, Sebastian Stan, Paul Rudd, Tom Hiddleston',
    ReleaseDate = N'18/12/2026',
    [Language] = N'Tiếng Anh - Phụ đề Tiếng Việt',
    AgeRating = N'T13',
    AgeRatingDesc = N'T13 - PHIM ĐƯỢC PHỔ BIẾN ĐẾN NGƯỜI XEM TỪ ĐỦ 13 TUỔI TRỞ LÊN (13+)',
    [Description] = N'Sự kiện bom tấn quy tụ các biệt đội siêu anh hùng từ nhiều thực tại và vũ trụ khác nhau của MCU gồm Avengers, Fantastic Four và X-Men. Khi đa vũ trụ đứng trước bờ vực sụp đổ, tất cả buộc phải gác lại khác biệt để hợp lực đối đầu mối hiểm họa tối thượng mang trí tuệ siêu việt và ma thuật hủy diệt: Doctor Doom (Robert Downey Jr.).',
    PosterFile = N'movie_9.jpg'
WHERE MovieId = 9;

UPDATE dbo.Movies
SET Director = N'Destin Daniel Cretton',
    [Cast] = N'Tom Holland, Zendaya, Sadie Sink, Jacob Batalon, Jon Bernthal, Mark Ruffalo, Michael Mando',
    ReleaseDate = N'31/07/2026',
    [Language] = N'Tiếng Anh - Phụ đề Tiếng Việt',
    AgeRating = N'T13',
    AgeRatingDesc = N'T13 - PHIM ĐƯỢC PHỔ BIẾN ĐẾN NGƯỜI XEM TỪ ĐỦ 13 TUỔI TRỞ LÊN (13+)',
    [Description] = N'Sau khi cả thế giới quên đi danh tính thật của mình, Peter Parker (Tom Holland) bước vào chương mới đầy cô độc của cuộc đời người hùng đường phố. Giữa những biến đổi thể chất bất thường và nỗi day dứt nhìn bạn bè cũ bước tiếp, Người Nhện buộc phải vượt qua giới hạn bản thân trước một kẻ thù mới đầy bí ẩn và nguy hiểm.',
    PosterFile = N'movie_10.jpg'
WHERE MovieId = 10;

UPDATE dbo.Movies
SET Director = N'Christopher Nolan',
    [Cast] = N'Matt Damon, Tom Holland, Anne Hathaway, Robert Pattinson, Lupita Nyong''o, Zendaya, Charlize Theron',
    ReleaseDate = N'17/07/2026',
    [Language] = N'Tiếng Anh - Phụ đề Tiếng Việt',
    AgeRating = N'T16',
    AgeRatingDesc = N'T16 - PHIM ĐƯỢC PHỔ BIẾN ĐẾN NGƯỜI XEM TỪ ĐỦ 16 TUỔI TRỞ LÊN (16+)',
    [Description] = N'Chuyển thể từ thiên sử thi bất hủ của đại thi hào Homer và quay hoàn toàn bằng công nghệ IMAX tối tân, tác phẩm tái hiện hành trình kéo dài hàng thập kỷ đầy giông bão của vị vua đảo quốc Ithaca – Odysseus (Matt Damon). Sau chiến thắng thành Troy, ông phải đối mặt với cơn thịnh nộ của các vị thần, quái vật biển khơi và vô vàn thử thách sinh tử để tìm đường trở về bên hoàng hậu Penelope.',
    PosterFile = N'movie_11.jpg'
WHERE MovieId = 11;

UPDATE dbo.Movies
SET Director = N'Andrew Stanton, Kenna Harris',
    [Cast] = N'Tom Hanks, Tim Allen, Joan Cusack, Greta Lee, Conan O''Brien, Scarlett Spears',
    ReleaseDate = N'19/06/2026',
    [Language] = N'Tiếng Anh - Phụ đề Tiếng Việt / Lồng tiếng',
    AgeRating = N'P',
    AgeRatingDesc = N'P - PHIM ĐƯỢC PHÉP PHỔ BIẾN ĐẾN NGƯỜI XEM Ở MỌI ĐỘ TUỔI',
    [Description] = N'Khi cô bé Bonnie nhận được Lilypad – chiếc máy tính bảng hình chú ếch thông minh có sức hút áp đảo, nhóm đồ chơi truyền thống gồm Woody, Buzz Lightyear và Jessie phải đối mặt với thử thách lớn nhất từ trước tới nay: nguy cơ bị thế giới công nghệ thay thế và lãng quên. Một chuyến phiêu lưu mới đầy tiếng cười và cảm xúc về giá trị của tuổi thơ.',
    PosterFile = N'movie_12.jpg'
WHERE MovieId = 12;

UPDATE dbo.Movies
SET Director = N'Christopher McQuarrie',
    [Cast] = N'Tom Cruise, Hayley Atwell, Ving Rhames, Simon Pegg, Esai Morales, Pom Klementieff, Henry Czerny',
    ReleaseDate = N'30/05/2025',
    [Language] = N'Tiếng Anh - Phụ đề Tiếng Việt',
    AgeRating = N'T16',
    AgeRatingDesc = N'T16 - PHIM ĐƯỢC PHỔ BIẾN ĐẾN NGƯỜI XEM TỪ ĐỦ 16 TUỔI TRỞ LÊN (16+)',
    [Description] = N'Điệp viên kỳ cựu Ethan Hunt (Tom Cruise) cùng đội IMF bước vào nhiệm vụ cuối cùng mang tính sống còn nhằm vô hiệu hóa "Thực Thể" (The Entity) – trí tuệ nhân tạo nổi loạn đe dọa kiểm soát kho vũ khí hạt nhân toàn cầu. Để chặn thảm họa, Ethan phải truy tìm mã nguồn nằm sâu trong xác tàu ngầm Nga và đối mặt với kẻ thù truyền kiếp Gabriel.',
    PosterFile = N'movie_13.jpg'
WHERE MovieId = 13;

UPDATE dbo.Movies
SET Director = N'Matt Shakman',
    [Cast] = N'Pedro Pascal, Vanessa Kirby, Joseph Quinn, Ebon Moss-Bachrach, Ralph Ineson, Julia Garner',
    ReleaseDate = N'25/07/2025',
    [Language] = N'Tiếng Anh - Phụ đề Tiếng Việt',
    AgeRating = N'T13',
    AgeRatingDesc = N'T13 - PHIM ĐƯỢC PHỔ BIẾN ĐẾN NGƯỜI XEM TỪ ĐỦ 13 TUỔI TRỞ LÊN (13+)',
    [Description] = N'Lấy bối cảnh thế giới tương lai mang phong cách hoài cổ thập niên 1960, gia đình siêu anh hùng đầu tiên của Marvel – Reed Richards, Sue Storm, Johnny Storm và Ben Grimm – phải đối mặt với thử thách vĩ đại nhất khi thực thể vũ trụ ăn hành tinh Galactus cùng sứ giả Silver Surfer giáng xuống Trái Đất, buộc họ chiến đấu để bảo vệ hành tinh và chính gia đình mình.',
    PosterFile = N'movie_14.jpg'
WHERE MovieId = 14;

UPDATE dbo.Movies
SET Director = N'Yukiyo Teramoto',
    [Cast] = N'Wasabi Mizuta, Megumi Ohara, Yumi Kakazu, Subaru Kimura, Tomokazu Seki',
    ReleaseDate = N'23/05/2025',
    [Language] = N'Tiếng Nhật - Phụ đề Tiếng Việt / Lồng tiếng',
    AgeRating = N'P',
    AgeRatingDesc = N'P - PHIM ĐƯỢC PHÉP PHỔ BIẾN ĐẾN NGƯỜI XEM Ở MỌI ĐỘ TUỔI',
    [Description] = N'Kỷ niệm 45 năm điện ảnh Doraemon, nhóm bạn Nobita dùng bảo bối bước vào thế giới kỳ diệu bên trong những bức họa cổ và đặt chân tới Công quốc Artoria châu Âu thế kỷ 13. Tại đây, họ kết bạn với công chúa Claire cùng cậu họa sĩ Mairo rồi bị cuốn vào cuộc chiến bảo vệ viên ngọc huyền thoại Artoria Blue khỏi thế lực bóng tối.',
    PosterFile = N'movie_15.jpg'
WHERE MovieId = 15;
GO

PRINT N'Đã cập nhật đầy đủ thông tin chi tiết và poster cho 15 phim trong bảng Movies.';
GO
