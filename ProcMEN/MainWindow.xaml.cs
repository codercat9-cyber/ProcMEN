using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Security.Principal;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using ProcMEN.Converters;
using ProcMEN.Models;
using ProcMEN.Services;

namespace ProcMEN;

public partial class MainWindow : Window, INotifyPropertyChanged
{
    public ObservableCollection<AutostartItem> Autostart { get; } = new();
    public ObservableCollection<ProcessItem>   Processes { get; } = new();

    private string _filter = "";
    private bool _onlyBackground;

    private readonly DispatcherTimer _searchDebounce;
    private readonly DispatcherTimer _processAutoRefresh;
    private readonly Settings _settings;

    public ICommand RefreshCommand { get; }
    public ICommand FocusSearchCommand { get; }
    public ICommand DeleteSelectedCommand { get; }
    public ICommand ClearSearchCommand { get; }
    public ICommand Tab1Command { get; }
    public ICommand Tab2Command { get; }

    public MainWindow()
    {
        InitializeComponent();

        _settings = SettingsService.Load();

        RefreshCommand        = new RelayCommand(async () => await ReloadAllAsync());
        FocusSearchCommand    = new RelayCommand(() => { SearchBox.Focus(); SearchBox.SelectAll(); });
        DeleteSelectedCommand = new RelayCommand(DeleteSelected);
        ClearSearchCommand    = new RelayCommand(() => SearchBox.Text = "");
        Tab1Command           = new RelayCommand(() => Tabs.SelectedIndex = 0);
        Tab2Command           = new RelayCommand(() => Tabs.SelectedIndex = 1);

        DataContext = this;

        ApplySettings();

        _searchDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
        _searchDebounce.Tick += (_, _) =>
        {
            _searchDebounce.Stop();
            ApplyFilters();
            UpdateCount();
        };

        _processAutoRefresh = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(Math.Clamp(_settings.ProcessRefreshSeconds, 1, 30))
        };
        _processAutoRefresh.Tick += async (_, _) =>
        {
            if (Tabs.SelectedIndex == 1 && !_isReloading)
                await ReloadProcessesQuietAsync();
        };

        var ver = Assembly.GetExecutingAssembly().GetName().Version;
        VersionText.Text = $"ProcMEN {ver?.Major}.{ver?.Minor} · WPF · .NET 8  ·  F5 обновить · Ctrl+F поиск · Del убить/откл.";

