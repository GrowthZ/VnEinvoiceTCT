using System.IO;
using OpenCvSharp;
using VnEinvoice.Application;
using VnEinvoice.Core.Models;
using VnEinvoice.Desktop;
using VnEinvoice.Infrastructure;
using Xunit;

namespace VnEinvoice.Integration.Tests;

[Trait("Category", "Integration")]
public sealed class CaptchaOcrTests
{
    [Fact]
    public async Task RecognizeAsync_CleanText_ReadsWithPackagedNativeLibrariesAndModel()
    {
        using var image = new Mat(80, 360, MatType.CV_8UC3, Scalar.White);
        Cv2.PutText(image, "ABC123", new Point(20, 58), HersheyFonts.HersheySimplex, 1.8, Scalar.Black, 3, LineTypes.AntiAlias);

        var result = await new CaptchaOcrService().RecognizeAsync(image.ToBytes(".png"), default);

        Assert.Equal("ABC123", result.Text);
        Assert.InRange(result.Confidence, 0, 1);
    }

    [Fact]
    public async Task RecognizeAsync_Cancelled_DoesNotStartRecognition()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new CaptchaOcrService().RecognizeAsync([], cancellation.Token));
    }

    [Theory]
    [InlineData("ABC123", false, 0.8f, "ABC123")]
    [InlineData("", false, 0.8f, "")]
    [InlineData("", true, 0.8f, "")]
    [InlineData("WRONG1", false, 0f, "")]
    [InlineData("WRONG1", false, 0.49f, "")]
    [InlineData("ABC123", false, 0.5f, "ABC123")]
    public async Task RefreshCaptcha_OcrResultOrFailure_LeavesManualLoginAvailable(string suggestion, bool fail, float confidence, string expectedAnswer)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                var portal = new FakePortal();
                var account = new AccountProfile { TaxCode = "0100000001", BusinessName = "Synthetic company", Credentials = [new() { Portal = TaxPortalKind.EInvoice, EncryptedPassword = "synthetic-ciphertext" }] };
                using var vm = new CaptchaLoginViewModel(portal, account, new FakeOcr(suggestion, fail, confidence));

                vm.RefreshCaptchaCommand.ExecuteAsync(null).GetAwaiter().GetResult();

                Assert.NotNull(vm.CaptchaImage);
                Assert.Equal(expectedAnswer, vm.CaptchaAnswer);
                Assert.False(vm.IsBusy);
                Assert.Equal(0, portal.LoginCalls);
                if (confidence < 0.5f)
                {
                    Assert.False(vm.LoginCommand.CanExecute(null));
                    Assert.Contains("độ tin cậy thấp", vm.Message);
                }
                vm.CaptchaAnswer = "EDITED";
                Assert.True(vm.LoginCommand.CanExecute(null));
                if (fail) Assert.Contains("nhập mã trong ảnh", vm.Message);
                completion.SetResult();
            }
            catch (Exception ex) { completion.SetException(ex); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        await completion.Task.WaitAsync(TimeSpan.FromSeconds(15));
    }

    [Fact]
    public async Task RefreshCaptcha_PortalSvg_FillsSolvedTextWithoutOcr()
    {
        var svg = SvgCaptchaSolverTests.Samples().First();
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                var portal = new FakePortal((string)svg[1]);
                var account = new AccountProfile { TaxCode = "0100000001", BusinessName = "Synthetic company", Credentials = [new() { Portal = TaxPortalKind.EInvoice, EncryptedPassword = "synthetic-ciphertext" }] };
                var ocr = new FakeOcr("WRONG1", false, 1f);
                using var vm = new CaptchaLoginViewModel(portal, account, ocr);

                vm.RefreshCaptchaCommand.ExecuteAsync(null).GetAwaiter().GetResult();

                Assert.Equal((string)svg[0], vm.CaptchaAnswer);
                Assert.Equal(0, ocr.Calls);
                Assert.Equal(0, portal.LoginCalls);
                Assert.True(vm.LoginCommand.CanExecute(null));
                completion.SetResult();
            }
            catch (Exception ex) { completion.SetException(ex); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        await completion.Task.WaitAsync(TimeSpan.FromSeconds(15));
    }

    private sealed class FakeOcr(string text, bool fail, float confidence) : ICaptchaOcrService
    {
        public int Calls { get; private set; }
        public Task<CaptchaOcrResult> RecognizeAsync(byte[] png, CancellationToken ct)
        {
            Calls++;
            Assert.NotEmpty(png);
            return fail ? Task.FromException<CaptchaOcrResult>(new DllNotFoundException("Synthetic missing OCR runtime"))
                : Task.FromResult(new CaptchaOcrResult(text, confidence));
        }
    }

    private sealed class FakePortal(string svg = "<svg viewBox=\"0,0,200,40\"><path d=\"M10 10 L30 10 L30 30 Z\" fill=\"#000\"/></svg>") : ICompanyLoginPortal
    {
        public int LoginCalls { get; private set; }
        public Task<CompanyLoginCaptcha> GetCaptchaAsync(CancellationToken ct) => Task.FromResult(
            new CompanyLoginCaptcha("synthetic-key", svg));
        public Task<PortalCompanyProfile> LoginAsync(string username, string password, string captchaKey, string captchaAnswer, CancellationToken ct)
        {
            LoginCalls++;
            throw new InvalidOperationException("OCR must not submit a login request.");
        }
        public void PreserveSession(Guid accountId) => throw new NotSupportedException();
        public void Dispose() { }
    }
}
