# VN E-Invoice Manager — Hướng dẫn cài đặt và sử dụng

Phiên bản 0.7.0 (28/11/2026) • Windows 10/11 (64-bit)

VN E-Invoice Manager giúp kế toán quản lý hóa đơn điện tử của nhiều doanh nghiệp trên cùng một máy:
- tra cứu danh sách hóa đơn mua vào, bán ra trên cổng hóa đơn điện tử của cơ quan Thuế (hoadondientu.gdt.gov.vn);
- tải XML và PDF của các hóa đơn cần dùng, kể cả PDF gốc từ nhà cung cấp hóa đơn (M-Invoice, Viettel, VNPT, MISA);
- tra cứu và tải tờ khai thuế đã nộp cùng thông báo của cơ quan Thuế (dịch vụ công dichvucong.gdt.gov.vn);
- xuất Excel và lưu trữ toàn bộ dữ liệu ngay trên máy của bạn.

---

## 1. Chuẩn bị

| Cần có | Ghi chú |
|---|---|
| Máy tính Windows 10 hoặc 11, bản 64-bit | Không cần cài thêm .NET hay SQL Server; gói cài đặt đã có đủ. |
| Microsoft Edge | Có sẵn trên Windows. Dùng để tạo file PDF hóa đơn. |
| Kết nối Internet | Để đăng nhập phần mềm và kết nối cổng hoadondientu.gdt.gov.vn. |
| Tài khoản sử dụng phần mềm | Tên đăng nhập và mật khẩu do đơn vị cung cấp phần mềm cấp. |
| Tài khoản tra cứu hóa đơn điện tử của doanh nghiệp | Tên đăng nhập (thường là mã số thuế) và mật khẩu bạn vẫn dùng trên hoadondientu.gdt.gov.vn. |
| Tài khoản Thuế điện tử của doanh nghiệp (nếu tải tờ khai) | Tên đăng nhập (thường là `MST-QL`) và mật khẩu bạn dùng để đăng nhập dichvucong.gdt.gov.vn (đối tượng Doanh nghiệp). |
| Khoảng 500 MB ổ đĩa trống | Chưa tính dung lượng XML/PDF tải về. |

---

## 2. Cài đặt

1. Tải và chạy **`VnEinvoiceManagerApp-win-Setup.exe`** (đơn vị cung cấp phần mềm gửi link). Không cần quyền quản trị; phần mềm cài cho tài khoản Windows đang dùng và tạo lối tắt **VN E-Invoice Manager** trên Desktop và Start Menu.
2. Nếu Windows hiện cảnh báo "Windows protected your PC" (SmartScreen), bấm **More info → Run anyway**. Chỉ làm vậy khi file nhận trực tiếp từ đơn vị cung cấp phần mềm.
3. Cài xong, mở phần mềm bằng lối tắt **VN E-Invoice Manager**.
4. Màn hình **Đăng nhập phần mềm** hiện ra: nhập tài khoản được cấp rồi bấm **Đăng nhập**. Phần mềm nhớ tên đăng nhập; mỗi lần mở chỉ cần nhập mật khẩu. Bước này cần Internet.

Lưu ý:
- Mỗi tài khoản Windows chỉ mở được **một cửa sổ** phần mềm. Nếu thấy thông báo "Phần mềm đã mở", hãy tìm cửa sổ đang chạy trên thanh taskbar.
- Dữ liệu (danh sách doanh nghiệp, hóa đơn đã tải, cài đặt) được lưu tại `%LOCALAPPDATA%\VnEinvoiceManager`, **không** nằm trong thư mục cài đặt. Cập nhật hay gỡ cài đặt không xóa dữ liệu này.
- Đang dùng bản giải nén từ file ZIP (0.5.0 trở về trước): chạy Setup một lần như trên, dữ liệu cũ được dùng lại. Sau đó có thể xóa thư mục giải nén cũ.
- Gỡ cài đặt: **Settings → Apps → Installed apps → VN E-Invoice Manager → Uninstall**.

### Cập nhật lên phiên bản mới

