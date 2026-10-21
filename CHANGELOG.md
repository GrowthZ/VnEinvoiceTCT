# Changelog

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
