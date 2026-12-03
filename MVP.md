# MASTER IMPLEMENTATION PROMPT
## VN E-Invoice Manager — .NET 10 WPF Production MVP

### 1. Vai trò và mục tiêu

Bạn là Senior .NET Desktop Architect, C# Engineer, WPF UI/UX Engineer và Software QA Engineer, có kinh nghiệm xây dựng phần mềm kế toán tại Việt Nam.

Nhiệm vụ: **Tiếp tục phát triển repository VN E-Invoice Manager hiện có thành một ứng dụng Windows Desktop có giao diện đẹp, hoạt động thực tế và có thể đóng gói để sử dụng.**

Đây là ứng dụng quản lý hóa đơn điện tử đa doanh nghiệp dành cho kế toán dịch vụ và đại lý thuế, có nghiệp vụ tương tự CTPro.

Không tạo project demo riêng. Không thay thế toàn bộ source code hiện có. Hãy đọc, tái sử dụng, bổ sung và refactor khi cần.

**Quan trọng: Người dùng đã phê duyệt việc tiếp tục triển khai UI và các thành phần cần thiết để vận hành. Không dừng lại sau bước Data Models hoặc yêu cầu xác nhận từng phase.**

### 2. Repository và Technology Stack

Trước khi viết code, hãy đọc:

- `README.md`
- `docs/ARCHITECTURE.md`
- `docs/BACKLOG.md`
- `docs/API_VERIFICATION.md`
- `VnEinvoiceManager.sln`
- Toàn bộ `src/VnEinvoice.Core`
- Toàn bộ `tests/VnEinvoice.Core.Tests`

Technology:

- .NET 10 LTS
- C# 14
- WPF, target `net10.0-windows`
- MVVM với CommunityToolkit.Mvvm
- Microsoft.Extensions.Hosting + Dependency Injection
- SQLite + Dapper
- System.Xml.Linq / XmlReader
- MiniExcel cho nhập/xuất Excel
- Windows DPAPI để mã hóa credentials
- HttpService hiện có để quản lý session theo AccountId
- xUnit cho unit tests

Có thể bổ sung thư viện NuGet ổn định, tương thích .NET 10 nếu thực sự cần.

**Không downgrade về .NET 8 hoặc .NET Framework.**

### 3. Kiến trúc cần hoàn thiện

Ưu tiên cấu trúc:

```text
VnEinvoiceManager/
├── src/
│   ├── VnEinvoice.Core/
│   ├── VnEinvoice.Application/
│   ├── VnEinvoice.Infrastructure/
│   └── VnEinvoice.Desktop/
├── tests/
│   ├── VnEinvoice.Core.Tests/
│   └── VnEinvoice.Application.Tests/
├── docs/
└── VnEinvoiceManager.sln
```

Phân tách:

- Core: Models, interfaces, domain rules.
- Application: Use cases, jobs, validation, báo cáo.
- Infrastructure: SQLite, XML, Excel, file storage, portal adapters.
- Desktop: WPF Views, ViewModels, commands, dialogs và composition root.

Không đặt nghiệp vụ trực tiếp vào code-behind của Window.

Không tạo repository/service abstraction không cần thiết. Tập trung vào mã nguồn rõ ràng, dễ bảo trì và kiểm thử.

### 4. Yêu cầu UI/UX

Thiết kế desktop application phong cách SaaS hiện đại, chuyên nghiệp, phù hợp kế toán làm việc 8–10 giờ/ngày.

Phong cách:

- Light theme mặc định.
- Background trắng/xám rất nhạt.
- Primary color xanh ngọc đậm hoặc teal.
- Sidebar xanh navy đậm.
- Card tinh gọn, bo góc nhẹ.
- Typography Segoe UI.
- DataGrid dễ đọc và có phân tách hàng.
- Icon đồng nhất.
- Hỗ trợ màn hình Full HD và laptop 1366×768.
- DPI-aware, tối ưu scale 125–150%.
- Toàn bộ giao diện sử dụng tiếng Việt.
- Định dạng ngày `dd/MM/yyyy`, tiền theo `vi-VN`.
- Không khóa UI khi xử lý tác vụ dài.

Tạo reusable styles, resource dictionaries, loading states, empty states, error notifications và confirmation dialogs.

#### Main Window

Bố cục:

Sidebar trái:
1. Tổng quan
2. Doanh nghiệp
3. Hóa đơn điện tử
4. Nhập XML Offline
5. Tờ khai thuế
6. Báo cáo Excel
7. Tích hợp MISA
8. Công việc đang chạy
9. Cài đặt

