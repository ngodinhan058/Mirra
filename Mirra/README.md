# Mirra cho Windows và Android

Trên Windows 64 bit, mở **Mirra.exe** trong thư mục ứng dụng. Nếu chuyển sang nơi khác, hãy chuyển cả thư mục cùng các thư viện, cấu hình phím và bộ cài Android. Bản scrcpy 5.1 đi kèm đã được sửa để vẽ màn hình Android ngay trong Mirra. Bạn chỉ cần mở Mirra.exe. Không cần cài .NET riêng.

Chọn **Bắt đầu chiếu**. Khi chiếu qua ADB, thanh công cụ nằm sát cạnh phải. Rê chuột lên biểu tượng khoảng nửa giây để xem tên và phím tắt. Các nút âm lượng và nguồn nằm ở giữa. Phía dưới có Quay lại, Trang chủ, Ứng dụng gần đây và nút đỏ **Dừng phiên**. Nhấn **F11** để ẩn thanh công cụ và xem toàn màn hình. Nhấn lại để trở về.

Để đổi màu Mirra trên Windows, bấm bánh răng **Cài đặt** → **Giao diện** rồi chọn **Sáng** hoặc **Tối**. Màu thay đổi ngay và được lưu cho lần mở sau. Màu hình ảnh từ điện thoại vẫn giữ nguyên.

## Ba thẻ kết nối trên màn hình chính

- **Kết nối USB** hướng dẫn bật gỡ lỗi, nhận điện thoại qua cáp và bắt đầu chiếu.
- **Kết nối Wi-Fi** dùng gỡ lỗi không dây để chiếu và điều khiển. Cả hai cách này đều không cần APK.
- **Cứu hộ & dự phòng** tập hợp **Xem không cần ADB**, **Cứu hộ USB** và **Dự phòng Android** (cài APK, quản lý quyền). **Điều khiển OTG** nằm trong cùng mục, chỉ gửi thao tác và không cần APK.

## Điều khiển qua Wi-Fi

Dùng Android 11 trở lên và kết nối cùng Wi-Fi riêng. Không cần APK hoặc cáp USB. Trên điện thoại, mở **Tùy chọn cho nhà phát triển → Gỡ lỗi qua Wi-Fi**. Trên PC, chọn **Kết nối Wi-Fi** ở màn hình chính. Chỉ ghép với máy tính tin cậy.

- **Mã 6 số** — Trên Android, chọn ghép bằng mã, giữ hộp thoại mở và nhập cả địa chỉ IP kèm cổng và mã 6 số vào Mirra. Nhấn **Ghép nối và chiếu**.
- **Quét QR** — Trên Android, chọn ghép bằng QR trong mục Gỡ lỗi qua Wi-Fi rồi quét mã trên PC. Tạo lại mã nếu hết hai phút. Nếu mạng chặn tìm kiếm tự động, dùng mã 6 số.
- **Đã ghép** — Chọn điện thoại đã kết nối rồi nhấn **Bắt đầu chiếu qua Wi-Fi**. Nếu không tự kết nối, nhập địa chỉ IP và cổng ở màn hình chính Gỡ lỗi qua Wi-Fi. Cổng này khác cổng ghép nối và có thể thay đổi khi đổi mạng.

Trong phiên Wi-Fi, bạn có thể điều khiển và dùng bố cục game như khi chiếu bằng USB. Muốn thu hồi quyền, vào Gỡ lỗi qua Wi-Fi trên điện thoại, chọn máy tính và nhấn **Quên**. **Xem không cần ADB** là chế độ riêng chỉ xem hình qua Mirra USB, dùng PIN 8 số.

## Thoát Mirra

**×** và **Alt+F4** dừng phiên và thoát hẳn Mirra. **−** thu nhỏ cửa sổ và giữ phiên đang chạy. Bật **Ẩn vào khay hệ thống khi thu nhỏ** nếu muốn dùng nút **−** để ẩn cửa sổ. Bấm biểu tượng Mirra trong khay hoặc mở lại Mirra.exe để hiện cửa sổ. Khi mở lại ngay trong lúc Mirra đang thoát, cửa sổ mới sẽ chờ phiên cũ kết thúc.

Nếu cửa sổ không phản hồi, chạy **Thoat-Mirra.cmd** cạnh Mirra.exe và chờ khoảng 6 giây. Khi cập nhật, hãy thoát hoàn toàn Mirra trước khi thay tệp.

## Cứu hộ USB trên Pixel 6 Pro (thử nghiệm)

