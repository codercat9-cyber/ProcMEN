# HANDOFF — состояние на 2026-12-12 (конец сеанса)

## Текущее состояние

**Рабочее MVP.** `dotnet build` — ноль ошибок, ноль предупреждений. `ProcMEN.exe` запускается, окно открывается, 5-секундный smoke-run прошёл чисто (PID 33912, ~150 МБ, без падений). Автозагрузка и фоновые процессы сканируются и отображаются в тёмном UI.

Все пять обязательных файлов проекта на месте: README.md, AGENTS.md, HANDOFF.md, CHANGELOG.md, .gitignore. Две методичных записи в git.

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

- [ ] Иконка у самого окна (`Window.Icon`) — сейчас дефолтная иконка WPF.
- [ ] Debounce на поле поиска — сейчас фильтр пересчитывается на каждый символ (на 1500+ строк уже заметно подтормаживает).
- [ ] Auto-refresh процессов раз в N секунд — сейчас только по кнопке.
- [ ] Right-click меню с «Открыть папку», «Копировать путь», «Свойства файла».
- [ ] Сохранение состояния окна (размер, выбранная вкладка, флаг «только фоновые») в `%LocalAppData%\ProcMEN\settings.json`.
- [ ] Иконки для задач планировщика — часто `ExePath` это `svchost.exe` или путь без .exe, иконка не вытаскивается.
- [ ] Горячие клавиши: F5 — обновить, Ctrl+F — фокус в поиск, Del — убить/отключить выделенное.
- [ ] Русификация Shell через локаль — сейчас всё по-русски в UI, но строки описаний файлов лежат как есть от PE-ресурса.

## Следующие шаги

1. Window.Icon + красивая иконка .ico.
2. Debounce поиска через `DispatcherTimer`.
3. Контекстное меню строк (reveal in Explorer, copy path).
4. Горячие клавиши.
5. Settings в LocalAppData.
6. Пакетный ресурс проекта: иконка приложения, манифест с именем «Менеджер ProcMEN».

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