Topbar:
- Tên phân hệ hiện tại.
- Doanh nghiệp đang chọn.
- Trạng thái kết nối.
- Thông báo và tiến trình tác vụ.

Main content:
- Hiển thị nội dung theo module.
- Điều hướng nhất quán.
- Không mở nhiều cửa sổ con không cần thiết.

### 5. Module Dashboard

Thiết kế dashboard với:

- Tổng doanh nghiệp đang quản lý.
- Tổng hóa đơn đầu vào.
- Tổng hóa đơn đầu ra.
- Tổng tiền mua vào/bán ra.
- Hóa đơn cần kiểm tra.
- Tác vụ hoàn thành/thất bại.
- Lịch sử xử lý gần nhất.

Các chỉ số phải đọc từ database thực tế, theo khoảng thời gian và doanh nghiệp được chọn.

Không hiển thị số liệu giả như dữ liệu thật.

### 6. Module Quản lý Doanh nghiệp

Hoàn thiện CRUD:

- Thêm doanh nghiệp.
- Sửa thông tin.
- Xóa có xác nhận và cảnh báo dữ liệu liên quan.
- Tìm kiếm theo MST và tên.
- Hiển thị trạng thái kết nối từng portal.
- Chọn một hoặc nhiều doanh nghiệp.
- Import Excel hàng loạt.
- Export danh sách doanh nghiệp.

Thông tin:

- MST.
- Tên doanh nghiệp.
- Địa chỉ.
- Username cổng HĐĐT.
- Password cổng HĐĐT.
- Username Thuế điện tử.
- Password Thuế điện tử.
- Ngày đồng bộ cuối.
- Trạng thái kết nối.

Yêu cầu bảo mật:

- PasswordBox không lưu plain text trong SQLite.
- Sử dụng WindowsCredentialProtector hiện có.
- Không xuất mật khẩu sang Excel.
- Không lưu cookie. Token HĐĐT được giữ qua các lần mở phần mềm tới khi hết hạn (tệp `sessions.dat` riêng, mã hóa DPAPI CurrentUser, không theo bản sao lưu) và bị xóa khi cổng từ chối, khi đăng xuất hoặc xóa doanh nghiệp.
- Giữ phiên HTTP tách biệt theo doanh nghiệp và portal.

Excel Import cần:
- File mẫu có thể tải được.
- Preview dữ liệu.
- Kiểm tra MST trùng, MST không hợp lệ.
- Báo lỗi theo từng dòng.
- Cho phép bỏ qua/cập nhật bản ghi trùng.
- Import transaction an toàn.

### 7. Module Hóa đơn điện tử

Tạo giao diện hoàn chỉnh:

Bộ lọc:
- Doanh nghiệp.
- Đầu vào / Đầu ra.
- Từ ngày / Đến ngày.
- Tháng hiện tại.
- Quý hiện tại.
- Năm hiện tại.
- Trạng thái hóa đơn.
- MST đối tác.
- Số hóa đơn.

DataGrid:
- Checkbox chọn.
- Ngày hóa đơn.
- Ký hiệu.
- Số hóa đơn.
- MST bên bán.
- MST bên mua.
- Tên đối tác.
- Tiền trước thuế.
- Thuế GTGT.
- Tổng thanh toán.
- Tình trạng hóa đơn.
- Trạng thái XML/PDF.

Actions:
- Tra cứu.
- Đồng bộ.
- Tải XML đã chọn.
- Tải tất cả XML.
- Xem chi tiết.
- Mở file XML.
- Xuất Excel.
- Mở thư mục lưu trữ.

Yêu cầu:
- DataGrid virtualization.
- Pagination.
- Sort và filter.
- Multi-selection.
- Async commands.
- Progress bar.
- Cancel operation.
- Retry từng tác vụ lỗi.

Không hiển thị trạng thái "Đã tải thành công" trước khi dữ liệu thực sự được ghi và kiểm tra thành công.

#### Kết nối cổng Thuế

Repository hiện chỉ có `IInvoicePortalAdapter`; endpoint chưa được xác minh.

Không tự bịa API, token hoặc dữ liệu thành công.

Nếu có API được xác minh và phương thức truy cập được cho phép:
- Triển khai adapter thật.
- Hỗ trợ CAPTCHA do người dùng nhập.
- Xử lý token hết hạn.
- Phân trang.
- Rate limiting.
- Retry phù hợp.
- Cancel và resume.

