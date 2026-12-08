# Gợi ý CAPTCHA bằng OCR cục bộ

## Đọc trực tiếp SVG (từ 0.7.3)

CAPTCHA của hoadondientu là SVG: 6 path có `fill` (mỗi path một ký tự, thứ tự x ngẫu nhiên) và 2 path nhiễu `fill="none"`. Dãy chữ lệnh (M/L/Q/Z) của mỗi ký tự cố định; chỉ tọa độ thay đổi. `SvgCaptchaSolver` lấy SHA-256 của dãy chữ lệnh, tra bảng 30 ký tự (`2-9`, `A-Z` trừ `I L O U`), rồi xếp theo tọa độ `M`. Áp dụng cho đăng nhập HĐĐT và CAPTCHA tra cứu HĐ máy tính tiền.

- Bảng dựng từ 60 mẫu thật (12/2026), nhãn đọc bằng mắt từ ảnh render; 40 mẫu mới đọc được cả 40, 8 mẫu đối chiếu bằng mắt khớp hết (fixture `tests/VnEinvoice.Integration.Tests/Fixtures/gdt-captcha-samples.json`). Chưa đối chiếu bằng lần đăng nhập thật.
- Có ký tự không nằm trong bảng (cổng đổi font/thư viện): trả null, ứng dụng chạy OCR như bên dưới. Không đoán.
- Mã được điền sẵn; người dùng vẫn bấm Xác nhận/Enter. Không áp dụng cho CAPTCHA PNG của dichvucong.

Khi cổng đổi kiểu CAPTCHA: lấy mẫu mới, cập nhật bảng `Glyphs` trong `SvgCaptchaSolver.cs` và fixture.

## OCR (dự phòng)

Trong **Doanh nghiệp → Đăng nhập nhanh HĐĐT**, mỗi lần lấy CAPTCHA mới, ứng dụng hiển thị ảnh gốc và chạy OCR trên máy. Nếu đọc được chuỗi chữ/số, mã được điền vào ô CAPTCHA để người dùng kiểm tra và sửa. Nếu không đọc được hoặc thiếu thư viện/model, vẫn có thể nhập tay. OCR không tự bấm đăng nhập, không gửi ảnh tới dịch vụ bên thứ ba và không thử lại mật khẩu khi nhận sai.

## Dùng lại phiên, không lấy CAPTCHA mới

Bản source cập nhật chỉ tự điền mã khi điểm confidence của OCR từ 0.5 trở lên. Điểm này không phải xác suất nhận đúng. Khi thấp hơn, ô mã để trống để người dùng nhập tay; vẫn cần kiểm tra mã gợi ý trước khi đăng nhập. Các ZIP demo đã tạo trước bản sửa không tự cập nhật.

Sau khi đăng nhập thành công và bấm **Lưu thông tin**, phiên được giữ trong RAM theo doanh nghiệp trong thời gian ứng dụng mở. Chọn doanh nghiệp tại thanh trên cùng, vào **Doanh nghiệp → Dùng lại phiên HĐĐT**. Ứng dụng kiểm tra hồ sơ bằng token hiện tại; không gọi endpoint CAPTCHA hay gửi lại mật khẩu.

Nếu chưa có phiên, phiên đã hết hạn hoặc cổng trả 401, ứng dụng yêu cầu xác thực lại qua **Đăng nhập nhanh HĐĐT**. Từ 0.7.2, token HĐĐT được giữ qua các lần mở ứng dụng trong `sessions.dat` (DPAPI CurrentUser, tệp riêng ngoài database), tới hạn `exp` trong JWT (không đọc được hạn thì 12 giờ). Cổng trả 401, người dùng hủy đăng nhập hoặc xóa doanh nghiệp thì phiên bị xóa khỏi tệp. Tính năng này không cung cấp đăng nhập mới bỏ qua CAPTCHA do cổng yêu cầu và không lấy cookie/token từ trình duyệt của người dùng.

## Thành phần

- OpenCvSharp4 và runtime Windows x64 slim `4.13.0.20260627`: ảnh xám, phóng to, phân ngưỡng Otsu, cắt lề trắng và thêm viền.
- Tesseract `5.2.0`: model `eng.traineddata` từ kho `tessdata_fast`, LSTM, chế độ một chuỗi ký tự, chỉ đọc A–Z và 0–9.
- Model được đưa vào source và copy tự động khi build/publish. Nguồn, commit, SHA-256 và giấy phép nằm trong `src/VnEinvoice.Desktop/tessdata`.
- OCR chạy ở background task; kiểm tra cancellation trước/sau bước native. Nếu đang nhận dạng thì hủy có hiệu lực khi bước native kết thúc.
- Ảnh và kết quả OCR của luồng ứng dụng chỉ nằm trong RAM. Tài khoản/token không được truyền vào dịch vụ OCR.

Giữ nguyên thư mục `tessdata` và các thư viện native khi giải nén. Windows x64 là nền tảng OCR được đóng gói. Tesseract cần Microsoft Visual C++ Runtime; nếu máy khách thiếu runtime, OCR sẽ báo chưa khả dụng và ô nhập tay vẫn hoạt động. Hướng dẫn phụ thuộc chính thức: https://github.com/charlesw/tesseract/blob/master/ReadMe.md

## Phạm vi đã kiểm tra

Test nhận dạng dùng ảnh chữ tổng hợp để kiểm tra OpenCV + native Tesseract + model thực. Test ViewModel xác nhận điền gợi ý, fallback khi không đọc được/thiếu DLL, sửa tay và không tự gọi đăng nhập. Smoke test WPF bao gồm cửa sổ đăng nhập nhanh và kiểm tra binding.

OCR không đảm bảo nhận đúng CAPTCHA bị biến dạng/gạch nhiễu. Một ảnh CAPTCHA cũ được kiểm tra offline chưa đọc được bằng cấu hình hiện tại; chưa có số liệu tỷ lệ nhận đúng trên cổng Thuế. OCR cũng không tự khắc phục lỗi HTTP 403 ở bước xác thực hoặc đọc hồ sơ. Đăng nhập thật cần được kiểm chứng riêng.

Đã thử đăng nhập thật đúng một lần theo xác nhận của người dùng: CAPTCHA nhận HTTP 200, OCR đưa ra 6 ký tự với confidence 0, authenticate nhận HTTP 403 JSON. Không thử lại; chưa thể xác định mã OCR sai hay yêu cầu xác thực có vấn đề. Test dùng lại phiên đã qua với HTTP giả, chưa nghiệm thu với tài khoản thật vì chưa có phiên đăng nhập thành công trong lần kiểm tra này.

Nguồn thư viện: https://github.com/shimat/opencvsharp và https://github.com/charlesw/tesseract

Nguồn model: https://github.com/tesseract-ocr/tessdata_fast
