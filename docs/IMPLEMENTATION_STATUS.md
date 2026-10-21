# Trạng thái triển khai MVP — 09/10/2026

## Phạm vi

Đã xây dựng trên Core sẵn có, không thay public contracts Core và không loại bỏ test cũ. Thêm Application, Infrastructure, Desktop và Application.Tests vào solution. Không có Git metadata trong workspace khi bắt đầu; không tạo commit.

| Yêu cầu | Kết quả / phạm vi kiểm chứng |
| --- | --- |
| WPF shell 9 phân hệ | XAML + ViewModels + commands thực; smoke render các trang/dialog và kiểm tra binding |
| CRUD và restart | Test transaction, duplicate rollback, đọc lại bằng instance database mới, delete |
| Excel doanh nghiệp | Test 20 doanh nghiệp, dòng sai/trùng, skip/update, không export password |
| DPAPI | Protect/unprotect chạy trên Windows, SQLite lưu ciphertext |
| XML đơn/batch | Test namespace/no namespace, hướng hóa đơn, nhiều dòng/thuế suất, schema lạ, thiếu trường, số sai locale, XXE |
| Tách doanh nghiệp | Cùng XML nhập theo AccountId khác nhau được quản lý riêng; XML không khớp MST bị từ chối |
| Job cancel/retry/recover | Checkpoint từng file; không thêm bản ghi trùng khi tiếp tục; XML lỗi không ngắt cả batch |
| Excel | 10 sheet, số hóa đơn/MST text, tiền numeric, đối soát tổng chi tiết, cờ unknown/related |
| Tài liệu | SHA-256, immutable save, chặn tên traversal, HTML escape/CSP; PDF merge kiểm tra thứ tự |
| Backup/restore | SQLite backup API, integrity/version/foreign-key/table checks, bản sao trước restore |
| Tờ khai và mapping | Lưu/đọc lại theo doanh nghiệp, trạng thái do người dùng, Excel mapping tham khảo |
| HTTP Core | Giữ tests token isolation/retry/host restriction; chưa có adapter production |

## Giới hạn đã công bố

- Schema parser được kiểm thử bằng fixture tổng hợp. Cần mẫu XML thật đã ẩn thông tin của từng nhà cung cấp và các phiên bản mới để mở rộng; chưa xác minh chữ ký số.
- XML không chứng minh tình trạng mới nhất. Các bản offline được gắn cần kiểm tra; không tự cộng chứng từ thay thế/điều chỉnh vào tổng kê khai. Dashboard ghi rõ tổng giá trị XML thô.
- Hướng hóa đơn được nhận diện từ MST; trường hợp người mua/bán cùng MST cần đối soát thủ công. MVP chỉ VND.
- Pagination 100 dòng hiển thị; dữ liệu hóa đơn của doanh nghiệp vẫn được đọc vào RAM, sắp xếp DataGrid trong trang. Chưa benchmark kho hàng trăm nghìn hóa đơn.
- Batch XML retry theo file; export Excel lỗi chạy lại từ trang Báo cáo. Hủy trong bước MiniExcel ghi workbook có hiệu lực sau khi writer trả về.
- Restore database giữ đường dẫn tài liệu; người dùng cần phục hồi cả thư mục đúng vị trí. Chưa có gói backup ZIP tự gom file, installer, auto-update, licensing hoặc phân quyền nhiều người.
- Test WPF xác nhận tạo/render và bindings; không thay thế toàn bộ nghiệm thu thủ công trên màn hình thật ở mọi DPI/thiết bị.

## Tích hợp bị chặn bởi dữ liệu ngoài repository

**Cổng Thuế:** chưa có endpoint/schema/request-response được xác minh hoặc tài khoản được phép kiểm thử. Không gọi các route giả định trong tài liệu. Cần tài liệu chính thức/cho phép truy cập, tenant thử nghiệm, bằng chứng tách session theo doanh nghiệp và portal, quy trình CAPTCHA thủ công, token expiry, pagination và rate limiting.

**MISA:** chưa có template/schema theo phiên bản SME/AMIS. Cần file mẫu, mapping được kế toán duyệt và round-trip import đối soát trước khi tuyên bố tương thích.

**PDF nhà cung cấp:** chỉ ghép file có sẵn, chưa download live. Cần nguồn/API được xác minh và quyền truy cập.

## Các bước để phát hành thương mại

1. Nghiệm thu bộ XML thật đã ẩn thông tin; bổ sung schema adapters/XSD/chữ ký số và bộ trường hợp nghiệp vụ được kế toán ký duyệt.
2. Hoàn thành API verification và test E2E được phép; mỗi portal dùng session/service riêng, không chia sẻ credential/token.
3. Kiểm thử import MISA bằng template đúng phiên bản; thêm quy tắc liên kết và đối soát được duyệt thay vì suy đoán từ XML thiếu dữ liệu.
4. Benchmark và chuyển lọc/phân trang xuống SQLite; kiểm thử crash/disk-full, DPI 125–150%, kho dữ liệu lớn, recovery trên máy khác.
5. Đóng gói installer ký số, chính sách backup/vận hành, updater, kiểm soát truy cập và quy trình hỗ trợ.

## Kết quả thực tế trên Windows x64

- SDK local: **10.0.401**; giữ target .NET 10/C# 14.
- `dotnet restore`: thành công.
- `dotnet build -c Release --no-restore`: **0 warning, 0 error**.
- `dotnet test -c Release --no-build`: **31/31 passed**, 0 failed, 0 skipped (3 Core + 28 Application/Infrastructure/WPF).
- `dotnet publish ... -r win-x64 --self-contained true -p:PublishSingleFile=false`: thành công.
- File chạy: `publish/win-x64/VnEinvoice.Desktop.exe` (162.816 bytes); cần giữ các DLL/runtime bên cạnh.
- Chạy thử bản publish: cửa sổ **VN E-Invoice Manager** xuất hiện, đóng bằng CloseMainWindow, **exit code 0**.
- SHA-256 exe: `6C494D2F6C8FC15C4C162A6FE34AAA660FDC687F28605EB1842BA449088FEEE3`.
- Test reports: `tests/VnEinvoice.Core.Tests/TestResults/release-tests.trx`, `tests/VnEinvoice.Application.Tests/TestResults/release-tests.trx`.
- Ảnh render: `artifacts/ui/page-0.png` đến `page-8.png`, cùng AccountDialog/InvoiceDialog/ImportPreviewDialog. Dữ liệu ví dụ chỉ nằm trong test.

Source chính thêm: `src/VnEinvoice.Application/{Contracts,AccountValidation,JobRunner}.cs`; `src/VnEinvoice.Infrastructure/{WorkspaceDatabase,FileStorage,XmlInvoiceParserService,ExcelService,DocumentService}.cs`; Desktop App/MainWindow/MainViewModel, 3 dialogs, Themes/Light.xaml và app.manifest. Thêm fixture và tests dưới `tests/VnEinvoice.Application.Tests`. Cập nhật solution, Directory.Build.props, build.ps1, .gitignore, README, CHANGELOG và tài liệu kiến trúc/backlog/hướng dẫn.