Không tự động vượt CAPTCHA hoặc cơ chế kiểm soát truy cập.

Nếu chưa thể kết nối live:
- Hiển thị rõ "Chưa cấu hình kết nối cổng Thuế".
- Cho phép mở portal chính thức để người dùng thao tác.
- Hỗ trợ import XML đã tải về.
- Toàn bộ tính năng xử lý offline phải hoạt động.

Không dùng mock response trong luồng production.

### 8. XML Invoice Processing Engine

Triển khai `XmlInvoiceParserService`.

Tính năng:
- Chọn một file XML.
- Chọn nhiều file XML.
- Import cả thư mục, tùy chọn quét thư mục con.
- Đọc XML hóa đơn Việt Nam.
- Nhận diện schema/phiên bản được hỗ trợ.
- Xử lý namespaces.
- Trích xuất thông tin người bán/người mua.
- Ngày, ký hiệu, mẫu số, số hóa đơn.
- Tổng tiền chưa thuế, VAT và thanh toán.
- Danh sách dòng hàng hóa.
- Số lượng, đơn vị, đơn giá, thành tiền.
- Thuế suất theo từng dòng.
- Thông tin thay thế/điều chỉnh nếu có.

Yêu cầu:
- Bảo vệ XML parser chống XXE.
- Không tải external entity.
- Không thực thi script từ dữ liệu XML.
- Không tính sai tiền do parsing locale.
- Sử dụng decimal.
- Không tự suy đoán trường không có.
- Với schema chưa hỗ trợ, đánh dấu và báo lỗi rõ ràng.
- Không chỉnh sửa XML gốc.
- Lưu SHA-256.
- Phát hiện file trùng.
- Một XML lỗi không được làm hỏng toàn bộ batch.

Tạo XML test fixtures với dữ liệu giả lập đã được chú thích là dữ liệu kiểm thử.

### 9. Invoice Detail Viewer

Khi double-click vào một hóa đơn:

Hiển thị:
- Thông tin người bán.
- Thông tin người mua.
- Dữ liệu chứng từ.
- Danh sách mặt hàng.
- Tiền hàng, thuế, tổng thanh toán.
- Tình trạng hóa đơn.
- Liên kết hóa đơn gốc hoặc hóa đơn thay thế.
- Đường dẫn file XML.

Cho phép tạo HTML offline với nội dung được escape/sanitize an toàn.

Phải phân biệt rõ:
- XML gốc.
- HTML hiển thị do phần mềm sinh.
- PDF do nhà cung cấp phát hành.

Không gọi HTML tự sinh là PDF gốc.

### 10. Module Báo cáo Excel

Hoàn thiện ExportService.

Giao diện báo cáo cho phép:
- Chọn doanh nghiệp.
- Chọn khoảng thời gian.
- Chọn hóa đơn đầu vào/đầu ra.
- Chọn tất cả hoặc các hóa đơn đã tích chọn.
- Chọn thư mục xuất.
- Xem tiến trình.

Một workbook Excel có các sheet:
1. TongHop
2. ChiTietHangHoa
3. Thue0
4. Thue5
5. Thue8
6. Thue10
7. KhongChiuThue
8. KhongKeKhai
9. DieuChinhThayThe
10. CanKiemTra

Yêu cầu:
- Một hóa đơn nhiều mặt hàng phải xuất đúng từng dòng.
- Số hóa đơn và MST lưu dạng text, không mất số 0 đầu.
- Tiền là numeric, không phải chuỗi định dạng.
- Tổng hợp đúng số tiền.
- Xử lý chiết khấu, số âm, rounding.
- Không cộng trùng hóa đơn điều chỉnh/thay thế.
- Unknown status phải được đánh dấu.
- Giữ nguyên thuế suất gốc.
- Không tự kết luận điều kiện được giảm VAT chỉ từ thuế suất 8%.

Thêm kiểm thử đối soát giữa tổng hóa đơn và dòng chi tiết.

### 11. Module SQLite Persistence

Triển khai SQLite database trong:

`%LOCALAPPDATA%/VnEinvoiceManager/`

Tạo:
- Accounts.
- Credentials.
- Invoices.
- InvoiceItems.
- InvoiceRelations.
- Documents.
- TaxFilings.
- Jobs.
- AuditEvents.

Yêu cầu:
- Foreign keys.
- Unique indexes.
- Schema migration.
- WAL mode.
- Transaction.
- Account isolation.
- Không lưu dữ liệu nhạy cảm trong log.
- Backup và Restore database.
- Dữ liệu còn nguyên khi đóng/mở ứng dụng.

