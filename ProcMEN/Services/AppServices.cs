using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using ProcMEN.Models;

namespace ProcMEN.Services;

// Две отдельные службы приложений. Имя не берём из команды, PID или строки поиска.
internal static class AppServices
{
    private static readonly Dictionary<string, string> Apps = new()
    {
        ["Hamachi2Svc"] = "Hamachi · VPN",
        ["CoworkVMService"] = "Claude Cowork · виртуальная машина"
    };

    private static dynamic Connect()
    {
        var type = Type.GetTypeFromProgID("WbemScripting.SWbemLocator", true)
            ?? throw new InvalidOperationException("WMI недоступен");
        dynamic locator = Activator.CreateInstance(type)
            ?? throw new InvalidOperationException("Не удалось открыть WMI");
        return locator.ConnectServer(".", @"root\cimv2");
    }

    internal sealed record Snapshot(string Mode, string State, bool Delayed, string Path)
    {
        public bool CanToggle => !Delayed && Mode is "Auto" or "Disabled" && State is "Running" or "Stopped";
        public string Status => (State switch
        {
            "Running" => "Работает",
            "Stopped" => "Остановлена",
            _ => State
        }) + " · " + (Mode switch
        {
            "Auto" => Delayed ? "отложенный старт" : "авто",
            "Disabled" => "отключена",
            "Manual" => "вручную",
            _ => Mode
        });
    }

    private static Snapshot Read(dynamic service)
    {
        object? Value(string name) => service.Properties_.Item(name).Value;
        string name = Convert.ToString(Value("Name")) ?? "";
        bool delayed = Value("DelayedAutoStart") is true;
        if (Apps.ContainsKey(name))
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\{name}");
            delayed |= key?.GetValue("DelayedAutoStart") is 1;
        }
        return new Snapshot(Convert.ToString(Value("StartMode")) ?? "", Convert.ToString(Value("State")) ?? "",
            delayed, Convert.ToString(Value("PathName")) ?? "");
    }

    internal static void AppendTo(List<AutostartItem> list)
    {
        try
        {
            dynamic wmi = Connect();
            foreach (var (id, label) in Apps)
            {
                try
                {
                    Snapshot s = Read(wmi.Get($"Win32_Service.Name='{id}'"));
                    var path = AutostartService.TryExtractExe(s.Path);
                    list.Add(new AutostartItem
                    {
                        Name = label, LocationKey = id, ExePath = path, Command = $"{id} · {path}",
                        Source = AutostartSource.AppService, SourceDescription = "Службы приложений",
                        IsEnabled = s.Mode == "Auto", Status = s.Status, CanToggle = s.CanToggle,
                        Hint = s.CanToggle ? "Меняет автозапуск службы и запускает или останавливает её сейчас."
                            : "Нестандартный режим или переходное состояние. Проверь в службах Windows.",
                        Icon = IconCache.Get(path)
                    });
                }
                catch (COMException ex) when ((uint)ex.HResult == 0x80041002) { /* приложение не установлено */ }
                catch (Exception ex) { Logger.Error($"Чтение службы {id}", ex); }
            }
        }
        catch (Exception ex) { Logger.Error("Службы приложений недоступны", ex); }
    }

    internal static void SetEnabled(AutostartItem item, bool enable)
    {
        if (item.LocationKey is not string id || !Apps.ContainsKey(id))
            throw new InvalidOperationException("Неизвестная служба");
        dynamic wmi = Connect();
        dynamic GetService() => wmi.Get($"Win32_Service.Name='{id}'");
        Snapshot Current() => Read(GetService());
        void Change(string method, string? mode = null)
        {
            dynamic service = GetService();
            dynamic result;
            if (mode is null) result = service.ExecMethod_(method);
            else
            {
                dynamic input = service.Methods_.Item(method).InParameters.SpawnInstance_();
                input.Properties_.Item("StartMode").Value = mode;
                result = service.ExecMethod_(method, input);
            }
            int code = Convert.ToInt32(result.Properties_.Item("ReturnValue").Value);
            if (code == 2) throw new UnauthorizedAccessException();
            if (code != 0) throw new InvalidOperationException($"{id} · {method} · код Windows {code}");
        }

        Apply(Current, Change, enable);
    }

    internal static void Apply(Func<Snapshot> current, Action<string, string?> change, bool enable)
    {
        var before = current();
        if (!before.CanToggle || (before.Mode == "Auto") == enable)
            throw new InvalidOperationException("Состояние службы изменилось. Обнови список.");
        string mode = enable ? "Auto" : "Disabled";
        string state = enable ? "Running" : "Stopped";
        change("ChangeStartMode", enable ? "Automatic" : "Disabled");
        try
        {
            if (current().State != state) change(enable ? "StartService" : "StopService", null);
            for (int i = 0; i < 60; i++)
            {
                var after = current();
                if (after.State == state && after.Mode == mode) return;
                Thread.Sleep(250);
            }
            throw new TimeoutException("Windows не подтвердила состояние службы за 15 секунд");
        }
        catch (Exception ex)
        {
            try { change("ChangeStartMode", enable ? "Disabled" : "Automatic"); }
            catch (Exception rollback) { throw new AggregateException("Проверь режим службы в Windows", ex, rollback); }
            throw;
        }
    }
}