Phần mềm tự cập nhật, bạn không phải tải hay cài lại:
1. Mỗi lần mở, phần mềm kiểm tra bản mới và tải ngầm phần thay đổi (thường chỉ vài MB) trong lúc bạn làm việc.
2. Tải xong, thanh trạng thái phía dưới hiện nút **Cập nhật lên x.y.z**. Bấm để khởi động lại ngay với bản mới.
3. Không bấm cũng được: bản mới được cài khi bạn đóng phần mềm, lần mở sau là bản mới.

Phiên bản đang dùng hiện ở góc dưới thanh bên trái. Không có mạng thì phần mềm vẫn chạy bình thường và thử lại ở lần mở sau. Dữ liệu cũ được giữ nguyên và dùng lại tự động. Sau khi đã mở bản mới, không quay lại dùng bản cũ hơn được (bản cũ báo "Database được tạo bởi phiên bản phần mềm mới hơn").

---

## 3. Bắt đầu nhanh

1. **Doanh nghiệp → + Thêm doanh nghiệp**: nhập mã số thuế, bấm **Tìm**, nhập mật khẩu hóa đơn điện tử, bấm **Lưu doanh nghiệp**.
2. Vào **Tải hóa đơn cổng Thuế**, chọn doanh nghiệp, bấm **Đăng nhập** và nhập mã CAPTCHA.
3. Chọn **Kỳ** (mặc định "Quý trước") và **Mua vào / Bán ra / Cả hai**, bấm **Tìm kiếm**.
4. Lọc và tích chọn các hóa đơn cần dùng.
5. Bấm **Xuất Excel**, **Xuất PDF** hoặc **Tải chi tiết**.

Chi tiết từng bước ở các mục dưới đây.

---

## 4. Thêm doanh nghiệp

1. Vào **Doanh nghiệp**, bấm **+ Thêm doanh nghiệp**.
2. Nhập **Mã số thuế**: 10 chữ số, hoặc dạng `0123456789-001` cho chi nhánh. Bấm **Tìm** để phần mềm tự điền tên và địa chỉ từ cổng Thuế.
   - **Hộ kinh doanh**: nhập mã số thuế 10 chữ số. Hóa đơn của hộ kinh doanh có thể ghi số định danh 12 số; phần mềm tự nhận số này ở lần **Đăng nhập** cổng Thuế đầu tiên, vì vậy hãy đăng nhập một lần trước khi nhập XML từ máy.
3. Nhập **Mật khẩu HĐĐT**, tức mật khẩu đăng nhập hoadondientu.gdt.gov.vn. Tích **Hiện mật khẩu** bên cạnh để xem lại mật khẩu vừa gõ.
4. **Tên đăng nhập HĐĐT**: để trống nếu bạn đăng nhập bằng mã số thuế.
5. Bấm **Lưu doanh nghiệp**.

Về mật khẩu:
- Mật khẩu được mã hóa và chỉ mở được bởi **đúng tài khoản Windows đang dùng**. Khi chuyển máy hoặc đổi tài khoản Windows, cần nhập lại mật khẩu.
- Khi đã đổi mật khẩu trên cổng Thuế: chọn doanh nghiệp → **Sửa** → nhập mật khẩu mới → **Lưu doanh nghiệp**.
- Muốn giữ mật khẩu cũ khi sửa thông tin khác thì để trống ô mật khẩu.
- **Hiện mật khẩu** chỉ hiện mật khẩu đang gõ; mật khẩu đã lưu không hiện lại.

**Nhiều doanh nghiệp cùng lúc:**
1. Bấm **Tải file mẫu** để lấy file Excel có các cột `MST`, `TenDoanhNghiep`, `DiaChi`. Trong Excel, định dạng cột MST là **Text** để không mất số 0 ở đầu.
2. Điền danh sách, rồi bấm **Nhập Excel**. Phần mềm hiện màn hình xem trước, báo các dòng lỗi và các mã số thuế đã có.
3. Mật khẩu nhập sau, cho từng doanh nghiệp, qua nút **Sửa**.

Doanh nghiệp đang làm việc được chọn ở ô góc trên bên phải cửa sổ, hoặc ô **Tài khoản đang chọn** trên trang Tải hóa đơn cổng Thuế.

