using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ProcMEN.Models;
using ProcMEN.Services;

static void Check(bool ok, string name)
{
    if (!ok) throw new InvalidOperationException(name);
    Console.WriteLine($"OK {name}");
}

var state = new AppServices.Snapshot("Auto", "Running", false, "");
void Simulate(string operation, string? mode)
{
    state = operation switch
    {
        "ChangeStartMode" => state with { Mode = mode == "Automatic" ? "Auto" : "Disabled" },
        "StopService" => state with { State = "Stopped" },
        "StartService" => state with { State = "Running" },
        _ => throw new InvalidOperationException(operation)
    };
}
AppServices.Apply(() => state, Simulate, false);
Check(state is { Mode: "Disabled", State: "Stopped" }, "disable and stop");
AppServices.Apply(() => state, Simulate, true);
Check(state is { Mode: "Auto", State: "Running" }, "restore and start");
try
{
    AppServices.Apply(() => state, (operation, mode) =>
    {
        if (operation == "StopService") throw new UnauthorizedAccessException();
        Simulate(operation, mode);
    }, false);
    throw new InvalidOperationException("unexpected success");
}
catch (UnauthorizedAccessException)
{
    Check(state.Mode == "Auto", "rollback on failure");
}
Check(!(state with { Mode = "Manual" }).CanToggle && !(state with { Delayed = true }).CanToggle,
    "preserve manual and delayed services");
Check(AutostartService.TryExtractExe(@"C:\Program Files\App\app.exe --run") == @"C:\Program Files\App\app.exe",
    "unquoted executable");
var json = Path.Combine(AppContext.BaseDirectory, "export-test.json");
CsvExportService.ExportAutostartJson(json, new[] { new AutostartItem { Name = "Пример" } });
using (var file = System.Text.Json.JsonDocument.Parse(File.ReadAllText(json)))
    Check(file.RootElement[0].GetProperty("Name").GetString() == "Пример", "JSON export");

// Только дерево WPF в памяти. Без Show, Loaded, сохранения настроек и вызовов служб.
var thread = new Thread(() =>
{
    var app = new Application();
    app.Resources.MergedDictionaries.Add(new ResourceDictionary
        { Source = new Uri("/ProcMEN;component/Styles/Theme.xaml", UriKind.Relative) });
    var window = new ProcMEN.MainWindow();
    var toggle = (CheckBox)window.FindName("LightThemeBox");
    var initial = ((SolidColorBrush)window.FindResource("BgBrush")).Color;
    toggle.IsChecked = toggle.IsChecked != true;
    toggle.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
    Check(initial != ((SolidColorBrush)window.FindResource("BgBrush")).Color, "WPF theme switch");
    window.Autostart.Add(new AutostartItem { Name = "Alpha", IsEnabled = true });
    window.Autostart.Add(new AutostartItem { Name = "Beta" });
    window.Processes.Add(new ProcessItem { Name = "Alpha", MemoryBytes = 1048576 });
    window.Processes.Add(new ProcessItem { Name = "Beta", MemoryBytes = 2097152 });
    ((TextBox)window.FindName("SearchBox")).Text = "Beta";
    window.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
    const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
    foreach (string name in new[] { "ApplyFilters", "UpdateStats" })
    {
        var method = window.GetType().GetMethod(name, flags) ?? throw new MissingMethodException(name);
        method.Invoke(window, null);
    }
    foreach (string name in new[] { "StatMemory", "StatAutoOn", "StatAutoOff" })
        Console.WriteLine($"{name} = {((TextBlock)window.FindName(name)).Text}");
    Check(((TextBlock)window.FindName("StatMemory")).Text == "2 МБ" &&
        ((TextBlock)window.FindName("StatAutoOn")).Text == "0" &&
        ((TextBlock)window.FindName("StatAutoOff")).Text == "1", "filtered totals");
    ((TextBox)window.FindName("SearchBox")).Text = "Alpha";
    foreach (string name in new[] { "ApplyFilters", "UpdateStats" })
    {
        var method = window.GetType().GetMethod(name, flags) ?? throw new MissingMethodException(name);
        method.Invoke(window, null);
    }
    Check(((TextBlock)window.FindName("StatMemory")).Text == "1 МБ" &&
        ((TextBlock)window.FindName("StatAutoOn")).Text == "1", "second filter");
});
thread.SetApartmentState(ApartmentState.STA);
thread.Start();
thread.Join();
if (Array.IndexOf(args, "--read-services") >= 0)
{
    var rows = new List<AutostartItem>();
    AppServices.AppendTo(rows);
    foreach (var row in rows) Console.WriteLine($"{row.LocationKey} {row.Status} {row.CanToggle}");
    Check(rows.Count > 0, "read installed services");
}
