<#
.SYNOPSIS
  Збирає VRoom для Meta Quest і завантажує APK у канал магазину Meta (за замовчуванням ALPHA).

.DESCRIPTION
  1. Бере AndroidBundleVersionCode з ProjectSettings і збільшує його на 1 (магазин приймає лише більший код).
  2. Збирає Builds/Quest/VRoom.apk через Unity у пакетному режимі (Unity з цим проєктом має бути закрита).
  3. Завантажує APK утилітою Meta ovr-platform-util у вибраний канал.

  App ID і App Secret (Meta Horizon Developer Dashboard > ваш застосунок > Development > API)
  беруться зі змінних середовища VROOM_META_APP_ID / VROOM_META_APP_SECRET або з файлу
  tools/quest/meta-app.local.json, який скрипт сам створить при першому запуску. Файл не потрапляє в git.

.EXAMPLE
  .\tools\quest\upload-quest.ps1 -Notes "Нові меблі"
.EXAMPLE
  .\tools\quest\upload-quest.ps1 -SkipBuild      # завантажити вже зібраний APK
.EXAMPLE
  .\tools\quest\upload-quest.ps1 -NoUpload       # лише зібрати APK з новим versionCode
#>
param(
    [string]$Notes = "",
    [string]$Channel = "ALPHA",
    [ValidateSet("TEENS_AND_ADULTS", "MIXED_AGES", "CHILDREN")]
    [string]$AgeGroup = "TEENS_AND_ADULTS",
    [string]$VersionName = "",
    [switch]$SkipBuild,
    [switch]$NoUpload
)

$ErrorActionPreference = "Stop"
$Root = (Resolve-Path (Join-Path $PSScriptRoot "..\..")).Path
$Apk = Join-Path $Root "Builds\Quest\VRoom.apk"
$ProjectSettings = Join-Path $Root "ProjectSettings\ProjectSettings.asset"
$ConfigFile = Join-Path $PSScriptRoot "meta-app.local.json"
$Log = Join-Path $Root "Builds\quest-build.log"

function Write-Step([string]$Text) { Write-Host ""; Write-Host "==> $Text" -ForegroundColor Cyan }
function Stop-WithError([string]$Text) { Write-Host ""; Write-Host "ПОМИЛКА: $Text" -ForegroundColor Red; exit 1 }

function Find-Unity {
    $version = (Select-String -Path (Join-Path $Root "ProjectSettings\ProjectVersion.txt") -Pattern "^m_EditorVersion:\s*(\S+)").Matches[0].Groups[1].Value
    $candidates = @(
        "$env:ProgramFiles\Unity\Hub\Editor\$version\Editor\Unity.exe",
        "${env:ProgramFiles(x86)}\Unity\Hub\Editor\$version\Editor\Unity.exe"
    )
    foreach ($c in $candidates) { if (Test-Path $c) { return $c } }
    Stop-WithError "Не знайдено Unity $version. Встановіть її через Unity Hub."
}

function Test-ProjectOpen {
    $lock = Join-Path $Root "Temp\UnityLockfile"
    if (-not (Test-Path $lock)) { return $false }
    try { $s = [System.IO.File]::Open($lock, "Open", "ReadWrite", "None"); $s.Close(); return $false }
    catch { return $true }
}

function Find-PlatformUtil {
    $local = Join-Path $PSScriptRoot "ovr-platform-util.exe"
    if (Test-Path $local) { return $local }
    $cmd = Get-Command "ovr-platform-util.exe" -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }
    Write-Host "Утиліти Meta ovr-platform-util ще немає." -ForegroundColor Yellow
    Write-Host "Відкриваю сторінку завантаження. Завантажте ovr-platform-util.exe і покладіть його сюди:"
    Write-Host "  $local"
    Start-Process "https://developers.meta.com/vr/downloads/package/platform-utils-cli-pc/"
    Stop-WithError "Після цього запустіть скрипт ще раз (з -SkipBuild, якщо APK уже зібрано)."
}