---

## 5. Đăng nhập cổng Thuế

1. Vào **Tải hóa đơn cổng Thuế**, chọn doanh nghiệp ở **Tài khoản đang chọn**.
2. Bấm **Đăng nhập**. Hộp thoại **Nhập mã CAPTCHA xác thực** hiện ra.
   - Phần mềm có thể điền sẵn mã gợi ý. **Luôn kiểm tra lại** cho khớp với ảnh rồi mới bấm **Xác nhận**.
   - Ảnh khó đọc: bấm **Làm mới** để lấy ảnh khác.
   - Nhập sai: phần mềm tự lấy ảnh mới, bạn nhập lại.
3. Đăng nhập thành công thì dòng trạng thái chuyển thành **● Đã đăng nhập HĐĐT**.

Phiên đăng nhập được giữ cả khi đóng rồi mở lại phần mềm, tới khi cổng Thuế cho hết hạn: mở lại trong thời gian đó thì không phải nhập CAPTCHA đăng nhập. Phiên chỉ dùng được trên đúng tài khoản Windows đã đăng nhập. Nếu phiên hết hạn khi đang làm việc, hộp thoại CAPTCHA tự hiện; nhập mã xong phần mềm làm tiếp.

---

## 6. Tìm kiếm danh sách hóa đơn

1. Chọn điều kiện tìm kiếm:
   - **Kỳ**: Tháng này, Tháng trước, Quý này, Quý trước, Năm nay, Năm trước, hoặc **Tùy chọn** rồi tự sửa ngày **Từ – Đến**. Mặc định là **Quý trước**.
   - Ngày luôn ở dạng **ngày/tháng/năm** (dd/mm/yyyy), cả trên phần mềm lẫn file Excel xuất ra, dù Windows đặt định dạng vùng nào.
   - **Mua vào / Bán ra / Cả hai**.
   - **Loại HĐ**: Tất cả, HĐ điện tử, hoặc HĐ máy tính tiền.
2. Bấm **Tìm kiếm**.

Điều cần biết khi tìm kiếm:
- **Tìm kiếm chỉ lấy danh sách hóa đơn**, chưa tải file XML/PDF. File chỉ được tải khi bạn chọn hóa đơn và bấm xuất hoặc tải (mục 8).
- **Kết quả hiện dần**, tháng gần nhất trước, hóa đơn đầu tiên thường hiện sau chưa đến 1 giây. Bạn không phải chờ tải xong cả kỳ: trong lúc danh sách còn đang về, vẫn lọc, tích chọn và xuất được các hóa đơn đã hiện.
- Hãy chờ đến khi thanh dưới cùng báo **"Đã tải đủ"** rồi mới đối chiếu hoặc kê khai.
- Thanh dưới cùng cửa sổ hiện tiến độ. Bấm **Hủy tác vụ** để dừng; các hóa đơn đã tải vẫn được giữ.
- Bấm **Tìm kiếm** lần nữa thì phần mềm tìm lại theo điều kiện mới.
- Thời gian của lần tìm gần nhất hiện ngay bên phải nút **Tải chi tiết**.

