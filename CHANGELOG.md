# CHANGELOG

Все заметные изменения — здесь. Формат по мотивам [Keep a Changelog](https://keepachangelog.com/ru/), обратный хронологический порядок.

## [Unreleased]

### В планах
- Window.Icon + .ico-файл приложения.
- Debounce на поле поиска.
- Автообновление процессов по таймеру.
- Контекстное меню строк (Открыть папку, Копировать путь).
- Горячие клавиши F5 / Ctrl+F / Del.
- Сохранение состояния окна в `%LocalAppData%\ProcMEN\settings.json`.

---

## [2026-12-12] — Рабочее MVP

### Добавлено
- **Тёмная тема** `Styles/Theme.xaml`: палитра `#1A1D23 / #23272F / #4FC3F7`, стили кнопок (обычная/акцент/опасная/иконка), текстового поля с фокусной рамкой, CheckBox-тумблера, TabControl с подчёркиванием активной вкладки, виртуализированного ListBox, тонкого ScrollBar, карточки.
- **Модели** `AutostartItem`, `ProcessItem` с `INotifyPropertyChanged`, человекочитаемыми строками памяти и состояния.
- **Сервис автозагрузки** `AutostartService` — сканирует 7 источников: HKCU Run, HKCU RunOnce, HKLM Run, HKLM Wow6432 Run, Startup user, Startup common, Task Scheduler. Включение/отключение через `StartupApproved` (REG_BINARY, 1-й байт 02/03) + `ITaskDefinition.Enabled` для задач. `.lnk` разворачивается через `WScript.Shell`.
- **Сервис процессов** `ProcessService` — список, фильтр «только фоновые» по `MainWindowHandle`, Kill / Suspend / Resume (P/Invoke на `ntdll.NtSuspendProcess`/`NtResumeProcess`).
- **Кэш иконок** `IconCache` — `Icon.ExtractAssociatedIcon` → `BitmapSource` c `Freeze`, кэш по пути, нормализация (снимает кавычки и разворачивает `%VAR%`).
- **Главное окно** `MainWindow`: шапка с бэйджом прав, поле поиска, две вкладки с крупными заголовками колонок, статус-бар. Фильтр через `ICollectionView`, перезапуск от админа через `UseShellExecute + Verb=runas`.
- **Конвертеры** `BoolToVisibility`, `InverseBoolToVisibility`, `NonEmptyToVisibility`.

### Изменено
- `TargetFramework` → `net8.0-windows10.0.19041.0` (для поддержки `SupportedOSPlatformVersion`).
- Подавлен ворнинг `WFAC010` через `NoWarn` (WinForms-специфичный, нас не касается, WPF сама умеет DPI).

### Проверено
- `dotnet build` — Предупреждений: 0, Ошибок: 0.
- `ProcMEN.exe` живой 5-секундный запуск: окно открылось, ~150 МБ, без падений, корректно убилось.

---

## [2026-12-12] — Инициализация

### Добавлено
- Solution `ProcMEN.sln` и проект `ProcMEN\ProcMEN.csproj` (.NET 8 WPF, `UseWindowsForms=true` для `System.Drawing`).
- Манифест `app.manifest` — `asInvoker`, PerMonitorV2 DPI, longPathAware.
- `App.xaml` + `App.xaml.cs` с глобальным обработчиком `DispatcherUnhandledException` и `AppDomain.UnhandledException` — упавший код показывает MessageBox вместо тихой смерти.
- Пять обязательных файлов проекта: `README.md`, `AGENTS.md`, `HANDOFF.md`, `CHANGELOG.md`, `.gitignore`.
- Git-репозиторий инициализирован, первый коммит «Инициализация скелета и методика ведения проекта».

### Решения по архитектуре
- **Автозагрузка** через четыре источника: Registry Run (HKCU/HKLM/Wow6432), папки Startup (user/common), Task Scheduler (COM `Schedule.Service`).
- **Тумблер** автозагрузки — через `...\Explorer\StartupApproved\Run` (REG_BINARY, первый байт 02/03), без удаления оригинальной записи в Run.
- **UI** — WPF без MVVM-фреймворков, `ObservableCollection` + `ICollectionView` для поиска и фильтрации.
- **Иконки процессов** — `ExtractAssociatedIcon` через `System.Drawing`, конвертация в `BitmapSource`, кэш по пути exe.
- **Без NuGet** — только стандартная BCL .NET.
