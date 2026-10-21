# Khung kiểm thử

Dùng xUnit 2.9.2 và Microsoft.NET.Test.Sdk 18.0.1 đã có trong dự án. Phiên bản package và cấu hình test dùng chung nằm ở `tests/Directory.Build.props`; file này import cấu hình gốc để giữ Nullable, ImplicitUsings và LangVersion. Không cần thêm thư viện mock.

## Cấu trúc

| Project / Category | Phạm vi | Phụ thuộc môi trường |
| --- | --- | --- |
| `VnEinvoice.Core.Tests` / `Unit` | HTTP handler giả, session, authentication, retry, circuit breaker | .NET 10, không gọi mạng |
| `VnEinvoice.Application.Tests` / `Unit` | Validation tài khoản, phân trang | .NET 10, không WPF/SQLite/file |
| `VnEinvoice.Integration.Tests` / `Integration` | Workflow offline cũ: XML, SQLite, DPAPI, file, Excel, PDF | Windows, dữ liệu tổng hợp và thư mục tạm riêng |
| `VnEinvoice.Integration.Tests` / `UI` | Render WPF và kiểm tra binding | Windows có môi trường desktop; ảnh tại `artifacts/ui` |

Các test offline và WPF trước đây nằm trong `Application.Tests` được chuyển nguyên hành vi sang `Integration.Tests`, cùng fixture XML. Unit test Application chỉ tham chiếu project Application, không kéo theo Desktop. `dotnet test VnEinvoiceManager.sln` và `build.ps1` vẫn chạy tất cả.

## Chạy test

Từ thư mục gốc, với .NET SDK 10 theo `global.json`. Script ưu tiên `.tools/dotnet/dotnet.exe` nếu có; nếu không dùng `dotnet` trong PATH.

```powershell
# Mặc định: unit test, Release; tự restore/build
powershell -ExecutionPolicy Bypass -File .\test.ps1

# Kiểm thử offline có SQLite/file/DPAPI
powershell -ExecutionPolicy Bypass -File .\test.ps1 -Suite Integration

# WPF smoke
powershell -ExecutionPolicy Bypass -File .\test.ps1 -Suite UI

# Toàn bộ, gồm WPF
powershell -ExecutionPolicy Bypass -File .\test.ps1 -Suite All

# Một nhóm hoặc một method; filter được kết hợp với Category của suite
powershell -ExecutionPolicy Bypass -File .\test.ps1 -Filter 'FullyQualifiedName~HttpRetryPolicyTests'

# Khi đã restore sau lần thay đổi csproj gần nhất
powershell -ExecutionPolicy Bypass -File .\test.ps1 -NoRestore
```

TRX lưu ở `artifacts/tests/<Suite>/`, tên tự sinh để tránh ghi đè giữa các project. Script trả lỗi nếu lệnh test lỗi. Filter không khớp có thể được VSTest coi là thành công; luôn kiểm tra số test đã chạy. Test Explorer của IDE cũng nhận diện các project xUnit và Category.

## Viết test mới

- Đặt test vào project đúng tầng; tên `ClassTests.cs`, method `Method_Condition_ExpectedBehavior`.
- Mỗi test tạo dữ liệu riêng, theo Arrange → Act → Assert. Dùng `[Theory]`/`[InlineData]` cho các biến thể đầu vào.
- Unit test tự nhận `Category=Unit` qua `TestAssembly.cs`. Test tích hợp thêm `[Trait("Category", "Integration")]`; test WPF thêm `UI`.
- HTTP: dùng `Fakes/RecordingHttpMessageHandler.cs` với `HttpService` để không phát request thật. Authentication: dùng `Fakes/FakeAuthenticationService.cs`, chỉ khai báo callback cần cho ca test.
- Retry: inject callback `delay` ghi lại khoảng chờ và `jitter: () => 0`, không chờ 2/4/8 giây thực. Xem `HttpRetryPolicyTests`.
- Đồng thời: dùng `TaskCompletionSource` để giữ thao tác đang chạy, có cancellation/timeout bảo vệ; không dùng `Thread.Sleep` để đoán thời điểm. Xem test refresh đồng thời.
- Test file/database dùng thư mục GUID riêng, dọn trong `Dispose`/`finally` và xác minh đường dẫn trước khi xóa. Không dùng database hay tài khoản người dùng thật.
- Test phải gọi mã production và kiểm tra kết quả quan sát được. Không thêm test trống hoặc `Assert.True(true)` cho tính năng chưa triển khai.