**Hóa đơn máy tính tiền phải nhập mã CAPTCHA:**
- Từ tháng 11/2026, cổng Thuế chỉ cho tra hóa đơn máy tính tiền **tối đa 10 ngày mỗi lần**, và **mỗi lần tra phải nhập một mã CAPTCHA**, kể cả khi sang trang (mỗi trang 50 hóa đơn).
- Phần mềm tự chia kỳ thành các đoạn 10 ngày để số mã phải nhập là ít nhất. Ví dụ: 1 tháng cần 3–4 mã, 1 quý cần 10 mã, 1 năm cần 37 mã (cho mỗi chiều mua vào/bán ra). Đoạn nào có trên 50 hóa đơn thì cần thêm 1 mã cho mỗi 50 hóa đơn.
- Hộp thoại **Mã CAPTCHA tra cứu HĐ máy tính tiền** hiện lần lượt, ghi rõ đoạn ngày và trang đang tra. Phần mềm điền sẵn mã gợi ý: kiểm tra, sửa nếu sai, rồi bấm **Enter**. Hộp thoại kế tiếp hiện ngay trong lúc đoạn trước đang tải, bạn nhập liên tục được.
- Hóa đơn điện tử vẫn tải song song, không phải chờ bạn nhập mã.
- Nhập sai mã thì hộp thoại báo và hiện ảnh mới cho đúng đoạn đó; không phải đăng nhập lại.
- Bấm **Bỏ qua HĐ máy tính tiền** nếu không cần phần này: phần mềm không hỏi mã nữa trong lượt tìm đó và báo **"CHƯA ĐỦ"** kèm số đoạn chưa tra.
- Các đoạn đã tải đủ (đã qua, không gồm hôm nay) được nhớ trong 60 phút. Trong thời gian này, bấm **Tìm kiếm** lại hoặc mở rộng kỳ (ví dụ từ tháng lên quý) thì phần mềm chỉ hỏi mã cho các đoạn chưa có.

**Về tốc độ:**
- Mỗi lần tra hóa đơn điện tử, cổng Thuế chỉ cho phép tối đa 1 tháng và 50 hóa đơn mỗi trang. Vì vậy tra cả năm, cả mua vào lẫn bán ra, cần nhiều lượt hơn hẳn so với tra một tháng.
- Vào giờ cao điểm, cổng Thuế phản hồi chậm; tra cả năm có thể mất vài phút. Tốc độ này do cổng Thuế quyết định, phần mềm không rút ngắn được.
- Nếu doanh nghiệp **không có hóa đơn máy tính tiền** (cả mua vào lẫn bán ra), chọn **Loại HĐ = HĐ điện tử**: không phải nhập mã CAPTCHA, số lượt tra giảm hơn một nửa và không phải chờ phần máy tính tiền (phần này của cổng hay chậm). Riêng hóa đơn mua vào từ nhà hàng, cây xăng… thường là hóa đơn máy tính tiền; khi chưa chắc, hãy để **Tất cả**.

**Khi cổng Thuế không phản hồi một số tháng:** phần mềm vẫn hiện các tháng đã tải được và báo **"CHƯA ĐỦ"**, kèm danh sách tháng và loại hóa đơn còn thiếu. Bấm **Tìm kiếm** lại sau ít phút. Không dùng danh sách đang báo "CHƯA ĐỦ" để đối chiếu hoặc kê khai.

---

## 7. Xem và lọc danh sách

- **Trạng thái**: lọc theo trạng thái trên cổng Thuế (Hóa đơn mới, thay thế, điều chỉnh, đã bị thay thế, đã bị điều chỉnh, đã bị hủy).
- **Lọc nhanh**: gõ rồi bấm **Tìm** (hoặc Enter). Gõ số thì tìm **chính xác** số hóa đơn hoặc mã số thuế (gõ 12 chỉ ra hóa đơn số 12, không ra 120, 312). Gõ chữ thì tìm trong tên đối tượng, ký hiệu. Xóa trống ô để hiện lại tất cả.
- Cột **HĐ gốc (ĐC/TT)**: với hóa đơn điều chỉnh/thay thế, hiện ký hiệu/số hóa đơn gốc. Bấm vào để mở bản in hóa đơn gốc (kể cả khi hóa đơn gốc ở kỳ khác).
- Góc phải phía trên bảng hiện **Tổng số**, số hóa đơn hợp lệ, số hóa đơn hủy và tổng giá trị (không tính hóa đơn hủy).
- Dòng cuối bảng là tổng các cột tiền của các dòng đang hiển thị.
- Hóa đơn bị hủy hiển thị **màu đỏ**.
- Cột **XML** và **PDF** có dấu ✓ khi file đã có trên máy.
- Cột **Trạng thái** (cuối bảng) cho biết kết quả tải file:
  - *Thành công*;
  - *Đã có XML*: đã tải hoặc đã nhập trước đó;
  - *Không có XML*: cổng Thuế không có hồ sơ gốc;
  - *Lỗi: …*: kèm lý do.

