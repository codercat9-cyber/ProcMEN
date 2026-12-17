using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media.Imaging;

namespace ProcMEN.Models;

public enum AutostartSource
{
    RegistryHkcuRun,
    RegistryHkcuRunOnce,
    RegistryHklmRun,
    RegistryHklmRunWow6432,
    StartupFolderUser,
    StartupFolderCommon,
    ScheduledTask,
    AppService
}

public sealed class AutostartItem : INotifyPropertyChanged
{
    public string Name { get; init; } = "";
    public string Command { get; init; } = "";
    public string? ExePath { get; init; }
    public AutostartSource Source { get; init; }
    public string SourceDescription { get; init; } = "";
    public string? LocationKey { get; init; }
    public string? TaskPath { get; init; }
    public bool CanToggle { get; init; } = true;
    public string Hint { get; init; } = "Меняет следующий автозапуск. Уже запущенное приложение продолжит работать.";
    public BitmapSource? Icon { get; set; }

    private bool _isEnabled;
    public bool IsEnabled
    {
        get => _isEnabled;
        set
        {
            if (_isEnabled == value) return;
            _isEnabled = value;
            OnPropertyChanged();
        }
    }

    private string _status = "";
    public string Status
    {
        get => _status;
        set
        {
            if (_status == value) return;
            _status = value;
            OnPropertyChanged();
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