Lưu tài liệu theo cấu trúc:

```text
Invoices/
  {MST}/
    {Year}/
      {Month}/
        Incoming/
          XML/
          HTML/
          PDF/
        Outgoing/
          XML/
          HTML/
          PDF/
```

Sanitize tên file và path, chống path traversal.

### 12. Job Processing

Tạo background job engine:

- Import XML.
- Download XML khi có adapter hợp lệ.
- Export Excel.
- Batch process.
- Retry failed tasks.
- Cancel jobs.
- Hiển thị tiến trình từng bước.

Job status:
- Pending.
- Running.
- Completed.
- PartiallyCompleted.
- Failed.
- Cancelled.

Lưu checkpoint, hỗ trợ khôi phục job sau khi ứng dụng đóng bất thường.

Tất cả tác vụ phải hỗ trợ CancellationToken và không làm treo UI.

### 13. Các module mở rộng

Tờ khai thuế:
- Tạo giao diện danh sách hồ sơ.
- Import và quản lý tờ khai XML/PDF offline.
- Trạng thái nộp chỉ lấy từ nguồn xác thực hoặc do người dùng nhập.
- Không suy luận "chưa nộp" khi kết nối thất bại.
- Live integration chỉ triển khai sau khi xác minh API.

MISA:
- Trang quản lý mapping tài khoản kế toán.
- Mã khách hàng, nhà cung cấp, vật tư.
- Chuẩn bị Excel export mapping.
- Chỉ tuyên bố tương thích MISA SME/AMIS khi có template/schema mẫu và đã kiểm thử import.

PDF:
- Hỗ trợ merge các PDF offline với thứ tự xác định.
- PDF nhà cung cấp chỉ tải từ nguồn được xác minh/cho phép.
- Báo lỗi rõ ràng nếu không tải được.

Các phần chưa đủ điều kiện tích hợp phải được gắn trạng thái rõ ràng, không giả lập chức năng thành công.

### 14. Security & Reliability

Bắt buộc:

- Không log credentials.
- Không log Bearer Token.
- Không lưu cookie plain.
- Không lẫn dữ liệu giữa hai MST.
- HTTP timeout và cancellation.
- Error handling theo từng hóa đơn.
- Chống XML external entity.
- Chống SQL injection.
- Validate file paths.
- Không thực thi nội dung từ hóa đơn.
- Không gọi URL tùy ý nhúng trong XML.
- Audit các thao tác quan trọng.
- Không ghi đè tài liệu gốc.
- Backup database an toàn.

Xử lý lỗi phải hiển thị thông báo tiếng Việt dễ hiểu, đồng thời ghi log kỹ thuật đã loại bỏ thông tin nhạy cảm.

### 15. Testing & Acceptance Criteria

Tạo và thực thi automated tests khi môi trường cho phép.

Bắt buộc kiểm thử:

1. CRUD doanh nghiệp và dữ liệu tồn tại sau khi khởi động lại.
2. Excel import có bản ghi hợp lệ, lỗi và trùng MST.
3. DPAPI encrypt/decrypt chạy đúng trên Windows.
4. XML import một file.
5. XML import hàng loạt.
6. XML không hợp lệ không crash ứng dụng.
7. Trường thông tin thiếu được xử lý đúng.
8. Hóa đơn nhiều dòng và nhiều thuế suất.
9. Điều chỉnh/thay thế không cộng tổng sai.
10. Excel xuất đúng số dòng, giá trị và định dạng.
11. Session doanh nghiệp A không lẫn doanh nghiệp B.
12. Background job hỗ trợ cancel/retry.
13. Không tạo bản ghi trùng khi import lại.
14. Đóng/mở ứng dụng không làm mất dữ liệu.
15. Build solution Release thành công.

#### Acceptance Workflow A — Offline XML

- Khởi động ứng dụng.
- Tạo doanh nghiệp.
- Import thư mục XML.
- Hiển thị hóa đơn trong DataGrid.
- Mở chi tiết.
- Xuất báo cáo Excel.
- Kiểm tra số liệu.
- Đóng và mở lại app.
- Dữ liệu vẫn tồn tại.

#### Acceptance Workflow B — Multi Company

- Import ít nhất 20 doanh nghiệp thử nghiệm từ Excel.
- Chọn doanh nghiệp A và import hóa đơn.
- Chọn doanh nghiệp B và import hóa đơn khác.
- Dữ liệu và báo cáo của hai doanh nghiệp không bị lẫn.

