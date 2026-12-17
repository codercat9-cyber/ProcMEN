<#
.SYNOPSIS
  Публикует репозиторий ProcMEN на GitHub через Personal Access Token.
  Без confirm-диалогов, с автопроверками на каждом шаге.

.DESCRIPTION
  Что делает скрипт:
    1. Проверяет наличие git и доступ к api.github.com.
    2. Проверяет токен через GET /user (узнаёт логин владельца).
    3. Создаёт репозиторий на GitHub, если его ещё нет (public по умолчанию).
    4. Настраивает origin на HTTPS с embed-токеном для push.
    5. Пушит текущую ветку (по умолчанию main) со всеми тегами.
    6. Сверяет локальный HEAD с удалённым через API — убеждается, что всё долетело.
    7. Чистит URL origin от токена (чтобы он не светился в .git/config).

.PARAMETER Repo
  Имя репозитория на GitHub. По умолчанию "ProcMEN".

.PARAMETER Owner
  Логин владельца. Если не указан — берётся из токена (GET /user).

.PARAMETER Token
  Personal Access Token с scope "repo". Можно задать как параметр,
  как $env:GITHUB_TOKEN, или скрипт спросит интерактивно (без эха).

  Создать токен:
    https://github.com/settings/tokens/new?scopes=repo&description=ProcMEN%20publish

  Нужен именно classic PAT со scope "repo" (чтобы создать публичный репозиторий
  и пушить в него). Fine-grained тоже подойдёт, но проще classic.

.PARAMETER Branch
  Ветка для push. По умолчанию "main".

.PARAMETER Private
  Создать приватный репозиторий. По умолчанию публичный (open source).

.EXAMPLE
  .\publish-to-github.ps1 -Token ghp_xxx
  # создаст public-репо "ProcMEN" в твоём аккаунте и запушит main

.EXAMPLE
  $env:GITHUB_TOKEN = 'ghp_xxx'; .\publish-to-github.ps1 -Repo MyFork -Private

.NOTES
  Скрипт ничего не удаляет и ничего не форсит. Если репо уже есть и в нём
  чужой код — push может быть отклонён, скрипт сообщит и остановится.
#>

[CmdletBinding()]
param(
    [string]$Repo    = 'ProcMEN',
    [string]$Owner   = '',
    [string]$Token   = $env:GITHUB_TOKEN,
    [string]$Branch  = 'main',
    [switch]$Private
)

$ErrorActionPreference = 'Stop'
$ProgressPreference    = 'SilentlyContinue'

function Write-Step  ([string]$msg) { Write-Host "→  $msg" -ForegroundColor Cyan }
function Write-Ok    ([string]$msg) { Write-Host "✓  $msg" -ForegroundColor Green }
function Write-Warn2 ([string]$msg) { Write-Host "!  $msg" -ForegroundColor Yellow }
function Write-Fail  ([string]$msg) { Write-Host "✗  $msg" -ForegroundColor Red; exit 1 }

Write-Host ''
Write-Host 'ProcMEN → GitHub publisher' -ForegroundColor White
Write-Host '──────────────────────────'

# 1. Токен
if (-not $Token) {
    Write-Warn2 'Токен не задан параметром и переменной окружения $env:GITHUB_TOKEN.'
    Write-Host  '  Создать токен: https://github.com/settings/tokens/new?scopes=repo&description=ProcMEN%20publish'
    $sec = Read-Host -Prompt 'Введи PAT (ввод скрыт)' -AsSecureString
    $Token = [Runtime.InteropServices.Marshal]::PtrToStringAuto(
        [Runtime.InteropServices.Marshal]::SecureStringToBSTR($sec))
    if (-not $Token) { Write-Fail 'Пустой токен — выхожу.' }
}
$headers = @{
    Authorization = "token $Token"
    Accept        = 'application/vnd.github+json'
    'User-Agent'  = 'ProcMEN-publisher'
}

# 2. git на месте?
Write-Step 'Проверяю git...'
try { $gitVer = & git --version } catch { Write-Fail "git не найден в PATH: $_" }
Write-Ok "$gitVer"

# 3. Текущая папка — git-репозиторий?
Write-Step 'Проверяю, что текущая папка — git-репозиторий...'
try { $topLevel = & git rev-parse --show-toplevel 2>$null } catch { }
if (-not $topLevel) { Write-Fail 'Не git-репозиторий. Запусти из корня ProcMEN, где лежит .git.' }
Write-Ok "репозиторий: $topLevel"

