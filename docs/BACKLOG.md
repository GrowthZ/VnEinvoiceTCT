# Implementation backlog (gắn với 5 module)

## P0 — MVP kế toán dùng offline & hóa đơn

| ID | Module | Story | Hoàn thành khi |
| --- | --- | --- | --- |
| ACC-01 | 1 | CRUD danh sách công ty | Validate MST, duplicate policy, thêm/sửa/xóa có confirm |
| ACC-02 | 1 | Excel bulk import | Preview, báo lỗi theo dòng, đếm thành công/thất bại |
| ACC-03 | 1 | Password DPAPI | Không lưu plain, clear session/logout, không export bí mật |
| INV-01 | 2 | Kết nối portal được cho phép | Endpoint/schema đã xác minh, login CAPTCHA thủ công/được hỗ trợ |
| INV-02 | 2 | Tra cứu theo ngày đầu vào/đầu ra | Hỗ trợ phân trang, progress, cancel, từng AccountId |
| INV-03 | 2 | Batch XML | Checkpoint, retry lỗi tạm thời, SHA-256, không tải lại file nguyên vẹn |
| INV-04 | 2 | HTML hiển thị offline | Tạo bản render, cảnh báo không phải bản gốc từ NCC |
| RPT-01 | 4 | Parse XML | Hỗ trợ nhiều schema + các mẫu thực tế có test |
| RPT-02 | 4 | Excel summary/detail | Sheet tổng hợp, dòng hàng, grouping thuế suất |
| RPT-03 | 4 | Thay thế/điều chỉnh | Quan hệ hóa đơn gốc, cờ loại trừ khỏi tổng hợp mù |
| CORE-01 | Cross | Job processor + SQLite | Resumable job, migration, backup, audit |
| UI-01 | Cross | WPF MVVM | Companies, E-Invoice, Batch, Reports, Settings |

## P1 — Mở rộng thương mại

| ID | Module | Story | Rủi ro/ghi chú |
| --- | --- | --- | --- |
| INV-05 | 2 | Tải PDF NCC | Đã làm 28/11/2026: WebView2 tra cứu có người dùng hỗ trợ (M-Invoice, Viettel, VNPT, MISA) + gắn PDF tay. Còn: thêm NCC theo thống kê, nhập từ email |
| INV-06 | 2 | Cảnh báo MST/địa chỉ | Có dữ liệu chính thức + timestamp, tránh kết luận tuyệt đối |
| TAX-01 | 3 | Danh sách hồ sơ đã nộp | Đã làm 28/11/2026: dichvucong "Tra cứu hồ sơ đã nộp trên DVC" (GdtEtaxPortal, từ 0.7.0; trước đó SSO eTax) |
| TAX-02 | 3 | Batch XML/PDF tờ khai | Đã làm 28/11/2026: XML tờ khai (giải nén zip hồ sơ) + thông báo, lưu theo năm/mã hồ sơ, bỏ qua tệp đã có |
| TAX-03 | 3 | Excel trạng thái tờ khai | Đã làm 28/11/2026: trạng thái nguyên văn cổng + thời điểm tra cứu; lỗi không ghi đè |
| RPT-04 | 4 | Phụ lục giảm VAT | Rules engine theo hiệu lực thời gian và danh mục ngoại lệ |
| INT-01 | 5 | Mapping MISA SME | Template thực tế, mapping tài khoản/đối tượng, dry-run |
| INT-02 | 5 | MISA AMIS import | Phụ thuộc kênh tích hợp được cấp quyền/hỗ trợ |
| INT-03 | 5 | XML → Excel offline | Chạy không cần đăng nhập cổng Thuế |
| INT-04 | 5 | Merge PDF | Lựa chọn sắp xếp, password-protected PDF error handling |

## Release logic

1. **Phase 1 (đã tạo code)**: models, account-scoped HttpService, security, tests scaffolding.
2. **Phase 2**: repository SQLite, offline XML parser, Excel, bộ hóa đơn test đã ẩn PII.
3. **Phase 3**: WPF MVVM, account list, offline actions, jobs.
4. **Phase 4**: portal adapters sau xác minh endpoint/được cấp quyền.
5. **Phase 5**: hồ sơ thuế, NCC PDF, MISA, business rules, licensing/updater.

Cập nhật 09/10/2026: đã triển khai phase 2–3 và các phần offline tờ khai, mapping, PDF ở phase 5. Phase 4/live, xác minh chữ ký số và tương thích MISA còn chờ điều kiện tích hợp. Chi tiết nghiệm thu trong IMPLEMENTATION_STATUS.md.
