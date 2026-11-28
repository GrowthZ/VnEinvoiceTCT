# Portal/API verification checklist

## Kiểm tra lỗi đăng nhập — 10/10/2026

- Gọi trực tiếp `GET https://hoadondientu.gdt.gov.vn/api/captcha` từ máy phát triển nhận HTTP 200, JSON có `key` và `content`. Chỉ kiểm tra bước lấy CAPTCHA; chưa chứng minh tài khoản đăng nhập thành công.
- Các route authenticate/profile/category trong `GdtCompanyLoginPortal` được đối chiếu với JavaScript công khai của trang chính thức. Đây là quan sát frontend, không phải cam kết API dành cho bên thứ ba.
- Thông báo HTTP 403 cũ dùng chung cho cả CAPTCHA, authenticate, profile và thông tin doanh nghiệp, khiến người dùng không biết bước nào bị từ chối. Đã sửa để hiển thị bước lỗi và không tự kết luận tài khoản/mật khẩu sai. Khi đã nhận token, thông báo nêu rõ bước đăng nhập trước đó đã thành công.
- Thêm 5 test offline cho bốn vị trí HTTP 403 và luồng lấy hồ sơ thành công, dùng tài khoản/token tổng hợp. Toàn bộ 72 test đạt.
- Sau khi người dùng xác nhận, đã gửi đúng một POST đăng nhập: CAPTCHA HTTP 200, OCR đọc 6 ký tự với confidence 0, authenticate HTTP 403 JSON. Không gọi đến bước đọc hồ sơ/doanh nghiệp, không thử lại. Chưa xác định nguyên nhân HTTP 403; không kết luận mật khẩu sai. Không lưu mật khẩu/token hoặc nội dung hồ sơ vào báo cáo.
- Gói `VnEinvoiceManager-Demo-OCR-win-x64-2026-10-10` có thông báo lỗi mới, gợi ý CAPTCHA và nút dùng lại phiên còn hiệu lực. Runtime được dùng chung trong vòng đời ứng dụng, giữ phiên theo doanh nghiệp sau khi đóng dialog. Lần đăng nhập mới vẫn dùng hợp đồng CAPTCHA hiện tại; không có endpoint đăng nhập mới không CAPTCHA được xác minh.

## Nguyên nhân HTTP 403 khi đăng nhập — đã xác định 10/10/2026

Body 403 của cổng: `{"status":403,"message":"Hệ thống phát hiện hành vi không hợp lệ. Yêu cầu đã bị chặn."}`. Cổng chặn mọi POST authenticate thiếu header `request-id` (UUID mới mỗi request, do axios interceptor của frontend gắn), trước cả bước kiểm tra CAPTCHA. `Action`/`End-Point` không bắt buộc. Thử bằng tài khoản giả + CAPTCHA sai: thiếu `request-id` → 403; có `request-id` → 401 "Mã captcha không đúng.".

Đã sửa: `HttpService.SendAsync` gắn `request-id` cho mọi request. Kiểm chứng trực tiếp qua `GdtCompanyLoginPortal` với tài khoản giả: cổng trả lỗi CAPTCHA thay vì 403. Mục "Điều tra bổ sung" bên dưới là kết luận cũ trước khi tìm ra nguyên nhân.

Sau khi đăng nhập được, `/api/category/dsdkts/{mst}` (cần token) không trả `tennnt` với tài khoản thật, trong khi `/api/category/public/dsdkts/{mst}/manager` trả đủ `tennnt` và địa chỉ cho cùng MST. Đã chuyển sang endpoint public/manager (frontend dùng ở `invoiceManagerCheckUser`). Địa chỉ dùng trường dự phòng như frontend: `dctstxa`→`dctsxaten`, `dctsthuyen`→`dctshuyenten`, `dctstinh`→`dctstinhten` (dữ liệu thật thường để trống mã xã, chỉ có tên xã).

## Tra cứu danh sách hóa đơn — đối chiếu frontend 10/10/2026

Theo chunk `1121-*.js` và `_app-*.js` (`lookupSearchPurchase`/`lookupSearchSold`, `generateSearchString`):

- `GET /api/{query|sco-query}/invoices/{purchase|sold}?sort=tdlap:desc&size=N&search=...&state=<cursor>`; trả `datas`, `total`, `state`. `sco-query` là hóa đơn máy tính tiền.
- `search` dạng `tdlap=ge=dd/MM/yyyyT00:00:00;tdlap=le=dd/MM/yyyyT23:59:59`. Form giới hạn khoảng ngày khoảng 30 ngày, nên `GdtInvoicePortalAdapter` chia theo tháng dương lịch.
- Form mua vào bắt chọn `ttxly` (chỉ cho 5/6/8, mặc định 5), nhưng API chấp nhận bỏ lọc và trả đủ cả ba (xem mục đo 13/10/2026), nên adapter không gửi `ttxly`. Bán ra mặc định "Tất cả", không gửi `ttxly`.
- Cột: `nbmst/nbten`, `nmmst/nmten|nmtnmua`, `tgtcthue`, `tgtthue`, `tgtttbso`, `tthai` (1 mới, 2 thay thế, 3 điều chỉnh, 4 bị thay thế, 5 bị điều chỉnh, 6 bị hủy).
- Kết thúc phân trang khi `state` rỗng hoặc đã đủ `total`. `tdlap` được hiểu là UTC và quy về ngày UTC+7.

