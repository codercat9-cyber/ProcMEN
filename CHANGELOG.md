# CHANGELOG

Все заметные изменения — здесь. Формат по мотивам [Keep a Changelog](https://keepachangelog.com/ru/), обратный хронологический порядок.

## [Unreleased]

### 2026-12-23

- В правилах Git закреплён запрет на автоматическое добавление Claude в соавторы. При очистке истории сохранены авторы, остальные соавторы и деревья файлов.
- Восстановлено русское описание репозитория в GitHub About. Название и адрес сохранены.
- В README добавлены отличия ветки `main` от сборки v1.0.0, пример управления службами, порядок возврата RunOnce и команды проверок.

### 2026-12-22

В README указан соавтор документации. В AGENTS.md обновлён пример подписи совместного коммита.

### 2026-12-17

- Разделены окно Hamachi и VPN. У служб Hamachi и Cowork есть статус, подтверждение и проверка результата. При ошибке запуска или остановки программа пытается вернуть прежний режим.
- RunOnce переносится с проверкой значения. Добавлено чтение результата для StartupApproved и планировщика, исправлен путь корневых задач и выбор значка.
- Добавлены светлая палитра, сохранение сортировки, JSON для автозагрузки, фильтр запретов и статистика по отфильтрованным строкам.
- При конфликте с запретом запуска ProcMEN просит снять его явно.
- Скрипты отправляют описание и текст релизов в UTF-8, в том числе из Windows PowerShell 5.1.
- Добавлены локальные проверки в `tools/Checks`.

---

## [2026-12-12] — Файловый логгер с номерами строк

### Добавлено
- **`Services/Logger.cs`** — thread-safe файловый логгер в `%LocalAppData%\ProcMEN\procmen.log` с ротацией при 5 МБ (одна копия `.old`). Методы `Info`/`Warn`/`Error(ex)`/`Fatal(ex)`.
- **Атрибуты `CallerFilePath`/`CallerLineNumber`/`CallerMemberName`** — каждая запись содержит имя файла, номер строки и метод вызывающего кода без reflection. Пример: `App.xaml.cs:23 (.ctor)`.
- **Полный `ex.ToString()`** для exceptions — включает цепочку `InnerException`, тип, сообщение, и stack trace с именами файлов и номерами строк (из portable PDB). Отформатировано псевдо-деревом `├─ │ └─`.
- **Баннер в начале сессии** через `Logger.MarkSessionStart(version)` — время запуска, PID, версия, OS, число ядер, флаг Admin.
- **Все три глобальных обработчика в `App.xaml.cs`** пишут в лог с `FATAL`/`ERROR` перед показом MessageBox. В MessageBox добавлен путь к логу — можно скинуть при баг-репорте.
- **Все `catch (Exception)` в `MainWindow.xaml.cs`** инструментированы `Logger.Error`/`Warn` с контекстом (какая операция, PID, exe-имя).
- **Portable PDB встроен в single-file publish** через `IncludeSymbolsInSingleFile=true` + `DebugType=portable` — номера строк в stack trace работают и в Release-сборке.

### Фиксы наблюдения
- Windows Event Log на падении молчал — значит падение всегда ловил `DispatcherUnhandledException` и MessageBox. Без файлового лога мы не видели что случилось. Теперь любое падение будет в `procmen.log`.

### Проверено
- `dotnet build` — 0 ошибок, 0 предупреждений.
- Smoke-run 8 сек (PID 4120, 193 МБ, admin): лог создан, баннер записан, формат записей корректный.

---

## [2026-12-12] — Лицензия MIT и скрипт публикации на GitHub

### Добавлено
- **`LICENSE`** — MIT. Открытый код, совместим с любыми целями, кроме гарантий. Автору — строчка атрибуции и всё.
- **`publish-to-github.ps1`** — PowerShell-скрипт автоматической публикации на GitHub через Personal Access Token. Автопроверки на каждом шаге:
  - `git` в PATH, текущая папка — git-репо, есть коммиты.
  - `api.github.com` отвечает.
  - Токен валиден (`GET /user` → логин).
  - Репо существует или создаётся (`POST /user/repos` или `/orgs/{org}/repos`).
  - После push — сверка удалённого HEAD с локальным (`GET /repos/{o}/{r}/git/ref/heads/{br}`).
  - Сверка числа коммитов (через `Link` заголовок API).
  - Чистка токена из origin URL (остаётся чистый `https://github.com/...`).
  - На ошибке — остановка с цветной причиной, origin всегда остаётся без токена даже если push упал.
- **Ссылка на создание токена** прямо в `.SYNOPSIS` и в README: `github.com/settings/tokens/new?scopes=repo&description=ProcMEN%20publish` (scope `repo` предзаполнен).
- **Секция «Публикация своей копии»** в README с таблицей параметров скрипта.
- **Файл пересохранён с BOM UTF-8** — иначе PowerShell 5 на Windows читает его как ANSI и падает на кириллице.

### Проверено
- Парсер `[System.Management.Automation.Language.Parser]::ParseFile` → `PARSE OK`, 0 синтаксических ошибок.

---

## [2026-12-12] — Экспорт CSV

### Добавлено
- **`CsvExportService`** (`Services/CsvExportService.cs`) — три метода: `ExportAutostart`, `ExportProcesses`, `ExportBlocked`. Разделитель `;` (в русской локали Excel десятичная запятая делает `,` непригодным разделителем), BOM UTF-8 (Excel без BOM рисует крякозябры), экранирование по RFC 4180: поле с `;`, `"`, `\r`, `\n` → в двойные кавычки, `"` внутри → `""`. Строки через CRLF.
- **Кнопка «⤓ Экспорт CSV»** в toolbar — экспортирует видимые (отфильтрованные через `ICollectionView`) строки активной вкладки. `SaveFileDialog` с предзаполненным именем (`procmen-autostart.csv` / `procmen-processes.csv` / `procmen-blocked.csv`), стартовая папка — Рабочий стол, фильтр `.csv`, авто-подстановка расширения.
- **Колонки CSV**:
  - Автозагрузка: Имя, Источник, Команда/путь, Путь к exe, Включено, Ключ реестра, Задача.
  - Процессы: PID, Имя, Описание, Путь к exe, Память в байтах, CPU в %, Окно, Состояние.
  - Запреты: Имя exe, Известный путь.
- Числа форматируются с `InvariantCulture` — чтобы Excel не споткнулся на разделителе дробной части на разных локалях.

### Проверено
- `dotnet build` — 0 ошибок, 0 предупреждений.
- Smoke-run 6 сек (PID 14780, 190 МБ) — без падений.

---

## [2026-12-12] — Иконка приложения

### Добавлено
- **`tools/IconGen/`** — свой генератор ICO файлов. Рисует через `System.Drawing.Graphics` закруглённый квадрат акцентного цвета (`#4FC3F7`) с треугольником «play» (`#101216`) в шести размерах (16/32/48/64/128/256). Пакует в ICO-контейнер руками: ICONDIR + N × ICONDIRENTRY + PNG payload (современный Vista+ ICO формат).
- **`ProcMEN/app.ico`** — сгенерированный файл (~7 КБ), включён как `ApplicationIcon` в csproj (встраивается в PE-ресурсы apphost) и как `Resource` для `Window.Icon="/app.ico"`. Итог: иконка показывается в заголовке окна, в панели задач, в Alt+Tab и в проводнике рядом с exe.
- **ApplicationIcon в csproj** автоматически внедряет .ico в нативный apphost — Windows берёт её для exe иконки в проводнике.
- Удалён `DrawingImage AppIcon` из `Theme.xaml` — больше не нужен, теперь иконка настоящая.

### Как пересобирать иконку
```powershell
dotnet run --project tools/IconGen -- ProcMEN/app.ico
```

### Проверено
- `dotnet build` — 0 ошибок, 0 предупреждений.
- Smoke-run 6 сек (PID 20268, 66 МБ) — без падений.

---

## [2026-12-12] — Сортировка, футер и запрет запуска через IFEO

### Добавлено
- **Кликабельные заголовки колонок** — обе вкладки. Стиль `SortHeader` в `Theme.xaml`: прозрачная кнопка с hover-подсветкой. Клик меняет `SortDescriptions` в `ICollectionView`, повторный — реверс. Индикатор ▲/▼ рядом с активной колонкой через `UpdateSortIndicators()`. По умолчанию: процессы по памяти DESC, автозагрузка — внутри групп по имени.
- **Футер со статистикой** — четыре чипа: Σ память, Σ CPU, включено / отключено. `UpdateStats()` вызывается после каждого обновления и переключения тумблера.
- **Запрет запуска (IFEO)** — новая третья вкладка «Запрет запуска»:
  - `ProcessBlockService` создаёт в `HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options\<exe>` значение `Debugger` = `systray.exe` (fallback: `rundll32.exe`) и маркер `ProcMENBlocked = 1`.
  - При попытке запустить заблокированный exe Windows подменяет его на заглушку (не показывает окно, завершается сразу).
  - Маркер `ProcMENBlocked` защищает от удаления чужих IFEO-записей (админские настройки Microsoft для драйверов).
  - На строке процесса — кнопка «⛔ Запретить» рядом с «Убить». Диалог подтверждения объясняет, что текущий процесс не убивается.
  - На вкладке — список заблокированных, «＋ Добавить по имени...» (свой тёмный диалог), «✓ Разрешить снова» на строке.
  - Нужны админ-права (HKLM) — `UnauthorizedAccessException` ловится, пользователю подсказка «Нажми перезапустить от админа».
- Модель `BlockedItem` с `INotifyPropertyChanged`, иконка через `IconCache` если нашли живой процесс с тем же именем.

### Проверено
- `dotnet build` — 0 ошибок, 0 предупреждений.
- Smoke-run 7 сек (PID 23076, 188 МБ), все три вкладки инициализируются, падений нет.

---

## [2026-12-12] — Настройки, CPU% и группировка

### Добавлено
- **SettingsService** (`Services/SettingsService.cs`) — хранение в `%LocalAppData%\ProcMEN\settings.json` через `System.Text.Json`. Поля: размер и позиция окна, флаг Maximized, выбранная вкладка, «только фоновые», `GroupAutostart`, `ProcessRefreshSeconds`.
- **Восстановление окна** при старте — размер, позиция, maximized-состояние, выбранная вкладка, флаг фильтра. Сохранение в `Closing`.
- **CPU%** в колонке процессов — delta `TotalProcessorTime` между двумя снимками / (dt · CoreCount) · 100. Новая колонка в UI с подсветкой `≥ 10 %` акцентным цветом (`WarnBrush`). Новый `ProcessSample` record и метод `SnapshotAsync` в `ProcessService` отделяют снятие данных от конструирования `ProcessItem`.
- **Группировка автозагрузки** по источнику через `PropertyGroupDescription("SourceDescription")` + `GroupStyle.HeaderTemplate` — крупный акцентный заголовок с количеством записей.
- **Конвертер** `HighCpuConverter` в `Converters.cs` — `CpuPercent >= 10 ? true : false` для DataTrigger.

### Исправлено
- **`ArgumentNullException` на старте**: `TabControl.OnSelectionChanged` выстреливает во время `InitializeComponent`, когда `CollectionViewSource.View` ещё null. Добавлены null-guard'ы в `UpdateCount`/`ApplyFilters` и проверка `e.OriginalSource == Tabs` в `OnTabChanged`.

### Проверено
- `dotnet build` — 0 ошибок, 0 предупреждений.
- Smoke-run 7 сек (PID 18172, 187 МБ) — без падений, корректно убился.

---

## [2026-12-12] — Полировка UI

### Добавлено
- **Иконка окна** в заголовке: векторная `DrawingImage` (акцентный прямоугольник + треугольник play), ресурс `AppIcon` в `Theme.xaml`, подключён через `Icon="{StaticResource AppIcon}"`.
- **Горячие клавиши**: F5 — обновить, Ctrl+F — фокус в поиск с выделением, Del — убить процесс / переключить пункт автозагрузки, Esc — очистить поиск, Ctrl+1/Ctrl+2 — переключение вкладок.
- **`RelayCommand`** в `Converters/RelayCommand.cs` — минимальная реализация `ICommand` без MVVM-фреймворка.
- **Debounce поиска** через `DispatcherTimer` 180 мс — на 1000+ строк фильтр перестал тормозить.
- **Автообновление процессов** каждые 3 секунды, точечное (dict по PID): убирает исчезнувшие, добавляет новые, обновляет память существующих — выделение не сбрасывается.
- **Контекстное меню** на каждой строке: «Открыть папку с файлом» (`explorer /select,`), «Копировать путь», «Копировать PID» (только для процессов).
- **Тёмный стиль** для `ContextMenu` + `MenuItem` + обычного `CheckBox` (квадратик с галочкой на акценте).

### Изменено
- `ReloadAllAsync` защищён флагом `_isReloading` — одновременно работает только один скан.
- Подсказка по хоткеям выведена в статус-бар рядом с версией.

### Проверено
- `dotnet build` — 0 ошибок, 0 предупреждений.
- Smoke-run 5 сек (PID 10808, ~151 МБ, без падений).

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
