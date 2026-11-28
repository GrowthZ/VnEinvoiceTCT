# Nghiên cứu: lấy hóa đơn gốc (PDF/XML) từ nhà cung cấp hóa đơn điện tử

Ngày 28/11/2026 • Backlog INV-05 "Tải PDF NCC"

## Kết luận nhanh

- **Không có kênh chung cho người mua.** Cổng HĐĐT của Thuế chỉ có XML và bản in dựng lại; bản PDF gốc (bản thể hiện) nằm ở trang tra cứu riêng của từng nhà cung cấp (NCC). Chưa thấy NCC nào công bố API cho *người mua*; API tích hợp của NCC dành cho *người bán*, dùng tài khoản của người bán.
- **Nhận diện được NCC và mã tra cứu ngay từ dữ liệu đã có.** XML/JSON hóa đơn có `MSTTCGP` (MST tổ chức cung cấp giải pháp) và các trường `TTKhac` như "Mã tra cứu", "Mã số bí mật", "Fkey", "Link tra cứu".
- **Rào cản chính là CAPTCHA**, mỗi NCC một kiểu: Viettel dùng reCAPTCHA v2, M-Invoice dùng reCAPTCHA v3, VNPT dùng ảnh, MISA hỏi CAPTCHA sau 5 lần nhập sai.
- **Khuyến nghị:** làm "tra cứu có người dùng hỗ trợ" trong trình duyệt nhúng (WebView2). App mở đúng trang tra cứu của NCC, điền sẵn mã; người dùng giải CAPTCHA nếu có; app bắt file PDF tải về và gắn vào hóa đơn. Bổ sung nhập từ email về sau. Không dựa vào lỗ hổng CAPTCHA phía server.

## 1. Dữ liệu thực tế trên máy (42 hóa đơn tải từ cổng)

Đếm theo `msttcgp` trong JSON chi tiết hóa đơn và các trường `ttkhac`/`cttkhac`. Không ghi giá trị thật.

| MSTTCGP | NCC | Số HĐ | Thông tin tra cứu có trong hóa đơn |
|---|---|---|---|
| 0106026495-001 | M-INVOICE (azinvoice/minvoice)¹ | 24 | `Mã tra cứu` (16 ký tự) |
| 0100684378 | VNPT | 8 | `Fkey` (10 ký tự), `MaTimKiem` (17), `Extra1/2/9`, `SoPhuongTien` (HĐ xăng dầu) |
| 0100109106 | Viettel | 1 | `Mã số bí mật` (15), `Link tra cứu người bán` = vinvoice.viettel.vn/utilities/invoice-search |
| (trống) | — | 9 | Không có MSTTCGP; 1 HĐ có `Mã tra cứu` (8 ký tự) |

¹ Theo danh bạ trên meinvoice.vn, chưa đối chiếu với danh sách chính thức của Tổng cục Thuế.

Nhận xét:
- Tên trường khác nhau theo NCC và theo người bán (VNPT dùng Extra1…9). Cần bảng ánh xạ theo NCC.
- XML chỉ đôi khi có link tra cứu. Phải biết sẵn địa chỉ tra cứu của từng NCC, không đi theo link lạ trong XML (đã ghi ở docs/API_VERIFICATION.md mục "Quy trình tích hợp có trách nhiệm").

## 2. Khảo sát từng NCC (đọc JavaScript công khai, 28/11/2026)

### Viettel — vinvoice.viettel.vn
- Trang `/utilities/invoice-search`, form `supplierTaxCode` (MST người bán), `reservationCode` (mã số bí mật), `recaptcha` (Google reCAPTCHA v2, bắt buộc trên form).
- `POST /api/services/einvoicequery/sync/utility/downloadPDF?taxCode=<MST bán>`, body JSON như form, trả `application/octet-stream`. Lỗi thì frontend thử `…/einvoiceadminapplication/no-auth/invoice-v1/downloadPDF`. Còn có `utility/downloadFileZip` (có thể gồm XML).
- Thử đúng 1 request với HĐ mua vào của doanh nghiệp, **không gửi reCAPTCHA**: HTTP 200, 201 KB. Tức là hiện server **không kiểm tra** reCAPTCHA. Đây là sơ hở của NCC, có thể bị đóng bất cứ lúc nào. Không nên xây tính năng dựa vào nó; dùng có chủ đích thì có thể bị coi là vượt cơ chế chống tự động.

### M-Invoice — tracuuhoadon.minvoice.com.vn
- Ứng dụng React. API: `Search/SearchInvoiceCaptcha` (PDF, header token reCAPTCHA v3 action-based), `Search/DownloadXml`, `Search/GetSellerSignature`. Có tra cứu theo tài khoản người mua (`Search/SearchInvoiceByAccount`, đăng nhập MST + user + password).
- reCAPTCHA v3 không bắt người dùng giải, nhưng token chỉ sinh được trong trình duyệt thật đang mở trang đó. Phù hợp với WebView2, không phù hợp với HttpClient.
- Chưa gọi thử API thật.

### VNPT — <MST người bán>(-tt78).vnpt-invoice.com.vn
- Mỗi người bán một subdomain theo MST; nhập mã tra cứu và CAPTCHA ảnh.
- Với HĐ xăng dầu trên máy, cả `<MST>.vnpt-invoice.com.vn` và `<MST>-tt78…` đều không phân giải DNS. Người bán có thể dùng cổng riêng hoặc tên miền khác, nên không suy ra địa chỉ chắc chắn từ MST. Cần thêm mẫu.

