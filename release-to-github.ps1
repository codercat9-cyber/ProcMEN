<#
.SYNOPSIS
  Создаёт GitHub Release и прикрепляет файлы (релизный .exe и т.п.).
  Без подтверждений, с автопроверками на каждом шаге.

.DESCRIPTION
  Что делает скрипт:
    1. Проверяет git, токен, доступ к GitHub (как publish-to-github.ps1).
    2. Проверяет, что все файлы из -Assets существуют локально.
    3. Создаёт git-тег на HEAD локально (если его ещё нет), пушит на origin.
    4. Проверяет на GitHub, существует ли уже релиз с таким тегом:
         - нет → создаёт новый;
         - есть и -Overwrite не задан → останавливается с ошибкой;
         - есть и -Overwrite → удаляет старые assets, оставляет сам release.
    5. Генерирует release notes через GitHub API /releases/generate-notes
       (автоматические заметки на основе коммитов между тегами),
       если -Notes не задан параметром.
    6. Загружает каждый asset через uploads.github.com с progress-выводом.
    7. Сверяет размер каждого загруженного asset'а с локальным файлом.

.PARAMETER Repo
  Имя репозитория. По умолчанию "ProcMEN".

.PARAMETER Owner
  Логин владельца. Если пусто — берётся из токена.

.PARAMETER Token
  Personal Access Token с scope "repo".
  Создать: https://github.com/settings/tokens/new?scopes=repo&description=ProcMEN%20release

.PARAMETER Tag
  Git-тег релиза, например "v1.0.0". Обязательный.

.PARAMETER Title
  Заголовок релиза. По умолчанию "ProcMEN <Tag>".

.PARAMETER Notes
  Текст релиза (markdown). Если не задан — генерируется GitHub-ом автоматически
  на основе коммитов и PR между предыдущим тегом и текущим.

.PARAMETER NotesFile
  Путь к файлу с текстом релиза (markdown). Перекрывает -Notes если задан.

.PARAMETER Assets
  Массив путей к файлам, которые прикрепляются к релизу.
  По умолчанию: @("publish\ProcMEN.exe").

.PARAMETER Branch
  На какой ветке делать тег. По умолчанию "main".

