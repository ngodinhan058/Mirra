# Mirra

**Chiếu và điều khiển điện thoại Android trên Windows.** Kết nối bằng USB hoặc Wi-Fi, dùng bàn phím và chuột trên máy tính, hoặc tạo kịch bản tự động hóa cho các thao tác lặp lại.

Mirra tích hợp scrcpy để truyền màn hình và gửi thao tác đến điện thoại. Với kết nối ADB thông thường, Mirra không cần cài APK lên điện thoại.

## Tính năng

- Chiếu và điều khiển Android qua USB hoặc Wi-Fi.
- Dùng phím tắt và thanh công cụ để thao tác nhanh; hỗ trợ toàn màn hình.
- Tạo tự động hóa bằng Blueprint trực quan hoặc viết TypeScript.
- Tìm nút trên màn hình bằng ảnh mẫu và OCR tiếng Việt, tiếng Anh.
- Điều khiển OTG qua USB trong trường hợp không dùng ADB; chế độ này gửi chuột và bàn phím, không truyền hình ảnh.
- Có tùy chọn cứu hộ và dự phòng Android, gồm xem màn hình không cần ADB và ứng dụng Mirra USB.
- Giao diện sáng/tối, có thể thu nhỏ xuống khay hệ thống.

## Bắt đầu

1. Tải gói Mirra dành cho Windows từ mục **Releases** của repository.
2. Giải nén toàn bộ gói vào một thư mục. Giữ `Mirra.exe` cùng các thư viện và tài nguyên đi kèm.
3. Trên điện thoại, bật **Tùy chọn cho nhà phát triển → Gỡ lỗi qua USB**.
4. Kết nối điện thoại bằng cáp dữ liệu, mở khóa và chấp nhận yêu cầu cho phép gỡ lỗi từ máy tính.
5. Mở `Mirra.exe` và chọn **Bắt đầu chiếu**.

Để kết nối không dây, Android 11 trở lên hỗ trợ ghép nối qua **Gỡ lỗi qua Wi-Fi**. Máy tính và điện thoại cần ở trên mạng có thể liên lạc với nhau.

## Yêu cầu

- Windows 64 bit.
- Điện thoại Android có bật phương thức kết nối bạn muốn dùng.
- USB cần bật gỡ lỗi USB và chấp nhận máy tính. Wi-Fi cần Android 11 trở lên và bật gỡ lỗi qua Wi-Fi.

Ứng dụng Windows được đóng gói tự chứa, không cần cài .NET riêng. Các chế độ xem không cần ADB, cứu hộ USB và theo dõi USB là tính năng tùy chọn; chúng cần cài **Mirra USB** và có thể yêu cầu quyền Android tương ứng.

## Tự động hóa

Mở **Tự động hóa** khi điện thoại đang chiếu để tạo Blueprint hoặc viết TypeScript. Mirra có thể tìm hình mẫu, nhận dạng chữ bằng OCR, chạm, giữ, vuốt và chờ theo điều kiện. Kịch bản chạy trên máy tính; ảnh mẫu và dự án có thể lưu thành tệp `.mirra.json` để dùng lại.

## Mã nguồn

- `Mirra/`: ứng dụng Windows và mã nguồn ứng dụng Android Mirra USB.
- `app/` và `server/`: phần scrcpy đã tích hợp để truyền màn hình và điều khiển.
- Hướng dẫn chi tiết cách dùng, Wi-Fi, tự động hóa, cứu hộ và biên dịch: [Mirra/README.md](Mirra/README.md).

## Công nghệ

Mirra cho Windows dùng C#/.NET 9 và WPF. Ứng dụng Android được xây dựng bằng Java. Phần truyền màn hình và điều khiển dựa trên scrcpy; tự động hóa dùng OpenCV, Tesseract OCR và Jint.

## Giấy phép

Mirra kết hợp mã nguồn của dự án này với scrcpy và các thư viện bên thứ ba. Hãy xem [LICENSE](LICENSE), các thông báo giấy phép trong repository và mục `Mirra/AutomationData` trước khi phân phối bản build.