### MISA meInvoice — meinvoice.vn/tra-cuu
- Tra theo mã tra cứu: nhập sai quá 5 lần thì phải nhập CAPTCHA; tải được PDF và XML.
- Chính MISA quảng cáo tính năng "tải PDF gốc của NCC" cho hóa đơn đầu vào. Họ dùng link tra cứu + mã tra cứu, NCC chưa hỗ trợ thì mở link để người dùng tự tải rồi upload. Họ chỉ ghi "hầu hết NCC phổ biến", không công bố danh sách. Cách này đúng với hướng khuyến nghị bên dưới.

### Khác
- SePay có API tải hóa đơn theo mã tracking, nhưng chỉ cho hóa đơn phát hành qua SePay, không dùng chung được.
- Chưa khảo sát: BKAV (eHoaDon), FPT, EFY/iHoadon, MobiFone, Thái Sơn, SoftDreams/EasyInvoice, CyberBill, Fast, WinInvoice. Nên chọn theo thống kê MSTTCGP trên dữ liệu khách hàng.

## 3. Phương án

| # | Phương án | Ưu | Nhược |
|---|---|---|---|
| A | Adapter HTTP gọi thẳng API tra cứu từng NCC | Nhanh, chạy hàng loạt | Vướng CAPTCHA (v2/v3/ảnh); API nội bộ dễ đổi; rủi ro điều khoản sử dụng |
| B | **WebView2 có người dùng hỗ trợ**: mở trang tra cứu NCC trong app, tự điền MST/mã, người dùng giải CAPTCHA nếu có, app bắt sự kiện tải file | Hợp lệ, chạy với mọi loại CAPTCHA, thêm NCC chỉ cần cấu hình URL + ô cần điền | Mỗi hóa đơn có thể cần 1 thao tác; cần WebView2 Runtime (có sẵn trên Win 10/11 mới) |
| C | Nhập từ email (IMAP/Outlook): người bán gửi PDF/XML/link qua email | Lấy đúng file gốc, không CAPTCHA | Cần quyền hộp thư; email không đồng nhất |
| D | Hợp tác chính thức với NCC (API đối tác) | Ổn định, hợp lệ | Thời gian đàm phán, mỗi NCC một hợp đồng |
| E | Thủ công: nút "Mở trang tra cứu" + "Gắn PDF" | Làm ngay, rủi ro thấp | Tốn công người dùng |

## 4. Khuyến nghị lộ trình

1. **Bước 1 (nhỏ, làm ngay):** đọc `MSTTCGP` + thông tin tra cứu từ XML/JSON, lưu vào hóa đơn; bảng NCC → (tên, trang tra cứu, trường mã). Thêm cột "NCC" và nút **Mở trang tra cứu** (chỉ host trong danh sách cho phép, copy sẵn mã). Thêm **Gắn PDF gốc** (kiểm PDF hợp lệ, SHA-256, đánh dấu nguồn "PDF NCC", khác bản in dựng lại).
2. **Bước 2:** cửa sổ WebView2 tra cứu: tự điền form theo cấu hình từng NCC, bắt `DownloadStarting`/response PDF, lưu vào `.../PDF/` cạnh XML. Làm trước cho M-Invoice, Viettel, VNPT, MISA, sau đó theo thống kê.
3. **Bước 3 (tùy chọn):** tải hàng loạt bằng WebView2: tự chuyển qua từng hóa đơn, chỉ dừng khi NCC hỏi CAPTCHA.
4. **Bước 4 (tùy chọn):** nhập từ hộp thư email.

Không làm: giải CAPTCHA tự động của NCC; gọi API bỏ qua reCAPTCHA; đi theo link bất kỳ trong XML.

## 5. Cần quyết định

- NCC ưu tiên: nên lấy thống kê `MSTTCGP` từ dữ liệu vài khách hàng thật (app có thể tự đếm).
- Có chấp nhận phụ thuộc WebView2 Runtime và thêm gói `Microsoft.Web.WebView2` không.
- Có làm nhập email không, và hộp thư nào (Gmail/Outlook/IMAP).

## Nguồn

- Dữ liệu: 42 JSON + 3 XML trong `%LOCALAPPDATA%\VnEinvoiceManager\Invoices` (chỉ đọc tên trường, không trích dữ liệu).
- JavaScript công khai: `vinvoice.viettel.vn/app/main.*.bundle.js`, chunk `4.*.chunk.js`; `tracuuhoadon.minvoice.com.vn/assets/index-*.js`.
- [MISA: Tra cứu và tải hóa đơn PDF gốc của nhà cung cấp](https://www.meinvoice.vn/tin-tuc/20644/tra-cuu-va-tai-hoa-don-pdf-goc-cua-nha-cung-cap/)
- [MISA: Người mua hàng tra cứu hóa đơn điện tử](https://helpact.misa.vn/?p=759)
- [meinvoice.vn: danh bạ NCC (MST 0106026495)](https://www.meinvoice.vn/tin-tuc/22115/nha-cung-cap-phan-mem-hoa-don-dien-tu/)
- [ACC Group: tra cứu hóa đơn VNPT](https://accgroup.vn/tra-cuu-hoa-don-dien-tu-vnpt/)
- [SePay eInvoice API: tải hóa đơn](https://developer.sepay.vn/vi/einvoice-api/v1/tai-hoa-don)