Ví dụ thêm vào `VnEinvoice.Application.Tests`:

```csharp
using Xunit;

namespace VnEinvoice.Application.Tests;

public sealed class BranchTaxCodeTests
{
    [Fact]
    public void IsTaxCode_BranchCode_AcceptsThreeDigitSuffix()
    {
        var taxCode = "0100000001-001";

        var valid = AccountValidation.IsTaxCode(taxCode);

        Assert.True(valid);
    }
}
```

## Đối chiếu yêu cầu trong update.md

Đây là khung và bộ test khởi đầu, không phải xác nhận đã nghiệm thu toàn bộ tính năng tải online. Test thành phần không thay thế test luồng đầy đủ.

| Yêu cầu | Test hiện có / việc cần bổ sung |
| --- | --- |
| 1. Session hết hạn có refresh | `AuthenticationCoordinatorTests.EnsureAsync_ExpiredSession_UsesSupportedRefresh` |
| 2. Nhiều 401 chỉ refresh một lần | `RecoverUnauthorizedAsync_ConcurrentFailures_RefreshesOnce` kiểm tra coordinator; cần thêm luồng qua `AuthenticatedHttpClient` |
| 3. CAPTCHA làm dừng công việc | Test coordinator chuyển `HumanVerificationRequired`; cần thêm test hàng đợi pause |
| 4. Xác minh xong resume | Cần thêm test queue resume sau xác minh |
| 5. Authentication không lặp vô hạn | Test coordinator không gọi lại khi chờ xác minh; cần thêm test HTTP vẫn 401 sau refresh |
| 6. Cách ly công ty | `PerAccountBearerTokenIsNotShared`, `Logout_OnlyClearsSelectedAccountAndPortal` |
| 7–10. 502, timeout, Retry-After, cancellation | `HttpRetryPolicyTests` và `HttpServiceTests` |
| 11–12. Lỗi riêng lẻ, không xử lý lại XML hoàn tất | `OfflineWorkflowTests` kiểm tra import; cần bổ sung download online qua adapter giả |
| 13. XML hỏng | `XxeAndMalformedXmlAreRejected` |
| 14. HTML đăng nhập giả XML | Cần test riêng cho đường tải XML |
| 15. Khôi phục sau restart | Test checkpoint/persistence của import; cần test download queue |
| 16. Circuit breaker | `PortalCircuitBreakerTests` kiểm tra ngưỡng và reset; cần thêm half-open/recovery |
| 17. Giới hạn storage root | `ImmutableStorageRejectsTamperingAndTraversal` |
| 18. Giữ byte XML gốc | `BatchErrorIsolationRetryDedupAndMultiCompanyPersistence` kiểm tra byte file import |
| Phân trang đủ, không trùng/lặp | `InvoicePaginationTests` |

Các trường hợp còn thiếu nên được bổ sung cùng phần triển khai liên quan. Không dùng test bỏ qua để báo tính năng đã có. Test chỉ dùng dữ liệu tổng hợp, không xác minh tích hợp cổng Thuế thực tế.

## Kết quả kiểm tra khung

Đã chạy trên Windows với SDK .NET 10.0.401, cấu hình Release: 67 test đạt (39 Unit, 27 Integration, 1 UI), không lỗi và không bỏ qua. Lệnh mặc định `test.ps1 -NoRestore` cũng đã chạy riêng 39 Unit thành công. Đây là kết quả tại thời điểm thiết lập khung; chạy lại sau mỗi thay đổi mã.

Cập nhật 10/10/2026 sau chẩn đoán 403 và tích hợp OCR: 77 test đạt (39 Unit, 37 Integration, 1 UI), 0 failed/skipped. Có 5 ca cho luồng lấy CAPTCHA/đăng nhập/hồ sơ và 5 ca OCR; smoke test UI bao gồm thêm `QuickCompanyLoginDialog`.

Sau bổ sung dùng lại phiên: 80 test đạt (39 Unit, 40 Integration, 1 UI). Ba ca mới kiểm tra giữ phiên sau dispose dialog/cách ly doanh nghiệp, 401 không lặp xác thực và 403 không xóa token đang có.
