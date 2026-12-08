# Hướng dẫn sử dụng bản offline

## Khởi chạy

Cài bằng `VnEinvoiceManagerApp-win-Setup.exe` (trang Releases của https://github.com/GrowthZ/VnEinvoiceTCT), hoặc chạy thẳng `publish/win-x64/VnEinvoice.Desktop.exe` khi phát triển. Bản self-contained không cần cài .NET hay SQL Server. Windows 10/11 x64, một tài khoản Windows, một tiến trình ứng dụng tại một thời điểm.

Bản cài bằng Setup (thư mục `%LOCALAPPDATA%/VnEinvoiceManagerApp`) tự kiểm tra GitHub Releases mỗi lần mở, tải ngầm bản mới và cài khi người dùng bấm **Cập nhật lên x.y.z** hoặc khi đóng app. Bản chạy từ thư mục publish/zip không tự cập nhật. Biến môi trường `VNEINVOICE_UPDATE_SOURCE` (thư mục hoặc URL) thay nguồn cập nhật, dùng để thử.

Phát hành bản mới: tăng `Version` trong `Directory.Build.props`, thêm mục `## x.y.z — …` vào `CHANGELOG.md` (làm ghi chú phát hành), commit, rồi chạy `.\release.ps1`. Script build, test, đóng gói Velopack (gói delta so với bản trước) và đăng release `vx.y.z` lên GitHub bằng tài khoản `gh` đang đăng nhập. `.\release.ps1 -LocalFeed <thư mục>` chỉ đóng gói vào thư mục để thử vòng cập nhật.

Lần đầu, ứng dụng tự tạo `%LOCALAPPDATA%/VnEinvoiceManager/workspace.db`. Không đưa database đang hoạt động lên thư mục mạng dùng chung.

## Quy trình A — Hóa đơn XML

1. Vào **Doanh nghiệp → Thêm doanh nghiệp**, nhập MST và tên. MST chấp nhận 10 chữ số hoặc `0123456789-001`. Kiểm tra này chỉ xác thực cấu trúc, không xác nhận đăng ký/hoạt động của MST.
2. Chọn doanh nghiệp ở góc trên bên phải.
3. Vào **Nhập XML Offline**, chọn nhiều file hoặc cả thư mục. Có thể quét thư mục con; không theo liên kết thư mục.
4. Theo dõi thanh tiến trình. Dùng **Hủy tác vụ** nếu cần. Lỗi từng file nằm ở **Công việc đang chạy**.
5. Vào **Hóa đơn điện tử**, chọn ngày và **Tra cứu**. Mỗi trang có 100 dòng; nhấn tiêu đề cột để sắp xếp trang hiện tại. Tích chọn được giữ khi đổi trang, mất khi tải lại dữ liệu.
6. Double-click dòng hoặc **Chi tiết** để xem mặt hàng. **Mở XML** dùng Notepad để tránh thực thi nội dung; **Xem HTML offline** tạo bản hiển thị đã escape, có CSP chặn tài nguyên ngoài.
7. **Xuất XML đã tích / tất cả XML** sao chép các file đã lưu sau khi kiểm tra SHA-256. Đây là xuất offline, không tải từ portal.
8. Vào **Báo cáo Excel**, chọn khoảng ngày/hướng và phạm vi đã tích hoặc toàn bộ kết quả. Chọn tên file mới. Phần mềm không ghi đè file xuất có sẵn.
9. Đóng/mở lại; dữ liệu được đọc từ SQLite.

## Quy trình B — Nhiều doanh nghiệp

**Tải danh sách hóa đơn từ cổng Thuế:**

1. **Doanh nghiệp → Thêm doanh nghiệp**: nhập MST, bấm **Tìm** để lấy tên/địa chỉ từ cổng Thuế, nhập **mật khẩu HĐĐT** rồi **Lưu**. Tên đăng nhập để trống nghĩa là dùng MST. Mật khẩu được mã hóa DPAPI.
2. Chọn doanh nghiệp ở góc trên bên phải, vào **Tải hóa đơn cổng Thuế**, bấm **Đăng nhập** và nhập mã CAPTCHA. Phần mềm đọc thẳng mã từ ảnh SVG của cổng và điền sẵn (dự phòng bằng OCR khi cổng đổi kiểu mã); bấm **Xác nhận**. Sai mã thì ảnh mới tự tải lại. Xem [giới hạn và phụ thuộc OCR](CAPTCHA_OCR.md).
3. Chọn **Kỳ** (hoặc sửa Từ/Đến), **Mua vào / Bán ra / Cả hai**, **Loại HĐ** rồi bấm **Tìm kiếm**.
   - Tìm kiếm chỉ lấy danh sách, không tải XML/PDF.
   - Phần mềm tự chia theo tháng. Mua vào không lọc kết quả kiểm tra nên lấy đủ cả ba nhóm 5/6/8 trong một lần. Mỗi tháng phân trang đến khi đủ tổng cổng báo.
   - **Loại HĐ** quyết định nguồn được tra: Tất cả, HĐ điện tử, hoặc HĐ máy tính tiền.
   - Tìm kiếm chạy nền: kết quả hiện dần, tháng mới nhất trước, và vẫn lọc, tích chọn, xuất được trong lúc đang tải.
   - Bấm lại Tìm kiếm thì chạy theo điều kiện mới. **Hủy tác vụ** thì giữ phần đã tải.
   - Nếu chưa đăng nhập hoặc phiên hết hạn giữa chừng, hộp thoại CAPTCHA tự hiện.
4. **Trạng thái** (Hóa đơn mới / thay thế / điều chỉnh / đã bị thay thế / đã bị điều chỉnh / đã bị hủy, đúng nhãn của cổng) và **Lọc nhanh** (bấm **Tìm**/Enter; gõ số = khớp chính xác số HĐ hoặc MST, gõ chữ = tìm trong tên, ký hiệu) lọc trên danh sách đã tải, không gọi lại cổng. Cột **HĐ gốc (ĐC/TT)** bấm được để mở bản in HĐ gốc; **Xuất so sánh ĐC/TT** xuất Excel theo mẫu "So sánh HĐ điều chỉnh". Thanh trên hiện Tổng số / Hợp lệ / Hủy / Tổng giá trị (không tính HĐ hủy); dòng cuối bảng là tổng từng cột tiền. Hóa đơn bị hủy hiển thị màu đỏ. **Xuất Excel** xuất đúng các dòng đang hiển thị.

5. **Tải chi tiết**: tích ô đầu dòng (**Chọn tất cả** = tích tất cả dòng đang hiển thị) rồi bấm **Tải chi tiết**; không tích dòng nào thì phần mềm hỏi tải toàn bộ danh sách. Mỗi hóa đơn được tải:
   - **XML** từ cổng (`invoice.zip`) khi cổng có hồ sơ gốc, nhập như **Nhập XML Offline** (kiểm tra MST, SHA-256, không ghi đè).
   - **PDF** đúng bản **In hóa đơn** của cổng: phần mềm lấy dữ liệu chi tiết từ cổng, dựng lại mẫu in (nền, viền, ô chữ ký số như trên cổng) rồi in PDF bằng Microsoft Edge có sẵn trên Windows. Hóa đơn không có XML vẫn có PDF.
   Cột **XML**/**PDF** đánh dấu ✓ khi đã có file. **Trạng thái**: *Thành công*, *Đã có XML* (đã nhập trước đó), *Không có XML* (cổng không có hồ sơ gốc), hoặc *Lỗi: …*. Lỗi một hóa đơn không dừng cả lượt; **Hủy tác vụ** để dừng. Phiên hết hạn giữa chừng sẽ hỏi CAPTCHA rồi tiếp tục từ hóa đơn đang tải.
6. **Xuất PDF**: tích các hóa đơn cần xuất (**Chọn tất cả** = tất cả dòng đang hiển thị; không tích dòng nào thì phần mềm hỏi xuất toàn bộ), bấm **Xuất PDF** và chọn nơi lưu; PDF được gom vào thư mục con mang tên công ty (vd `Tài liệuCÔNG TY …`), nơi lưu được nhớ cho lần sau. Kết hợp bộ lọc Trạng thái + **Chọn tất cả** để xuất riêng hóa đơn điều chỉnh/thay thế. PDF còn thiếu được tạo trước (chỉ gọi API chi tiết, không tải XML); file đã có trong thư mục đích không bị ghi đè. Xuất xong (PDF hoặc Excel), phần mềm hỏi có mở thư mục vừa xuất không.
7. Chuột phải một dòng: **Xem hóa đơn (PDF)** (tự tải nếu chưa có; nhấp đúp cũng vậy), **Tải XML + PDF hóa đơn này**, **Mở XML**, **Mở thư mục chứa**. Máy không có Edge: phần mềm lưu bản HTML cùng mẫu, mở và In → Lưu PDF.

File lưu ở `Thư mục lưu/<MST>/<năm>/<tháng>/<Incoming|Outgoing>/XML` và `.../PDF/<MST người bán>_<mẫu số><ký hiệu>_<số>.pdf` (có MST người bán vì hóa đơn mua vào của các nhà cung cấp khác nhau có thể trùng ký hiệu/số). Hóa đơn đã tải xuất hiện ở **Hóa đơn điện tử** và **Báo cáo Excel**. XML phần mềm chưa đọc được (vd ngoại tệ) vẫn được lưu nguyên bản, trạng thái ghi rõ lý do. Phiên đăng nhập HĐĐT được giữ theo từng doanh nghiệp, kể cả khi đóng rồi mở lại ứng dụng, tới khi token hết hạn hoặc cổng từ chối; đổi doanh nghiệp sẽ xóa danh sách đang hiển thị.

**Tải file mẫu** tạo workbook có ba cột `MST`, `TenDoanhNghiep`, `DiaChi`. Trong Excel, định dạng cột MST là **Text** trước khi nhập để giữ số 0 đầu. Không đưa mật khẩu vào workbook.

**Nhập Excel** luôn có màn hình xem trước với số dòng, lỗi, cờ MST đã tồn tại. Dòng không hợp lệ hoặc MST lặp trong file bị bỏ qua. Có thể bỏ qua MST đã có hoặc cập nhật tên/địa chỉ, giữ thông tin đăng nhập. Các dòng được chấp nhận lưu trong một transaction.

Đổi doanh nghiệp ở thanh trên cùng để thay đổi hóa đơn, tờ khai, mapping và công việc. Import XML tự nhận đầu vào/đầu ra từ MST; từ chối XML không thuộc doanh nghiệp đang chọn.

Xóa doanh nghiệp cần xác nhận: xóa dữ liệu liên quan trong database, **giữ tài liệu gốc trên đĩa**. Backup trước nếu cần phục hồi.

## Quy trình C — Batch, lỗi và tiếp tục

Một XML lỗi không ngắt cả batch. File thành công được checkpoint ngay. XML trùng nội dung không thêm bản ghi mới. Cùng khóa hóa đơn nhưng nội dung khác được báo cần đối soát; không ghi đè.

Sau khi bị ngắt hoặc khởi động lại, vào **Công việc đang chạy**, chọn công việc XML, nhấn **Thử lại / tiếp tục XML**. Chỉ file chưa thành công được xử lý lại. Cần giữ file nguồn ở vị trí cũ. Với báo cáo Excel lỗi/hủy, chạy lại từ trang Báo cáo với tên file mới. Khi đóng cửa sổ lúc đang chạy, ứng dụng yêu cầu hủy và lưu checkpoint trước; đóng lại khi tác vụ dừng.

## Diễn giải số liệu

- Hỗ trợ cấu trúc `DLHDon` phiên bản `2.0.0`, `2.0.1`, `2.1.0`, có/không namespace, đơn vị VND. Schema lạ, XML nhiều hóa đơn hoặc ngoại tệ bị từ chối rõ ràng. Đây không phải kiểm chứng XSD/chữ ký số của cơ quan Thuế.
- Tiền dùng decimal, XML dùng dấu chấm thập phân, không dấu phân nhóm. Trường số thiếu hiển thị/Excel để trống, HTML ghi thiếu dữ liệu; không tự suy ra thuế từ thuế suất.
- Tổng chi tiết lệch tiền hàng/thuế/tổng thanh toán quá 1 đồng được đánh dấu. Chiết khấu `TChat=3` có giá trị âm; giữ nguyên thuế suất gốc.
- Tình trạng từ XML offline mặc định **chưa xác minh**. Có liên quan thì hiển thị thông tin thay thế/điều chỉnh; không coi đó là tình trạng mới nhất trên portal.
- Dashboard hiển thị tổng **giá trị XML thô**, không phải doanh thu/chi phí kê khai. Hóa đơn thay thế/điều chỉnh có thể cùng xuất hiện; không dùng tổng này để kê khai.
- Workbook có 10 sheet theo MVP. `TongHop` là từng chứng từ; `ChiTietHangHoa` là từng dòng. `HoaDonLienQuan` giữ khóa liên quan. `DuocCongTongDaXacMinh` luôn false với chứng từ chưa đủ bằng chứng, và chúng nằm ở `CanKiemTra`. Không tự cộng chuỗi hóa đơn điều chỉnh/thay thế thành số kê khai.
- Không suy luận điều kiện giảm VAT chỉ từ thuế suất 8%. Cần kế toán đối soát trước khi sử dụng báo cáo.

## Tờ khai, MISA và PDF

**Tờ khai thuế — tải từ cổng:**
1. Doanh nghiệp → Sửa: nhập **Tài khoản Thuế điện tử** (thường là `MST-QL`; để trống thì app dùng `MST-QL`) và mật khẩu Thuế điện tử.
2. Trang Tờ khai thuế: chọn doanh nghiệp, bấm **Đăng nhập dịch vụ công** và nhập CAPTCHA (đúng chữ thường như trong ảnh). App đăng nhập dichvucong.gdt.gov.vn và đối chiếu MST tổ chức. Phiên chỉ giữ trong RAM.
3. **Ngày nộp từ/đến** mặc định là tháng đầu của quý hiện tại; chọn "từ ngày" thì "đến ngày" tự về cuối tháng đó. Cổng cho tra tối đa 30 ngày mỗi lượt.
4. Nhập **Mã xác nhận** trong ảnh cạnh nút tra cứu (cổng đòi mã mới ở mỗi lượt; nút ↻ lấy mã khác), bấm **Tra cứu hồ sơ**. App đọc mục "Tra cứu hồ sơ đã nộp trên DVC", đủ mọi trang, lưu danh sách vào máy và cập nhật trạng thái nếu đã có. Danh sách gồm mọi hồ sơ đã nộp trên dịch vụ công (tờ khai, văn bản đề nghị gia hạn…).
5. Tích hồ sơ (hoặc không tích để tải toàn bộ), bấm **Tải tờ khai + thông báo**. Cổng chỉ cho tải hồ sơ thuộc lượt tra cứu gần nhất: tải ngay sau khi tra cứu tháng đó. Tệp lưu tại `{thư mục lưu}/{MST}/ToKhai/{năm nộp}/{mã hồ sơ}/` với tên `ToKhai_…` (XML giải nén từ zip của cổng) và `ThongBao_…`. Tệp đã có thì bỏ qua. Cột **Kết quả tải** ghi rõ phần thiếu.
6. **Xuất Excel** ra bảng trạng thái tờ khai.

Trạng thái là chữ nguyên văn của cổng lúc tra cứu (cột Nguồn). Tra cứu lỗi không ghi đè dữ liệu. Không có tệp hoặc lỗi kết nối không có nghĩa là chưa nộp.

**Tờ khai thuế — nhập offline:** mở "Nhập tờ khai offline", nhập XML/PDF, đặt mã/kỳ/trạng thái, chọn dòng và lưu để sửa. Trạng thái ghi rõ do người dùng nhập.

**Tích hợp MISA:** mapping theo doanh nghiệp gồm MST đối tác, mã khách hàng/NCC/vật tư, TK Nợ/Có. Thêm/sửa/xóa dòng (phím Delete), lưu, xuất Excel tham khảo. Chưa có template/schema mẫu hoặc kết quả import MISA được xác minh.

**PDF gốc nhà cung cấp (NCC):** nút **PDF gốc NCC** đọc MSTTCGP và mã tra cứu trong hóa đơn, mở trang tra cứu của NCC trong WebView2, tự điền mã và lưu PDF `…_NCC.pdf` khi trang trả về (M-Invoice tự động; Viettel/VNPT cần người dùng hoàn thành CAPTCHA). **Gắn PDF gốc** dùng cho NCC chưa hỗ trợ. Không tự giải CAPTCHA của NCC.

**Cài đặt → Ghép PDF:** thêm file, dùng Lên/Xuống để sắp xếp, bỏ file không cần, ghép ra tên mới. PDF lỗi/mật khẩu không được bỏ qua âm thầm. PDF ghép không phải một bản gốc do nhà cung cấp phát hành.

## Bảo mật, backup và restore

Mật khẩu nhập bằng PasswordBox, lưu dưới dạng DPAPI CurrentUser. Để trống giữ nguyên mật khẩu; tùy chọn xóa mật khẩu xóa cả hai portal. Không export mật khẩu, không lưu cookie. Token HĐĐT lưu trong `%LOCALAPPDATA%VnEinvoiceManagersessions.dat` (DPAPI CurrentUser), chỉ tới khi hết hạn. DPAPI không bảo vệ trước phần mềm độc hại chạy cùng tài khoản Windows.

**Sao lưu đầy đủ:** (1) dùng **Sao lưu database** trong Cài đặt, (2) sao chép cả thư mục tài liệu và `settings.json`, (3) giữ backup tại nơi được bảo vệ. Sao lưu SQLite dùng API backup để xử lý WAL an toàn. Không chỉ copy `workspace.db` đang mở.

**Khôi phục:** chọn file `.db`, xác nhận. Ứng dụng kiểm tra integrity, foreign keys, phiên bản và bảng bắt buộc; tự tạo `workspace.db.before-restore-*` trước khi thay database. Tài liệu phải được phục hồi tại đường dẫn cũ. Đổi máy/tài khoản Windows cần nhập lại mật khẩu DPAPI. Công việc còn chạy được chuyển sang đã ngắt để tiếp tục thủ công.

Đổi thư mục lưu trữ chỉ áp dụng cho file nhập mới. Tài liệu cũ giữ nguyên đường dẫn. Log `errors.log` chỉ chứa thời điểm, loại exception và HResult; không có nội dung chứng từ, password hay token.

## Giới hạn vận hành

Mỗi XML tối đa 20 MB; tờ khai tối đa 50 MB. UI phân trang 100 dòng, nhưng hiện tải danh sách hóa đơn của doanh nghiệp vào RAM để lọc; cần chuyển sang truy vấn phân trang SQL cho kho rất lớn. Excel dùng MiniExcel; yêu cầu hủy có hiệu lực trước/sau bước ghi workbook, có thể cần đợi bước ghi hiện tại kết thúc. Chưa có xác minh chữ ký số, adapter live hoặc kết quả nghiệm thu từ hóa đơn thật đã ẩn thông tin.
