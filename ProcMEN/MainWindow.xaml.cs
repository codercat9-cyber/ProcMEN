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
    public ObservableCollection<BlockedItem>   Blocked   { get; } = new();

    private string _filter = "";
    private bool _onlyBackground;

    private readonly DispatcherTimer _searchDebounce;
    private readonly DispatcherTimer _processAutoRefresh;
    private readonly Settings _settings;
    private readonly ResourceDictionary _light = new() { Source = new Uri("/ProcMEN;component/Styles/Light.xaml", UriKind.Relative) };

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
            if (Tabs.SelectedIndex == 1 && !_isReloading && !_changingStartup)
                await ReloadProcessesQuietAsync();
        };

        var ver = Assembly.GetExecutingAssembly().GetName().Version;
        VersionText.Text = $"ProcMEN {ver?.Major}.{ver?.Minor} · F5 обновить · Ctrl+F поиск";

        UpdateAdminBadge();
        Loaded += async (_, _) =>
        {
            await ReloadAllAsync();
            ApplyGrouping();
            ApplyAutostartSort();
            ApplyProcessSort();
            UpdateSortIndicators();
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
        LightThemeBox.IsChecked = _settings.LightTheme;
        ApplyTheme();
        _autoSortProp = _settings.StartupSort is "Name" or "SourceDescription" or "Command" or "IsEnabled"
            ? _settings.StartupSort : "Name";
        _procSortProp = _settings.ProcessSort is "Pid" or "CpuPercent" or "Name" or "Description" or "MemoryBytes" or "IsSuspended"
            ? _settings.ProcessSort : "MemoryBytes";
        _autoSortDir = _settings.StartupDescending ? ListSortDirection.Descending : ListSortDirection.Ascending;
        _procSortDir = _settings.ProcessDescending ? ListSortDirection.Descending : ListSortDirection.Ascending;
        Loaded += (_, _) => { Tabs.SelectedIndex = Math.Clamp(_settings.SelectedTab, 0, Tabs.Items.Count - 1); };
    }

    private void OnThemeClick(object sender, RoutedEventArgs e) => ApplyTheme();

    private void ApplyTheme()
    {
        var dictionaries = Application.Current.Resources.MergedDictionaries;
        _settings.LightTheme = LightThemeBox.IsChecked == true;
        if (!_settings.LightTheme) dictionaries.Remove(_light);
        else if (!dictionaries.Contains(_light)) dictionaries.Add(_light);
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
            _settings.StartupSort = _autoSortProp;
            _settings.StartupDescending = _autoSortDir == ListSortDirection.Descending;
            _settings.ProcessSort = _procSortProp;
            _settings.ProcessDescending = _procSortDir == ListSortDirection.Descending;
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

    // --- СОРТИРОВКА ---

    private void OnAutostartSortClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button b || b.Tag is not string prop) return;
        if (_autoSortProp == prop)
            _autoSortDir = _autoSortDir == ListSortDirection.Ascending
                ? ListSortDirection.Descending : ListSortDirection.Ascending;
        else { _autoSortProp = prop; _autoSortDir = ListSortDirection.Ascending; }
        ApplyAutostartSort();
    }

    private void OnProcessSortClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button b || b.Tag is not string prop) return;
        if (_procSortProp == prop)
            _procSortDir = _procSortDir == ListSortDirection.Ascending
                ? ListSortDirection.Descending : ListSortDirection.Ascending;
        else { _procSortProp = prop; _procSortDir = ListSortDirection.Descending; }
        ApplyProcessSort();
    }

    private void ApplyAutostartSort()
    {
        var av = (CollectionViewSource)FindResource("AutostartView");
        if (av.View is null) return;
        av.View.SortDescriptions.Clear();
        if (_settings.GroupAutostart && _autoSortProp != nameof(AutostartItem.SourceDescription))
            av.View.SortDescriptions.Add(new SortDescription(
                nameof(AutostartItem.SourceDescription), ListSortDirection.Ascending));
        if (!string.IsNullOrEmpty(_autoSortProp))
            av.View.SortDescriptions.Add(new SortDescription(_autoSortProp!, _autoSortDir));
        av.View.Refresh();
        UpdateSortIndicators();
    }

    private void ApplyProcessSort()
    {
        var pv = (CollectionViewSource)FindResource("ProcessView");
        if (pv.View is null) return;
        pv.View.SortDescriptions.Clear();
        if (!string.IsNullOrEmpty(_procSortProp))
            pv.View.SortDescriptions.Add(new SortDescription(_procSortProp!, _procSortDir));
        pv.View.Refresh();
        UpdateSortIndicators();
    }

    private void UpdateSortIndicators()
    {
        if (AhName is null) return; // ранний вызов до InitializeComponent
        void Mark(Button b, string text, string prop, string? active, ListSortDirection dir)
        {
            if (active == prop)
                b.Content = text + (dir == ListSortDirection.Ascending ? "  ▲" : "  ▼");
            else
                b.Content = text;
        }
        Mark(AhName,    "Имя",              "Name",              _autoSortProp, _autoSortDir);
        Mark(AhCmd,     "Команда / путь",   "Command",           _autoSortProp, _autoSortDir);
        Mark(AhSrc,     "Источник",         "SourceDescription", _autoSortProp, _autoSortDir);
        Mark(AhEnabled, "Включено",         "IsEnabled",         _autoSortProp, _autoSortDir);
        Mark(PhName,    "Имя",              "Name",              _procSortProp, _procSortDir);
        Mark(PhDesc,    "Описание / путь",  "Description",       _procSortProp, _procSortDir);
        Mark(PhPid,     "PID",              "Pid",               _procSortProp, _procSortDir);
        Mark(PhCpu,     "CPU",              "CpuPercent",        _procSortProp, _procSortDir);
        Mark(PhMem,     "Память",           "MemoryBytes",       _procSortProp, _procSortDir);
        Mark(PhState,   "Состояние",        "IsSuspended",       _procSortProp, _procSortDir);
    }

    // --- СТАТИСТИКА ФУТЕРА ---

    private void UpdateStats()
    {
        if (StatMemory is null) return;
        long memSum = 0;
        double cpuSum = 0;
        foreach (var p in ProcessList.Items.OfType<ProcessItem>()) { memSum += p.MemoryBytes; cpuSum += p.CpuPercent; }
        double mb = memSum / 1024.0 / 1024.0;
        StatMemory.Text = mb < 1024 ? $"{mb:0} МБ" : $"{mb / 1024.0:0.00} ГБ";
        StatCpu.Text = cpuSum < 0.1 ? "0 %" : $"{Math.Min(100, cpuSum):0.0} %";

        int on = 0, off = 0;
        foreach (var a in AutostartList.Items.OfType<AutostartItem>()) { if (a.IsEnabled) on++; else off++; }
        StatAutoOn.Text  = on.ToString();
        StatAutoOff.Text = off.ToString();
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
            AdminBadge.SetResourceReference(TextBlock.ForegroundProperty, "SuccessBrush");
            ElevateButton.Visibility = Visibility.Collapsed;
        }
    }

    private bool _isReloading;
    private bool _changingStartup;

    // Текущая сортировка каждой вкладки: property → направление
    private string? _autoSortProp;
    private ListSortDirection _autoSortDir = ListSortDirection.Ascending;
    private string? _procSortProp = "MemoryBytes";
    private ListSortDirection _procSortDir = ListSortDirection.Descending;

    private async System.Threading.Tasks.Task ReloadAllAsync()
    {
        if (_isReloading || _changingStartup) return;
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

            ReloadBlocked();

            ApplyFilters();
            UpdateCount();
            StatusText.Text = $"найдено {autos.Count} пунктов автозагрузки, {procs.Count} процессов, запретов: {Blocked.Count}";
        }
        catch (Exception ex)
        {
            Logger.Error("ReloadAllAsync упал", ex);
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
            if (_procSortProp is "MemoryBytes" or "CpuPercent")
                ((CollectionViewSource)FindResource("ProcessView")).View.Refresh();
            UpdateCount();
        }
        catch (Exception ex) { Logger.Warn("ReloadProcessesQuietAsync: " + ex.Message); }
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
        if (SearchBox.IsKeyboardFocusWithin) return;
        if (Tabs.SelectedIndex == 0 && AutostartList.SelectedItem is AutostartItem a)
        {
            if (a.IsEnabled) _ = ChangeStartupAsync(a, false);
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
        catch (Exception ex) { Logger.Error("Reveal в Explorer упал", ex); StatusText.Text = "explorer: " + ex.Message; }
    }

    private void OnCopyPathClick(object sender, RoutedEventArgs e)
    {
        var path = GetContextPath(sender);
        if (string.IsNullOrWhiteSpace(path)) return;
        try { Clipboard.SetText(path); StatusText.Text = "скопировано: " + path; }
        catch (Exception ex) { Logger.Warn("Clipboard.SetText(path) упал: " + ex.Message); StatusText.Text = "буфер: " + ex.Message; }
    }

    private void OnCopyPidClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.DataContext is ProcessItem p)
        {
            try { Clipboard.SetText(p.Pid.ToString()); StatusText.Text = "PID " + p.Pid + " скопирован"; }
            catch (Exception ex) { Logger.Warn("Clipboard.SetText(PID) упал: " + ex.Message); StatusText.Text = "буфер: " + ex.Message; }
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

        var bv = (CollectionViewSource)FindResource("BlockedView");
        if (av.View is null || pv.View is null || bv.View is null) return;

        av.View.Filter = AutostartFilter;
        pv.View.Filter = ProcessFilter;
        bv.View.Filter = o => _filter.Length == 0 || (o is BlockedItem b && (Contains(b.ExeName) || Contains(b.KnownPath)));
    }

    private bool AutostartFilter(object o)
    {
        if (_filter.Length == 0) return true;
        if (o is not AutostartItem a) return false;
        return Contains(a.Name) || Contains(a.Command) || Contains(a.SourceDescription) || Contains(a.ExePath);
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
        if (CountLabel is null || !IsLoaded) return;
        UpdateStats();
        if (Tabs.SelectedIndex == 2)
        {
            var blocked = ((CollectionViewSource)FindResource("BlockedView")).View;
            CountLabel.Text = $"{blocked?.Cast<object>().Count() ?? 0} / {Blocked.Count} запретов";
            return;
        }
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

    private void OnExportCsvClick(object sender, RoutedEventArgs e)
    {
        _searchDebounce.Stop();
        ApplyFilters();
        UpdateCount();
        Logger.Info($"экспорт с вкладки {Tabs.SelectedIndex}");
        var tab = Tabs.SelectedIndex;
        string defaultName = tab switch
        {
            0 => "procmen-autostart.csv",
            1 => "procmen-processes.csv",
            2 => "procmen-blocked.csv",
            _ => "procmen.csv"
        };
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            FileName = Path.GetFileNameWithoutExtension(defaultName),
            Filter = "CSV для Excel (*.csv)|*.csv" + (tab == 0 ? "|JSON (*.json)|*.json" : ""),
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
            OverwritePrompt = true,
            AddExtension = true
        };
        if (dlg.ShowDialog(this) != true) return;
        var extension = dlg.FilterIndex == 2 ? ".json" : ".csv";
        if (!Path.GetExtension(dlg.FileName).Equals(extension, StringComparison.OrdinalIgnoreCase))
        {
            StatusText.Text = $"Для выбранного формата укажи расширение {extension}";
            return;
        }

        try
        {
            int count;
            switch (tab)
            {
                case 0:
                {
                    var view = ((CollectionViewSource)FindResource("AutostartView")).View;
                    var list = new List<AutostartItem>();
                    foreach (var o in view) if (o is AutostartItem a) list.Add(a);
                    if (Path.GetExtension(dlg.FileName).Equals(".json", StringComparison.OrdinalIgnoreCase))
                        CsvExportService.ExportAutostartJson(dlg.FileName, list);
                    else CsvExportService.ExportAutostart(dlg.FileName, list);
                    count = list.Count;
                    break;
                }
                case 1:
                {
                    var view = ((CollectionViewSource)FindResource("ProcessView")).View;
                    var list = new List<ProcessItem>();
                    foreach (var o in view) if (o is ProcessItem p) list.Add(p);
                    CsvExportService.ExportProcesses(dlg.FileName, list);
                    count = list.Count;
                    break;
                }
                case 2:
                default:
                {
                    var view = ((CollectionViewSource)FindResource("BlockedView")).View;
                    var list = new List<BlockedItem>();
                    foreach (var o in view) if (o is BlockedItem b) list.Add(b);
                    CsvExportService.ExportBlocked(dlg.FileName, list);
                    count = list.Count;
                    break;
                }
            }
            Logger.Info($"экспортировано {count} строк в {dlg.FileName}");
            StatusText.Text = $"экспортировано {count} строк → {dlg.FileName}";
        }
        catch (Exception ex)
        {
            Logger.Error("экспорт упал", ex);
            StatusText.Text = "экспорт: " + ex.Message;
        }
    }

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
            Logger.Error("Elevate (runas) упал", ex);
            StatusText.Text = "не удалось поднять права: " + ex.Message;
        }
    }

    private void OnShowService(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: ProcessItem p } || p.ServiceName is not string id) return;
        Tabs.SelectedIndex = 0;
        SearchBox.Text = id;
        ApplyFilters();
        UpdateCount();
        var service = Autostart.FirstOrDefault(a => a.Source == AutostartSource.AppService && a.LocationKey == id);
        if (service is null) { StatusText.Text = "Служба не найдена. Обнови список через F5."; return; }
        AutostartList.SelectedItem = service;
        AutostartList.ScrollIntoView(service);
        StatusText.Text = $"{service.Name} · {service.Status}";
    }

    private async void OnAutostartToggleClick(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox cb || cb.Tag is not AutostartItem item) return;
        bool target = cb.IsChecked == true;
        cb.GetBindingExpression(CheckBox.IsCheckedProperty)?.UpdateTarget();
        await ChangeStartupAsync(item, target);
    }

    private async System.Threading.Tasks.Task ChangeStartupAsync(AutostartItem item, bool target)
    {
        if (!item.CanToggle || _changingStartup || target == item.IsEnabled) return;
        if (_isReloading) { StatusText.Text = "Идёт обновление, повтори после сканирования."; return; }
        bool service = item.Source == AutostartSource.AppService;
        if (service)
        {
            if (!IsAdmin) { StatusText.Text = "Для управления службами перезапусти ProcMEN от админа."; return; }
            string effect = item.LocationKey == "Hamachi2Svc"
                ? "VPN отключится. Удалённое подключение через Hamachi оборвётся."
                : "Задачи Claude Cowork могут прерваться. Сохрани работу.";
            string question = target ? "Включить автоматический запуск и запустить службу сейчас?"
                : $"Остановить службу и отключить её запуск до повторного включения?\n\n{effect}";
            if (MessageBox.Show(this, question, item.Name, MessageBoxButton.YesNo,
                MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        }
        if (target && Blocked.Any(b => string.Equals(b.ExeName, Path.GetFileName(item.ExePath), StringComparison.OrdinalIgnoreCase)))
        {
            StatusText.Text = "Сначала сними запрет для этого файла на вкладке «Запрет запуска».";
            return;
        }
        _changingStartup = true;
        AutostartList.IsEnabled = false;
        StatusText.Text = $"Меняю настройки · {item.Name}";
        string message;
        try
        {
            await System.Threading.Tasks.Task.Run(() => AutostartService.SetEnabled(item, target));
            item.IsEnabled = target;
            message = service
                ? (target ? "Служба запущена, автозапуск включён" : "Служба остановлена, запуск отключён")
                : (target ? "Автозапуск включён" : "Автозапуск отключён. Уже запущенные процессы и службы продолжают работать");
        }
        catch (UnauthorizedAccessException ex)
        {
            Logger.Error($"Автозапуск {item.Name}", ex);
            message = "Недостаточно прав. Перезапусти ProcMEN от админа.";
        }
        catch (Exception ex)
        {
            Logger.Error($"Автозапуск {item.Name}", ex);
            message = ex.Message;
        }
        finally
        {
            _changingStartup = false;
            AutostartList.IsEnabled = true;
        }
        if (service)
        {
            await ReloadAllAsync();
            var fresh = Autostart.FirstOrDefault(a => a.Source == item.Source && a.LocationKey == item.LocationKey);
            if (fresh is not null && !ReferenceEquals(fresh, item))
            {
                AutostartList.SelectedItem = fresh;
                AutostartList.ScrollIntoView(fresh);
            }
            else message += " · Не удалось обновить список, нажми F5";
        }
        else
        {
            ((CollectionViewSource)FindResource("AutostartView")).View.Refresh();
            UpdateStats();
        }
        StatusText.Text = $"{item.Name} — {message}";
    }

    private void OnSuspendClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button b || b.Tag is not ProcessItem p) return;
        try
        {
            ProcessService.Suspend(p);
            StatusText.Text = $"процесс {p.Name} (PID {p.Pid}) поставлен на паузу";
        }
        catch (Exception ex) { Logger.Error($"Suspend PID {p.Pid} упал", ex); StatusText.Text = "не удалось поставить на паузу: " + ex.Message; }
    }

    private void OnResumeClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button b || b.Tag is not ProcessItem p) return;
        try
        {
            ProcessService.Resume(p);
            StatusText.Text = $"процесс {p.Name} (PID {p.Pid}) возобновлён";
        }
        catch (Exception ex) { Logger.Error($"Resume PID {p.Pid} упал", ex); StatusText.Text = "не удалось возобновить: " + ex.Message; }
    }

    // --- ЗАПРЕТ ЗАПУСКА (IFEO) ---

    private void ReloadBlocked()
    {
        try
        {
            Blocked.Clear();
            foreach (var exe in ProcessBlockService.GetBlocked())
            {
                string? probePath = null;
                try
                {
                    // пробуем найти путь через текущие процессы — для иконки
                    foreach (var p in Processes)
                        if (string.Equals(System.IO.Path.GetFileName(p.ExePath), exe, StringComparison.OrdinalIgnoreCase))
                        { probePath = p.ExePath; break; }
                }
                catch { }
                Blocked.Add(new BlockedItem
                {
                    ExeName = exe,
                    KnownPath = probePath,
                    Icon = IconCache.Get(probePath)
                });
            }
        }
        catch (Exception ex) { Logger.Error("ReloadBlocked упал", ex); StatusText.Text = "запреты: " + ex.Message; }
    }

    private void OnBlockRefreshClick(object sender, RoutedEventArgs e)
    {
        ReloadBlocked();
        UpdateCount();
    }

    private void OnBlockClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button b || b.Tag is not ProcessItem p) return;
        var exeName = System.IO.Path.GetFileName(p.ExePath);
        if (string.IsNullOrWhiteSpace(exeName))
        {
            StatusText.Text = $"нет пути к exe для {p.Name} — не могу запретить";
            return;
        }
        var r = MessageBox.Show(
            $"Запретить запуск \"{exeName}\" навсегда?\n\n" +
            "Любая попытка запустить этот exe (вручную, автозагрузкой, другим процессом) " +
            "будет перехвачена Windows через IFEO и завершится ничем. " +
            "Снять запрет можно на вкладке «Запрет запуска».\n\n" +
            "Текущий работающий процесс не убивается — закрой его отдельно, если нужно.",
            "ProcMEN — запрет запуска",
            MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (r != MessageBoxResult.Yes) return;

        try
        {
            ProcessBlockService.Block(exeName);
            ReloadBlocked();
            Tabs.SelectedIndex = 2;
            StatusText.Text = $"запрет на запуск {exeName} установлен";
        }
        catch (UnauthorizedAccessException)
        {
            Logger.Warn($"IFEO Block {exeName}: нет прав HKLM");
            StatusText.Text = "нет прав для IFEO (нужен HKLM). Нажми «Перезапустить от админа».";
        }
        catch (Exception ex)
        {
            Logger.Error($"IFEO Block {exeName} упал", ex);
            StatusText.Text = "блокировка: " + ex.Message;
        }
    }

    private void OnUnblockClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button b || b.Tag is not BlockedItem item) return;
        try
        {
            ProcessBlockService.Unblock(item.ExeName);
            Blocked.Remove(item);
            UpdateCount();
            StatusText.Text = $"{item.ExeName} снова разрешён";
        }
        catch (UnauthorizedAccessException)
        {
            Logger.Warn($"IFEO Unblock {item.ExeName}: нет прав HKLM");
            StatusText.Text = "нет прав для IFEO. Перезапусти от админа.";
        }
        catch (Exception ex)
        {
            Logger.Error($"IFEO Unblock {item.ExeName} упал", ex);
            StatusText.Text = "разблокировка: " + ex.Message;
        }
    }

    private void OnBlockAddClick(object sender, RoutedEventArgs e)
    {
        var dlg = new Window
        {
            Title = "Запретить запуск по имени exe",
            Width = 420, Height = 180,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = this,
            ResizeMode = ResizeMode.NoResize,
            Background = (System.Windows.Media.Brush)FindResource("BgBrush")
        };
        var tb = new TextBox { Margin = new Thickness(0, 0, 0, 12), Height = 36 };
        var ok = new Button { Content = "Запретить", Style = (Style)FindResource("AccentButton"), MinWidth = 110 };
        var cancel = new Button { Content = "Отмена", MinWidth = 90, Margin = new Thickness(8, 0, 0, 0) };
        var hint = new TextBlock
        {
            Text = "Введи имя файла с расширением, например:  OneDrive.exe",
            Foreground = (System.Windows.Media.Brush)FindResource("TextMutedBrush"),
            Margin = new Thickness(0, 0, 0, 8), FontSize = 12
        };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(ok); buttons.Children.Add(cancel);
        var panel = new StackPanel { Margin = new Thickness(16) };
        panel.Children.Add(hint); panel.Children.Add(tb); panel.Children.Add(buttons);
        dlg.Content = panel;
        ok.Click += (_, _) => { dlg.DialogResult = true; dlg.Close(); };
        cancel.Click += (_, _) => { dlg.DialogResult = false; dlg.Close(); };
        tb.Focus();
        if (dlg.ShowDialog() != true) return;

        var name = tb.Text?.Trim();
        if (string.IsNullOrWhiteSpace(name)) return;
        try
        {
            ProcessBlockService.Block(name);
            ReloadBlocked();
            UpdateCount();
            StatusText.Text = $"запрет на запуск {name} установлен";
        }
        catch (UnauthorizedAccessException)
        {
            Logger.Warn($"IFEO Block (manual) {name}: нет прав HKLM");
            StatusText.Text = "нет прав для IFEO. Перезапусти от админа.";
        }
        catch (Exception ex)
        {
            Logger.Error($"IFEO Block (manual) {name} упал", ex);
            StatusText.Text = "блокировка: " + ex.Message;
        }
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
        catch (Exception ex) { Logger.Error($"Kill PID {p.Pid} ({p.Name}) упал", ex); StatusText.Text = "не удалось убить: " + ex.Message; }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
