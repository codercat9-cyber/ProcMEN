using System;
using System.Collections.Generic;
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
if (Array.IndexOf(args, "--read-services") >= 0)
{
    var rows = new List<AutostartItem>();
    AppServices.AppendTo(rows);
    foreach (var row in rows) Console.WriteLine($"{row.LocationKey} {row.Status} {row.CanToggle}");
    Check(rows.Count > 0, "read installed services");
}
