# ProcMEN — менеджер автозагрузки и фоновых процессов

ProcMEN показывает записи автозагрузки, процессы и запреты запуска в Windows. В окне поиска можно переключить светлую и тёмную темы. Программа запоминает тему, вкладку и сортировку.

### Почему приложение остаётся в фоне

Обычный тумблер автозагрузки влияет на следующий запуск. Уже запущенная программа продолжает работать. У Hamachi запись `LogMeIn Hamachi Ui` управляет окном, а VPN обслуживает отдельная служба `Hamachi2Svc`. У Claude Cowork это `CoworkVMService`.

Открой «Автозагрузка → Службы приложений» от администратора или нажми «К службе» у соответствующего процесса. Выключение после подтверждения останавливает службу и отключает её запуск. Обратное переключение возвращает автоматический режим и запускает службу. **Hamachi разорвёт VPN, а Cowork может прервать задачи.** Ручной и отложенный запуск доступны только для просмотра. Внешние изменения подхватит F5.

Отключённые RunOnce хранятся в `HKCU\Software\ProcMEN\DisabledRunOnce`. При совпадении имён ProcMEN отменяет перенос. Записи, которые старые версии уже удалили, автоматически восстановить нельзя.

**Лицензия:** [MIT](LICENSE). Открытый код — бери, модифицируй, распространяй, встраивай в свой софт. Автору — одна строчка атрибуции в документации, и всё.

---

## Быстрый старт

```powershell
cd C:\Users\KOT\Desktop\ProcMEN
dotnet build
dotnet run --project ProcMEN
```