**Xem một hóa đơn:**
- Bấm đúp vào dòng để mở PDF. Nếu chưa có, phần mềm tự tải hóa đơn đó trước.
- Chuột phải vào dòng để có thêm lựa chọn: **Tải XML + PDF hóa đơn này**, **Mở XML**, **Mở thư mục chứa**.

---

## 8. Chọn hóa đơn, xuất Excel và PDF

**Chọn hóa đơn:**
- Tích ô ở đầu mỗi dòng cần chọn.
- Ô **Chọn tất cả** (bên trái nút Xuất Excel) tích mọi hóa đơn **đang hiển thị theo bộ lọc**. Bấm lần nữa để bỏ tích tất cả.
- Mẹo: lọc **Trạng thái = Hóa đơn điều chỉnh** rồi bấm **Chọn tất cả** để xuất riêng nhóm hóa đơn đó.

**Xuất Excel:**
1. Bấm **Xuất Excel** và chọn nơi lưu. File xuất gồm **tất cả các dòng đang hiển thị** (theo bộ lọc), có cả số tiền, trạng thái hóa đơn và kết quả kiểm tra.
2. Xuất xong, phần mềm hỏi **"Mở thư mục vừa xuất?"**. Chọn **Yes** để mở thư mục, file vừa xuất được chọn sẵn; chọn **No** để làm tiếp.

**Xuất so sánh ĐC/TT:** xuất Excel theo mẫu "So sánh HĐ điều chỉnh": mỗi hóa đơn điều chỉnh/thay thế đang hiển thị nằm cạnh hóa đơn gốc, kèm chênh lệch ngày, tổng tiền, tiền thuế, tổng thanh toán. Hóa đơn gốc lấy trong danh sách đã tải; nếu hóa đơn gốc ở kỳ khác thì để trống phần tiền, xem cột Ghi chú. Muốn so sánh đủ, chọn kỳ tìm kiếm bao gồm cả ngày của hóa đơn gốc.

**Xuất PDF:**
1. Tích các hóa đơn cần xuất, bấm **Xuất PDF**. Nếu chưa tích hóa đơn nào, phần mềm hỏi có xuất toàn bộ danh sách đang hiển thị không.
2. Chọn nơi lưu. PDF được gom vào một thư mục con mang tên công ty. Nơi lưu được nhớ cho lần sau.
3. Hóa đơn chưa có PDF sẽ được tải từ cổng Thuế; mỗi hóa đơn mất vài giây. Có thể bấm **Hủy tác vụ** bất cứ lúc nào: PDF đã tạo được giữ lại, lần sau không tạo lại.
4. File đã có sẵn trong thư mục đích **không bị ghi đè**.
5. Xuất xong, phần mềm hỏi **"Mở thư mục vừa xuất?"**.

**Tải chi tiết (XML + PDF vào kho lưu trữ):**
- Tích hóa đơn rồi bấm **Tải chi tiết**. Chưa tích hóa đơn nào thì phần mềm hỏi có tải toàn bộ không.
- Phần mềm tải **XML gốc** (khi cổng có hồ sơ gốc) và **PDF** về kho lưu trữ của phần mềm.
- Hóa đơn đã tải xuất hiện ở trang **Hóa đơn điện tử** và dùng được cho **Báo cáo Excel**.
- Lỗi ở một hóa đơn không làm dừng cả lượt.

**Về file PDF:**
- PDF được dựng theo mẫu **"In hóa đơn"** của cổng Thuế (giống khi bấm In hóa đơn trên trang web) và in bằng Microsoft Edge.
- Đây **không phải** file PDF gốc do nhà cung cấp hóa đơn điện tử phát hành.
- Máy không có Edge: phần mềm lưu bản HTML cùng mẫu. Mở file đó và chọn In → Lưu dưới dạng PDF.

