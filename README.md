# VN E-Invoice Manager

Ứng dụng Windows WPF .NET 10 quản lý hóa đơn điện tử đa doanh nghiệp theo hướng offline. Đây là sản phẩm độc lập, không liên quan hoặc sử dụng mã nguồn CTPro.

## Chạy bản đã đóng gói

Mở **`publish/win-x64/VnEinvoice.Desktop.exe`** trên Windows 10/11 x64. Giữ nguyên toàn bộ thư mục publish. Bản self-contained có runtime và dependency, không cần SQL Server hoặc cài .NET riêng.

Lần đầu mở sẽ tự tạo `%LOCALAPPDATA%/VnEinvoiceManager/`. Xem [hướng dẫn sử dụng, backup/restore](docs/USER_GUIDE.md).

## Đã triển khai

- WPF/MVVM, DI/Hosting, 9 phân hệ tiếng Việt, light theme teal/navy, cấu hình DPI PerMonitorV2.
- CRUD doanh nghiệp; mật khẩu DPAPI; Excel template, preview, lỗi từng dòng, xử lý MST trùng, import transaction, export không có mật khẩu.
- SQLite/Dapper, migration, WAL, foreign keys, chống trùng, tách AccountId, audit; dữ liệu tồn tại sau khi khởi động lại.
- Import XML file/batch/thư mục; parser chống XXE, namespace, decimal, SHA-256, không sửa file gốc; lỗi schema/MST/money rõ ràng.
- Danh sách hóa đơn lọc, phân trang 100 dòng, tích chọn, chi tiết, HTML offline escape, mở XML, xuất bản sao XML đã kiểm tra hash.
- Báo cáo MiniExcel 10 sheet, giữ số 0 đầu, numeric money, dòng hàng và thuế suất gốc, phân loại cần kiểm tra/điều chỉnh/thay thế.
- Dashboard từ dữ liệu thực; job XML có checkpoint, cancel, retry và phục hồi sau khi bị ngắt; job Excel ghi trạng thái.
- Tờ khai XML/PDF offline, trạng thái người dùng; mapping MISA và Excel tham khảo; ghép PDF offline theo thứ tự.
- Backup/restore database, thư mục tài liệu cấu hình được, thông báo lỗi tiếng Việt và log không chứa dữ liệu nhạy cảm.

## Build, test, publish

Cần Windows với SDK .NET 10; Visual Studio cần bản hỗ trợ .NET 10 và workload desktop. Repository có `global.json`; không hạ target framework.

```powershell
dotnet restore
dotnet build -c Release
dotnet test -c Release
dotnet publish .\src\VnEinvoice.Desktop\VnEinvoice.Desktop.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false -o .\publish\win-x64
```

Máy triển khai ban đầu chỉ có SDK 9. SDK 10.0.401 đã được tải từ Microsoft vào `.tools/dotnet`, không đổi SDK hệ thống. Script dưới đây tự dùng SDK local nếu có, nếu không dùng `dotnet` trong PATH:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1 -Publish
```

`ExecutionPolicy Bypass` chỉ áp dụng cho tiến trình chạy script. SDK/package cache local và publish được bỏ qua trong `.gitignore`. Nếu sao chép source sang máy khác, cài SDK 10 trước khi build.

Kết quả thực tế và ma trận nghiệm thu nằm trong [docs/IMPLEMENTATION_STATUS.md](docs/IMPLEMENTATION_STATUS.md). Bộ test dùng dữ liệu giả lập có chú thích, không đưa fixture vào dữ liệu production. Test WPF render các trang/dialog vào `artifacts/ui` và kiểm tra lỗi binding.

## Cấu trúc

| Project | Trách nhiệm |
| --- | --- |
| `VnEinvoice.Core` | Models, HTTP session độc lập theo AccountId, DPAPI, contract portal sẵn có |
| `VnEinvoice.Application` | Validation, contract storage/parser, job coordinator/checkpoint |
| `VnEinvoice.Infrastructure` | SQLite/Dapper, XML, MiniExcel, file bất biến, HTML/PDF |
| `VnEinvoice.Desktop` | WPF, ViewModels, dialogs, theme, composition root |
| `VnEinvoice.Core.Tests` | Unit test HTTP, session/authentication, retry và circuit breaker |
| `VnEinvoice.Application.Tests` | Unit test validation và phân trang, không phụ thuộc WPF/SQLite |
| `VnEinvoice.Integration.Tests` | Workflow offline, database/security/Excel/XML/PDF và WPF smoke |

Chạy unit test: `powershell -ExecutionPolicy Bypass -File .\test.ps1`.
Chạy toàn bộ: `powershell -ExecutionPolicy Bypass -File .\test.ps1 -Suite All`.
Xem [hướng dẫn viết và chạy test](docs/TESTING.md) để lọc test và mở rộng các kịch bản trong `update.md`.

## Giới hạn cần hiểu trước khi sử dụng

Kết nối cổng HĐĐT dùng các route quan sát từ frontend chính thức (xem [API_VERIFICATION](docs/API_VERIFICATION.md)), không phải API tích hợp được công bố. Người dùng tự nhập CAPTCHA mỗi lần đăng nhập. Module **Tải hóa đơn cổng Thuế** tải danh sách, XML và PDF theo bản "In hóa đơn" của cổng (cần Microsoft Edge để in PDF).

XML hỗ trợ cấu trúc DLHDon 2.0.0/2.0.1/2.1.0 và VND; chưa kiểm chứng XSD/chữ ký số, chưa có bộ hóa đơn thật đã ẩn thông tin để nghiệm thu. Trường số thiếu được giữ dấu thiếu và xuất ô trống. Tình trạng offline giữ chưa xác minh, không tự suy là hóa đơn gốc hợp lệ.

Giá trị dashboard là tổng chứng từ thô; **không phải số kê khai**. `CanKiemTra` và `DieuChinhThayThe` phải được đối soát. HTML sinh bởi phần mềm không phải PDF gốc nhà cung cấp. Thuế suất 8% không chứng minh quyền giảm VAT.

MISA chỉ có mapping/Excel tham khảo; chưa tuyên bố tương thích SME/AMIS. Cần template/schema theo phiên bản và kiểm thử import. Danh sách hóa đơn hiện lọc trong RAM, sort trên trang; chưa benchmark dữ liệu lớn. Hủy bước ghi Excel chờ bước ghi kết thúc trước khi bỏ file tạm.

DPAPI chỉ giải mã bằng tài khoản Windows đã lưu. Backup đầy đủ cần cả database, settings và thư mục tài liệu; restore database không tự di chuyển XML/PDF. Không dùng SQLite trên ổ mạng cho nhiều người cùng sửa.

## Tài liệu

- [Hướng dẫn sử dụng](docs/USER_GUIDE.md)
- [Kịch bản demo khách hàng](docs/DEMO_GUIDE.md)
- [Tự điền CAPTCHA (đọc SVG, dự phòng OCR)](docs/CAPTCHA_OCR.md)
- [Trạng thái triển khai và nghiệm thu](docs/IMPLEMENTATION_STATUS.md)
- [Kiến trúc](docs/ARCHITECTURE.md)
- [Backlog](docs/BACKLOG.md)
- [Điều kiện xác minh API](docs/API_VERIFICATION.md)
- [Changelog](CHANGELOG.md)
