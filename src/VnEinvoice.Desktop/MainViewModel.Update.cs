using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace VnEinvoice.Desktop;

public partial class MainViewModel
{
    private Action? restartToUpdate;
    [ObservableProperty] private string? updateVersion;
    public string AppVersionText => "Phiên bản " + AppUpdater.CurrentVersionText;
    public string UpdateButtonText => "Cập nhật lên " + UpdateVersion;
    public bool HasUpdate => UpdateVersion is not null;

    /// <summary>The new version is downloaded: offer an immediate restart; otherwise it installs when the app closes.</summary>
    public void UpdateReady(string? version, Action restart)
    {
        if (version is null) return;
        restartToUpdate = restart;
        UpdateVersion = version;
        Message = $"Đã tải bản {version}. Bấm \"{UpdateButtonText}\" để khởi động lại ngay, hoặc bản mới sẽ được cài khi bạn đóng phần mềm.";
    }

    partial void OnUpdateVersionChanged(string? value) { OnPropertyChanged(nameof(HasUpdate)); OnPropertyChanged(nameof(UpdateButtonText)); }

    [RelayCommand] private void RestartToUpdate()
    {
        if (IsBusy) { Message = "Đang có tác vụ chạy. Đợi tác vụ xong hoặc bấm Hủy tác vụ rồi cập nhật."; return; }
        restartToUpdate?.Invoke();
    }
}