- Xuất XML (`handleExportXML` → `exportXml`): `GET /api/{query|sco-query}/invoices/export-xml?nbmst&khmshdon&khhdon&shdon`, phản hồi là blob được lưu thành `invoice.zip`. Frontend chặn với "Không tồn tại hồ sơ gốc" khi dòng không có `hsgoc`. Adapter đọc `invoice.xml` trong zip (giới hạn 20 MB) và hiện trường `message` của cổng khi lỗi.

- Bản PDF trên cổng không phải file tải về: nút "In hóa đơn" gọi `GET /api/{query|sco-query}/invoices/detail?nbmst&lhdon&khhdon&shdon&khmshdon`, dựng component ViewInvoice (chunk 9822, CSS `styles__ViewInvoiceWrap`, ảnh `/static/images/viewinvoice-bg.jpg`, `sign-check.jpg`) rồi gọi `window.print()`. Quét 134 file JS của cổng không có endpoint trả PDF hóa đơn. URL người dùng quan sát khi xem hóa đơn (10/10/2026): `/api/query/invoices/detail?nbmst=4601602905&khhdon=C26TTP&shdon=401&khmshdon=1` — không có `lhdon`, trùng với URL adapter tạo (test `GetDetailAsync_SendsPrintParameters_LikePortalViewInvoice`). Phản hồi là JSON, được lưu cạnh PDF (`.json`). `PortalInvoicePrinter` dựng lại mẫu này (mẫu GTGT/bán hàng kèm QR `qrcode` mức L; đã đối chiếu với ảnh "Xem hóa đơn" C26TTP/401 do người dùng cung cấp; chưa có phần riêng của loại kiêm tờ khai hoàn thuế) và in PDF bằng Edge headless.

Chưa chạy tra cứu/xuất XML thật với phiên đăng nhập (cần CAPTCHA do người dùng nhập); nội dung thật của `invoice.zip` chưa được xác nhận. Test offline: `GdtInvoicePortalAdapterTests`.

## Đăng nhập được nhưng không tải được danh sách — đo trực tiếp 13/10/2026

Người dùng nhập CAPTCHA, công cụ chẩn đoán đăng nhập bằng mật khẩu đã lưu và chỉ gọi API tra cứu danh sách. Không lưu token/mật khẩu.

- Buổi sáng `/api/query` trả trong dưới 1,5 giây. `/api/sco-query` (HĐ máy tính tiền) thì nhiều lần liền không phản hồi trong 30 giây. Khi chờ 90 giây, gateway của cổng tự trả 504 sau 60 giây, có lần trả 500. Những lần trả được đều dưới 4,5 giây, và gọi lại thường có kết quả ngay.
- Hiện tượng treo giống nhau với HTTP/1.1 dùng lại kết nối, HTTP/1.1 mở kết nối mới mỗi request và HTTP/2, nên lỗi nằm ở phía server, không phải do cách ứng dụng kết nối. Khi chưa đăng nhập, cả hai endpoint trả 403 trong dưới 0,2 giây.
- Buổi chiều `/api/query` cũng chậm: các lần thành công mất 12–25 giây, nhiều request vượt quá 30 giây. Trình duyệt không tự đặt timeout mà chờ tới giới hạn 60 giây của gateway, nên trên web vẫn tải được, chỉ chậm hơn.
- Nguyên nhân ứng dụng cũ thất bại:
  - Mỗi request bị cắt ở 30 giây và chỉ thử tối đa 4 lần mỗi tháng; một tháng lỗi là hủy cả lượt.
  - Circuit breaker dùng chung mở sau 5 lần lỗi liên tiếp, chặn luôn cả `/api/query`.
  - Lỗi timeout bị báo là "Đã hủy".
  - Mua vào gọi 3 lần cho mỗi tháng (ttxly 5/6/8) ở cả hai nguồn.
- Mua vào không gửi `ttxly`: API chấp nhận. Tháng 01/2026 trả 120 hóa đơn, đúng bằng 92 (ttxly 5) + 28 (ttxly 6) + 0 (ttxly 8). Mới đối chiếu một tháng; lần đối chiếu cả năm bị dừng giữa chừng vì cổng quá tải.
- Khoảng ngày dài hơn 1 tháng: HTTP 400 "Khoảng thời gian tìm kiếm không được lớn hơn 1 tháng". Vẫn phải chia theo tháng.

