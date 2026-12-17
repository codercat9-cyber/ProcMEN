using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media.Imaging;

namespace ProcMEN.Models;

public sealed class ProcessItem : INotifyPropertyChanged
{
    public int Pid { get; init; }
    public string Name { get; init; } = "";
    public string? ServiceName => Name.ToLowerInvariant() switch
    {
        "hamachi-2" => "Hamachi2Svc",
        "cowork-svc" => "CoworkVMService",
        _ => null
    };
    public string? ExePath { get; init; }
    public string? Description { get; init; }
    public bool HasWindow { get; init; }
    public BitmapSource? Icon { get; set; }

    // Для вычисления CPU%: предыдущая метка TotalProcessorTime и момент снятия.
    public TimeSpan PrevCpuTime { get; set; }
    public DateTime PrevSampleTime { get; set; }

    private long _memoryBytes;
    public long MemoryBytes
    {
        get => _memoryBytes;
        set
        {
            if (_memoryBytes == value) return;
            _memoryBytes = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(MemoryText));
        }
    }

    public string MemoryText
    {
        get
        {
            double mb = _memoryBytes / 1024.0 / 1024.0;
            return mb < 1024 ? $"{mb:0.0} МБ" : $"{mb / 1024.0:0.00} ГБ";
        }
    }

    private double _cpuPercent;
    public double CpuPercent
    {
        get => _cpuPercent;
        set
        {
            if (Math.Abs(_cpuPercent - value) < 0.01) return;
            _cpuPercent = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CpuText));
        }
    }

    public string CpuText => _cpuPercent < 0.1 ? "—" : $"{_cpuPercent:0.0} %";

    private bool _isSuspended;
    public bool IsSuspended
    {
        get => _isSuspended;
        set
        {
            if (_isSuspended == value) return;
            _isSuspended = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(StateText));
        }
    }

    public string StateText => _isSuspended ? "ПАУЗА" : "активен";

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
