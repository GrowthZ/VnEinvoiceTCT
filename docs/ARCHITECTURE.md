# Technical architecture — VN E-Invoice Manager

## 1. Định hướng

- Windows desktop local-first (một máy kế toán có thể phục vụ nhiều pháp nhân).
- Target hiện tại: .NET 10 LTS (`net10.0`) cho Core và Tests; WPF dùng `net10.0-windows` + `UseWPF` trong project riêng.
- Tách UI khỏi domain và infrastructure; dễ chuyển đổi WPF -> WinUI/web nếu cần mà không viết lại core nghiệp vụ.
- Tách dữ liệu theo `AccountId` trên **mọi** model, job, storage path và log.
- Sử dụng các connector/adapter được phép truy cập; không thiết kế dựa vào giả định API nội bộ không thay đổi.
- Không tự động hạch toán hóa đơn thay thế, điều chỉnh hay hóa đơn có rủi ro mà chưa được người dùng duyệt.

## 2. Cấu trúc hướng đích

```text
VN E-Invoice Manager (WPF desktop)
  │
  ├─ Accounts (MST, credentials, Excel importer)
  ├─ E-Invoice (list/search/sync/XML/PDF)
  ├─ Tax Filings (submitted returns + archive)
  ├─ Reports (sheet summary/detail/tax buckets/replacements)
  └─ Integration (MISA/AMIS mapping, offline XML/PDF)
  │
  ▼
Application commands + background job coordinator
  │
  ├─ IInvoicePortalAdapter  ─ HTTP session isolation per AccountId
  ├─ ITaxFilingAdapter      ─ independent portal session
  ├─ IProviderPdfAdapter    ─ whitelist of supplier hosts
  ├─ IXmlInvoiceParser      ─ secure parsing + version detection
  ├─ IExcelReportExporter   ─ reproducible reports
  ├─ IRiskCheckService      ─ source/time/evidence + review states
  └─ IMisaExporter          ─ template versioning + human review
  │
  ▼
SQLite (metadata, job checkpoints, links) + encrypted credentials
File system (original raw XML immutable; derived PDF/HTML/Excel)
```

**Đã triển khai offline (09/10/2026):** Models + HttpService + DPAPI; Application jobs/validation; Infrastructure SQLite/XML/Excel/HTML/PDF; Desktop WPF/MVVM. Xem IMPLEMENTATION_STATUS.md và USER_GUIDE.md để biết giới hạn. Adapters live vẫn chưa được xác minh.

## 3. Database schema đề xuất

| Table | Core columns | Rules |
| --- | --- | --- |
| accounts | id PK, tax_code, name, registered_address | Unique normalized tax_code per workspace |
| account_credentials | id, account_id FK, portal, login_name, encrypted_secret | Không lưu password plain, không export |
| invoices | id PK, account_id FK, origin, portal_document_id, invoice_key, status, seller_tax_code, buyer_tax_code, issue_date, totals | Unique (account_id, origin, portal_document_id), hỗ trợ duplicate logic |
| invoice_items | id, invoice_id FK, line_no, name, qty, price, tax_rate, net, vat | Giữ nguyên text thuế suất từ XML |
| invoice_relations | id, account_id, source_invoice_id, target_invoice_id, relation_type | Graph: adjusted/replaced/cancelled, bản gốc bất biến |
| tax_filings | id, account_id, declaration_code, period, source, status, submitted_at | Không suy trạng thái từ thiếu file |
| documents | id, account_id, invoice_id nullable, kind, local_path, sha256, source, downloaded_at | Chống trùng/hash; track provenance |
| jobs | id, account_id, type, status, cursor, completed, failed, started_at, finished_at | Retry/continue, không tải lại toàn bộ |
| audit_events | id, account_id, actor, event, created_at, correlation_id | Không bao giờ log password/token/PII tùy tiện |

Use SQLite WAL with safe transactional writes, backup/restore and future schema migrations. For multi-user teamwork, SQLite on a shared network folder is **not** the intended architecture; add server + authorization instead.

## 4. Dữ liệu gốc, xử lý lặp lại