Đã sửa:
- `/api/query` chờ tối đa 65 giây mỗi lần thử, giống trình duyệt.
- `/api/sco-query` dùng client riêng: timeout 20 giây, retry nhanh 2 lần, circuit riêng.
- Tháng nào vẫn lỗi sau khi retry thì bị bỏ qua và báo "CHƯA ĐỦ" kèm tháng và nguồn; các tháng đã tải vẫn được giữ.
- Ô "Loại HĐ" giới hạn luôn nguồn được tra trên cổng, nên chọn "HĐ điện tử" sẽ không gọi `sco-query`.
- Lỗi timeout và lỗi circuit breaker giờ có thông báo riêng.
- Bản sửa trung gian (`sco-query` 10 giây, `query` 30 giây) tải được cả năm 2026 cả hai chiều với tài khoản thật lúc cổng chậm: bán ra 410, mua vào 605 hóa đơn, phần máy tính tiền được báo thiếu theo từng tháng. Lượt tiếp theo, chỉ tra HĐ điện tử, vẫn thất bại vì tháng 10 timeout 4 lần liền ở mốc 30 giây. Do đó bản cuối tăng timeout lên 65 giây và cho phép bỏ qua tháng ở cả hai nguồn. Bản cuối mới kiểm bằng test offline, chưa đo trên cổng thật.

## Vì sao trang web nhanh mà ứng dụng chậm — đo trực tiếp 13/10/2026 (chiều)

Trang `/tra-cuu/tra-cuu-hoa-don`, mỗi lần bấm Tìm kiếm:
- chỉ gửi 1 request: 1 tháng, 1 chiều, tab đang mở (mặc định "Hóa đơn điện tử"), 15 dòng/trang;
- `sco-query` chỉ được gọi khi người dùng bấm sang tab máy tính tiền;
- axios interceptor gắn `request-id`, `Action` (`encodeURIComponent("Tìm kiếm (hóa đơn bán ra)")`…, trang sau thì rỗng), `End-Point` (`/tra-cuu/tra-cuu-hoa-don`) và `Accept-Language: vi`;
- `search` được ghép thẳng vào URL, không mã hóa.

Đo tuần tự 9 tháng bán ra (`query`), mỗi tháng gọi cả ba kiểu, xoay vòng thứ tự để loại ảnh hưởng của bộ đệm:

| Kiểu request | Trung vị | Trung bình | Lỗi |
|---|---|---|---|
| Ứng dụng cũ: size 50, `search` mã hóa, không `Action`/`End-Point` | 20,4 giây | 16,5 giây | 2 lần HTTP 500 sau khoảng 27 giây |
| Như trình duyệt, size 50 | 2,0 giây | 4,9 giây | 1 lần HTTP 500 |
| Như trình duyệt, size 15 | 0,8 giây | 3,9 giây | 0 |

Trường `time` mà cổng trả về gần bằng tổng thời gian, tức là chính cổng xử lý request kiểu cũ chậm hơn. Chưa tách được yếu tố nào quyết định (header hay cách mã hóa), nên ứng dụng làm theo trình duyệt ở cả hai điểm.

Các ghi nhận khác:
- `size` > 50: HTTP 500 "findInvoicePurchase.size: phải nhỏ hơn hoặc bằng 50".
- Gửi song song 4 request: 3/8 request bị HTTP 429 ngay lập tức. Vì vậy ứng dụng giữ cách gửi lần lượt.
- `sco-query` gửi như trình duyệt: 2,0 và 2,6 giây (mới thử 2 request).

Đã sửa:
- `GdtInvoicePortalAdapter` gửi `Action`, `End-Point`, `Referer`, `Accept-Language: vi` và `search` không mã hóa cho tra cứu, chi tiết và xuất XML.
- User-Agent đổi sang chuỗi Chrome đầy đủ.

## Song song và hiện dần — đo trực tiếp 13/10/2026 (chiều muộn)

Đo đúng luồng của ứng dụng: cả năm 2026, hai chiều chạy cùng lúc, mọi nguồn. Kết quả 1.130 hóa đơn (mua vào 718, bán ra 412), không tháng nào bị bỏ qua.

| PortalConcurrency | Tổng thời gian | Số request | HTTP 429 | Hóa đơn đầu tiên hiện sau |
|---|---|---|---|---|
| 2 | 209 giây | 62 | 0 | 0,3 giây |
| 1 (tuần tự) | 206 giây | 55 | 0 | 2,2 giây |

- Lúc đo, cổng đang quá tải: mỗi request mất 10–40 giây, có lỗi 500 "Row retrieval response timeout of 10000, missing responses from nodes". Khi chính server là điểm nghẽn, gửi song song không rút ngắn tổng thời gian.
- Lúc cổng rảnh (lần đo trước), 4 request song song xong trong 3,5 giây so với 10 giây nếu chạy lần lượt.
- Song song 2 không gây 429, nên giữ mặc định 2.
- Lợi ích rõ nhất là hiện dần, tháng mới nhất trước: hóa đơn đầu tiên lên bảng sau 0,3 giây.
- `sco-query` mua vào có dữ liệu ở tháng 01 và 03/2026, nên không được bỏ qua nguồn máy tính tiền theo mặc định.

## "Tổng kết quả thay đổi giữa các trang" — đo trực tiếp 17/10/2026

Tài khoản 4601637506 (nhiều HĐ máy tính tiền bán ra). Trong ngày, app báo lỗi này 7 lần liền khi tìm cả năm, trong khi trang web vẫn hiện danh sách vì frontend chỉ lấy `total` của trang mới nhất, không kiểm tra.