# 4. Есть ли коммиты?
try { $head = & git rev-parse HEAD 2>$null } catch { }
if (-not $head) { Write-Fail 'В репозитории нет коммитов. Сначала сделай хотя бы один commit.' }
Write-Ok "HEAD: $head"

# 5. GitHub доступен?
Write-Step 'Проверяю доступ к api.github.com...'
try {
    $meta = Invoke-RestMethod -Uri 'https://api.github.com/meta' -Headers @{ 'User-Agent' = 'ProcMEN-publisher' } -TimeoutSec 15
    Write-Ok "api.github.com отвечает (verifiable_password_authentication=$($meta.verifiable_password_authentication))"
} catch { Write-Fail "нет доступа к api.github.com: $($_.Exception.Message)" }

# 6. Токен валиден — кто мы?
Write-Step 'Проверяю токен (GET /user)...'
try {
    $me = Invoke-RestMethod -Uri 'https://api.github.com/user' -Headers $headers -TimeoutSec 15
} catch {
    Write-Fail "токен отклонён GitHub-ом: $($_.Exception.Message). Проверь scope 'repo'."
}
Write-Ok "залогинен как: $($me.login)  (id=$($me.id))"
if (-not $Owner) { $Owner = $me.login }

# 7. Репозиторий существует?
$repoUrl = "https://api.github.com/repos/$Owner/$Repo"
Write-Step "Проверяю $Owner/$Repo ..."
$exists = $null
try {
    $exists = Invoke-RestMethod -Uri $repoUrl -Headers $headers -TimeoutSec 15
    Write-Ok "репозиторий уже существует: $($exists.html_url)  (private=$($exists.private))"
} catch {
    if ($_.Exception.Response.StatusCode -ne 404) { Write-Fail "ошибка проверки: $($_.Exception.Message)" }
    Write-Warn2 "не найден — создам"
}

$description = 'ProcMEN — менеджер автозагрузки и фоновых процессов Windows (WPF .NET 8)'
$jsonType = 'application/json; charset=utf-8'
# Исправляем только старую испорченную строку ProcMEN. Своё описание форка сохраняем.
if ($exists -and $exists.full_name -eq 'codercat9-cyber/ProcMEN' -and
    $exists.description -match '^ProcMEN [-—?] \?+ \?+ \? \?+ \?+ Windows \(WPF \.NET 8\)$') {
    $repair = @{ description = $description } | ConvertTo-Json
    $updated = Invoke-RestMethod -Method PATCH -Uri $repoUrl -Headers $headers -TimeoutSec 20 -ContentType $jsonType -Body ([Text.Encoding]::UTF8.GetBytes($repair))
    if ($updated.description -cne $description) { Write-Fail 'GitHub вернул другое описание' }
    Write-Ok 'Кириллица в описании восстановлена'
}

# 8. Создать если нет
if (-not $exists) {
    Write-Step "Создаю репозиторий $Owner/$Repo ..."
    $body = @{
        name        = $Repo
        description = $description
        private     = [bool]$Private
        has_issues  = $true
        has_wiki    = $false
        auto_init   = $false
    } | ConvertTo-Json
    $createUrl = if ($Owner -eq $me.login) {
        'https://api.github.com/user/repos'
    } else {
        "https://api.github.com/orgs/$Owner/repos"
    }
    $create = Invoke-RestMethod -Method POST -Uri $createUrl -Headers $headers -Body ([Text.Encoding]::UTF8.GetBytes($body)) -ContentType $jsonType -TimeoutSec 20
    Write-Ok "создан: $($create.html_url)"
}

# 9. Настройка origin (с токеном для push)
$cleanUrl   = "https://github.com/$Owner/$Repo.git"
$tokenUrl   = "https://x-access-token:$Token@github.com/$Owner/$Repo.git"

Write-Step 'Настраиваю remote origin ...'
$remotes = & git remote
if ($remotes -contains 'origin') {
    & git remote set-url origin $tokenUrl | Out-Null
} else {
    & git remote add origin $tokenUrl | Out-Null
}
Write-Ok "origin → $cleanUrl"

