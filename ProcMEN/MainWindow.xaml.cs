using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Security.Principal;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using ProcMEN.Models;
using ProcMEN.Services;

namespace ProcMEN;

public partial class MainWindow : Window, INotifyPropertyChanged
{
    public ObservableCollection<AutostartItem> Autostart { get; } = new();
    public ObservableCollection<ProcessItem>   Processes { get; } = new();

    private string _filter = "";
    private bool _onlyBackground;

    public MainWindow()
    {
        InitializeComponent();
        DataContext = this;

        var ver = Assembly.GetExecutingAssembly().GetName().Version;
        VersionText.Text = $"ProcMEN {ver?.Major}.{ver?.Minor} · WPF · .NET 8";

        UpdateAdminBadge();
        Loaded += async (_, _) => await ReloadAllAsync();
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

    private async System.Threading.Tasks.Task ReloadAllAsync()
    {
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
        }
    }

    // --- ФИЛЬТРЫ ---

    private void OnSearchChanged(object sender, TextChangedEventArgs e)
    {
        _filter = (SearchBox.Text ?? "").Trim();
        ApplyFilters();
        UpdateCount();
    }

    private void OnOnlyBackgroundClick(object sender, RoutedEventArgs e)
    {
        _onlyBackground = OnlyBackgroundBox.IsChecked == true;
        _ = ReloadProcessesAsync();
    }

    private void OnTabChanged(object sender, SelectionChangedEventArgs e) => UpdateCount();

    private void ApplyFilters()
    {
        var av = (CollectionViewSource)FindResource("AutostartView");
        var pv = (CollectionViewSource)FindResource("ProcessView");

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
        if (Tabs.SelectedIndex == 0)
        {
            var view = ((CollectionViewSource)FindResource("AutostartView")).View;
            int shown = view.Cast<object>().Count();
            CountLabel.Text = $"{shown} / {Autostart.Count} записей автозагрузки";
        }
        else
        {
            var view = ((CollectionViewSource)FindResource("ProcessView")).View;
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