- `/api/query` (HĐ điện tử): `total` giống nhau ở mọi trang và mọi lượt; đi hết cursor ra đúng `total`.
- `/api/sco-query` (HĐ máy tính tiền): cổng có hai nguồn dữ liệu, mỗi request rơi ngẫu nhiên vào một nguồn (khoảng 57% vào nguồn thiếu). `total` theo nguồn đã trả, nên nhảy giữa hai giá trị, ví dụ 01/2026 là 424/316, 10/2026 là 458/368.
  - Nguồn thiếu thiếu khoảng 25% số dòng ở mọi tháng, kể cả 12/2025.
  - Nguồn thiếu luôn là tập con của nguồn đủ (đối chiếu id ở 4 tháng mua vào). Các dòng chỉ có ở nguồn đủ là hóa đơn bình thường (`tthai` 1, `ttxly` 8).
  - Không phân biệt được nguồn qua header, cấu trúc JSON hay nội dung dòng.
- Đi cursor bình thường trên `sco-query` ra tập khác nhau mỗi lượt, ví dụ 09/2026 lần đầu 548, lần sau 577, vì cursor của nguồn này dùng tiếp ở nguồn kia. Cách 15 dòng/trang của web cũng vậy: 10/2026 được 426 trên 458.
- Đi cursor chỉ nhận trang có `total` cao nhất (trang thấp hơn thì gọi lại đúng cursor đó, thấy `total` cao hơn thì đi lại từ đầu): 10/2026 hai lượt đều đúng 458, cùng một tập.

Đã sửa:
- `InvoicePagination.CollectAsync` chỉ nhận trang có `total` cao nhất như trên, thay vì hủy cả lượt khi `total` đổi. Cũng nhờ vậy, hóa đơn mới phát sinh giữa chừng làm `total` tăng thì app đi lại tháng đó.
- `sco-query` lấy ít nhất 10 phản hồi mỗi phần. Phần nhỏ (1 trang) chỉ biết có nguồn đủ khi một phản hồi trả `total` cao hơn; xác suất sót còn khoảng 0,57^10 ≈ 0,4% mỗi phần bị lệch.
- Vẫn 429 sau khi đã retry thì bỏ tháng đó và báo "CHƯA ĐỦ", không hủy cả lượt.

Kiểm chứng bằng `SearchAsync` mới, cả năm 2026:
- Lượt 1: mua vào 917 (HĐ điện tử 877 + HĐ máy tính tiền 40), bán ra 7.558 (1.842 + 5.716), đúng tổng các `total` cao nhất. Lượt này gửi 462 request (bản cũ khoảng 80); bán ra mất 265 giây.
- Lượt 2 ngay sau: bán ra 7.584, tức thêm đúng số hóa đơn mới phát sinh trong lúc đo. Mua vào hỏng vì 429 sau nhiều lượt đo liên tiếp; lỗi 429 này dẫn tới thay đổi thứ ba ở trên.

Tốc độ, cùng ngày:
- Hóa đơn hiện theo từng trang ngay khi về, không chờ xong cả tháng.
- Mẫu kiểm tra HĐ máy tính tiền chỉ gửi sau khi mọi phần đã tải xong lượt đầu, và dừng ngay khi đã thấy hai `total` khác nhau.
- Đo theo luồng app, hai chiều chạy cùng lúc:

| Kỳ tìm | Hóa đơn đầu tiên | Đủ danh sách | Xong kiểm tra | Request | 429 |
|---|---|---|---|---|---|
| 10/2026 (730 HĐ) | 0,4 giây | 10,2 giây | 11,6 giây | 33 | 1 |
| Cả năm 2026 (8.501 HĐ) | 0,3 giây | 280 giây | 280 giây | 411 | 33 |

- Giới hạn là tần suất cổng cho phép: khoảng 3 request/giây, nhanh hơn thì bị 429. Nhịp 300 ms của Limiter đã sát ngưỡng này.
- So với trang web: xem đủ 730 hóa đơn tháng 10/2026 trên web cần khoảng 51 lần chuyển trang (15 dòng/trang, 4 tab), và vẫn có thể thiếu HĐ máy tính tiền.

Khi `total` của `sco-query` không còn nhảy giữa các lần gọi, đặt `CashRegisterSamples` về 1.

## HĐ máy tính tiền bắt CAPTCHA, tối đa 10 ngày — đọc frontend 12/11/2026

Người dùng báo: cổng chỉ cho tra HĐ máy tính tiền tối đa 10 ngày mỗi lần, và mỗi lần tải phải nhập một mã CAPTCHA. Đã đọc JavaScript công khai hiện hành (`_app-755f01fff0623a8a.js`, `1121-c1db58774eef5d85.js`, `1408-63a82fc1d6229166.js`):

- Tab máy tính tiền (`activeTab == 2`) gọi `withCaptcha` trước mỗi lần Tìm kiếm, mỗi lần chuyển trang (`handleLoad`) và mỗi lần xuất Excel. Hộp thoại (module 74762) lấy `GET /api/captcha` (`captchaGet`, không gắn token) rồi trả `{ckey: key, cvalue}`.
- `lookupSearchPurchase`/`lookupSearchSold` gọi `sendGet(url, captcha, jwt, headers)`. Axios gửi `ckey`/`cvalue` hai lần: trên query string (tham số `params`) và trong header (vì `headers` được ghép từ `{Action}` và chính đối tượng captcha).
- HĐ điện tử (`query`), xem chi tiết và xuất XML không cần CAPTCHA.
- Form vẫn đặt khoảng ngày 30 ngày (`days:30`), nên giới hạn 10 ngày nằm ở phía server. App lấy 10 ngày tính cả hai đầu (`CashRegisterWindowDays`).

