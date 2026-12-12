using System;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using ProcMEN.Services;

namespace ProcMEN;

public partial class App : Application
{
    public App()
    {
        var ver = Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "?";
        Logger.MarkSessionStart(ver);

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

        Exit += (_, e) => Logger.Info($"приложение штатно завершено, код={e.ApplicationExitCode}");

        Logger.Info("App() конструктор отработал, обработчики подписаны");
    }

    private static void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Logger.Fatal("Исключение на UI-потоке (DispatcherUnhandledException)", e.Exception);
        MessageBox.Show(
            e.Exception.ToString() + "\r\n\r\nПолный лог: " + Logger.LogPath,
            "ProcMEN — упал UI-поток",
            MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true; // не даём процессу умереть
    }

    private static void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        var ex = e.ExceptionObject as Exception;
        Logger.Fatal($"Необработанное исключение AppDomain (IsTerminating={e.IsTerminating})", ex);
        if (ex is not null)
            MessageBox.Show(
                ex.ToString() + "\r\n\r\nПолный лог: " + Logger.LogPath,
                "ProcMEN — необработанное исключение",
                MessageBoxButton.OK, MessageBoxImage.Error);
    }

    private static void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        Logger.Error("Непронаблюдённое исключение в Task", e.Exception);
        e.SetObserved();
    }
}