- Key chống trùng ưu tiên ID nguồn + pháp nhân + loại đầu vào/đầu ra. Trường hợp ID nguồn thay đổi: phát hiện fingerprint ký hiệu + số hóa đơn + MST bên bán + năm phát hành, sau đó yêu cầu đối soát, không ghi đè mù.
- Dữ liệu XML gốc lưu immutable + SHA-256. HTML/Excel/PDF có thể sinh hoặc tải riêng và ghi rõ nguồn; HTML tự sinh **không phải PDF gốc do nhà cung cấp ký/phát hành**.
- Định dạng thư mục đề xuất: `CompanyTaxCode/YYYY/MM/Incoming|Outgoing/XML|PDF|HTML`; tên file chỉ chữ/số/gạch dưới/gạch ngang sau khi sanitize. Chặn path traversal.
- Tải batch có checkpoint; mỗi hóa đơn xử lý độc lập, thất bại hóa đơn nào đánh dấu lỗi hóa đơn đó.

## 5. Trạng thái hóa đơn & quy tắc thuế

- `Unknown`, `Original`, `Replaced`, `Adjusted`, `Cancelled` được xác định từ metadata + XML + nguồn đáng tin cậy; cho phép `Unknown` thay vì suy đoán.
- Báo cáo phải xác định liên hệ hóa đơn điều chỉnh/thay thế, không tự động cộng mọi hóa đơn vào doanh thu/chi phí.
- Nhóm thuế suất 0/5/8/10/KCT/KKKNT là **nhãn hiển thị**, không phải toàn bộ quy tắc kê khai.
- Điều kiện giảm VAT 2% phải được áp dụng theo **ngày hiệu lực + nhóm hàng/dịch vụ + ngoại lệ**, không được suy chỉ từ thuế suất 8%.
- Cảnh báo rủi ro MST và địa chỉ phải có nguồn, timestamp truy vấn và trạng thái `NeedsReview`; việc sai khác địa chỉ có thể do chuẩn hóa tên đường/sáp nhập địa giới.

## 6. Quy trình nghiệp vụ

1. Nhập danh sách doanh nghiệp bằng Excel: MST + tên + optional login; validate MST, chống trùng, mã hóa bí mật ngay khi import.
2. Kế toán chọn một/một nhóm doanh nghiệp; xác thực với cổng nguồn theo phương thức được phép; thử trước với tenant thử nghiệm được cấp quyền.
3. Chọn ngày, loại hóa đơn; truy vấn phân trang; lưu metadata vào DB và diff so với đợt trước.
4. Job queue tải XML gốc có giới hạn tốc độ, checkpoint, tự retry lỗi tạm thời, riêng lỗi AUTH/CAPTCHA yêu cầu thao tác người dùng.
5. Parse XML an toàn, so sánh tổng tiền, tình trạng điều chỉnh, liên hệ hóa đơn gốc.
6. Tạo Excel tổng hợp, chi tiết sản phẩm, theo thuế suất, danh sách rủi ro; xuất MISA theo template phiên bản phù hợp.
7. Lưu báo cáo kèm tên quy tắc/timestamp; hỗ trợ phục hồi jobs khi khởi động lại.

## 7. Tiêu chí nghiệm thu MVP

- **Tách tài khoản:** request của A không gửi bearer/cookie của B; chạy song song 50–100 doanh nghiệp không lẫn dữ liệu.
- **Đọc dữ liệu:** bộ fixture XML đủ case có/không namespaces, XML sai, hóa đơn thay thế/điều chỉnh, số tiền âm/chiết khấu, multi-tax.
- **Độ bền:** ngắt kết nối giữa batch rồi khôi phục; retry không gửi lại POST đăng nhập; không mất tài liệu XML nguyên bản.
- **Excel:** kiểm tra cộng dồn, số dòng hóa đơn, thuế suất, tổng tiền, rounding và bộ test mẫu đã được kế toán ký xác nhận.
- **Bảo mật:** không có secret plain trong DB/zip/log, audit quyền truy cập, kiểm tra path traversal, XXE, rò cookie.
- **Kết nối live:** chỉ pass khi có endpoint/payload được xác minh, tài khoản thử nghiệm được phép, test CAPTCHA/timeout/logout/đổi mật khẩu và không vi phạm hạn mức/điều khoản hệ thống.
