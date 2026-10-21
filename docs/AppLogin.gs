/**
 * Kiểm tra đăng nhập phần mềm VN E-Invoice Manager bằng Google Sheet.
 *
 * Cài đặt:
 * 1. Tạo Google Sheet, đổi tên tab thành "Users". Dòng 1 là tiêu đề, mỗi dòng sau là một người dùng:
 *      A: Tên đăng nhập | B: Mật khẩu | C: Hết hạn (ngày, để trống = không hạn) | D: Đăng nhập gần nhất (script tự ghi)
 *    Các cột từ E trở đi (họ tên, ghi chú…) tùy ý. Định dạng cột B là "Văn bản thuần" để mật khẩu số không mất số 0 đầu.
 * 2. Trong Sheet: Tiện ích mở rộng > Apps Script, dán toàn bộ file này, bấm Lưu.
 * 3. Triển khai > Tùy chọn triển khai mới > Loại: Ứng dụng web.
 *    Thực thi với tư cách: Tôi. Người có quyền truy cập: Bất kỳ ai. Cấp quyền khi được hỏi.
 * 4. Chép URL kết thúc bằng /exec vào AppLogin.ServiceUrl (src/VnEinvoice.Desktop/LoginDialog.xaml.cs) rồi build lại.
 *    Sửa script sau này: Triển khai > Quản lý triển khai > Sửa > Phiên bản mới (giữ nguyên URL).
 *
 * Chưa có tab "Users" hoặc tab chưa có tài khoản nào: phần mềm mở luôn, không hỏi đăng nhập.
 * Khóa một người: xóa dòng hoặc đặt "Hết hạn" là ngày đã qua; có hiệu lực từ lần mở phần mềm tiếp theo.
 * Mật khẩu lưu dạng rõ trong Sheet: chỉ chia sẻ Sheet cho quản trị viên.
 */
function doGet(e) {
  var sheet = SpreadsheetApp.getActiveSpreadsheet().getSheetByName('Users');
  var rows = sheet ? sheet.getDataRange().getValues() : [];
  // Chưa có tab "Users" hoặc chưa có tài khoản nào: không cần đăng nhập.
  if (!rows.slice(1).some(function (r) { return String(r[0]).trim(); })) return reply(true, '');

  var req = e.parameter;
  var user = String(req.username || '').trim().toLowerCase();
  if (!user || !req.password) return reply(false, 'Nhập tên đăng nhập và mật khẩu.'); // dòng trống trong Sheet không được khớp
  var cache = CacheService.getScriptCache(), failKey = 'fail:' + user;
  var fails = Number(cache.get(failKey) || 0);
  if (fails >= 5) return reply(false, 'Sai mật khẩu quá 5 lần. Thử lại sau 15 phút.');

  var today = new Date(); today.setHours(0, 0, 0, 0);
  for (var i = 1; i < rows.length; i++) {
    if (String(rows[i][0]).trim().toLowerCase() !== user || String(rows[i][1]) !== String(req.password)) continue;
    if (rows[i][2] instanceof Date && rows[i][2] < today) return reply(false, 'Tài khoản đã hết hạn. Liên hệ quản trị viên.');
    sheet.getRange(i + 1, 4).setValue(new Date());
    cache.remove(failKey);
    return reply(true, '');
  }
  cache.put(failKey, String(fails + 1), 900);
  return reply(false, 'Sai tên đăng nhập hoặc mật khẩu.');
}

function reply(ok, message) {
  return ContentService.createTextOutput(JSON.stringify({ ok: ok, message: message })).setMimeType(ContentService.MimeType.JSON);
}