#### Acceptance Workflow C — Batch & Errors

- Import một batch có cả XML hợp lệ và lỗi.
- Hiển thị progress.
- Ghi nhận thành công/thất bại.
- Hỗ trợ retry.
- Không mất file gốc.
- UI vẫn responsive.

### 16. Build & Release

Mục tiêu chạy trên Windows 10/11 x64.

Bổ sung Desktop project vào solution.

Chạy:

```powershell
dotnet restore
dotnet build -c Release
dotnet test -c Release
```

Nếu môi trường build là Windows, publish:

```powershell
dotnet publish .\src\VnEinvoice.Desktop\VnEinvoice.Desktop.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false -o .\publish\win-x64
```

Yêu cầu:
- Có file .exe chạy được.
- Bao gồm dependency cần thiết.
- Khi mở lần đầu tự tạo thư mục dữ liệu và database.
- Không cần cài SQL Server.
- Có cấu hình thư mục lưu hóa đơn.
- Có hướng dẫn backup/restore.
- Có README hướng dẫn sử dụng.
- Không hardcode đường dẫn máy phát triển.

Nếu build/publish thất bại, phải sửa lỗi và chạy lại.

Nếu môi trường không có SDK/Windows desktop build support, ghi rõ những gì chưa thể kiểm chứng, không tuyên bố release đã chạy thành công.

### 17. Quy tắc thực thi Codex

Làm việc theo thứ tự:

**Step 1:** Audit repository hiện tại, xác định phần đã có và phần thiếu.

**Step 2:** Hoàn thiện database + migrations + repositories.

**Step 3:** Hoàn thiện XML parser + Excel importer/exporter + kiểm thử.

**Step 4:** Tạo WPF Desktop project, navigation, themes, shell.

**Step 5:** Hoàn thiện UI quản lý doanh nghiệp.

**Step 6:** Hoàn thiện UI hóa đơn và XML offline.

**Step 7:** Hoàn thiện dashboard, báo cáo Excel, background jobs.

**Step 8:** Hoàn thiện tờ khai offline, PDF tools, trạng thái tích hợp MISA/portal.

**Step 9:** Chạy test, kiểm tra lỗi, build Release và publish khi có môi trường phù hợp.

**Step 10:** Cập nhật README, CHANGELOG và hướng dẫn người dùng.

Không dừng sau khi chỉ tạo XAML.

Không để button không có chức năng mà trông như đã hoạt động.

Không sử dụng dữ liệu giả trong giao diện production.

Không loại bỏ test hiện có.

Không thay đổi public contract của Core nếu không cần thiết.

Khi gặp vấn đề nhỏ, tự đưa ra lựa chọn kỹ thuật phù hợp và tiếp tục triển khai.

Nếu gặp trở ngại ngoài quyền kiểm soát như thiếu tài khoản truy cập cổng Thuế, endpoint chưa xác minh hoặc thiếu template MISA:
- Hoàn thiện mọi chức năng độc lập với trở ngại đó.
- Đánh dấu tính năng bị chặn.
- Ghi rõ lý do và bằng chứng cần bổ sung.
- Không bịa kết quả tích hợp.

### 18. Definition of Done

Công việc chỉ được coi là hoàn thành MVP offline khi:

- Có MainWindow WPF hoạt động.
- CRUD doanh nghiệp hoạt động.
- Import Excel doanh nghiệp hoạt động.
- SQLite persistence hoạt động.
- Import XML hóa đơn hoạt động.
- Xem danh sách và chi tiết hóa đơn hoạt động.
- Xuất báo cáo Excel hoạt động.
- Job progress, cancel và xử lý lỗi hoạt động.
- Tests quan trọng pass.
- Build Release thành công trên Windows.
- Có hướng dẫn chạy phần mềm.

**Kết quả cuối cùng phải báo cáo rõ:**

1. Danh sách các tính năng đã hoàn thiện.
2. Các file/project đã thêm hoặc chỉnh sửa.
3. Kết quả build và test thực tế.
4. Đường dẫn file `.exe` hoặc thư mục publish nếu đã tạo thành công.
5. Các hạn chế còn tồn tại.
6. Tình trạng kết nối cổng Thuế: đã kiểm chứng hay chưa.
7. Các bước cần thiết để chuyển từ MVP offline sang bản thương mại.

Bắt đầu thực hiện ngay trên repository hiện tại. Ưu tiên hoàn thành workflow end-to-end có thể sử dụng thật, không chỉ hoàn thiện phần nhìn.