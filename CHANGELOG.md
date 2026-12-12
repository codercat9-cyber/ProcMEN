# CHANGELOG

Все заметные изменения в проекте — здесь. Формат по мотивам [Keep a Changelog](https://keepachangelog.com/ru/), в обратном хронологическом порядке.

## [Unreleased]

### В работе
- Тёмная тема `Styles\Theme.xaml`.
- Модели `AutostartItem`, `ProcessItem`.
- Сервисы автозагрузки и процессов.
- Главное окно с двумя вкладками, поиском и индикатором прав администратора.

---

## [2026-12-12] — Инициализация

### Добавлено
- Solution `ProcMEN.sln` и проект `ProcMEN\ProcMEN.csproj` (.NET 8 WPF, `UseWindowsForms=true` для `System.Drawing`).
- Манифест `app.manifest` — `asInvoker`, PerMonitorV2 DPI, longPathAware.
- `App.xaml` + `App.xaml.cs` с глобальным обработчиком `DispatcherUnhandledException` и `AppDomain.UnhandledException` — упавший код показывает MessageBox вместо тихой смерти.
- Пять обязательных файлов проекта: `README.md`, `AGENTS.md`, `HANDOFF.md`, `CHANGELOG.md`, `.gitignore`.
- Git-репозиторий инициализирован, первый коммит «Начальный скелет и методика ведения проекта».

### Решения по архитектуре
- **Автозагрузка** через четыре источника: Registry Run (HKCU/HKLM/Wow6432), папки Startup (user/common), Task Scheduler (COM `Schedule.Service`).
- **Тумблер** автозагрузки — через `...\Explorer\StartupApproved\Run` (REG_BINARY, первый байт 02/03), без удаления оригинальной записи в Run.
- **UI** — WPF без MVVM-фреймворков, `ObservableCollection` + `ICollectionView` для поиска и фильтрации.
- **Иконки процессов** — `ExtractAssociatedIcon` через `System.Drawing`, конвертация в `BitmapSource`, кэш по пути exe.
- **Без NuGet** — только стандартная BCL .NET.