Chưa kiểm chứng trên cổng thật:
- Body khi nhập sai CAPTCHA. App nhận diện mọi lỗi 4xx có `message`/`details` nhắc tới captcha/mã xác thực. Lần đăng nhập trước, cổng trả 401 "Mã captcha không đúng.". Lỗi 401 loại này không làm mất phiên.
- Thông báo lỗi khi tra quá 10 ngày.
- Nguồn dữ liệu `sco-query` còn lệch như đo 17/10/2026 hay không. Bỏ lấy nhiều mẫu vì mỗi mẫu tốn một CAPTCHA. Phân trang vẫn chỉ nhận trang có `total` cao nhất.

## PDF gốc từ nhà cung cấp hóa đơn (NCC) — đọc frontend và chạy thử 28/11/2026

Nghiên cứu đầy đủ: `plans/reports/research-261128-0105-provider-original-invoice-retrieval.md`.

- **Nhận diện:** XML có `TTChung/MSTTCGP`, JSON chi tiết của cổng có `msttcgp`; mã tra cứu nằm trong `TTKhac/TTin` (XML) hoặc `ttkhac/cttkhac/...` (`ttruong`/`dlieu`, JSON). Dữ liệu thật trên máy phát triển: M-Invoice 24, VNPT 8, Viettel 1, không ghi NCC 9.
- **Viettel** `vinvoice.viettel.vn/utilities/invoice-search`: form Angular có `supplierTaxCode`, `reservationCode` (mã số bí mật) và một ô xác thực bắt buộc (28/11 là thanh trượt ghép hình). PDF trả từ `POST /api/services/einvoicequery/sync/utility/downloadPDF?taxCode=`. Một request thử không kèm xác thực vẫn nhận PDF, nghĩa là server chưa kiểm tra. App **không** dựa vào kẽ hở này: người dùng tự hoàn thành ô xác thực.
- **M-Invoice** `tracuuhoadon.minvoice.com.vn/?mst=&sbm=`: form React `taxCode`/`checkCode`, reCAPTCHA v3 chạy ngầm, PDF từ `api/Search/SearchInvoiceCaptcha`. Chạy thử qua WebView2 với hóa đơn thật: tự điền, tự tra cứu và lưu được PDF bản thể hiện gốc (3/3 hóa đơn, khoảng 315 KB mỗi file).
- **VNPT** `tracuuhoadon.vnpt-invoice.com.vn` (cổng chung) hoặc `<MST bán>-tt78.vnpt-invoice.com.vn`: form `strFkey` (= `Fkey` trong hóa đơn) + CAPTCHA ảnh `captch`. Đã kiểm tra bước tự điền bằng ảnh chụp; chưa chạy hết vòng vì cần người nhập CAPTCHA. Có người bán VNPT không có subdomain theo MST, nên dùng cổng chung.
- **MISA** `www.meinvoice.vn/tra-cuu/`: `#txtCode` + `#btnSearchInvoice`; CAPTCHA chỉ hiện sau 5 lần nhập sai. Chưa có hóa đơn MISA thật để chạy thử.
- **Bắt PDF:** WebView2 `WebResourceResponseReceived` (phản hồi `pdf`/`octet-stream` từ host của NCC) và `DownloadStarting` (kể cả `blob:`). Chỉ lưu khi nội dung bắt đầu bằng `%PDF-`, PDFsharp mở được, và (nếu NCC có khai báo) URL đúng API trả PDF. Điều hướng cấp trang chỉ trong host của NCC. App không tự giải CAPTCHA của NCC.

Code: `src/VnEinvoice.Application/OriginalInvoices.cs`, `src/VnEinvoice.Infrastructure/OriginalPdfs.cs`, `src/VnEinvoice.Desktop/ProviderLookupWindow.xaml(.cs)`, `MainViewModel.OriginalPdf.cs`. Test: `LookupProvidersTests`, `OriginalPdfTests`.

## Tờ khai thuế: Tra cứu hồ sơ đã nộp trên dịch vụ công — đo trực tiếp 28/11/2026

Người dùng đồng ý cho đăng nhập thật bằng tài khoản Thuế điện tử của một doanh nghiệp. Chỉ đọc: không nộp, không sửa hồ sơ. Không lưu mật khẩu, cookie hoặc dữ liệu hồ sơ vào repository. Fixture test là dữ liệu tổng hợp, chỉ giữ cấu trúc trang.

Đến 0.6.x app SSO sang thuedientu.gdt.gov.vn ("Tra cứu tờ khai", module 360103). Từ 0.7.0 app dùng mục **Tra cứu hồ sơ → Tra cứu hồ sơ đã nộp trên DVC** (`/tthc/tchs`) ngay trên dichvucong; không còn gửi request nào sang thuedientu.