Релизная сборка (один .exe в `publish\`):

```powershell
dotnet publish ProcMEN\ProcMEN.csproj -c Release -o publish
```

На выходе: `publish\ProcMEN.exe` — одиночный исполняемый файл.

---

## Что внутри

```
ProcMEN\
├── README.md          ← ты здесь — что это и как запустить
├── AGENTS.md          ← правила для нейронки, стек, запреты
├── HANDOFF.md         ← состояние на сейчас, незаконченное
├── CHANGELOG.md       ← что сделано по дням
├── ProcMEN.sln        ← solution для Visual Studio / Rider
├── .gitignore
└── ProcMEN\
    ├── ProcMEN.csproj ← .NET 8 WPF + System.Drawing
    ├── app.manifest   ← asInvoker, PerMonitorV2 DPI
    ├── App.xaml[.cs]  ← точка входа, глобальный обработчик ошибок
    ├── MainWindow.xaml[.cs] ← главное окно, три вкладки
    ├── Styles\
    │   ├── Theme.xaml ← базовые стили и тёмная палитра
    │   └── Light.xaml ← светлая палитра
    ├── Models\
    │   ├── AutostartItem.cs ← запись автозагрузки (имя, путь, источник, состояние)
    │   └── ProcessItem.cs   ← процесс (PID, имя, память, иконка)
    └── Services\
        ├── AutostartService.cs ← чтение/запись Run, Startup, Task Scheduler
        ├── AppServices.cs      ← Hamachi и Cowork через WMI
        ├── ProcessService.cs   ← перечисление процессов, kill, suspend
        └── IconCache.cs        ← вытаскивание иконок exe через Shell
```

---

## Горячие клавиши

| Клавиша | Действие |
|---|---|
| `F5` | Обновить все вкладки |
| `Ctrl + F` | Фокус в поле поиска (с выделением) |
| `Ctrl + 1 / Ctrl + 2` | Переключение вкладок |
| `Del` | Завершить выделенный процесс / отключить включённый пункт автозагрузки |
| `Esc` | Очистить поиск |
| Правый клик по строке | Контекстное меню: открыть папку, копировать путь, копировать PID |

Пункты автозагрузки сгруппированы по источнику (HKCU · HKLM · папки · планировщик), фильтр поиска работает по обеим вкладкам сразу. Процессы автообновляются каждые 3 секунды — колонка CPU% показывает текущую нагрузку, подсвечивается жёлтым при `≥ 10 %`.

## Где хранятся настройки и логи

- `%LocalAppData%\ProcMEN\settings.json` — размер и позиция окна, выбранная вкладка, флаг «только фоновые», период автообновления. Удалить файл — сброс к дефолтам.
- `%LocalAppData%\ProcMEN\procmen.log` — лог всех важных операций и ошибок. Каждая запись содержит имя файла и номер строки откуда пришла (`MainWindow.xaml.cs:742`). Падения UI-потока сохраняются с полным стектрейсом и всеми inner exceptions. Файл ротируется при 5 МБ (становится `procmen.log.old`).
- Если программа «закрылась и сдохла» — открой `procmen.log`, в конце будет блок `[FATAL]` с полным трейсом.

## Экспорт в CSV и JSON

Кнопка «⤓ Экспорт» сохраняет строки с учётом поиска и сортировки. Все вкладки поддерживают CSV для Excel с разделителем «точка с запятой» и UTF-8 BOM. Для автозагрузки можно выбрать JSON. Статистика внизу тоже учитывает фильтр.

---

## Создание GitHub Release с готовым .exe

Второй скрипт — `release-to-github.ps1` — создаёт релиз на GitHub, пушит тег и прикрепляет файлы (по умолчанию `publish\ProcMEN.exe`).

```powershell
# сначала собери релиз
dotnet publish ProcMEN\ProcMEN.csproj -c Release -o publish

# потом опубликуй
.\release-to-github.ps1 -Tag v1.0.0 -Token ghp_xxx
```

Что скрипт делает:
1. Проверяет токен и репозиторий (как publish-to-github.ps1).
2. Создаёт git-тег на HEAD, если его нет локально → пушит на origin.
3. Создаёт GitHub Release (или обновляет существующий при `-Overwrite`).
4. Автоматически генерирует release notes через `/releases/generate-notes` на основе коммитов.
5. Загружает каждый файл из `-Assets` через uploads.github.com с таймингом.
6. Сверяет размер и state загруженного asset'а с локальным файлом.

### Параметры

| Параметр | По умолчанию | Описание |
|---|---|---|
| `-Tag` | **обязателен** | Имя тега, например `v1.0.0` |
| `-Title` | `ProcMEN <Tag>` | Заголовок релиза |
| `-Notes` | —  | Markdown-текст описания (если пусто — сгенерит GitHub) |
| `-NotesFile` | — | Путь к файлу с описанием (перекрывает `-Notes`) |
| `-Assets` | `publish\ProcMEN.exe` | Массив путей к файлам |
| `-Branch` | `main` | На какой ветке тег |
| `-Draft` | флаг | Создать как черновик |
| `-Prerelease` | флаг | Отметить как pre-release |
| `-Overwrite` | флаг | Если релиз уже есть — снести старые assets и залить заново |

---

## Публикация своей копии на GitHub

Скрипт `publish-to-github.ps1` проверяет Git и доступ к GitHub, при необходимости создаёт публичный репозиторий, пушит ветку и сверяет HEAD. Для исходного репозитория он также исправляет старое описание с вопросительными знаками. Для этого нужны права изменения описания. Свои описания форков скрипт сохраняет.

### 1. Создай Personal Access Token

Перейди по ссылке — scope `repo` уже выбран, остаётся нажать "Generate":

**[github.com/settings/tokens/new?scopes=repo&description=ProcMEN%20publish](https://github.com/settings/tokens/new?scopes=repo&description=ProcMEN%20publish)**

Скопируй токен (он показывается один раз).

### 2. Запусти скрипт

```powershell
cd C:\Users\KOT\Desktop\ProcMEN
.\publish-to-github.ps1 -Token ghp_xxxxxxxxxxxx
```

или через переменную окружения (токен не светится в истории PowerShell):

```powershell
$env:GITHUB_TOKEN = 'ghp_xxxxxxxxxxxx'
.\publish-to-github.ps1
```

### Параметры

| Параметр | По умолчанию | Описание |
|---|---|---|
| `-Repo` | `ProcMEN` | Имя репо на GitHub |
| `-Owner` | логин из токена | Куда пушить (user или org) |
| `-Token` | `$env:GITHUB_TOKEN` | PAT. Если пусто — спросит интерактивно без эха |
| `-Branch` | `main` | Какую ветку пушить |
| `-Private` | — флаг | Создать приватный репо (по умолчанию публичный) |

### Автопроверки на каждом шаге

- `git` есть в PATH, текущая папка — git-репозиторий, есть хотя бы один коммит.
- `api.github.com` отвечает.
- Токен валиден: `GET /user` → узнаём логин.
- Репо существует или создаётся через `POST /user/repos` (или `/orgs/{org}/repos` для организации).
- После push: `GET /repos/{owner}/{repo}/git/ref/heads/{branch}` → сверка SHA с локальным `git rev-parse HEAD`.
- Сверка числа коммитов (через `Link` заголовок).
- Чистка токена из `origin URL` — остаётся обычный `https://github.com/.../ProcMEN.git`.

Если на любом шаге что-то не так — скрипт останавливается с внятной причиной (красным), ничего не ломает. Токен из origin снимается даже если push провалился.

## Как это работает

### Автозагрузка — что мы сканируем

| Источник | Путь |
|---|---|
| Реестр (пользователь) | `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` |
| Реестр (пользователь, RunOnce) | `HKCU\Software\Microsoft\Windows\CurrentVersion\RunOnce` |
| Реестр (система) | `HKLM\Software\Microsoft\Windows\CurrentVersion\Run` |
| Реестр (32-бит на 64-бит) | `HKLM\Software\Wow6432Node\Microsoft\Windows\CurrentVersion\Run` |
| Папка (пользователь) | `%AppData%\Microsoft\Windows\Start Menu\Programs\Startup` |
| Папка (все) | `%ProgramData%\Microsoft\Windows\Start Menu\Programs\StartUp` |
| Планировщик задач | задачи с триггером `LogonTrigger` или `BootTrigger` |
| Службы приложений | `Hamachi2Svc`, `CoworkVMService` |

### Включение / отключение — главный трюк

Windows держит отдельный ключ, где отмечает, какие пункты автозагрузки сейчас разрешены:

```
HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run
HKLM\Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run
HKCU\...\Explorer\StartupApproved\StartupFolder
```

Значение — REG_BINARY из 12 байт. Первый байт решает всё:

- `02` — пункт включён
- `03` — пункт отключён

Остальные 11 байт — таймстамп (FILETIME) + паддинг. Мы читаем первый байт и переключаем его. Запись в самом `Run` **не трогается** — если захочешь вернуть, всё остаётся на месте.

Для задач планировщика — вызов `task.Enabled = false` через COM `Schedule.Service` (dynamic, никакого NuGet).

### Процессы

- `Process.GetProcesses()` — быстро, нативно.
- Иконка — `System.Drawing.Icon.ExtractAssociatedIcon(exePath)` → `BitmapSource`, кэшируется в `IconCache` по пути exe.
- Фильтр «только фоновые» — процессы без `MainWindowHandle` (невидимое окно).
- Kill — `Process.Kill()`.
- Suspend/Resume — `NtSuspendProcess` / `NtResumeProcess` из `ntdll.dll` через P/Invoke.
- CPU% — delta `TotalProcessorTime` между двумя снимками, делённая на `(dt × CoreCount) × 100`.

### Запрет запуска (вкладка «Запрет запуска»)

Стандартный Windows-механизм **Image File Execution Options** (IFEO):

```
HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options\<exeName.exe>
    Debugger          = C:\Windows\System32\systray.exe   ← заглушка
    ProcMENBlocked    = 1  (DWORD)                        ← наш маркер
```

При любой попытке запустить `exeName.exe` Windows вместо него запускает `Debugger` — пустую системную заглушку `systray.exe` (не показывает окно, завершается сразу). Текущий уже работающий процесс не убивается, но стартовать он больше не может — ни вручную, ни из автозагрузки, ни из планировщика.

**Маркер `ProcMENBlocked`** отличает НАШИ блокировки от админских настроек Microsoft (в IFEO бывают записи для отладки драйверов и системных процессов). Разблокировать мы можем только то, что помечено нами.

Нужны **админ-права** (HKLM). Без них кнопки блокировки выдают подсказку «Нажми перезапустить от админа».

### Куда смотреть, если хочу поменять X

| Хочу... | Иди в |
|---|---|
| Добавить новый источник автозагрузки | `Services\AutostartService.cs` — метод `Scan` |
| Сменить цвета/шрифты | `Styles\Theme.xaml` |
| Поменять раскладку окна | `MainWindow.xaml` |
| Добавить колонку в список | модель (`AutostartItem` или `ProcessItem`) + XAML вкладки |
| Поменять как работает поиск | `MainWindow.xaml.cs` — методы фильтра `ICollectionView` |
| Логика отключения | `AutostartService.SetEnabled` |

---

## Зависимости

- **.NET SDK 8.0** (уже стоит: `8.0.318`). Проверка: `dotnet --list-sdks`.
- **Windows 10 1809+** (манифест заявлен для Win10/11).
- Никаких внешних NuGet-пакетов. Всё на стандартной библиотеке .NET + Win32 через COM и P/Invoke.

---

## Права доступа

- Для чтения автозагрузки админ не нужен — `HKCU` читается всегда, `HKLM` доступен на чтение.
- Для **записи** в `HKLM\...\Run` и `StartupApproved` нужен админ. Приложение при попытке ловит `UnauthorizedAccessException` и предлагает перезапуск от администратора (манифест стоит `asInvoker`, UAC не дёргается на каждом запуске).
- Для kill/suspend системных процессов — тоже нужен админ.

---

## Что ещё планируется

Смотри **HANDOFF.md** — там живой список открытых хвостов.