        UpdateAdminBadge();
        Loaded += async (_, _) =>
        {
            await ReloadAllAsync();
            ApplyGrouping();
            _processAutoRefresh.Start();
        };
        Closing += (_, _) =>
        {
            _processAutoRefresh.Stop();
            _searchDebounce.Stop();
            SaveSettings();
        };
    }

    private void ApplySettings()
    {
        if (_settings.WindowWidth > 400) Width = _settings.WindowWidth;
        if (_settings.WindowHeight > 300) Height = _settings.WindowHeight;
        if (!double.IsNaN(_settings.WindowLeft) && !double.IsNaN(_settings.WindowTop))
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = _settings.WindowLeft;
            Top = _settings.WindowTop;
        }
        if (_settings.Maximized) WindowState = WindowState.Maximized;
        _onlyBackground = _settings.OnlyBackground;
        OnlyBackgroundBox.IsChecked = _onlyBackground;
        Loaded += (_, _) => { Tabs.SelectedIndex = Math.Clamp(_settings.SelectedTab, 0, 1); };
    }

    private void SaveSettings()
    {
        try
        {
            _settings.Maximized = WindowState == WindowState.Maximized;
            if (!_settings.Maximized)
            {
                _settings.WindowWidth = Width;
                _settings.WindowHeight = Height;
                _settings.WindowLeft = Left;
                _settings.WindowTop = Top;
            }
            _settings.SelectedTab = Tabs.SelectedIndex;
            _settings.OnlyBackground = _onlyBackground;
            SettingsService.Save(_settings);
        }
        catch { }
    }

    private void ApplyGrouping()
    {
        var av = (CollectionViewSource)FindResource("AutostartView");
        av.View.GroupDescriptions.Clear();
        if (_settings.GroupAutostart)
            av.View.GroupDescriptions.Add(new PropertyGroupDescription(nameof(AutostartItem.SourceDescription)));
    }

    private bool IsAdmin
    {
        get
        {
            try
            {
                using var identity = WindowsIdentity.GetCurrent();
                return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch { return false; }
        }
    }

    private void UpdateAdminBadge()
    {
        if (IsAdmin)
        {
            AdminBadge.Text = "режим администратора";
            AdminBadge.Foreground = (System.Windows.Media.Brush)FindResource("SuccessBrush");
            ElevateButton.Visibility = Visibility.Collapsed;
        }
    }

    private bool _isReloading;

    private async System.Threading.Tasks.Task ReloadAllAsync()
    {
        if (_isReloading) return;
        _isReloading = true;
        StatusText.Text = "сканирую...";
        RefreshButton.IsEnabled = false;

        try
        {
            var autoTask = AutostartService.ScanAsync();
            var procTask = ProcessService.ScanAsync(_onlyBackground);
            var autos = await autoTask;
            var procs = await procTask;

            Autostart.Clear();
            foreach (var a in autos.OrderBy(a => a.Source).ThenBy(a => a.Name, StringComparer.OrdinalIgnoreCase))
                Autostart.Add(a);

            Processes.Clear();
            foreach (var p in procs)
                Processes.Add(p);

            ApplyFilters();
            UpdateCount();
            StatusText.Text = $"найдено {autos.Count} пунктов автозагрузки, {procs.Count} процессов";
        }
        catch (Exception ex)
        {
            StatusText.Text = "ошибка: " + ex.Message;
        }
        finally
        {
            RefreshButton.IsEnabled = true;
            _isReloading = false;
        }
    }

    private async System.Threading.Tasks.Task ReloadProcessesQuietAsync()
    {
        if (_isReloading) return;
        _isReloading = true;
        try
        {
            var samples = await ProcessService.SnapshotAsync(_onlyBackground);
            var now = DateTime.UtcNow;
            var byPid = new Dictionary<int, ProcessSample>(samples.Count);
            foreach (var s in samples) byPid[s.Pid] = s;

            // убираем исчезнувшие
            for (int i = Processes.Count - 1; i >= 0; i--)
                if (!byPid.ContainsKey(Processes[i].Pid))
                    Processes.RemoveAt(i);

            var existing = new Dictionary<int, ProcessItem>(Processes.Count);
            foreach (var p in Processes) existing[p.Pid] = p;

            foreach (var s in samples)
            {
                if (existing.TryGetValue(s.Pid, out var cur))
                {
                    cur.MemoryBytes = s.MemoryBytes;
                    // CPU% = delta_cpu / (delta_time * cores) * 100
                    var dt = (now - cur.PrevSampleTime).TotalMilliseconds;
                    var dc = (s.CpuTime - cur.PrevCpuTime).TotalMilliseconds;
                    if (dt > 0 && dc >= 0)
                        cur.CpuPercent = Math.Min(100.0, dc / (dt * ProcessService.ProcessorCount) * 100.0);
                    cur.PrevCpuTime = s.CpuTime;
                    cur.PrevSampleTime = now;
                }
                else
                {
                    Processes.Add(new ProcessItem
                    {
                        Pid = s.Pid,
                        Name = s.Name,
                        ExePath = s.ExePath,
                        Description = s.Description,
                        HasWindow = s.HasWindow,
                        MemoryBytes = s.MemoryBytes,
                        Icon = Services.IconCache.Get(s.ExePath),
                        PrevCpuTime = s.CpuTime,
                        PrevSampleTime = now
                    });
                }
            }
            UpdateCount();
        }
        catch { /* тихий авто-рефреш — молчим */ }
        finally { _isReloading = false; }
    }

    // --- ФИЛЬТРЫ ---

    private void OnSearchChanged(object sender, TextChangedEventArgs e)
    {
        _filter = (SearchBox.Text ?? "").Trim();
        _searchDebounce.Stop();
        _searchDebounce.Start();
    }

    private void DeleteSelected()
    {
        if (Tabs.SelectedIndex == 0 && AutostartList.SelectedItem is AutostartItem a)
        {
            OnAutostartToggleClick(
                new CheckBox { IsChecked = a.IsEnabled, Tag = a },
                new RoutedEventArgs());
        }
        else if (Tabs.SelectedIndex == 1 && ProcessList.SelectedItem is ProcessItem p)
        {
            OnKillClick(new Button { Tag = p }, new RoutedEventArgs());
        }
    }

    // Контекстное меню строк
    private void OnRevealClick(object sender, RoutedEventArgs e)
    {
        var path = GetContextPath(sender);
        if (string.IsNullOrWhiteSpace(path)) return;
        try
        {
            if (File.Exists(path))
                Process.Start("explorer.exe", $"/select,\"{path}\"");
            else if (Directory.Exists(path))
                Process.Start("explorer.exe", $"\"{path}\"");
            else
                StatusText.Text = "файл не найден: " + path;
        }
        catch (Exception ex) { StatusText.Text = "explorer: " + ex.Message; }
    }

    private void OnCopyPathClick(object sender, RoutedEventArgs e)
    {
        var path = GetContextPath(sender);
        if (string.IsNullOrWhiteSpace(path)) return;
        try { Clipboard.SetText(path); StatusText.Text = "скопировано: " + path; }
        catch (Exception ex) { StatusText.Text = "буфер: " + ex.Message; }
    }

    private void OnCopyPidClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.DataContext is ProcessItem p)
        {
            try { Clipboard.SetText(p.Pid.ToString()); StatusText.Text = "PID " + p.Pid + " скопирован"; }
            catch (Exception ex) { StatusText.Text = "буфер: " + ex.Message; }
        }
    }

    private static string? GetContextPath(object sender)
    {
        if (sender is not FrameworkElement fe) return null;
        return fe.DataContext switch
        {
            AutostartItem a => a.ExePath ?? a.Command,
            ProcessItem p => p.ExePath,
            _ => null
        };
    }

    private void OnOnlyBackgroundClick(object sender, RoutedEventArgs e)
    {
        _onlyBackground = OnlyBackgroundBox.IsChecked == true;
        _ = ReloadProcessesAsync();
    }

    private void OnTabChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!ReferenceEquals(e.OriginalSource, Tabs)) return; // ранние события от вложенных контролов
        UpdateCount();
    }

    private void ApplyFilters()
    {
        var av = (CollectionViewSource)FindResource("AutostartView");
        var pv = (CollectionViewSource)FindResource("ProcessView");

        if (av.View is null || pv.View is null) return;

        av.View.Filter = AutostartFilter;
        pv.View.Filter = ProcessFilter;
        av.View.Refresh();
        pv.View.Refresh();
    }

    private bool AutostartFilter(object o)
    {
        if (_filter.Length == 0) return true;
        if (o is not AutostartItem a) return false;
        return Contains(a.Name) || Contains(a.Command) || Contains(a.SourceDescription);
    }

    private bool ProcessFilter(object o)
    {
        if (_filter.Length == 0) return true;
        if (o is not ProcessItem p) return false;
        return Contains(p.Name) || Contains(p.Description) || Contains(p.ExePath) || p.Pid.ToString().Contains(_filter);
    }

    private bool Contains(string? s) =>
        !string.IsNullOrEmpty(s) &&
        s.Contains(_filter, StringComparison.OrdinalIgnoreCase);

    private void UpdateCount()
    {
        if (CountLabel is null) return;
        if (Tabs.SelectedIndex == 0)
        {
            var view = ((CollectionViewSource)FindResource("AutostartView")).View;
            if (view is null) { CountLabel.Text = $"{Autostart.Count} записей автозагрузки"; return; }
            int shown = view.Cast<object>().Count();
            CountLabel.Text = $"{shown} / {Autostart.Count} записей автозагрузки";
        }
        else
        {
            var view = ((CollectionViewSource)FindResource("ProcessView")).View;
            if (view is null) { CountLabel.Text = $"{Processes.Count} процессов"; return; }
            int shown = view.Cast<object>().Count();
            CountLabel.Text = $"{shown} / {Processes.Count} процессов";
        }
    }

    // --- КНОПКИ ---

    private async void OnRefreshClick(object sender, RoutedEventArgs e) => await ReloadAllAsync();

    private async System.Threading.Tasks.Task ReloadProcessesAsync()
    {
        StatusText.Text = "обновляю процессы...";
        try
        {
            var procs = await ProcessService.ScanAsync(_onlyBackground);
            Processes.Clear();
            foreach (var p in procs) Processes.Add(p);
            ApplyFilters();
            UpdateCount();
            StatusText.Text = $"процессов: {procs.Count}";
        }
        catch (Exception ex) { StatusText.Text = "ошибка: " + ex.Message; }
    }

    private void OnElevateClick(object sender, RoutedEventArgs e)
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe)) return;
            var psi = new ProcessStartInfo
            {
                FileName = exe,
                UseShellExecute = true,
                Verb = "runas"
            };
            Process.Start(psi);
            Application.Current.Shutdown();
        }
        catch (Exception ex)
        {
            StatusText.Text = "не удалось поднять права: " + ex.Message;
        }
    }

    private void OnAutostartToggleClick(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox cb || cb.Tag is not AutostartItem item) return;
        bool target = !item.IsEnabled; // toggle по клику
        try
        {
            AutostartService.SetEnabled(item, target);
            item.Status = target ? "включено" : "отключено";
            StatusText.Text = $"{item.Name} — {(target ? "включено" : "отключено")}";
        }
        catch (UnauthorizedAccessException)
        {
            item.Status = "нужен админ";
            StatusText.Text = $"нет прав для {item.Name}. Нажми «Перезапустить от админа».";
            cb.IsChecked = item.IsEnabled; // откатываем визуал
        }
        catch (Exception ex)
        {
            item.Status = "ошибка";
            StatusText.Text = ex.Message;
            cb.IsChecked = item.IsEnabled;
        }
    }

    private void OnSuspendClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button b || b.Tag is not ProcessItem p) return;
        try
        {
            ProcessService.Suspend(p);
            StatusText.Text = $"процесс {p.Name} (PID {p.Pid}) поставлен на паузу";
        }
        catch (Exception ex) { StatusText.Text = "не удалось поставить на паузу: " + ex.Message; }
    }

    private void OnResumeClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button b || b.Tag is not ProcessItem p) return;
        try
        {
            ProcessService.Resume(p);
            StatusText.Text = $"процесс {p.Name} (PID {p.Pid}) возобновлён";
        }
        catch (Exception ex) { StatusText.Text = "не удалось возобновить: " + ex.Message; }
    }

    private async void OnKillClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button b || b.Tag is not ProcessItem p) return;
        var r = MessageBox.Show(
            $"Убить процесс {p.Name} (PID {p.Pid})?",
            "ProcMEN",
            MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (r != MessageBoxResult.Yes) return;

        try
        {
            ProcessService.Kill(p);
            Processes.Remove(p);
            UpdateCount();
            StatusText.Text = $"процесс {p.Name} (PID {p.Pid}) убит";
            await System.Threading.Tasks.Task.Yield();
        }
        catch (Exception ex) { StatusText.Text = "не удалось убить: " + ex.Message; }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
