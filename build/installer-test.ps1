<#
.SYNOPSIS
  설치 프로그램 시험 (M13 설계 B·B5·B6). 노트북의 지금 계정에서 돌리고, 끝에 정리한다 (사용자 결정: 일회용 계정 안 만듦).
  화면에 앱 창(사용 조건 창)이 잠깐 뜬다: 게이트처럼 사용자에게 허락을 받은 뒤 돌린다.

.DESCRIPTION
  1. 사전 확인: 이미 설치돼 있거나(제거 등록 키) 바로가기가 있거나 ClutchLink가 실행 중이면 멈춘다 (실제 설치를 건드리지 않게).
  2. 조용한 설치 (바탕화면 바로가기 포함): 종료 코드 0, 설치된 파일 5개 = zip 항목(해시), 설치된 exe = 무설치 exe = app exe,
     제거 등록(버전), 시작 메뉴·바탕화면 바로가기가 설치된 exe를 가리킴, 설치 폴더에 다른 파일 없음 (제거 프로그램 제외).
  3. 같은 버전 다시 설치(복구): 종료 코드 0, 해시 그대로.
  4. 낮은 버전 덮어쓰기 막음: 등록된 버전을 잠시 99.0.0으로 바꾸고 설치 → 0이 아닌 종료 코드, 파일 그대로 (등록 값은 되돌린다).
  5. 실행 중 갱신·제거 막음: 설치된 exe를 격리 사용자 폴더(--demo --user-data)로 띄운 채 조용한 설치 → 종료 코드 7, 조용한 제거 → 0이 아닌 종료 코드,
     파일 그대로. 그다음 앱을 닫는다.
  6. 조용한 제거: 종료 코드 0, 설치 폴더·제거 등록·바로가기가 없음, 격리 사용자 폴더(데이터)는 남아 있음.
  7. 정리 (실패해도 항상): 남아 있으면 조용한 제거, 격리 사용자 폴더와 이번 시험이 만든 단일 파일 추출 캐시 삭제, 남은 흔적 목록 기록.
  대화형 마법사(조건 보기, 바로가기 선택·해제, 마침 실행)와 네트워크를 끊은 첫 실행은 사람이 본다: docs/loop/m13/installer-checklist.md.
  실사용 데이터 폴더(%LOCALAPPDATA%\ClutchLink)는 쓰지 않는다. 앱은 늘 --user-data 격리 폴더로 띄운다.

.PARAMETER Artifacts
  build.ps1 -Gate 산출물 폴더 (artifacts/<SHA 앞 10자리>). release/의 설치 파일을 시험한다.

.OUTPUTS
  <Artifacts>/installer-test/installer-test.json (단계별 결과·남은 흔적), Inno 로그. 경로는 기록에 남기지 않는다.
#>
param([Parameter(Mandatory)] [string] $Artifacts)
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
. (Join-Path $PSScriptRoot 'common.ps1')