# 10. Push
# ErrorActionPreference=Stop ломает git: git честно пишет в stderr
# «branch 'main' set up to track...» даже при успешном push, и это
# трактуется как terminating error. Поэтому для этого блока — Continue.
Write-Step "Пушу ветку '$Branch' (+ теги) ..."
$pushFailed = $false
$pushMsg = ''
$oldPref = $ErrorActionPreference
$ErrorActionPreference = 'Continue'
try {
    $pushOut = & git push -u origin $Branch 2>&1
    foreach ($line in $pushOut) { Write-Host "   $line" }
    if ($LASTEXITCODE -ne 0) {
        $pushFailed = $true
        $pushMsg = "git push вернул код $LASTEXITCODE. Последняя строка: '$($pushOut | Select-Object -Last 1)'"
    }

    if (-not $pushFailed) {
        $tagsOut = & git push origin --tags 2>&1
        foreach ($line in $tagsOut) { Write-Host "   $line" }
        if ($LASTEXITCODE -ne 0) {
            # Теги без push_tags права — не критично, просто предупреждение.
            Write-Warn2 "push тегов вернул код $LASTEXITCODE (игнорирую — ветка главнее)"
        }
    }
} finally {
    $ErrorActionPreference = $oldPref
}

if ($pushFailed) {
    & git remote set-url origin $cleanUrl | Out-Null
    Write-Fail "push не прошёл: $pushMsg"
}
Write-Ok 'push завершён (или ветка уже актуальна)'

# 11. Снимаем токен из origin (токен не должен лежать в .git/config)
Write-Step 'Убираю токен из origin URL ...'
& git remote set-url origin $cleanUrl | Out-Null
$check = & git remote get-url origin
if ($check -ne $cleanUrl) { Write-Fail "origin остался с токеном: $check" }
Write-Ok "origin: $cleanUrl"

# 12. Проверка: HEAD на GitHub совпадает с локальным?
Write-Step "Сверяю удалённый HEAD ветки '$Branch' с локальным ..."
Start-Sleep -Seconds 2  # GitHub иногда отстаёт на пару секунд
try {
    $remoteRef = Invoke-RestMethod -Uri "$repoUrl/git/ref/heads/$Branch" -Headers $headers -TimeoutSec 20
    $remoteSha = $remoteRef.object.sha
    if ($remoteSha -eq $head) {
        Write-Ok "удалённый HEAD = $remoteSha   (совпадает с локальным)"
    } else {
        Write-Fail "НЕсовпадение SHA:  локальный=$head   удалённый=$remoteSha"
    }
} catch { Write-Fail "не смог получить удалённый ref: $($_.Exception.Message)" }

# 13. Сверяем счётчик коммитов (bonus-проверка; HEAD-сверка выше
#     уже гарантирует консистентность. Link-заголовок на PS 5 ведёт
#     себя по-разному, поэтому обёрнуто и ошибка идёт в info.)
$localCount = (& git rev-list --count $Branch).Trim()
Write-Step "Локальных коммитов в ветке '$Branch': $localCount"
try {
    $resp = Invoke-WebRequest -Uri "$repoUrl/commits?sha=$Branch&per_page=1" -Headers $headers -TimeoutSec 15 -UseBasicParsing
    $raw = $resp.RawContent
    if ($raw -and $raw -match 'Link:[^\r\n]*[?&]page=(\d+)[^>]*>;\s*rel="last"') {
        $remoteCount = [int]$Matches[1]
        if ([int]$localCount -eq $remoteCount) {
            Write-Ok "удалённых коммитов: $remoteCount (совпадает)"
        } else {
            Write-Warn2 "удалённо=$remoteCount vs локально=$localCount (норм, если на GitHub были PR)"
        }
    } else {
        Write-Host "   (API не вернул Link-заголовок — коммитов немного, счётчик пропускаем)" -ForegroundColor DarkGray
    }
} catch { Write-Host "   (счётчик коммитов пропущен: $($_.Exception.Message))" -ForegroundColor DarkGray }

# 14. Итог
Write-Host ''
Write-Host "Всё долетело." -ForegroundColor Green
Write-Host "Репозиторий:  https://github.com/$Owner/$Repo" -ForegroundColor White
Write-Host "Clone:        git clone $cleanUrl" -ForegroundColor White
Write-Host ''