function Get-Credentials {
    $appId = $env:VROOM_META_APP_ID
    $secret = $env:VROOM_META_APP_SECRET
    if ((-not $appId -or -not $secret) -and (Test-Path $ConfigFile)) {
        $cfg = Get-Content $ConfigFile -Raw | ConvertFrom-Json
        if (-not $appId) { $appId = $cfg.appId }
        if (-not $secret) { $secret = $cfg.appSecret }
    }
    if (-not $appId -or -not $secret) {
        Write-Host "Потрібні App ID і App Secret застосунку VRoom." -ForegroundColor Yellow
        Write-Host "Де взяти: developers.meta.com > My projects > VRoom > Development > API."
        if (-not $appId) { $appId = (Read-Host "App ID").Trim() }
        if (-not $secret) {
            $secure = Read-Host "App Secret (не показується)" -AsSecureString
            $secret = [System.Runtime.InteropServices.Marshal]::PtrToStringAuto([System.Runtime.InteropServices.Marshal]::SecureStringToBSTR($secure)).Trim()
        }
        if (-not $appId -or -not $secret) { Stop-WithError "App ID і App Secret не можуть бути порожніми." }
        @{ appId = $appId; appSecret = $secret } | ConvertTo-Json | Set-Content -Path $ConfigFile -Encoding utf8
        Write-Host "Збережено в $ConfigFile (цей файл не потрапляє в git)."
    }
    return @{ AppId = $appId; Secret = $secret }
}

# ---- 1-2. Збірка ----
if (-not $SkipBuild) {
    if (Test-ProjectOpen) { Stop-WithError "Проєкт VRoom відкритий в Unity. Закрийте Unity і запустіть скрипт знову." }

    $current = [int](Select-String -Path $ProjectSettings -Pattern "^\s*AndroidBundleVersionCode:\s*(\d+)").Matches[0].Groups[1].Value
    $next = $current + 1
    Write-Step "Збираю APK: versionCode $current -> $next (журнал: $Log)"

    $unity = Find-Unity
    $before = if (Test-Path $Apk) { (Get-Item $Apk).LastWriteTime } else { [datetime]::MinValue }
    $unityArgs = @("-batchmode", "-quit", "-projectPath", "`"$Root`"", "-buildTarget", "Android",
        "-executeMethod", "VRoom.EditorTools.BuildQuest.RunFromCommandLine",
        "-versionCode", "$next", "-logFile", "`"$Log`"")
    if ($VersionName) { $unityArgs += @("-versionName", "`"$VersionName`"") }

    $p = Start-Process -FilePath $unity -ArgumentList $unityArgs -Wait -PassThru -NoNewWindow
    if ($p.ExitCode -ne 0 -or -not (Test-Path $Apk) -or (Get-Item $Apk).LastWriteTime -le $before) {
        Write-Host (Get-Content $Log -Tail 30 | Out-String)
        Stop-WithError "Збірка не вдалася (код $($p.ExitCode)). Повний журнал: $Log"
    }
    $mb = [math]::Round((Get-Item $Apk).Length / 1MB, 1)
    Write-Host "Готово: $Apk ($mb МБ, versionCode $next)" -ForegroundColor Green
}
elseif (-not (Test-Path $Apk)) {
    Stop-WithError "Немає $Apk. Запустіть скрипт без -SkipBuild."
}

if ($NoUpload) { Write-Host "Завантаження пропущено (-NoUpload)."; exit 0 }

# ---- 3. Завантаження ----
$util = Find-PlatformUtil
$cred = Get-Credentials
Write-Step "Завантажую в канал $Channel застосунку $($cred.AppId)"

$uploadArgs = @("upload-quest-build", "--age-group", $AgeGroup,
    "--app-id", $cred.AppId, "--app-secret", $cred.Secret,
    "--apk", $Apk, "--channel", $Channel)
if ($Notes) { $uploadArgs += @("--notes", $Notes) }

& $util @uploadArgs
if ($LASTEXITCODE -ne 0) { Stop-WithError "Meta не прийняла збірку (код $LASTEXITCODE). Повідомлення утиліти вище." }

Write-Host ""
Write-Host "Завантажено в $Channel. Окуляри оновлять VRoom самі; щоб швидше: Бібліотека > VRoom > Оновити." -ForegroundColor Green