$Artifacts = (Resolve-Path $Artifacts).Path
$out = Join-Path $Artifacts 'installer-test'
if (Test-Path $out) { Remove-Item -Recurse -Force $out }
New-Item -ItemType Directory -Force $out | Out-Null
$info = Get-Content (Join-Path $Artifacts 'release/release.json') -Encoding UTF8 -Raw | ConvertFrom-Json
$names = Get-ReleaseNames $info.version
$setup = Join-Path $Artifacts "release/$($names.setup)"
$appDir = Join-Path $env:LOCALAPPDATA 'Programs\ClutchLink'
$installedExe = Join-Path $appDir 'ClutchLink.exe'
$uninstaller = Join-Path $appDir 'unins000.exe'
$regPath = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\$($script:InstallerAppId)_is1"
$startLink = Join-Path ([Environment]::GetFolderPath('Programs')) 'ClutchLink.lnk'
$desktopLink = Join-Path ([Environment]::GetFolderPath('DesktopDirectory')) 'ClutchLink.lnk'
$extractBase = Join-Path ([IO.Path]::GetTempPath()) '.net\ClutchLink'
$testData = Join-Path ([IO.Path]::GetTempPath()) ('clutchlink-installer-test-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
$started = Get-Date
$result = [ordered]@{ version = $info.version; setupSha256 = Get-Sha256Text $setup; steps = [ordered]@{}; passed = $false }
$wantFiles = [ordered]@{}
foreach ($e in @($info.zipEntries)) { $wantFiles[[string]$e.name] = [string]$e.sha256 }
$releaseExe = Get-Sha256Text (Join-Path $Artifacts "release/$($names.exe)")
$appExe = Get-Sha256Text (Join-Path $Artifacts 'app/ClutchLink.exe')

function Write-Result { $result | ConvertTo-Json -Depth 6 | Set-Content (Join-Path $out 'installer-test.json') -Encoding UTF8 }

function Invoke-Quiet([string] $File, [string] $Arguments, [string] $Log) {
    <# 조용한 실행의 종료 코드 (대화상자 없음). Inno 로그는 결과 폴더에 #>
    $p = Start-Process -FilePath $File -ArgumentList "$Arguments /LOG=`"$(Join-Path $out $Log)`"" -PassThru -Wait
    return $p.ExitCode
}

function Get-LinkTarget([string] $Path) {
    if (-not (Test-Path $Path)) { return $null }
    $shell = New-Object -ComObject WScript.Shell
    try { return $shell.CreateShortcut($Path).TargetPath } finally { [void][Runtime.InteropServices.Marshal]::ReleaseComObject($shell) }
}

function Get-AppProcesses { @(Get-Process -Name ClutchLink -ErrorAction SilentlyContinue) }

function Test-Installed([string] $Step) {
    <# 설치 결과 확인: 파일 5개 = zip 항목, exe 3곳 같음, 다른 파일 없음, 등록, 바로가기 #>
    $check = [ordered]@{}
    $files = @(Get-ChildItem $appDir -File | ForEach-Object Name | Sort-Object)
    $expected = @(@($wantFiles.Keys) + 'unins000.dat', 'unins000.exe' | Sort-Object)
    $check.filesExact = (($files -join '|') -eq ($expected -join '|'))
    $check.extraFiles = @($files | Where-Object { $expected -notcontains $_ })
    $check.hashesMatchZip = $true
    foreach ($n in $wantFiles.Keys) {
        $p = Join-Path $appDir $n
        if (-not (Test-Path $p) -or (Get-Sha256Text $p) -ne $wantFiles[$n]) { $check.hashesMatchZip = $false; $check.mismatch = $n }
    }
    $installed = if (Test-Path $installedExe) { Get-Sha256Text $installedExe } else { '' }
    $check.exeSameAsPortableAndApp = ($installed -eq $releaseExe) -and ($installed -eq $appExe)
    $reg = Get-ItemProperty $regPath -ErrorAction SilentlyContinue
    $check.registered = [bool]$reg
    $check.registeredVersion = if ($reg) { [string]$reg.DisplayVersion } else { $null }
    $check.startMenuLink = ((Get-LinkTarget $startLink) -eq $installedExe)
    $check.desktopLink = ((Get-LinkTarget $desktopLink) -eq $installedExe)
    $check.ok = $check.filesExact -and $check.hashesMatchZip -and $check.exeSameAsPortableAndApp -and $check.registered -and
        $check.registeredVersion -eq $info.version -and $check.startMenuLink -and $check.desktopLink
    $result.steps[$Step] = $check
    Write-Result
    if (-not $check.ok) { throw "[$Step] 설치 결과가 다릅니다: $($check | ConvertTo-Json -Compress)" }
}

function Get-Leftovers {
    [ordered]@{
        appDir = Test-Path $appDir
        registry = Test-Path $regPath
        startMenuLink = Test-Path $startLink
        desktopLink = Test-Path $desktopLink
        testData = Test-Path $testData
        processes = (Get-AppProcesses).Count
    }
}

$cacheBefore = @(if (Test-Path $extractBase) { Get-ChildItem $extractBase -Directory | ForEach-Object Name })
try {
    # ---- 1. 사전 확인: 실제 설치·실행을 건드리지 않는다 ----
    $pre = Get-Leftovers
    $result.steps.precheck = $pre
    if ($pre.appDir -or $pre.registry -or $pre.startMenuLink -or $pre.desktopLink -or $pre.processes -gt 0) {
        $result.abortedBeforeInstall = $true
        throw '이미 설치돼 있거나 바로가기가 있거나 ClutchLink가 실행 중입니다. 시험이 실제 설치를 건드리지 않게 멈춥니다 (먼저 제거·종료하세요).'
    }
    if (-not (Test-Path $setup)) { throw "설치 파일이 없습니다: $($names.setup)" }
    $quiet = '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART'

    # ---- 2. 조용한 설치 ----
    $code = Invoke-Quiet $setup "$quiet /TASKS=`"desktopicon`"" 'install.log'
    $result.steps.installExit = $code
    if ($code -ne 0) { throw "조용한 설치 실패 (종료 코드 $code)" }
    Test-Installed 'install'

    # ---- 3. 같은 버전 다시 설치 (복구) ----
    $code = Invoke-Quiet $setup "$quiet /TASKS=`"desktopicon`"" 'repair.log'
    $result.steps.repairExit = $code
    if ($code -ne 0) { throw "복구 설치 실패 (종료 코드 $code)" }
    Test-Installed 'repair'

    # ---- 4. 낮은 버전 덮어쓰기 막음 (등록 버전을 잠시 올린다) ----
    Set-ItemProperty $regPath -Name DisplayVersion -Value '99.0.0'
    try { $code = Invoke-Quiet $setup $quiet 'downgrade.log' }
    finally { Set-ItemProperty $regPath -Name DisplayVersion -Value $info.version }
    $result.steps.downgradeExit = $code
    if ($code -eq 0) { throw '더 새 버전이 등록된 상태에서 설치가 진행됐습니다 (낮은 버전 덮어쓰기를 막지 못함).' }
    Test-Installed 'afterDowngradeRefused'

    # ---- 5. 실행 중 갱신·제거 막음 (격리 사용자 폴더로 띄운다) ----
    New-Item -ItemType Directory -Force $testData | Out-Null
    $app = Start-Process -FilePath $installedExe -ArgumentList "--demo steady --user-data `"$testData`"" -PassThru
    $deadline = (Get-Date).AddSeconds(30)
    while ((Get-Date) -lt $deadline -and -not $app.HasExited -and $app.MainWindowHandle -eq 0) { Start-Sleep -Milliseconds 500; $app.Refresh() }
    if ($app.HasExited) { throw "앱이 바로 끝났습니다 (종료 코드 $($app.ExitCode))" }
    $code = Invoke-Quiet $setup $quiet 'running-update.log'
    $result.steps.runningUpdateExit = $code
    $code2 = Invoke-Quiet $uninstaller $quiet 'running-uninstall.log'
    $result.steps.runningUninstallExit = $code2
    $stillRunning = -not $app.HasExited
    # 앱 닫기: 같은 사용자 폴더의 실행에 종료 요청, 안 되면 강제
    Start-Process -FilePath $installedExe -ArgumentList "--exit --user-data `"$testData`"" -Wait | Out-Null
    if (-not $app.WaitForExit(20000)) { Stop-Process -Id $app.Id -Force; $result.steps.appForceClosed = $true }
    if ($code -ne 7) { throw "실행 중 갱신이 종료 코드 7로 멈추지 않았습니다 ($code)" }
    if ($code2 -eq 0) { throw '실행 중 제거가 멈추지 않았습니다 (종료 코드 0)' }
    if (-not $stillRunning) { throw '검사하는 동안 앱이 끝나 있었습니다 (시험 무효)' }
    Test-Installed 'afterRunningRefused'

    # ---- 6. 조용한 제거 ----
    $code = Invoke-Quiet $uninstaller $quiet 'uninstall.log'
    $result.steps.uninstallExit = $code
    if ($code -ne 0) { throw "조용한 제거 실패 (종료 코드 $code)" }
    $deadline = (Get-Date).AddSeconds(20)   # 제거 프로그램은 임시 사본으로 다시 떠 설치 폴더를 지운다
    while ((Get-Date) -lt $deadline -and (Test-Path $appDir)) { Start-Sleep -Milliseconds 500 }
    $after = Get-Leftovers
    $result.steps.uninstall = $after
    if ($after.appDir -or $after.registry -or $after.startMenuLink -or $after.desktopLink) { throw "제거 뒤 남은 것이 있습니다: $($after | ConvertTo-Json -Compress)" }
    if (-not $after.testData) { throw '제거가 사용자 데이터(격리 폴더)를 지웠습니다.' }
    $result.passed = $true
}
catch {
    $result.error = $_.Exception.Message
    Write-Host "실패: $($result.error)"
}
finally {
    # ---- 7. 정리 (늘): 이 시험이 설치한 것만 지운다. 사전 확인에서 멈췄으면 아무것도 지우지 않는다 ----
    if (-not $result.abortedBeforeInstall) {
        foreach ($p in Get-AppProcesses) { if ($p.Path -eq $installedExe) { Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue } }
        if (Test-Path $uninstaller) { $null = Invoke-Quiet $uninstaller '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART' 'cleanup-uninstall.log'; Start-Sleep -Seconds 3 }
        if (Test-Path $testData) { Remove-Item -Recurse -Force $testData -ErrorAction SilentlyContinue }
        if (Test-Path $extractBase) {
            Get-ChildItem $extractBase -Directory | Where-Object { $cacheBefore -notcontains $_.Name -and $_.CreationTime -ge $started } |
                ForEach-Object { Remove-Item -Recurse -Force $_.FullName -ErrorAction SilentlyContinue }
        }
    }
    $result.leftovers = Get-Leftovers
    $result.minutes = [math]::Round(((Get-Date) - $started).TotalMinutes, 1)
    Write-Result
    Write-Host "설치 시험: $(if ($result.passed) { '통과' } else { '실패' }) · 남은 흔적: $($result.leftovers | ConvertTo-Json -Compress)"
}
if (-not $result.passed) { exit 1 }
