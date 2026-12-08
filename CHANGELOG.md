# Changelog

## 0.7.3 — 08/12/2026 — Tự điền đúng mã CAPTCHA cổng HĐĐT

- CAPTCHA cổng hóa đơn điện tử (đăng nhập và tra cứu HĐ máy tính tiền) được đọc thẳng từ ảnh SVG của cổng, không qua OCR: mỗi ký tự có đường nét cố định nên phần mềm nhận đúng từng ký tự. Thử trên 100 mã thật: đọc được cả 100.
- Mã được điền sẵn, người dùng chỉ bấm **Xác nhận** / **Enter**. Phần mềm không tự gửi mã.
- Nếu cổng đổi kiểu CAPTCHA và có ký tự lạ, phần mềm không đoán mà quay về OCR gợi ý / nhập tay như trước.
- CAPTCHA đăng nhập dịch vụ công không đổi (người dùng tự nhập).

## 0.7.2 — 03/12/2026 — Giữ phiên đăng nhập HĐĐT khi mở lại phần mềm

- Đóng rồi mở lại phần mềm không phải nhập lại CAPTCHA đăng nhập cổng Thuế khi phiên của doanh nghiệp còn hạn (theo hạn của cổng; không đọc được hạn thì giữ 12 giờ). Dòng trạng thái hiện **● Đã đăng nhập HĐĐT** ngay khi mở.
- Phiên được mã hóa bằng tài khoản Windows (như mật khẩu đã lưu) trong tệp `sessions.dat` riêng, không nằm trong bản sao lưu database. Cổng từ chối phiên, hủy đăng nhập hoặc xóa doanh nghiệp thì phiên bị xóa; khi đó hộp thoại CAPTCHA hiện như trước.
- CAPTCHA tra cứu HĐ máy tính tiền và đăng nhập dịch vụ công không đổi.

## 0.7.1 — 02/12/2026 — Trang Hướng dẫn

- Mục **Hướng dẫn** mới ở cuối thanh bên: các bước tải hóa đơn từ cổng Thuế (thêm doanh nghiệp, đăng nhập, tìm kiếm, lọc, tải chi tiết và xuất) và tải tờ khai từ dịch vụ công (tài khoản Thuế điện tử, đăng nhập, tra cứu hồ sơ, tải tờ khai + thông báo), kèm lưu ý về CAPTCHA, báo "CHƯA ĐỦ" và cách gửi lỗi.
- Nút **Mở trang Tải hóa đơn cổng Thuế ›** và **Mở trang Tờ khai thuế ›** chuyển thẳng tới trang làm việc.

## 0.7.0 — 28/11/2026 — Tờ khai thuế qua "Tra cứu hồ sơ đã nộp" của dịch vụ công

- Trang **Tờ khai thuế** lấy danh sách từ mục **Tra cứu hồ sơ đã nộp trên DVC** của dichvucong.gdt.gov.vn, không còn chuyển sang thuedientu.gdt.gov.vn. Danh sách gồm mọi hồ sơ đã nộp trên dịch vụ công (tờ khai, văn bản đề nghị gia hạn…), có mã hồ sơ, tờ khai, kỳ, lần nộp, ngày nộp và trạng thái của cổng.
- Bộ lọc ngày nộp mặc định là tháng đầu của quý hiện tại. Chọn ngày bắt đầu thì ngày kết thúc tự về cuối tháng đó; mỗi lần tra cứu tối đa 30 ngày như cổng.
- Cổng đòi mã xác nhận ở mỗi lần tra cứu: ảnh mã và ô nhập nằm ngay cạnh nút **Tra cứu hồ sơ**, tự đổi mã mới sau mỗi lần tra (nút ↻ để lấy mã khác).
- **Tải tờ khai + thông báo** tải hồ sơ (giải nén tờ khai XML từ tệp zip của cổng) và các thông báo của cơ quan Thuế, kiểm tra MST trong XML, không ghi đè tệp đã có. Cổng chỉ cho tải hồ sơ thuộc lượt tra cứu gần nhất: tra cứu tháng nào thì tải ngay tháng đó.
- Danh sách tra cứu từ bản cũ (qua Thuế điện tử) vẫn hiển thị với nguồn "Thuế điện tử (bản cũ)".

## 0.6.3 — 28/11/2026 — Mở đúng cổng dịch vụ công

- Nút **Mở Thuế điện tử** ở trang Tờ khai thuế đổi thành **Mở dichvucong** và mở trang đăng nhập dichvucong.gdt.gov.vn thay cho thuedientu.gdt.gov.vn. Đăng nhập trong phần mềm vẫn qua dichvucong như trước.