**Lấy PDF gốc của nhà cung cấp hóa đơn (PDF NCC):**
1. Tích hóa đơn (không tích = toàn bộ danh sách đang hiển thị), bấm **PDF gốc NCC**. Ở trang **Hóa đơn điện tử** cũng có nút này.
2. Phần mềm đọc nhà cung cấp và mã tra cứu ghi trong hóa đơn, rồi mở cửa sổ trang tra cứu của nhà cung cấp với MST người bán và mã đã điền sẵn.
   - **M-Invoice:** tự tra cứu và lưu PDF, bạn không cần làm gì.
   - **Viettel:** hoàn thành ô xác thực (kéo thanh trượt ghép hình), bấm **Tìm kiếm**.
   - **VNPT:** nhập mã xác thực trong ảnh, bấm **Tìm kiếm**; trên trang kết quả bấm tải PDF.
   - **MISA:** trang tự tra cứu; nếu chưa tự lưu, bấm tải PDF trên trang kết quả.
3. Lưu xong, cửa sổ tự chuyển sang hóa đơn tiếp theo. Bấm **Bỏ qua ›** để bỏ hóa đơn đang mở.
4. PDF gốc lưu cạnh hóa đơn với tên kết thúc bằng `_NCC.pdf`; cột **PDF NCC** hiện ✓. Chuột phải → **Xem PDF gốc NCC** để mở.

Hóa đơn của nhà cung cấp chưa hỗ trợ, hoặc PDF nhận qua email: chuột phải → **Gắn PDF gốc NCC…** rồi chọn file PDF. Dòng trạng thái cuối lượt cho biết bao nhiêu hóa đơn chưa hỗ trợ, theo từng MST nhà cung cấp; hãy gửi thông tin này cho đơn vị cung cấp phần mềm để được bổ sung.

---

## 9. Nơi lưu file

Nút **Thư mục lưu** mở kho lưu trữ. Mặc định là `%LOCALAPPDATA%\VnEinvoiceManager\Invoices`, sắp xếp theo:

```
<Mã số thuế doanh nghiệp>\<Năm>\<Tháng>\Incoming (mua vào) | Outgoing (bán ra)\XML, PDF
```

Tên file PDF có dạng `<MST người bán>_<mẫu số><ký hiệu>_<số hóa đơn>.pdf`.

Muốn đổi nơi lưu: vào **Cài đặt → Thư mục lưu tài liệu mới → Chọn thư mục → Lưu cài đặt**. Thay đổi chỉ áp dụng cho file tải sau đó; file cũ giữ nguyên vị trí.

---

## 10. Các chức năng khác

- **Tổng quan**: số doanh nghiệp, số hóa đơn đầu vào/đầu ra và giá trị theo khoảng ngày.
- **Hóa đơn điện tử**: tra cứu các hóa đơn **đã lưu trên máy** (đã tải chi tiết hoặc nhập XML), xem chi tiết hàng hóa, mở XML, xuất XML.
- **Nhập XML Offline**: nhập hóa đơn XML có từ nguồn khác (chọn file hoặc cả thư mục).
- **Tờ khai thuế**: tra cứu hồ sơ đã nộp trên dịch vụ công (dichvucong.gdt.gov.vn → Tra cứu hồ sơ đã nộp trên DVC), tải tờ khai và thông báo của cơ quan Thuế.
  1. **Doanh nghiệp → Sửa**: nhập **Tài khoản Thuế điện tử** (thường là `MST-QL`) và mật khẩu, bấm **Lưu doanh nghiệp**. Đây là tài khoản bạn dùng để đăng nhập dichvucong.gdt.gov.vn.
  2. Mở **Tờ khai thuế**, bấm **Đăng nhập dịch vụ công**, nhập mã CAPTCHA đúng chữ thường/hoa như trong ảnh.
  3. **Ngày nộp từ/đến** mặc định là tháng đầu của quý hiện tại (ví dụ quý 4 là 01/10 – 31/10). Chọn ngày bắt đầu thì ngày kết thúc tự về cuối tháng đó. Mỗi lần tra cứu tối đa 30 ngày.
  4. Nhập **Mã xác nhận** trong ảnh cạnh nút tra cứu (mỗi lần tra cứu cần mã mới; bấm ↻ nếu khó đọc), bấm **Tra cứu hồ sơ**. Danh sách hiện mã hồ sơ, tờ khai, kỳ, lần nộp, ngày nộp và trạng thái của cổng.
  5. Tích các hồ sơ cần lấy (không tích = tất cả), bấm **Tải tờ khai + thông báo** ngay sau khi tra cứu tháng đó (cổng chỉ cho tải hồ sơ của lượt tra cứu gần nhất). File nằm trong thư mục lưu, mục `MST\ToKhai\năm\mã hồ sơ`. Bấm **Mở thư mục** để xem.
  6. **Xuất Excel** để có bảng trạng thái tờ khai.

  Nút **Mở dichvucong** mở trang đăng nhập dichvucong.gdt.gov.vn trên trình duyệt, khi cần thao tác trực tiếp trên cổng.

  Hồ sơ cổng không cho tải, cột **Kết quả tải** sẽ ghi rõ. Danh sách tra cứu từ bản 0.6.x (qua Thuế điện tử) vẫn hiển thị với nguồn "Thuế điện tử (bản cũ)"; muốn tải tệp thì tra cứu lại tháng đó. Tờ khai có sẵn trên máy thì dùng mục **Nhập tờ khai offline**.
