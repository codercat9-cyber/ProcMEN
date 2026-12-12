# HANDOFF — состояние на 2026-12-12

## Текущее состояние

Проект на стадии **инициализации скелета**. Создана структура папок, csproj, манифест, App.xaml с глобальным обработчиком ошибок. Тема, модели, сервисы и главное окно — **ещё не написаны**. Сборка не запускалась — нечего собирать кроме пустого App.

## Что в работе

Доделываю первый проход кода:
1. `Styles\Theme.xaml` — тёмная палитра, стили TabControl / Button / TextBox / ListView.
2. `Models\AutostartItem.cs`, `Models\ProcessItem.cs` — записи с `INotifyPropertyChanged`.
3. `Services\AutostartService.cs` — сканирование четырёх источников (Registry / Startup folders / Task Scheduler) + `SetEnabled` через StartupApproved.
4. `Services\ProcessService.cs` — перечисление процессов, Kill, Suspend/Resume через `ntdll`.
5. `Services\IconCache.cs` — `ExtractAssociatedIcon` → `BitmapSource`, кэш по пути.
6. `MainWindow.xaml` + code-behind — TabControl, поиск, DataGrid-ы.
7. `dotnet build` — поправить все ошибки компиляции до нуля.

## Незаконченное

- [ ] Тема `Theme.xaml` (цвета, стили контролов).
- [ ] Модели `AutostartItem`, `ProcessItem`.
- [ ] `AutostartService` — Scan + SetEnabled + Task Scheduler через COM.
- [ ] `ProcessService` — список, Kill, Suspend, Resume.
- [ ] `IconCache` + конвертер `Icon → BitmapSource`.
- [ ] `MainWindow` XAML (две вкладки, поиск, tool-bar).
- [ ] `MainWindow.xaml.cs` — загрузка данных, фильтры, обработчики кнопок.
- [ ] Первая успешная сборка `dotnet build`.
- [ ] Первый запуск `dotnet run`, визуальная проверка.
- [ ] Коммит «Начальный скелет и UI».

## Следующие шаги (по порядку)

1. Записать `Theme.xaml`, модели, сервисы, UI одним пакетом.
2. `dotnet build` → фиксить ошибки до зелёного.
3. Запуск, скриншот.
4. Обновить HANDOFF и CHANGELOG, коммит.
5. Дальше по CHANGELOG — рефайн UI (анимации, hover), поиск с debounce, индикаторы прав администратора.

## Известные грабли

- `System.Management` и WMI тащат мусор в сборку — **не использую**, беру `Process.GetProcesses()` напрямую.
- Запись в `HKLM\...\Run` и `StartupApproved` под HKLM требует админ-прав — ловим `UnauthorizedAccessException`, показываем кнопку «Перезапустить от администратора».
- Task Scheduler через COM — интерфейс `ITaskService` с ProgID `Schedule.Service`. Работать с `dynamic`, `Marshal.ReleaseComObject` в finally.
- Для иконок нужен `UseWindowsForms=true` в csproj — без него `System.Drawing.Icon` не компилируется в WPF-проекте под .NET 8.

## Как собирать и запускать

```powershell
cd C:\Users\KOT\Desktop\ProcMEN
dotnet build
dotnet run --project ProcMEN
```

Релиз:

```powershell
dotnet publish ProcMEN\ProcMEN.csproj -c Release -o publish
```