**Đăng nhập** (`https://dichvucong.gdt.gov.vn/tthc/`, Spring + Thymeleaf + htmx):
- `GET /tthc/login` trả cookie `JSESSIONID` và `<meta name="csrf-token">`. `GET /tthc/login/getCaptcha?<ms>` trả ảnh PNG 150×38, chữ thường và số.
- `POST /tthc/loginLDAP`, form `tenDN`, `matKhau` = Base64 của UTF-8 (`btoa(unescape(encodeURIComponent()))`), `doiTuong=DN`, `captcha`, header `X-XSRF-TOKEN`. Kết quả là JSON `status`: `200` hoặc `201` (có khảo sát) là thành công; `999` kèm `desc` là lỗi, ví dụ "Mã captcha không đúng, vui lòng thử lại.".
- Sau khi đăng nhập, Spring đổi mã CSRF; trang `/tthc/home` có `MST tổ chức: <MST>` và `<span class="ten_dn">`. App đối chiếu MST này với doanh nghiệp đang chọn.
- `POST /tthc/logout` (JSON, header CSRF) đăng xuất. Chưa đăng nhập hoặc hết phiên: request htmx nhận `403` kèm `HX-Refresh: true`.

**Tra cứu** (form `#form-search-advanced`, kết quả htmx thay `#table-container`):
- `GET /tthc/ho-so/search?maNghiepVu=&maTTHC=&maToKhai=&maHoSo=&tuNgay=dd/MM/yyyy&denNgay=dd/MM/yyyy&scope_tdt1=SELF&mstUyQuyen_tdt1=&captcha=<mã>`, header `HX-Request`. Ngày là **ngày nộp**. Frontend chặn khoảng > `RANGE_SEARCH_DAYS = 30` ngày (đến − từ), nên một tháng là một lượt.
- **Mỗi lượt tìm kiếm cần mã xác nhận riêng**: ảnh `GET /tthc/getCaptcha?<ms>` (khác ảnh đăng nhập). Sai hoặc thiếu mã: `400 text/plain` "Mã captcha không chính xác, vui lòng thử lại!". Sau mỗi lượt (đúng hay sai) frontend lấy ảnh mới và xóa ô nhập.
- Phân trang: `onChangePage(n, 10)` gửi lại form kèm `page=n&size=10`; lúc đó ô mã xác nhận đã bị xóa nên `captcha=` rỗng, và cổng vẫn trả kết quả. Quan sát thêm: có `page` thì cổng không kiểm tra mã. **App không dùng điều này để bỏ qua CAPTCHA**: chỉ gọi trang sau (hoặc mở lại một trang) của đúng khoảng ngày vừa tra kèm mã người dùng nhập.
- Kết quả: "Trang `<input id="gotoPageInput" value="n">` /`<span id="totalPage">y</span>` - Tổng số bản ghi: `<span>z</span>`", 10 dòng một trang. Cột: STT, Thao tác, Mã hồ sơ (ví dụ `G12.18-261012-00097884`), Tên TTHC, Tờ khai ("04/GTGT - TỜ KHAI…"), Kỳ tính thuế ("Q3/2026", hoặc một ngày với hồ sơ không phải tờ khai), Loại tờ khai, Lần nộp bổ sung, Lần nộp, Cơ quan thuế tiếp nhận, Ngày nộp (`dd/MM/yyyy HH:mm`), Trạng thái (badge, ví dụ "Đã chấp nhận"). Cột "Hồ sơ đính kèm" nằm trong comment HTML. Không có kết quả: "Không có dữ liệu", `totalPage` 0.
- Bảng gồm mọi thủ tục đã nộp trên dịch vụ công, không chỉ tờ khai (ví dụ văn bản đề nghị gia hạn nộp thuế GDNGHNT26).

**Chi tiết và tải tệp**:
- `GET /tthc/tchs/files/detail/<mã hồ sơ>?loai=` (trang đầy đủ, có `meta csrf-token` và `var token`). Nút "Tải xuống" hồ sơ: `<a onclick="downloadHoSo(this)" data-mahoso data-is-thue-dien-tu="false">`. Modal `#modalThongBao`: mỗi thông báo có tiêu đề ("V/v: Tiếp nhận hồ sơ thuế điện tử TT19"), thời điểm `HH:mm dd/MM/yyyy` và `data-id` (chuỗi số).
- Trước khi tải, frontend gọi `GET /tthc/tchs/validateIdTkhai?idTKhai=<mã hồ sơ>`: `200` hợp lệ, `400` thì báo "ID không hợp lệ hoặc phiên làm việc đã hết hạn". **Cổng chỉ trả `200` cho hồ sơ thuộc trang kết quả đang hiển thị**: sau khi tra tháng khác thì hồ sơ cũ bị `400`. App nhớ trang của từng hồ sơ trong lượt tra cứu và mở lại đúng trang đó trước khi kiểm tra.
- Hồ sơ: `POST /tthc/tchs/downloadhoso`, JSON `{"maHoSo": …}`, header `X-XSRF-TOKEN` = token trang chi tiết. Trả JSON `{fileName: "files_<mã>.zip", fileType: "application/zip", content: <base64>}`. Zip chứa `files_<mã>_0.xml`: XML `HSoThueDTu` (namespace `http://kekhaithue.gdt.gov.vn/TKhaiThue`), MST ở `NNT/mst`. Hồ sơ có `data-is-thue-dien-tu="true"` dùng `downloadhoso-tdt?loaiTraCuu=`; app chưa hỗ trợ và báo rõ.
- Thông báo: `POST /tthc/tchs/downloadthongbao`, JSON `{"idTbao": …, "loaiTBao": ""}`. Trả `{fileName: "Thong bao_<id>.xml", fileType: "xml", content: <base64>}`: XML `TBaoThueDTu`, MST ở `NNhanTBaoThue/maNNhan`.
- Tài liệu đính kèm: `POST /tthc/tchs/data-tai-lieu-dkem {"maHso": …}` trả `{"status":"00","data":null}` với các hồ sơ đã thử; app chưa dùng.