- **Báo cáo Excel**: xuất báo cáo 10 sheet từ các hóa đơn đã lưu trên máy (tổng hợp, chi tiết hàng hóa, theo thuế suất, hóa đơn điều chỉnh/thay thế, hóa đơn cần kiểm tra).
- **Tích hợp MISA**: khai báo mã khách hàng, nhà cung cấp, vật tư và tài khoản để xuất file tham khảo. Chưa được xác nhận nhập thẳng vào MISA.
- **Công việc đang chạy**: theo dõi các lượt nhập XML. Lượt bị gián đoạn có thể **Thử lại / tiếp tục**.
- **Cài đặt**: thư mục lưu, sao lưu và khôi phục dữ liệu, ghép nhiều PDF thành một file.
- **Hướng dẫn**: tóm tắt ngay trong phần mềm các bước tải hóa đơn cổng Thuế và tải tờ khai từ dịch vụ công, kèm nút mở thẳng trang làm việc tương ứng.

---

## 11. Sao lưu và chuyển máy

**Sao lưu định kỳ** (khuyến nghị mỗi tuần hoặc trước khi cài lại máy):
1. **Cài đặt → Sao lưu database**, lưu file `.db` ra ổ khác hoặc USB.
2. Chép thêm cả **thư mục lưu tài liệu** (mục 9), vì XML/PDF nằm ở đó chứ không nằm trong file `.db`.

**Khôi phục:**
1. **Cài đặt → Khôi phục database**, chọn file `.db` đã sao lưu, xác nhận.
2. Phần mềm tự giữ một bản dữ liệu hiện tại trước khi khôi phục.
3. Chép thư mục tài liệu về **đúng đường dẫn cũ**.

**Chuyển sang máy khác:**
1. Cài phần mềm trên máy mới.
2. Khôi phục database và chép thư mục tài liệu như trên.
3. Nhập lại mật khẩu hóa đơn điện tử cho từng doanh nghiệp (**Doanh nghiệp → Sửa**).

Không đặt dữ liệu phần mềm trên ổ mạng dùng chung cho nhiều người cùng mở.

---

## 12. Lưu ý quan trọng

- Phần mềm lấy dữ liệu từ cổng hoadondientu.gdt.gov.vn theo cách trang web tra cứu đang làm. Đây không phải kênh tích hợp chính thức do cơ quan Thuế công bố. Khi cổng Thuế thay đổi, phần mềm có thể cần được cập nhật.
- **Trạng thái hóa đơn** (hủy, thay thế, điều chỉnh) là trạng thái tại thời điểm bạn bấm Tìm kiếm. Hãy tìm kiếm lại trước khi đối chiếu hoặc kê khai.
- Các số tổng trong phần mềm là **tổng giá trị chứng từ**, không phải số liệu kê khai. Kế toán cần đối soát hóa đơn điều chỉnh, thay thế, hủy trước khi dùng cho tờ khai.
- Thuế suất 8% trên hóa đơn không tự chứng minh điều kiện được giảm thuế GTGT.
- Phần mềm chỉ kết nối tới cổng Thuế. Mật khẩu và dữ liệu hóa đơn không được gửi tới bất kỳ máy chủ nào khác.