## 0.6.2 — 28/11/2026 — Logo ứng dụng

- Logo mới (tờ hóa đơn và dấu tích trên nền navy) cho file chạy, thanh taskbar, lối tắt Desktop/Start Menu, bộ cài Setup (kèm màn hình chờ khi cài) và thanh bên trái của phần mềm.

## 0.6.1 — 28/11/2026 — Bản vá bảo mật

- Nâng thư viện mã hóa System.Security.Cryptography.Pkcs (đi kèm PDFsharp) từ 8.0.1 lên 10.0.15, vá hai lỗ hổng đã công bố (GHSA-846f-f764-76mx, GHSA-2fmv-rv2c-59x7). Chức năng không đổi.
- Bản đầu tiên phát hành qua tự động cập nhật: máy đã cài 0.6.0 nhận bản này mà không phải tải lại Setup.

## 0.6.0 — 28/11/2026 — Tự động cập nhật

- Cài đặt một lần bằng `VnEinvoiceManagerApp-win-Setup.exe` (không cần quyền quản trị, tạo lối tắt Desktop và Start Menu). Từ bản này, phần mềm tự kiểm tra bản mới mỗi lần mở và tải ngầm phần thay đổi.
- Tải xong, nút **Cập nhật lên x.y.z** hiện ở thanh trạng thái để khởi động lại ngay. Không bấm thì bản mới được cài khi đóng phần mềm.
- Dữ liệu (database, hóa đơn, tờ khai, cấu hình) vẫn ở `%LocalAppData%\VnEinvoiceManager`, tách khỏi thư mục cài đặt: cập nhật hay gỡ cài đặt không xóa dữ liệu. Ai đang dùng bản giải nén từ zip chỉ cần chạy Setup một lần.
- Không có mạng hoặc không kết nối được GitHub thì phần mềm vẫn chạy bình thường và thử lại ở lần mở sau.
- Thanh bên hiện số phiên bản đang dùng.

## 0.5.0 — 28/11/2026 — PDF gốc từ nhà cung cấp hóa đơn

- Nút **PDF gốc NCC** ở "Tải hóa đơn cổng Thuế" và "Hóa đơn điện tử". App đọc MST nhà cung cấp (MSTTCGP) và mã tra cứu ngay trong hóa đơn, mở trang tra cứu của nhà cung cấp trong cửa sổ trình duyệt nhúng (WebView2), tự điền MST người bán và mã, rồi lưu PDF bản thể hiện gốc khi trang trả về.
- Hỗ trợ: M-Invoice (tự tra cứu, không cần thao tác), Viettel S-Invoice (người dùng hoàn thành ô xác thực), VNPT Invoice (người dùng nhập CAPTCHA), MISA meInvoice. Chạy lần lượt nhiều hóa đơn: lưu xong tự sang hóa đơn kế tiếp, có nút Bỏ qua.
- PDF gốc lưu cạnh hóa đơn với tên `…_NCC.pdf` kèm `.source.json` ghi nguồn. App kiểm tra là PDF đọc được, không ghi đè. Bản in dựng lại từ cổng vẫn giữ nguyên.
- **Gắn PDF gốc…**: gắn PDF tải tay hoặc nhận qua email. **Xem PDF gốc**: mở file đã lưu. Cột NCC và PDF NCC trong danh sách hóa đơn từ cổng.
- Thông báo cuối lượt đếm số hóa đơn chưa hỗ trợ theo từng MST nhà cung cấp, để biết nên bổ sung nhà cung cấp nào.
- Máy chưa có WebView2 Runtime: mở trang bằng trình duyệt mặc định và copy sẵn mã tra cứu.

## 0.4.0 — 28/11/2026 — Tải tờ khai thuế từ Thuế điện tử

- Trang **Tờ khai thuế** đăng nhập dichvucong.gdt.gov.vn bằng tài khoản Thuế điện tử đã lưu của doanh nghiệp; người dùng chỉ nhập CAPTCHA. App vào "Tra cứu tờ khai" của thuedientu.gdt.gov.vn qua SSO, đối chiếu MST tổ chức với doanh nghiệp đang chọn.
- **Tra cứu tờ khai** theo ngày nộp, tự chia khoảng dài hơn 1 năm, đọc đủ mọi trang và so với tổng cổng báo. Danh sách được lưu vào máy: mã tờ khai, kỳ, loại (chính thức/bổ sung), lần nộp, ngày nộp, nơi nộp, trạng thái nguyên văn của cổng và thời điểm tra cứu.
- **Tải XML + thông báo**: tải tờ khai, phụ lục và các thông báo của cơ quan thuế vào `{thư mục lưu}/{MST}/ToKhai/{năm}/{mã giao dịch}/`. Kiểm tra MST trong XML, không ghi đè tệp đã lưu, bỏ qua tệp đã có. Phiên hết hạn giữa chừng thì hỏi CAPTCHA một lần rồi tải tiếp.
- **Xuất Excel** trạng thái tờ khai, ghi rõ trạng thái lấy từ cổng hay do người dùng nhập.
- Nhập tờ khai offline vẫn giữ nguyên (mục "Nhập tờ khai offline"). Tờ khai lấy từ cổng không sửa tay được trạng thái.