Giới hạn đã biết:
- Mới kiểm với một doanh nghiệp, một tài khoản `-QL`, một tháng có 2 hồ sơ (chưa gặp kết quả nhiều trang trên cổng thật; phân trang kiểm bằng fixture theo đúng mã nguồn trang). Chưa kiểm: tài khoản có nhiều MST, đại lý thuế ("Khai thay theo hợp đồng DLT"), hồ sơ loại Thuế điện tử, hồ sơ bị từ chối.
- CAPTCHA ảnh không dùng OCR (Tesseract đang cấu hình cho chữ in hoa của HĐĐT). Người dùng tự nhập cả mã đăng nhập và mã tra cứu.
- Trạng thái lưu đúng chữ của cổng tại thời điểm tra cứu (`CheckedAtUtc`). Lỗi tra cứu không ghi đè và không bị hiểu là "chưa nộp".

Code: `src/VnEinvoice.Infrastructure/{GdtEtaxPortal,DvcHtml,TaxReturnFiles}.cs`. Test offline: `GdtEtaxPortalTests`, `DvcHtmlTests`, `TaxReturnTextTests`.

## Kiểm chứng trực tiếp link xem hóa đơn — 10/10/2026

Người dùng tự nhập CAPTCHA; đăng nhập một lần bằng tài khoản doanh nghiệp, gọi đúng `/api/query/invoices/detail?nbmst=4601602905&khhdon=C26TTP&shdon=401&khmshdon=1`: HTTP 200, `Content-Type: application/json`, 4.328 byte, 148 trường. Không có file/đường dẫn PDF trong phản hồi; PDF là bản in của component ViewInvoice. Các trường bộ in dùng đều có mặt (`qrcode` 120 ký tự, `tdlap` UTC, `pban` 2.1.0, không có `lhdon`, `nbcks` là JSON có `Subject` chứa `CN=` và `SigningTime`). PDF dựng từ phản hồi thật khớp ảnh "Xem hóa đơn" trên cổng. Không lưu token/mật khẩu.

## Các endpoint trong tài liệu AI Agent

| Endpoint giả định | Tình trạng |
| --- | --- |
| `GET /api/captcha` | Đã nhận HTTP 200 và đối chiếu frontend; chưa có cam kết API tích hợp bên thứ ba |
| `POST /api/auth/login` | Chưa xác minh body/schema, JWT, TTL, cookies |
| `GET /api/invoice/search` | Chưa xác minh query/pagination/filter, quyền truy cập |
| `GET /api/invoice/export-xml?id=...` | Chưa xác minh route/file encoding/quyền truy cập |

Không hardcode các route này trong Core, không truyền dữ liệu thật tới server thử nghiệm chưa được phép. `IInvoicePortalAdapter` chỉ là interface.

## Điều tra bổ sung HTTP 403 — 10/10/2026

Đã đọc lại trang chủ và JavaScript công khai từ cổng, đều HTTP 200. Trang vẫn dùng `_app-b5260239d5b2ea83.js`; nội dung khớp bản lưu tại `artifacts/portal-verification`. Không gửi thêm POST authenticate và không đọc lại file tài khoản trong lần điều tra này.

Các kết luận có bằng chứng:

- Lần đăng nhập thật trước dừng tại authenticate (403), chưa nhận token, chưa gọi profile. Không có bằng chứng đây là lỗi quyền đọc hóa đơn.
- Mã OCR lần đó có confidence 0. Đây là nghi vấn cần loại trừ bằng nhập tay mã mới trong đúng phiên; không phải bằng chứng CAPTCHA chắc chắn sai.
- `GdtCompanyLoginPortal.SendAsync` trước đây bỏ nội dung lỗi. Frontend chính thức đọc `response.data.message` và `details`, trong khi công cụ chẩn đoán cũ chỉ tìm vài từ trong chuỗi JSON thô và trường `code` dạng số. JSON có escape Unicode cũng làm tìm từ trong chuỗi thô thiếu tin cậy. Không thể khôi phục lý do cụ thể của lần cũ vì không lưu body.
- Frontend gửi `request-id`, `Action`, `End-Point`; ứng dụng hiện chưa gửi các header này. Đây chỉ là khác biệt đã quan sát, chưa chứng minh header nào bắt buộc hoặc gây 403. Không thay header để suy đoán cách vượt lớp bảo vệ.
- Phiên trình duyệt đang mở không chứng minh một lần đăng nhập mới bằng mật khẩu hiện tại sẽ thành công. Ứng dụng không tự chia sẻ cookie/token với trình duyệt.