---

## 13. Xử lý sự cố thường gặp

| Hiện tượng | Cách xử lý |
|---|---|
| Thông báo "Phần mềm đã mở" | Phần mềm đang chạy sẵn. Tìm cửa sổ trên thanh taskbar. |
| "Không kết nối được máy chủ đăng nhập" | Kiểm tra Internet rồi bấm **Đăng nhập** lại. |
| "Sai tên đăng nhập hoặc mật khẩu" / "Tài khoản đã hết hạn" khi mở phần mềm | Liên hệ đơn vị cung cấp phần mềm. Nhập sai 5 lần thì phải chờ 15 phút mới thử lại được. |
| Windows chặn không cho mở | Bấm **More info → Run anyway**. Nếu phần mềm diệt virus cách ly file, thêm `%LOCALAPPDATA%\VnEinvoiceManagerApp` vào danh sách tin cậy rồi chạy lại Setup. |
| Không thấy nút **Cập nhật lên…** dù đã có bản mới | Mạng chặn GitHub, hoặc phần mềm đang chạy từ thư mục giải nén ZIP chứ không phải bản cài bằng Setup. Mở lại phần mềm khi có mạng; nếu vẫn không được, tải Setup mới nhất và chạy lại (dữ liệu được giữ nguyên). |
| Nhập CAPTCHA sai liên tục | Bấm **Làm mới** lấy ảnh mới và gõ tay; không dùng mã đang hiện trên trình duyệt. |
| "Đăng nhập chưa thành công…" | Thử đăng nhập trên hoadondientu.gdt.gov.vn bằng cùng mật khẩu. Nếu đã đổi mật khẩu, cập nhật ở **Doanh nghiệp → Sửa**. |
| Tìm kiếm chậm, hoặc báo "CHƯA ĐỦ" | Cổng Thuế đang quá tải. Tìm kiếm lại sau ít phút, chọn kỳ ngắn hơn, hoặc chọn **Loại HĐ = HĐ điện tử** nếu doanh nghiệp không có hóa đơn máy tính tiền. |
| Phải nhập CAPTCHA nhiều lần khi tìm kiếm | Do cổng Thuế bắt nhập mã cho mỗi 10 ngày hóa đơn máy tính tiền (mục 6). Chọn kỳ ngắn hơn, hoặc **Loại HĐ = HĐ điện tử** nếu doanh nghiệp không có hóa đơn máy tính tiền. |
| "Cổng Thuế không phản hồi hoặc mất kết nối" | Kiểm tra Internet rồi thử lại sau ít phút. |
| "Cổng Thuế tạm không ổn định…" | Chờ khoảng 30 giây rồi thử lại. |
| "Cổng Thuế trả HTTP 403…" khi tải | Tài khoản không có quyền với hóa đơn đó, hoặc cổng đang chặn tạm thời. Đăng nhập lại rồi thử lại. |
| Không tạo được PDF | Cài hoặc cập nhật Microsoft Edge. Trong lúc chờ, dùng bản HTML phần mềm đã lưu (mục 8). |
| Không có mã CAPTCHA gợi ý | Gõ tay mã trong ảnh. Gợi ý mã cần Microsoft Visual C++ Redistributable; thiếu thì chỉ mất tính năng gợi ý. |

**Khi cần hỗ trợ**, gửi cho đơn vị cung cấp:
- ảnh chụp thông báo lỗi;
- file `%LOCALAPPDATA%\VnEinvoiceManager\errors.log`. File này chỉ ghi thời điểm và loại lỗi, không chứa mật khẩu hay nội dung hóa đơn.

Mở nhanh thư mục này: nhấn **Windows + R**, gõ `%LOCALAPPDATA%\VnEinvoiceManager` rồi Enter.

---

**Liên hệ hỗ trợ:** [Tên đơn vị cung cấp] • [Số điện thoại] • [Email]
