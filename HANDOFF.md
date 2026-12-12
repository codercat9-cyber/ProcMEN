# HANDOFF — состояние на 2026-12-12 (пятый сеанс)

## Текущее состояние

**Три больших блока за один заход:**
1. **Сортировка** — клик по заголовку колонки меняет `ICollectionView.SortDescriptions`, повторный клик реверсит направление, индикатор ▲/▼ рядом с активной колонкой.
2. **Футер со статистикой** — чипы: Σ память, Σ CPU, включено/отключено автозагрузки.
3. **Запрет запуска (IFEO)** — третья вкладка «Запрет запуска». Заглушка `systray.exe` + маркер `ProcMENBlocked` в реестре отличает наши записи от чужих. Кнопка «⛔ Запретить» на строке процесса, диалог «Добавить по имени», кнопка «✓ Разрешить снова».

`dotnet build` — 0 ошибок, 0 предупреждений. Smoke-run 7 сек (PID 23076, 188 МБ) без падений.

## Что сделано

- `ProcMEN/Styles/Theme.xaml` — палитра (bg `#1A1D23`, акцент `#4FC3F7`, панели, danger/success/warn), стили для Window, Button (обычная/акцентная/опасная/иконка), TextBox (с фокусной рамкой), CheckBox-тумблер, TabControl/TabItem с подчёркиванием, ListBox с виртуализацией, тонкий ScrollBar, карточка-`Border`.
- `ProcMEN/Models/AutostartItem.cs` — INotifyPropertyChanged, enum `AutostartSource` (7 источников), иконка `BitmapSource`, статус-строка.
- `ProcMEN/Models/ProcessItem.cs` — PID, имя, описание, память, флаги HasWindow/IsSuspended, человекочитаемый `MemoryText` и `StateText`.
- `ProcMEN/Services/IconCache.cs` — `System.Drawing.Icon.ExtractAssociatedIcon` → `BitmapSource` через `Imaging.CreateBitmapSourceFromHIcon`, `ConcurrentDictionary`-кэш, нормализация пути (снимает кавычки, разворачивает `%VAR%`).
- `ProcMEN/Services/AutostartService.cs`:
  - Scan: HKCU Run / RunOnce, HKLM Run, HKLM Wow6432 Run, папки Startup user + common, Task Scheduler через COM `Schedule.Service` (dynamic, рекурсия по подпапкам, фильтр триггеров Logon/Boot).
  - SetEnabled: StartupApproved для реестровых и папочных пунктов (12-байт REG_BINARY, первый байт 02/03), `task.Enabled = false/true` для задач планировщика, удаление значения для RunOnce при отключении.
  - `ResolveShortcut` разворачивает `.lnk` через `WScript.Shell`.
- `ProcMEN/Services/ProcessService.cs` — `Process.GetProcesses()`, фильтр «только фоновые» по `MainWindowHandle`, сортировка по памяти, Kill/Suspend/Resume (NtSuspendProcess/NtResumeProcess из ntdll через P/Invoke).
- `ProcMEN/Converters/Converters.cs` — `BoolToVisibilityConverter`, `InverseBoolToVisibilityConverter`, `NonEmptyToVisibilityConverter`, все с `.Instance`.
- `ProcMEN/MainWindow.xaml` — шапка с бэйджом «без прав администратора», поле поиска, две вкладки (Автозагрузка / Процессы), заголовки колонок, статус-бар, карточки с рамкой и углом 10px.
- `ProcMEN/MainWindow.xaml.cs` — `ObservableCollection` + `ICollectionView` для фильтра, асинхронные сканы, обработчики тумблера автозагрузки с откатом при `UnauthorizedAccessException`, кнопки Пауза/Продолжить/Убить, перезапуск от админа через `UseShellExecute=true, Verb=runas`.
- `ProcMEN/ProcMEN.csproj` — таргет `net8.0-windows10.0.19041.0`, `UseWPF`+`UseWindowsForms` (для System.Drawing), `PublishSingleFile`+`PublishReadyToRun` для релиза, `NoWarn=WFAC010`.
- Два коммита: «Инициализация» + «Рабочее MVP».

## Открытые хвосты

- [ ] Иконки для задач планировщика часто пустые — `ExePath` бывает `svchost.exe` или путь без .exe; вытаскивать иконку из `taskPath`.
- [ ] Иконка `.ico` рядом с .exe для taskbar (в заголовке окна есть, в панели задач — дефолт WPF).
- [ ] Светлая тема переключателем (сейчас только тёмная).
- [ ] Сортировка колонок процессов по клику на заголовок (сейчас фиксированно по памяти).
- [ ] Кнопка «Экспорт» списка автозагрузки в CSV/JSON.
- [ ] Статистика внизу: сумма памяти по видимым процессам, суммарный CPU%.

## Следующие шаги

1. Клик по заголовку → сортировка (`SortDescriptions` в `ICollectionView`).
2. Экспорт автозагрузки в CSV через `File.WriteAllLines`.
3. Футер со статистикой.
4. `.ico` файл через runtime-генерацию из DrawingImage + подключение к apphost.

## Как собирать и запускать

```powershell
cd C:\Users\KOT\Desktop\ProcMEN
dotnet build
ProcMEN\bin\Debug\net8.0-windows10.0.19041.0\win-x64\ProcMEN.exe
```

Релиз (один .exe):

```powershell
dotnet publish ProcMEN\ProcMEN.csproj -c Release -o publish
publish\ProcMEN.exe
```

## Известные грабли (проверено)

- WPF-проект под .NET 8 без явного Windows-OS-таргета падает на `error NETSDK1135` потому что по умолчанию `TargetPlatformVersion=7.0` — лечится таргетом `net8.0-windows10.0.19041.0`.
- `WFAC010` (WinForms HighDpi в манифесте) выходит, когда `UseWindowsForms=true`; WPF эти настройки игнорит, они нужны только WinForms. Заглушено через `NoWarn=WFAC010`.
- `Process.MainModule.FileName` для системных процессов кидает `Win32Exception "Access is denied"` без админ-прав — обёрнуто в try/catch, иконка просто не будет.
- COM `Schedule.Service.GetTasks(1)` — флаг 1 это `TASK_ENUM_HIDDEN`, иначе скрытые задачи не видно.