.PARAMETER Draft
  Создать как черновик (не публичный, не рассылается watcher'ам).

.PARAMETER Prerelease
  Отметить как предрелиз.

.PARAMETER Overwrite
  Если релиз с таким тегом уже есть — снести старые assets и залить новые.
  Без этого флага скрипт остановится с ошибкой.

.EXAMPLE
  .\release-to-github.ps1 -Tag v1.0.0 -Token (Get-Content .\token.txt -Raw).Trim()
  # создаст релиз ProcMEN v1.0.0 и прикрепит publish\ProcMEN.exe

.EXAMPLE
  .\release-to-github.ps1 -Tag v1.1.0 -Assets @('publish\ProcMEN.exe','publish\ProcMEN.zip') -Overwrite

.NOTES
  Если asset больше 2 ГБ — uploads.github.com его отклонит.
  Для ~100 МБ файлов upload занимает минуту-две, прогресс пишется в консоль.
#>

[CmdletBinding()]
param(
    [string]$Repo       = 'ProcMEN',
    [string]$Owner      = '',
    [string]$Token      = $env:GITHUB_TOKEN,
    [Parameter(Mandatory=$true)][string]$Tag,
    [string]$Title      = '',
    [string]$Notes      = '',
    [string]$NotesFile  = '',
    [string[]]$Assets   = @('publish\ProcMEN.exe'),
    [string]$Branch     = 'main',
    [switch]$Draft,
    [switch]$Prerelease,
    [switch]$Overwrite
)

$ErrorActionPreference = 'Stop'
$ProgressPreference    = 'SilentlyContinue'

function Write-Step  ([string]$msg) { Write-Host "→  $msg" -ForegroundColor Cyan }
function Write-Ok    ([string]$msg) { Write-Host "✓  $msg" -ForegroundColor Green }
function Write-Warn2 ([string]$msg) { Write-Host "!  $msg" -ForegroundColor Yellow }
function Write-Fail  ([string]$msg) { Write-Host "✗  $msg" -ForegroundColor Red; exit 1 }

Write-Host ''
Write-Host "ProcMEN → GitHub Release publisher   [$Tag]" -ForegroundColor White
Write-Host '──────────────────────────────────────────'

# 1. Токен
if (-not $Token) {
    Write-Warn2 'Токен не задан параметром и переменной окружения $env:GITHUB_TOKEN.'
    Write-Host  '  Создать токен: https://github.com/settings/tokens/new?scopes=repo&description=ProcMEN%20release'
    $sec = Read-Host -Prompt 'Введи PAT (ввод скрыт)' -AsSecureString
    $Token = [Runtime.InteropServices.Marshal]::PtrToStringAuto(
        [Runtime.InteropServices.Marshal]::SecureStringToBSTR($sec))
    if (-not $Token) { Write-Fail 'Пустой токен — выхожу.' }
}
$apiHeaders = @{
    Authorization = "token $Token"
    Accept        = 'application/vnd.github+json'
    'User-Agent'  = 'ProcMEN-release-publisher'
}

# 2. git на месте + текущая папка — репо
try { $null = & git --version } catch { Write-Fail "git не найден в PATH: $_" }
try { $topLevel = & git rev-parse --show-toplevel 2>$null } catch { }
if (-not $topLevel) { Write-Fail 'Не git-репозиторий. Запусти из корня ProcMEN.' }
try { $head = (& git rev-parse HEAD).Trim() } catch { Write-Fail 'В репозитории нет коммитов.' }
Write-Ok "HEAD: $head"

# 3. Проверка токена и логина
Write-Step 'Проверяю токен (GET /user)...'
try { $me = Invoke-RestMethod -Uri 'https://api.github.com/user' -Headers $apiHeaders -TimeoutSec 15 }
catch { Write-Fail "токен отклонён GitHub-ом: $($_.Exception.Message). Нужен scope 'repo'." }
Write-Ok "залогинен как: $($me.login)"
if (-not $Owner) { $Owner = $me.login }

$repoUrl = "https://api.github.com/repos/$Owner/$Repo"

# 4. Репозиторий есть?
Write-Step "Проверяю $Owner/$Repo ..."
try { $null = Invoke-RestMethod -Uri $repoUrl -Headers $apiHeaders -TimeoutSec 15 }
catch { Write-Fail "репозиторий не найден: $($_.Exception.Message). Сначала publish-to-github.ps1." }
Write-Ok "репозиторий: https://github.com/$Owner/$Repo"

# 5. Все assets существуют?
Write-Step "Проверяю наличие файлов для выгрузки ($($Assets.Count) шт.)..."
$assetFiles = @()
foreach ($a in $Assets) {
    $full = Resolve-Path -LiteralPath $a -ErrorAction SilentlyContinue
    if (-not $full) { Write-Fail "файл не найден: $a" }
    $fi = Get-Item -LiteralPath $full
    Write-Host "   • $($fi.Name) — $([math]::Round($fi.Length / 1MB, 2)) МБ"
    $assetFiles += $fi
}
Write-Ok "все файлы на месте"

# 6. Создать тег локально если нет и запушить
Write-Step "Готовлю тег '$Tag' ..."
$localTag = & git tag -l $Tag
if (-not $localTag) {
    Write-Host "   тег ещё не существует — создаю на HEAD ($head)"
    & git tag -a $Tag -m "Release $Tag" 2>&1 | ForEach-Object { Write-Host "   $_" }
    if ($LASTEXITCODE -ne 0) { Write-Fail "git tag вернул код $LASTEXITCODE" }
} else {
    Write-Host "   тег уже есть локально"
}

$oldPref = $ErrorActionPreference
$ErrorActionPreference = 'Continue'
$tagPushOut = & git push origin $Tag 2>&1
foreach ($line in $tagPushOut) { Write-Host "   $line" }
$ErrorActionPreference = $oldPref
if ($LASTEXITCODE -ne 0) { Write-Fail "push тега упал: $(($tagPushOut | Select-Object -Last 1))" }
Write-Ok "тег $Tag на origin"

# 7. Существует ли уже release с этим тегом?
Write-Step "Проверяю, нет ли уже релиза с тегом $Tag ..."
$release = $null
try { $release = Invoke-RestMethod -Uri "$repoUrl/releases/tags/$Tag" -Headers $apiHeaders -TimeoutSec 15 }
catch {
    if ($_.Exception.Response.StatusCode -ne 404) { Write-Fail "ошибка проверки: $($_.Exception.Message)" }
}

if ($release) {
    if (-not $Overwrite) {
        Write-Fail "релиз $Tag уже существует: $($release.html_url). Передай -Overwrite для перезаливки assets."
    }
    Write-Warn2 "релиз существует — удаляю старые assets ($($release.assets.Count) шт.)"
    foreach ($a in $release.assets) {
        try {
            Invoke-RestMethod -Method DELETE -Uri $a.url -Headers $apiHeaders -TimeoutSec 20 | Out-Null
            Write-Host "   • удалён: $($a.name)"
        } catch { Write-Warn2 "не смог удалить $($a.name): $($_.Exception.Message)" }
    }
}

# 8. Готовим release body
if (-not $Title)  { $Title = "ProcMEN $Tag" }
$body = $Notes
if ($NotesFile -and (Test-Path -LiteralPath $NotesFile)) {
    Write-Step "Читаю release notes из $NotesFile ..."
    $body = Get-Content -LiteralPath $NotesFile -Raw -Encoding UTF8
} elseif (-not $body) {
    Write-Step 'Генерирую release notes через GitHub API ...'
    try {
        $gen = Invoke-RestMethod -Method POST -Uri "$repoUrl/releases/generate-notes" `
            -Headers $apiHeaders `
            -Body (@{ tag_name = $Tag; target_commitish = $Branch } | ConvertTo-Json) `
            -ContentType 'application/json' -TimeoutSec 30
        $body = $gen.body
        if (-not $body) { $body = "Release $Tag" }
        Write-Ok "сгенерировано $([math]::Round($body.Length/1024.0, 1)) КБ заметок"
    } catch {
        Write-Warn2 "generate-notes не ответил: $($_.Exception.Message). Оставлю пустое описание."
        $body = ''
    }
}

# 9. Создать release если его ещё нет
if (-not $release) {
    Write-Step "Создаю release $Tag ..."
    $createBody = @{
        tag_name         = $Tag
        target_commitish = $Branch
        name             = $Title
        body             = $body
        draft            = [bool]$Draft
        prerelease       = [bool]$Prerelease
    } | ConvertTo-Json -Depth 5
    try {
        $release = Invoke-RestMethod -Method POST -Uri "$repoUrl/releases" -Headers $apiHeaders `
            -Body ([Text.Encoding]::UTF8.GetBytes($createBody)) -ContentType 'application/json; charset=utf-8' -TimeoutSec 30
    } catch {
        Write-Fail "создание релиза упало: $($_.Exception.Message)"
    }
    Write-Ok "релиз создан: $($release.html_url)"
} else {
    Write-Step "Обновляю существующий релиз ..."
    $patchBody = @{
        name       = $Title
        body       = $body
        draft      = [bool]$Draft
        prerelease = [bool]$Prerelease
    } | ConvertTo-Json -Depth 5
    try {
        $release = Invoke-RestMethod -Method PATCH -Uri $release.url -Headers $apiHeaders `
            -Body ([Text.Encoding]::UTF8.GetBytes($patchBody)) -ContentType 'application/json; charset=utf-8' -TimeoutSec 30
    } catch { Write-Warn2 "не смог обновить метаданные: $($_.Exception.Message)" }
}

# 10. Upload assets
# Строим upload URL сами по ID релиза — надёжнее чем парсить upload_url.
# Формат: https://uploads.github.com/repos/{owner}/{repo}/releases/{id}/assets?name=...
if (-not $release.id) { Write-Fail "release.id пусто — не могу строить upload URL" }
$uploadBase = "https://uploads.github.com/repos/$Owner/$Repo/releases/$($release.id)/assets"
Write-Host "   (upload_url base: $uploadBase)" -ForegroundColor DarkGray
foreach ($fi in $assetFiles) {
    Write-Step "Загружаю $($fi.Name) ($([math]::Round($fi.Length / 1MB, 2)) МБ) ..."
    $url = "$uploadBase`?name=$([Uri]::EscapeDataString($fi.Name))"
    $uploadHeaders = @{
        Authorization  = "token $Token"
        Accept         = 'application/vnd.github+json'
        'User-Agent'   = 'ProcMEN-release-publisher'
    }
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    try {
        $resp = Invoke-RestMethod -Method POST -Uri $url -Headers $uploadHeaders `
            -ContentType 'application/octet-stream' -InFile $fi.FullName -TimeoutSec 600
    } catch {
        Write-Fail "upload $($fi.Name) упал: $($_.Exception.Message)"
    }
    $sw.Stop()
    $mbps = if ($sw.Elapsed.TotalSeconds -gt 0) { ($fi.Length / 1MB) / $sw.Elapsed.TotalSeconds } else { 0 }
    Write-Ok "загружено за $([math]::Round($sw.Elapsed.TotalSeconds, 1)) с (~$([math]::Round($mbps, 1)) МБ/с)"

    # 11. Сверка: API ответил size и state
    if ($resp.size -ne $fi.Length) {
        Write-Fail "размер на GitHub ($($resp.size)) не совпадает с локальным ($($fi.Length))"
    }
    if ($resp.state -ne 'uploaded') {
        Write-Warn2 "state=$($resp.state) (ожидался 'uploaded') — проверь релиз руками"
    } else {
        Write-Ok "state=uploaded, size=$($resp.size) байт (совпадает)  →  $($resp.browser_download_url)"
    }
}

# 12. Итог
Write-Host ''
Write-Host "Релиз опубликован." -ForegroundColor Green
Write-Host "URL:  $($release.html_url)" -ForegroundColor White
if ($Draft)      { Write-Warn2 'Это ЧЕРНОВИК — виден только тебе. Публикуй руками.' }
if ($Prerelease) { Write-Warn2 'Отмечен как pre-release.' }
Write-Host ''
