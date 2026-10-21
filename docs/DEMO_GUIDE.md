# VN E-Invoice Manager — Demo khách hàng

Bản demo ngày 10/10/2026, dành cho Windows 10/11 x64. Gói đã kèm .NET runtime, không cần cài .NET hay SQL Server riêng.

## Mở phần mềm

1. Giải nén toàn bộ ZIP vào một thư mục trên máy, ví dụ `Documents\VnEinvoice-Demo`.
2. Mở `VnEinvoice.Desktop.exe` trong thư mục vừa giải nén. Không chạy trực tiếp bên trong ZIP, không tách riêng file EXE khỏi các DLL đi kèm.
3. Mỗi tài khoản Windows chỉ mở một phiên ứng dụng tại một thời điểm.

Dữ liệu được lưu tại `%LOCALAPPDATA%\VnEinvoiceManager`, không nằm trong thư mục giải nén. Nếu máy đã dùng phần mềm, bản demo dùng lại dữ liệu hiện có. Để demo trên dữ liệu trống, dùng một tài khoản Windows riêng hoặc máy demo riêng; không xóa dữ liệu đang dùng.

## Kịch bản demo khoảng 5 phút

Tệp `DemoData\invoice-demo.xml` là dữ liệu tổng hợp để trình diễn, không phải hóa đơn thật và không có chữ ký số hợp lệ. Không nhập mẫu này vào kho dữ liệu nghiệp vụ đang sử dụng.

1. Vào **Doanh nghiệp → + Thêm doanh nghiệp**. Nhập MST mẫu `0100000002`, tên `DOANH NGHIỆP KIỂM THỬ B`. Không cần nhập tài khoản hay mật khẩu cổng Thuế. Chọn doanh nghiệp này trên thanh trên cùng.
2. Vào **Nhập XML Offline**, chọn `DemoData\invoice-demo.xml` trong thư mục giải nén.
3. Vào **Hóa đơn điện tử**, chọn khoảng ngày **01/10/2026–31/10/2026**, hướng **đầu vào**, nhấn **Tra cứu**. Kết quả mẫu: số hóa đơn `000001`, hai dòng hàng, tổng tiền hàng `300,50`, tiền thuế `26,04`, tổng thanh toán `326,54` VND.
4. Mở **Chi tiết** để xem mặt hàng; thử **Mở XML** và **Xem HTML offline**.
5. Vào **Báo cáo Excel**, chọn đúng khoảng ngày và hướng hóa đơn, xuất sang tên file mới. Workbook có 10 sheet, giữ số 0 đầu của MST và số hóa đơn. Chứng từ offline nằm trong nhóm cần kiểm tra.
6. Nhập lại cùng XML để trình diễn chống trùng: vẫn chỉ có một hóa đơn cho doanh nghiệp B.
7. Đóng rồi mở lại ứng dụng: doanh nghiệp và hóa đơn vẫn còn.

Tùy chọn trình diễn đa doanh nghiệp: thêm doanh nghiệp A với MST `0100000001`, chọn A và nhập cùng XML. Hóa đơn được nhận diện là **đầu ra** của A; dữ liệu được quản lý riêng với B.

## Phạm vi trình diễn

- Đã có: quản lý doanh nghiệp, nhập XML offline, tra cứu, xem chi tiết, xuất XML/Excel, lưu dữ liệu SQLite, checkpoint công việc và sao lưu database.
- Đồng bộ/tải hóa đơn hàng loạt từ cổng Thuế chưa được nghiệm thu. Nút đồng bộ hiện chưa cấu hình; không dùng luồng đăng nhập nhanh để khẳng định kết nối production đã hoàn tất.
- Chưa xác minh chữ ký số của XML. Tổng trên dashboard là giá trị chứng từ thô, không phải số kê khai thuế.
- Xuất mapping MISA là dữ liệu tham khảo, chưa xác nhận tương thích import SME/AMIS.

Đọc `HUONG_DAN.md` để xem hướng dẫn vận hành, sao lưu và khôi phục. Trong gói demo, đường dẫn khởi chạy là file `VnEinvoice.Desktop.exe` ngay cạnh tài liệu này.