Đã sửa source và build Release: phân loại các trường lỗi JSON thành gợi ý CAPTCHA, thông tin đăng nhập, tài khoản khóa, phản hồi HTML hoặc chưa rõ nguyên nhân. Chỉ hiển thị gợi ý cố định, không đưa payload/mật khẩu/token vào thông báo hoặc log. Không thử lại POST. OCR dưới 0.5 không tự điền ô mã; điểm confidence không phải xác suất nhận đúng. 24 test liên quan đăng nhập/OCR đạt, không lỗi hoặc bỏ qua. ZIP demo cũ chưa được đóng gói lại với bản sửa này.

### Hướng xử lý khi muốn tránh đăng nhập lặp lại

1. Với luồng hiện tại: dùng bản build mới, lấy CAPTCHA trong ứng dụng và nhập tay đúng ảnh. Nếu người dùng chủ động thử đăng nhập, đọc gợi ý phân loại; không lặp lại liên tục khi 403.
2. Nếu ứng dụng đã đăng nhập thành công: lưu thông tin và dùng lại phiên còn hiệu lực theo doanh nghiệp. Nút dùng lại phiên không nhập phiên Chrome và không giúp khi ứng dụng chưa từng nhận token.
3. Hướng cần triển khai: WebView2 mở trang HĐĐT chính thức để người dùng tự đăng nhập/xác thực, giữ phiên riêng của ứng dụng, rồi kiểm chứng cách dùng phiên đó để đọc hồ sơ và hóa đơn. Nếu chuyển token hợp lệ vào runtime, phải xác minh MST qua server trước khi gắn vào doanh nghiệp, chỉ giữ trong RAM và xóa khi đăng xuất. Chưa có WebView2/session bridge trong bản hiện tại, chưa chứng minh cổng hỗ trợ luồng này.
4. Để demo/nghiệp vụ offline ngay: tải XML bằng phiên website hợp lệ, nhập qua **Nhập XML Offline**; không cần đăng nhập cổng trong ứng dụng.

Không có cơ chế đăng nhập mới không CAPTCHA được xác minh. Không giả token, không coi 403 là thành công và không vô hiệu hóa bước xác thực. Muốn xác định chính xác lỗi còn lại cần phản hồi lỗi từ lần thử do người dùng chủ động thực hiện; không chia sẻ password, Authorization, Cookie hoặc HAR chưa che dữ liệu.

Nguồn frontend công khai: https://hoadondientu.gdt.gov.vn/_next/static/chunks/pages/_app-b5260239d5b2ea83.js

## Quy trình tích hợp có trách nhiệm

1. Tìm API/tài liệu chính thức hoặc phương thức tích hợp được nhà cung cấp/cơ quan Thuế cho phép. Đối với cổng chỉ hỗ trợ thao tác người dùng, ưu tiên quy trình có người dùng xác thực và CAPTCHA.
2. Chỉ thử với MST/tài khoản mà tổ chức có quyền quản lý, có chấp thuận và đáp ứng chính sách sử dụng.
3. Lưu tài liệu request/response đã che thông tin nhạy cảm, đối chiếu schema, pagination, timezone, trạng thái hóa đơn.
4. Thử giới hạn tốc độ/rate limiting theo hướng dẫn bên cung cấp; backoff lỗi 429, 503 theo `Retry-After` ở giai đoạn adapter.
5. Chứng minh cookie/session/token được tách theo MST *và theo portal* (E-Invoice khác ETax) trước khi deploy.
6. Quy trình không cho bên thứ ba nhận password/cookie/token/captcha của doanh nghiệp mà thiếu cơ chế bảo vệ và chấp thuận phù hợp.
7. Với PDF NCC, whitelist provider, chống SSRF/redirect và tải từ nguồn chính thức; không tự duyệt URL không tin cậy lấy từ XML.

## Lưu ý nghiệp vụ/tuân thủ

- Nghị định 123/2020/NĐ-CP, Nghị định 70/2025/NĐ-CP, Thông tư 32/2025/TT-BTC là căn cứ được đưa vào thiết kế xử lý hóa đơn; kiểm tra văn bản sửa đổi sau ngày phát hành.
- Nghị quyết 204/2025/QH15 và Nghị định 174/2025/NĐ-CP liên quan giảm VAT 2% từ 01/07/2025 đến 31/12/2026.
- Thông tin cảnh báo MST/địa chỉ không đồng nghĩa kết luận hóa đơn bất hợp pháp; cần bằng chứng, thời điểm dữ liệu và đánh giá của kế toán.

Tham khảo:
- https://chinhphu.vn/?classid=1&docid=213179&pageid=27160
- https://chinhphu.vn/?classid=0&docid=213855&pageid=27160
- https://xaydungchinhsach.chinhphu.vn/toan-van-nghi-quyet-so-204-2025-qh15-ve-giam-thue-gia-tri-gia-tang-119250628082120511.htm
- https://vanban.chinhphu.vn/?classid=1&docid=214310&pageid=27160&typegroupid=4