Chuẩn bị và thử khi điện thoại còn mở khóa và thao tác được. Chế độ này dùng [Android Open Accessory](https://source.android.com/docs/core/interaction/accessories/aoa) qua cáp dữ liệu. Không cần Wi-Fi, chia sẻ mạng, ADB hay quyền sửa cài đặt hệ thống. Windows cần mở được cổng USB trước và sau khi chuyển chế độ. Nếu thiếu trình điều khiển tương thích với WinUSB hoặc Pixel chặn dữ liệu USB thì có thể không kết nối được.

1. Cài **Mirra-USB.apk 1.5.1**. Trên điện thoại, mở **Cứu hộ USB**. Chỉ khi đồng ý cho Mirra chụp màn hình và thực hiện thao tác chạm, vuốt, hãy bật **Mirra · Cứu hộ USB** trong Trợ năng và cho phép thông báo. Bạn có thể tắt dịch vụ trong Trợ năng bất cứ lúc nào.
2. Mở khóa, chỉ cắm một Pixel vào máy tính riêng. Dừng phiên chiếu khác. Trên Windows chọn **Cứu hộ USB → Kết nối qua cáp**. Bước này có thể ngắt ADB và chia sẻ mạng USB. Nếu Android hỏi ứng dụng mở phụ kiện, chọn **Mirra USB**.
3. Đối chiếu đủ 12 ký tự trên hai màn hình. Chỉ ghép nếu mã trùng. Lần sau, mở Mirra USB, đợi nhận đúng máy tính rồi nhấn **Tăng âm lượng** một lần hoặc **Bắt đầu cứu hộ** để cho phép phiên mới. Nếu đổi máy, kết thúc phiên và chọn **Quên máy tính cứu hộ** trên điện thoại trước khi ghép lại.
4. Chọn **Trang chủ** trên Windows để ra khỏi Mirra USB rồi bấm hoặc kéo trên ảnh để chạm, vuốt. Ảnh cập nhật khoảng 1–2 lần mỗi giây theo thiết kế. Không có âm thanh. Màn hình được bảo vệ có thể đen. Mirra chặn chạm từ máy tính trong màn hình thiết lập của chính ứng dụng.
5. Chọn **Dừng cứu hộ**, nhấn **Esc**, dùng nút **Dừng** trong thông báo điện thoại, tắt màn hình hoặc rút cáp. Rút và cắm lại cáp để khôi phục kết nối USB thông thường.

Ghép máy không thay thế thao tác mở khóa và không tự chấp nhận hộp thoại của Android. Nếu màn hình hỏng hoàn toàn, máy đang khóa hoặc Android yêu cầu xác nhận USB, có thể vẫn cần sửa màn hình. Hãy sao lưu dữ liệu trước.

## Tự động hóa

Bấm **Tự động hóa** ở thanh trên cùng của Mirra. Khi đang chiếu, nút này thu gọn thành biểu tượng hai ô nối nhau. Bạn có thể soạn ngoại tuyến. Để chụp màn hình Android và chạy thao tác, bắt đầu chiếu qua ADB bằng USB hoặc Wi-Fi. Mỗi lượt chạy điều khiển thiết bị đang chiếu, kể cả khi bạn chuyển ứng dụng trên điện thoại.

### Tạo kịch bản tìm và chạm một nút

1. Chọn **Mới** để tạo kịch bản trống, rồi mở **Ảnh và OCR → Chụp màn hình** hoặc **Mở ảnh**. Kéo một khung quanh nút, lấy cả chữ hoặc viền đặc trưng. Nhập tên mẫu, chẳng hạn `dong-y`, chọn **+ Lưu** rồi **Tìm thử**. Khung xanh cho biết vị trí khớp ở ngưỡng 90%. **Đọc chữ vùng chọn** đọc tiếng Việt và tiếng Anh vào nhật ký bên dưới. Bấm trên ảnh để bỏ vùng chọn.
2. Trong **Blueprint**, kéo **Tìm ảnh**, **Chạm kết quả** và **Chờ** từ cột trái vào bảng. Chọn khối Tìm ảnh, chọn mẫu `dong-y` và đặt độ khớp. Có thể thay Tìm ảnh bằng **Tìm chữ · OCR** rồi nhập cụm chữ trên cùng một dòng.
3. Kéo **Tiếp** của Bắt đầu đến Tìm ảnh. Nối **Có** đến Chạm kết quả, nối **Không** đến Chờ, đặt 500 ms rồi nối Chờ về Tìm ảnh. Cũng có thể bấm đầu ra rồi bấm khối đích. Chuột phải trên đầu ra để ngắt. Nếu không nối tiếp, nhánh đó kết thúc. Kịch bản ví dụ này chờ cho đến khi tìm thấy rồi chạm một lần.
4. Chọn **Chạy Blueprint** hoặc **F5**. Xem nhật ký bên dưới. Chọn **Dừng** hoặc nhấn **Esc** khi cửa sổ Tự động hóa đang được chọn. Dừng phiên chiếu hoặc đóng cửa sổ tự động hóa cũng hủy lượt chạy. Cử chỉ đã gửi sang Android có thể hoàn tất.

Mirra lấy ảnh qua ADB, tìm mẫu bằng OpenCV ở kích thước gốc và đọc chữ bằng Tesseract trên máy tính. Hãy giữ nguyên hướng màn hình khi chạy. Nếu độ phân giải, giao diện hoặc kích cỡ nút thay đổi, chụp lại mẫu. Màn hình được bảo vệ có thể hiện màu đen. OCR đôi khi đọc sai chữ nhỏ hoặc cách điệu. Thử nhận diện trước khi nối thao tác chạm.

Kéo nền bảng để di chuyển sơ đồ. Lăn chuột để thu phóng tại con trỏ, bấm **Home** để xem toàn bộ sơ đồ hoặc **F4** để ẩn và hiện hai bảng bên cùng nhật ký. Khi chạy, khối đang xử lý sáng màu xanh lá. Bạn cũng có thể kéo tệp ảnh từ Windows vào thẻ **Ảnh và OCR**.

### Viết TypeScript

Mở thẻ **TypeScript**, nhập mã hoặc bấm tên hàm bên phải để chèn mẫu tại con trỏ. Chọn **Kiểm tra cú pháp** hoặc **Chạy TypeScript**. Khối **TypeScript** trong Blueprint cũng chạy mã của thẻ này. Mỗi lần gọi khối tạo một môi trường mới. Ví dụ sau thử tìm ảnh tối đa năm lần.

~~~ts
for (let i: number = 0; i < 5; i++) {
    const nut = findImage("dong-y", 92);
    if (nut) {
        log("Tìm thấy ở " + nut.x + "%, " + nut.y + "%");
        tap(nut.x, nut.y);
        break;
    }
    wait(500);
}
~~~

- `tap(x,y)`, `hold(x,y,ms)`, `swipe(x,y,x2,y2,ms)` dùng tọa độ phần trăm từ góc trên trái. Thời gian giữ, vuốt và `wait(ms)` từ 1 đến 30.000 mili giây.
- `findImage(tên, ngưỡng)` và `findText(chữ)` trả về `{x,y,score}` hoặc `null`. Ngưỡng khớp ảnh từ 1 đến 100, mặc định 90. `ocr()` trả về toàn bộ chữ. `log(chuỗi)` ghi nhật ký.
- esbuild chuyển mã TypeScript sang JavaScript, Jint thực thi tuần tự. Kiểm tra cú pháp không kiểm tra kiểu. Không có Node.js, import hay thư viện bên ngoài. Giới hạn mỗi lượt là 10 phút, 1.000 bước Blueprint và 1.000 cử chỉ. Bộ chạy mã có giới hạn bộ nhớ và số câu lệnh.

**Lưu thành…** (Ctrl+S) lưu cả sơ đồ, mã và ảnh mẫu trong một tệp `.mirra.json`. **Mở** để dùng lại. Khi đóng cửa sổ, Mirra lưu bản nháp tại `%LOCALAPPDATA%\Mirra\Automation\draft.json`. Ảnh mẫu có thể chứa dữ liệu riêng tư. Kiểm tra nội dung trước khi chia sẻ hoặc chạy tệp người khác gửi.

Giữ hai thư mục **AutomationData** và **x64** cạnh Mirra.exe. Máy Windows cần thư viện Microsoft Visual C++ Redistributable x64 để tải các thành phần nhận diện. Kiểm thử độc lập bằng `Mirra.exe --test-automation` trong một thư mục trống có quyền ghi. Dòng cuối của automation-checks.txt là PASS khi thành công.

## Phím theo ứng dụng

Trong phiên chiếu ADB qua USB hoặc Wi-Fi, Mirra kiểm tra mã ứng dụng ở cửa sổ trước trên điện thoại. Khi nhận diện ổn định, Mirra mở bố cục bạn lưu gần nhất cho đúng ứng dụng. Về màn hình chính, khóa máy hoặc mở ứng dụng chưa có bố cục sẽ trả lại chuột và bàn phím bình thường. Chế độ cứu hộ và Xem không cần ADB không dùng tính năng này.

- Nhấn **F10** trong ứng dụng để tạo bản nháp **Unname-1**. Thêm phím, đặt tên tùy ý rồi lưu. Dấu **+** tạo bố cục trống tiếp theo. Biểu tượng hai tờ giấy cho phép nhân bản hoặc sao chép một bố cục đã lưu từ ứng dụng khác. Mỗi ứng dụng có tối đa 12 bố cục.
- Đang chỉnh mà chuyển ứng dụng thì bản nháp tạm dừng. Quay lại ứng dụng cũ để chỉnh tiếp, hoặc lưu hay hủy bản nháp trước khi chuyển. Thoát hẳn Mirra sẽ mất thay đổi chưa lưu.
- Mirra luôn tự bật bàn phím khi bạn mở ứng dụng đã có bố cục. Để gõ bình thường, nhấn **F9** hoặc tắt **Bật bàn phím** trong **F10** rồi chọn **Lưu**. Thay đổi này chỉ có hiệu lực đến khi chuyển ứng dụng. Lần sau mở lại, Mirra tự bật bàn phím với bố cục đã lưu. Biểu tượng bàn phím màu tím khi bật và màu cam khi tạm tắt.
- Dữ liệu nằm trong thư mục **Keymaps** cạnh Mirra.exe trên máy tính, dùng chung theo mã ứng dụng. Bố cục ZZZ và hsr cũ được sao chép cho hai bản Việt Nam. Giữ cả thư mục này khi chuyển máy.

## Chơi game

Khi chiếu, Mirra chỉ hiện thanh biểu tượng ở cạnh phải. Bấm biểu tượng bàn phím hoặc nhấn **F10** để mở trình chỉnh bố cục và chọn cấu hình game. Sau khi lưu hoặc xác nhận hủy, bảng chỉnh phím tự đóng. Các nút âm lượng, nguồn và điều hướng Android nằm ngay trên thanh biểu tượng.

| Phím | Tác dụng |
|---|---|
| F9 | Tạm bật hoặc tắt bàn phím của ứng dụng đã có bố cục |
| F8 | Hiện hoặc ẩn gợi ý vị trí phím khi đang bật bàn phím. Mặc định ẩn mỗi phiên |
| F7 | Kéo giãn hình cho đầy khung hoặc giữ đúng tỷ lệ |
| F10 | Mở bảng bố cục bàn phím hoặc lưu thay đổi |

**Thêm nút** bằng cách kéo biểu tượng từ bảng bên phải và thả lên vị trí trong game. Bấm một lần ở vùng trống để tạo nhanh điểm chạm. Khi hiện ô **Nhập phím**, nhấn phím muốn dùng, bấm chuột phải, chuột giữa, nút hông hoặc lăn bánh xe. Chọn **Gán Esc** để dùng Esc trong game. Bấm **×** trong ô nhập để hủy lần gán này.

**Ghi vuốt** bằng cách giữ chuột trái ở vùng trống, kéo theo đường muốn vuốt rồi thả. Nhập phím ở cuối đường vừa vẽ. Mirra ghi cả đường cong và nhịp nhanh chậm theo thời gian kéo, tối đa 30 giây. Kéo nhãn cuối đường để di chuyển cả đường vuốt. Muốn thay đổi đường hoặc tốc độ, xóa nút rồi vẽ lại. Các bố cục cũ vẫn phát được đường vuốt thẳng đã lưu.

**Chỉnh ngay trên màn hình** bằng cách bấm nút vừa đặt. Kéo thanh trượt hoặc bấm **− / +** để chỉnh thông số. Bấm dấu tích để đóng. Bấm biểu tượng bút chì hoặc bấm đúp nhãn để đổi phím. Kéo nhãn để di chuyển. Bấm **×** ở góc nút để xóa. Nếu hai nhãn quá gần nhau, đường nối chỉ vị trí chạm thật.

| Công cụ | Cách dùng |
|---|---|
| Điểm chạm | Giữ theo phím. Nếu game bỏ qua cú bấm nhanh, tăng thời gian giữ tối thiểu lên tối đa 1.000 ms. |
| WASD | Kéo tâm để di chuyển, kéo góc dưới bên phải để chỉnh bán kính. Bấm đúp từng hướng để đổi phím. |
| Góc nhìn | Bấm phím xoay (mặc định Alt trái) để bắt hoặc thả chuột. Kéo thanh X phía trên để chỉnh độ nhạy ngang và thanh Y phía dưới để chỉnh độ nhạy dọc. |
| Chuột trái | Kéo biểu tượng lên nút bắn hoặc điểm cần giữ. Bấm hoặc giữ chuột trái để chạm ở đó, kể cả khi chưa bật xoay góc nhìn. |
| Chuột phải | Hoạt động như Chuột trái và thay thao tác Quay lại khi đang bật bố cục. |
| Phím nhìn | Giữ các phím mũi tên để xoay góc nhìn. Chọn vòng tròn để chỉnh tốc độ. |
| Chạm đôi | Bấm một lần để chạm hai lần cách nhau 50–500 ms. Mặc định 110 ms. |
| Liên chạm | Giữ phím để chạm lặp lại mỗi 50–1.000 ms. Mặc định 110 ms. Thả để dừng. |
| Nhấn lâu | Bấm một lần để giữ 100–5.000 ms rồi tự nhả. Mặc định 650 ms. |
| Khóa giữ | Bấm lần đầu để giữ, bấm lần nữa để nhả. Có thể hẹn tự nhả sau tối đa 30 giây. |
| Khi thả | Chạm một lần khi nhả phím. Có thể đặt độ trễ tới 2 giây. Bấm lại trong lúc chờ để hủy lần chạm đó. |
| Chuỗi chạm | Bấm một lần để chạm từ 2 đến 20 lần. Thanh trên chỉnh khoảng cách giữa các lần chạm, thanh dưới chỉnh số lần. Mặc định 3 lần cách nhau 110 ms. |
| Macro | Ghi thao tác chuột trên khung chiếu, gồm cả thời gian giữ, vuốt và khoảng nghỉ. |
| Script | Viết chuỗi thao tác bằng lệnh, xem trước vị trí và kiểm tra lỗi theo dòng. |

Bấm trực tiếp vào nhãn trên khung chiếu để chỉnh phím. Viền đỏ báo phím trùng. Mỗi cấu hình chứa tối đa 96 điểm.

**Ghi Macro và viết Script**

1. Nhấn **F10**, kéo **Macro** hoặc **Script** vào khung chiếu rồi nhấn phím muốn gán. Vị trí thả là nơi hiện nhãn phím. Di chuyển nhãn sau này vẫn giữ nguyên tọa độ các bước.
2. Với **Macro**, bấm, giữ hoặc kéo chuột trái trên khung chiếu. Mirra đánh số các bước trên hình và ghi thời gian giữa hai thao tác. Mỗi lần kéo tạo một đường vuốt thẳng từ điểm đầu đến điểm cuối. Trong lúc ghi, thao tác chỉ hiện trên bản xem trước. Chọn **Dừng ghi**, **Ghi thêm**, **Hoàn tác** hoặc **Sửa lệnh** để chỉnh chuỗi.
3. Với **Script**, nhập mỗi lệnh trên một dòng. Ví dụ sau chạm ở giữa màn hình, chờ 250 ms, giữ ở bên phải trong 500 ms rồi vuốt lên trong 300 ms.

~~~
tap 50 50
wait 250
hold 80 60 500
swipe 50 75 50 25 300
~~~

- Tọa độ X và Y tính theo phần trăm từ góc trên trái, từ 0 đến 100. Dùng dấu chấm nếu cần phần thập phân, ví dụ `25.5`. Mirra hỗ trợ bốn lệnh trên. `tap` chạm 40 ms. Thời gian cho `wait`, `hold` và `swipe` từ 1 đến 30.000 ms.
- Chọn **Số lượt phát** từ 1 đến 20. Mỗi chuỗi có tối đa 64 bước, tính cả khoảng nghỉ. Chọn **Áp dụng** rồi **Lưu** bố cục. Để sửa, bấm nhãn phím và chọn **Sửa macro** hoặc **Sửa script**.
- Khi chơi, bấm phím đã gán để phát và bấm lại để dừng. Mirra cũng dừng khi cửa sổ mất tiêu điểm.

**Lưu và hủy chỉnh sửa**

- Chọn **Lưu** ở cuối bảng hoặc nhấn **F10** khi không chờ gán phím để lưu toàn bộ cấu hình vừa chỉnh. Đổi cấu hình trong lúc chỉnh sửa vẫn giữ bản nháp.
- Chọn **Hủy** hoặc nhấn **Esc** để mở hộp xác nhận, kể cả khi đang hiện **KEY?**. **Tiếp tục chỉnh** hoặc nhấn Esc trong hộp xác nhận sẽ giữ bản nháp. Chỉ khi chọn **Bỏ thay đổi**, Mirra mới khôi phục tất cả cấu hình và phím về lúc bạn mở trình chỉnh sửa.
- **Đặt lại mặc định** đưa cấu hình đang chọn về các phím mẫu của Mirra. Bạn có thể hủy thao tác này trước khi lưu.

Nhấn **F9** để tạm tắt bố cục và dùng chuột bình thường. Nút chuột riêng không cần nhập phím. Kéo lại cùng biểu tượng để đổi vị trí. Các điểm chuột trái và phải đã lưu bằng bản cũ vẫn hoạt động khi bật xoay góc nhìn. Muốn dùng chúng cả khi con trỏ tự do, kéo biểu tượng tương ứng lên vị trí đó và lưu lại. Nhấn lại phím xoay để thả chuột. Esc cũng thả chuột nếu chưa gán cho game.

Chuột giữa, nút hông và lăn lên, xuống, trái, phải hoạt động khi bật bàn phím. Mỗi lần lăn được coi là một lần bấm rồi nhả. Mỗi nút chuột chỉ gán cho một điểm. Gán lại sẽ chuyển nút đó đến điểm mới. Phím riêng của thiết bị chỉ dùng được nếu Windows và trình điều khiển chuyển sự kiện cho Mirra. Ứng dụng không bắt phím toàn hệ thống.

Khi đã gán F7–F11 cho game, phím đó ưu tiên thao tác trong game lúc bật bàn phím. Dùng các nút bên phải để điều khiển Mirra. **Ctrl+Shift+F11** chuyển toàn màn hình nếu đã gán F11. **Alt+F4** vẫn thoát ứng dụng.

## Xem khi tắt chế độ nhà phát triển

Khi nâng cấp từ phiên bản 1.5 trở xuống, Mirra USB 1.5.1 tạo mã máy mới để sửa lỗi mở kênh bảo mật. Trên điện thoại, bắt đầu chia sẻ và xác nhận. Trên Windows, chọn **Cứu hộ & dự phòng → Xem không cần ADB**. Thay mã máy cũ bằng 16 ký tự mới rồi nhập PIN 8 số của phiên này. Nếu muốn ghép lại, bật **Ghi nhớ máy tính này** trước khi bắt đầu chia sẻ. Ghép nối gỡ lỗi Wi-Fi và cứu hộ USB không thay đổi.

Chế độ này chỉ truyền hình ảnh qua mạng nội bộ, không cần ADB hay quyền sửa cài đặt. Bạn cần thao tác được trên điện thoại để đồng ý mỗi phiên. Hãy chuẩn bị khi màn hình còn sử dụng được.

1. Cài hoặc cập nhật **Mirra-USB.apk 1.5.1**. Khi còn kết nối ADB, có thể dùng **Dự phòng Android → 1. Cài APK** trên máy tính. Bỏ qua bước cấp quyền hệ thống nếu chỉ muốn xem.
2. Dùng chung Wi-Fi riêng với máy tính, hoặc cắm cáp và trên Pixel mở **Cài đặt → Mạng và Internet → Điểm phát sóng và chia sẻ Internet → Chia sẻ mạng qua USB**. Máy tính có thể dùng dữ liệu di động. Chỉ cắm cáp sạc chưa tạo kết nối mạng.
3. Trong **Mirra USB** trên điện thoại, bật **Ghi nhớ máy tính này** nếu dùng máy tính riêng. Nhấn **Chia sẻ màn hình** rồi xác nhận. Mở **Xem không cần ADB** trên Windows. Mirra tự tìm điện thoại cùng mạng và điền IP. Nếu dùng mạng USB, Mirra có thể điền sẵn địa chỉ từ cáp kể cả với APK 1.2. Kiểm tra IP trên điện thoại khi có nhiều máy. Nếu Wi-Fi chặn tìm kiếm, nhập thủ công hoặc chọn **Tìm lại**. Nhập mã máy và PIN hiển thị trên điện thoại trong vòng hai phút.
4. Bấm **Kết nối**. Một phiên chỉ nhận một máy xem. Nếu mã sai hoặc hết hạn, dừng chia sẻ rồi tạo phiên mới. Mã máy dùng để kiểm tra chứng chỉ TLS. Không gửi mã và PIN cho người khác.
5. Nhấn **Dừng xem** trên Windows hoặc **Dừng chia sẻ** trên điện thoại. Khóa máy có thể kết thúc phiên. Không hỗ trợ âm thanh, bàn phím chơi game hoặc điều khiển qua mạng trong chế độ này. Android có thể che nội dung được bảo vệ.

### Kết nối lại với máy đã ghép

Mở **Xem không cần ADB** trên Windows. Trên điện thoại, nhấn **Chia sẻ màn hình** rồi xác nhận. Windows tự điền mã máy đã ghép và tự kết nối nếu tìm thấy đúng điện thoại. Nếu Wi-Fi chặn tìm kiếm, nhập IPv4 hiện tại trên điện thoại rồi nhấn **Kết nối**. Có thể bỏ trống PIN khi hai bên vẫn nhớ nhau. Nếu điện thoại đã quên máy tính, hãy mở một phiên mới và nhập PIN của phiên đó.

Nếu Mirra báo chưa tới được điện thoại, kiểm tra IP, kết nối chung Wi-Fi và tránh mạng khách có cách ly thiết bị. Bạn cũng có thể cho máy tính kết nối vào điểm phát Wi-Fi của điện thoại rồi mở phiên chia sẻ mới. Nếu đã xác minh mà chưa có hình, hãy mở khóa điện thoại và thử chia sẻ toàn bộ màn hình. Không cần USB hoặc ADB cho chế độ xem qua Wi-Fi.

Mỗi bên chỉ ghi nhớ một thiết bị. Windows bảo vệ thông tin ghép bằng tài khoản người dùng và không lưu PIN. Để thu hồi quyền xem tự động, dừng chia sẻ rồi nhấn **Quên máy tính** trên điện thoại. Nút **Quên** trong Mirra Windows xóa thông tin trên máy tính đó. Nếu đổi máy, hãy quên máy cũ trên điện thoại trước khi ghép lại.

## Chuẩn bị cho Pixel 6 Pro khi màn hình còn hoạt động

1. Sao lưu dữ liệu quan trọng trước. Bật Gỡ lỗi qua USB trong Cài đặt → Hệ thống → Tùy chọn cho nhà phát triển.
2. Cắm cáp dữ liệu vào máy Windows cá nhân. Mở khóa Pixel. Xác nhận đúng máy tính, chọn **Luôn cho phép từ máy tính này** rồi **Cho phép**. Nếu chưa nhận, thử cổng khác và kiểm tra Google USB Driver.
3. Trong Mirra, bật **Tự chiếu khi cắm USB** khi đã nhận đúng Pixel. Mirra lưu một số sê-ri và bắt đầu chiếu. Bật **Khởi động cùng Windows** nếu muốn chạy nền khi đăng nhập. Nhấn **−** để giữ phiên đang chạy hoặc **×** để dừng phiên và thoát hẳn.
4. Rút cáp, đợi Mirra báo đang chờ USB rồi cắm lại để thử. Kiểm tra cả khi khóa màn hình trong lúc vẫn còn thao tác được. Sau khi khởi động lại, điện thoại có thể cần mở khóa thủ công.
5. Trong Tùy chọn cho nhà phát triển, nếu thấy **Disable adb authorization timeout**, cân nhắc bật để quyền gỡ lỗi đã cấp không tự hết hạn do lâu không kết nối. Việc này ảnh hưởng tới tất cả máy đã tin cậy. Chỉ giữ các máy an toàn. Việc đổi tài khoản Windows, mất khóa ADB hoặc thu hồi ủy quyền có thể làm hiện yêu cầu xác nhận lại. Không chia sẻ khóa ADB.

## APK dự phòng tùy chọn

Trong **Dự phòng Android**, kiểm tra đúng tên và số sê-ri rồi chọn **Cài APK** và **Cấp quyền**. Mỗi bước đều có xác nhận. Mirra so sánh SHA-256 của APK đã cài với tệp Mirra-USB.apk đi kèm trước khi cấp quyền. Không cài bản nhận từ nguồn lạ. Nếu Android yêu cầu thao tác, xác nhận trên điện thoại.

Mở **Mirra USB** trên Pixel. Nếu thấy **Cần quyền từ máy tính**, nhấn **Xem cách cấp quyền** để đọc hướng dẫn. Android không hiện hộp thoại cho WRITE_SECURE_SETTINGS. Hãy cấp quyền này trong Mirra trên Windows. Riêng nút **Cho phép thông báo** mở hộp thoại Android hoặc trang cài đặt thông báo. Bạn có thể làm hai bước theo thứ tự bất kỳ.

Khi hiện **Sẵn sàng**, nhấn **Bật theo dõi USB** rồi xác nhận. Có thể chọn tiếp tục sau lần mở khóa đầu tiên khi khởi động lại. Kiểm tra thông báo của dịch vụ. Khi nhận trạng thái kết nối USB hoặc nguồn điện loại USB trong 3 giây, app thử đặt ADB_ENABLED thành 1. Một số bộ sạc cũng có thể kích hoạt. Dòng thông báo đã gửi yêu cầu chưa chứng minh ADB hoạt động. Hãy kiểm tra kết nối thực tế bằng Mirra trên Windows.

**Giới hạn và quyền riêng tư**

- WRITE_SECURE_SETTINGS là quyền rộng, có thể sửa nhiều cài đặt hệ thống. Mã theo dõi USB chỉ ghi cài đặt gỡ lỗi qua USB. Tính năng áp dụng với mọi cổng USB được nhận diện. Không dùng cổng USB lạ khi đang bật.
- APK 1.5.1 có quyền INTERNET để truyền hình trực tiếp trong mạng riêng bằng TLS trên TCP 38572. Khi bạn xác nhận chia sẻ, điện thoại chờ kết nối và trả lời yêu cầu tìm Mirra trên UDP 38572. Khi tìm, Windows gửi một mã ngẫu nhiên qua mạng nội bộ. Phản hồi không chứa tên máy, mã máy, PIN hay ảnh. Tìm kiếm dừng khi kết nối hoặc đóng hộp thoại. Ảnh không được lưu ra đĩa hoặc chuyển qua máy chủ trung gian.
- Để dừng, nhấn **Dừng** trên thông báo hoặc trong APK. Muốn thu hồi quyền, vào **Dự phòng Android → Thu hồi quyền** khi máy vẫn kết nối được, hoặc gỡ APK. Tắt gỡ lỗi thủ công nếu không dùng nữa. Dừng theo dõi không tự thu hồi ủy quyền máy tính.
- Android có thể chặn dịch vụ, chặn USB khi khóa, hoặc không gửi tín hiệu cắm cáp khi ADB đã tắt. App không thể tự xác nhận khóa RSA, mở khóa điện thoại hoặc phục hồi quyền máy tính đã mất. OTG chỉ gửi chuột và phím, không truyền hình ảnh. Nếu hỏng hẳn màn hình và mất ủy quyền, có thể cần thay hoặc lắp tạm màn hình.
- Tùy chọn Windows nằm tại %LOCALAPPDATA%\Mirra\settings.json. Khởi động cùng Windows dùng mục Mirra trong HKCU\Software\Microsoft\Windows\CurrentVersion\Run. Tắt tùy chọn trước khi di chuyển thư mục rồi bật lại sau.

## Biên dịch

Bộ chạy độc lập nằm ở **D:\vibe-code\Mirra**. Thư mục **D:\vibe-code\src** chứa toàn bộ mã nguồn. Trong đó, **Mirra** chứa giao diện Windows và ứng dụng Android, **app** và **server** chứa phần chiếu và điều khiển. Giữ các phần mã nguồn cùng nhau để biên dịch lại bản scrcpy đã tích hợp.

Thoát Mirra và mở PowerShell ở thư mục gốc mã nguồn. Cần .NET SDK 9, JDK 17, Android SDK Platform 36, Build Tools 36.0.0 và môi trường MSYS2 UCRT64 có Meson, Ninja cùng các thư viện của scrcpy. Các lệnh sau tạo lại thư mục build nếu cần và cập nhật bộ chạy hiện có, giữ lại ADB, scrcpy-server, các DLL và cấu hình phím.

~~~powershell
$env:Path = "C:\msys64\ucrt64\bin;C:\msys64\usr\bin;$env:Path"
$target = 'D:\vibe-code\Mirra'
if (!(Test-Path -LiteralPath "$target\Mirra.exe")) { throw "Kiểm tra đường dẫn bộ chạy Mirra." }
if (!(Test-Path -LiteralPath 'build\build.ninja')) {
    meson setup build --buildtype=release -Dportable=true
    if ($LASTEXITCODE) { throw "Không tạo được thư mục build." }
}
ninja -C build app/scrcpy.exe
if ($LASTEXITCODE) { throw "Không biên dịch được scrcpy." }
Copy-Item build\app\scrcpy.exe,app\data\scrcpy.png,app\data\disconnected.png -Destination $target
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Mirra\Phone\build.ps1 -OutputDirectory $target
if ($LASTEXITCODE) { throw "Không biên dịch được APK." }
dotnet publish .\Mirra\Mirra.csproj -c Release -o $target
if ($LASTEXITCODE) { throw "Không biên dịch được Mirra." }
Start-Process "$target\Mirra.exe" -ArgumentList '--test' -WorkingDirectory "$PWD\Mirra" -WindowStyle Hidden -Wait
~~~

Chế độ kiểm thử dùng dữ liệu mô phỏng và ghi ảnh các trạng thái cùng passed.txt vào thư mục build. Khóa ký APK được tạo riêng trên máy tại %LOCALAPPDATA%\Mirra\Signing. Bảo vệ cả thư mục đó, không phân phối khóa. Cần giữ lại để ký bản cập nhật tương thích.

Tài liệu [xác thực ADB](https://developer.android.com/tools/adb), [thời hạn ủy quyền ADB trong Android](https://android.googlesource.com/platform/packages/apps/Settings/+/00893e4540a114a226ef4b4a5d586d2df7a707bc/res/values/strings.xml), [Google USB Driver](https://developer.android.com/studio/run/win-usb) và [OTG](https://github.com/Genymobile/scrcpy/blob/master/doc/otg.md).