## 0.3.1 — 12/11/2026 — HĐ máy tính tiền theo quy định mới của cổng

- Cổng Thuế giờ chỉ cho tra HĐ máy tính tiền tối đa 10 ngày mỗi lần, và mỗi request (kể cả từng trang) phải kèm CAPTCHA. App chia kỳ đã chọn thành các kỳ 10 ngày liền nhau, nên số CAPTCHA là ít nhất: 10 kỳ/quý, 37 kỳ/năm.
- Hộp thoại CAPTCHA riêng cho tra cứu: OCR điền sẵn mã gợi ý, người dùng kiểm tra rồi bấm Enter. Trong lúc request trước đang chạy, người dùng nhập luôn mã kế tiếp. Hai chiều mua vào/bán ra dùng chung một hàng đợi hộp thoại.
- HĐ điện tử vẫn tải song song, không phải chờ CAPTCHA.
- Bấm "Bỏ qua HĐ máy tính tiền" thì không tra HĐ máy tính tiền trong cả lượt. Các kỳ bị bỏ qua được báo CHƯA ĐỦ, không bị bỏ im lặng.
- Kỳ HĐ máy tính tiền đã tải đủ (đã kết thúc trước hôm nay) được giữ 60 phút. Tìm kiếm lại, mở rộng kỳ hoặc đăng nhập lại giữa chừng không phải nhập lại CAPTCHA cho các kỳ này.
- Cổng báo sai CAPTCHA thì app hỏi mã mới cho đúng request đó, không coi là phiên hết hạn.
- Bỏ việc lấy 10 mẫu cho mỗi phần HĐ máy tính tiền, vì mỗi mẫu giờ tốn một CAPTCHA.

## 0.3.0 — 21/10/2026 — Tải hóa đơn cổng Thuế

- Đăng nhập cổng HĐĐT (CAPTCHA + OCR), phiên theo từng doanh nghiệp, tìm kiếm chạy nền, tải XML/PDF hàng loạt; báo cáo so sánh HĐ điều chỉnh/thay thế.
- Lọc ngay trên danh sách đã tải khi đổi Mua vào/Bán ra, ngày, loại HĐ, trạng thái; chỉ Tìm kiếm mới tải lại, có nhắc khi bộ lọc vượt phần đã tải.
- Sửa lỗi xuất Excel/ghép PDF báo "Thao tác không thành công" khi ghi đè file đã có (đã đồng ý ghi đè trong hộp thoại Lưu); thay file cũ chỉ sau khi file mới ghi xong.
- Thông báo rõ khi file đang mở hoặc không có quyền ghi thư mục; errors.log ghi thêm stack trace.

## 0.2.0 — 09/10/2026 — Offline MVP

- Thêm Application, Infrastructure, Desktop WPF .NET 10 và Application.Tests; giữ nguyên public contracts và tests Core.
- SQLite/Dapper migration v1, WAL, foreign keys, transaction, chống trùng, audit; backup/restore an toàn.
- CRUD doanh nghiệp, DPAPI, Excel template/preview/import/export không có mật khẩu.
- Parser XML DLHDon có namespace, số decimal, chống XXE, hash, bảo toàn file gốc, đối soát và cờ thiếu dữ liệu.
- Hóa đơn phân trang/lọc/chọn nhiều, chi tiết, HTML escape, xuất bản sao XML và workbook 10 sheet.
- Job XML lưu checkpoint, cancel/retry/recover; job xuất Excel ghi trạng thái.
- Dashboard từ SQLite; tờ khai XML/PDF offline; mapping MISA tham khảo; ghép PDF theo thứ tự.
- Theme tiếng Việt, DPI manifest, thông báo lỗi và trạng thái tích hợp chưa cấu hình.
- Thêm test tích hợp và render WPF 9 trang/dialog; thêm script build/publish và hướng dẫn sử dụng.
- Nâng SQLite native dependency để loại bỏ cảnh báo NU1903 của phiên bản phụ thuộc cũ.

Kết nối Thuế, tải XML/PDF live và import vào MISA chưa được xác minh; không có response giả trong production.
