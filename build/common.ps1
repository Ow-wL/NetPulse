<#
  build/*.ps1 공통 함수. 함수 이름은 PowerShell 기본 별칭(measure, select 등)과 겹치지 않게 Verb-Noun으로 짓는다 (M0 교훈).
#>

function Invoke-Step([string] $Name, [int] $TimeoutSeconds, [string] $File, [string[]] $Arguments, [string] $LogDir) {
    <# 명령을 제한시간 안에 실행한다. 넘기면 프로세스 트리를 끝내고 실패. 기록용 명령 문자열을 돌려준다. #>
    $log = Join-Path $LogDir "$Name.log"
    $quoted = $Arguments | ForEach-Object { if ($_ -match '\s') { '"' + $_ + '"' } else { $_ } }
    Write-Host "[$Name] $File $($quoted -join ' ')"
    $p = Start-Process -FilePath $File -ArgumentList $quoted -NoNewWindow -PassThru -RedirectStandardOutput $log -RedirectStandardError "$log.err"
    $null = $p.Handle   # 종료 코드를 읽을 수 있게 핸들을 잡아 둔다
    if (-not $p.WaitForExit($TimeoutSeconds * 1000)) {
        & taskkill /PID $p.Id /T /F | Out-Null
        throw "[$Name] 제한시간 $TimeoutSeconds 초를 넘겼습니다."
    }
    $p.WaitForExit()
    if ($p.ExitCode -ne 0) {
        Get-Content $log, "$log.err" -Tail 40 -ErrorAction SilentlyContinue | ForEach-Object { Write-Host "  $_" }
        throw "[$Name] 실패 (종료 코드 $($p.ExitCode))"
    }
    # 기록에는 저장소 밖 경로를 남기지 않는다 (산출물 폴더는 <out>, 저장소는 상대 경로)
    $record = "$File $($quoted -join ' ')".Replace($LogDir, '<out>').Replace((Get-Location).Path + '', '')
    return $record
}

function Get-FileManifest([string] $Folder) {
    <# 폴더 안 모든 파일의 상대 경로와 SHA-256 (경로 순 정렬) #>
    $base = (Resolve-Path $Folder).Path.TrimEnd('\') + '\'
    Get-ChildItem $Folder -Recurse -File | Sort-Object FullName | ForEach-Object {
        [ordered]@{ path = $_.FullName.Substring($base.Length).Replace('\', '/'); size = $_.Length; sha256 = (Get-FileHash $_.FullName -Algorithm SHA256).Hash }
    }
}

function Read-TrxSummary([string] $Path) {
    [xml] $trx = Get-Content $Path -Encoding UTF8 -Raw
    $c = $trx.TestRun.ResultSummary.Counters
    [ordered]@{ total = [int]$c.total; passed = [int]$c.passed; failed = [int]$c.failed; notExecuted = [int]$c.notExecuted; outcome = $trx.TestRun.ResultSummary.outcome }
}

function Get-Sha256Text([string] $Path) { (Get-FileHash $Path -Algorithm SHA256).Hash }

function Test-AllPassed($Summary) {
    <# 하나라도 실패·미실행이면 거짓. 테스트가 0개여도 거짓 (G4 1라운드 지적 8) #>
    return [bool]($Summary -and [int]$Summary.total -gt 0 -and [int]$Summary.passed -eq [int]$Summary.total -and
        [int]$Summary.failed -eq 0 -and [int]$Summary.notExecuted -eq 0)
}

# G4 답변의 판정 줄: 강조(**)만 허용하고 줄 전체가 판정이어야 한다 (G4 1라운드 지적 2).
# 첫 판정 줄은 '판정:'으로 시작하는 첫 줄이다. 그 줄이 정확히 APPROVE여야 승인이다.
$script:VerdictLinePattern = '^\s*\**\s*판정\s*:'
$script:ApprovePattern = '^\s*\**\s*판정\s*:\s*\**\s*APPROVE\s*\**\s*$'

function Get-FirstVerdictLine([string] $AnswerPath) {
    Get-Content $AnswerPath -Encoding UTF8 | Where-Object { $_ -match $script:VerdictLinePattern } | Select-Object -First 1
}

function Write-BenchSummary($Bench, [string] $Path) {
    <# 공개용 벤치 요약 (식별 정보 없음, M2 설계 5.9). 원본 표본은 비공개 산출물에 둔다. #>
    $lines = @('| 구간 | 표본 | 95백분위 (ms) | 최대 (ms) | 33 ms 초과 |', '| --- | --- | --- | --- | --- |')
    foreach ($s in $Bench.segments) { $lines += "| $($s.Segment) | $($s.Samples) | $($s.P95) | $($s.Max) | $($s.Over33) |" }
    $m = $Bench.memory
    $lines += ''
    $lines += "- 기준 간격 T: $([math]::Round($Bench.baselineMs, 2)) ms (CompositionTarget.Rendering 콜백 간격, 실제 표시 프레임과 다를 수 있음)"
    $lines += "- 원형 전환 $($Bench.transitions)회, 대체(페이드) $($Bench.fallbacks)회, 클립 없이 새 색이 그려진 콜백 $($Bench.unclippedNewThemeFrames)회, 마지막 화면 찍기 $([math]::Round($Bench.lastSnapshotMs, 1)) ms"
    $lines += "- 전용 메모리: 전환 2회 뒤 $($m.at2Mb) MB, 22회 뒤 $($m.at22Mb) MB, 62회 뒤 $($m.at62Mb) MB (22→62회 증가 $($m.plateauGrowthMb) MB)"
    $l = $Bench.leftovers
    $lines += "- 남은 것: 찍은 화면 $($l.snapshotLayers), 반복 모션 $($l.repeatsAtStart)→$($l.repeatsAtEnd), 모드 구독자 $($l.subscribersAtStart)→$($l.subscribersAtEnd)"
    $lines | Set-Content $Path -Encoding UTF8
}

# ================= 배포 묶기·검사 (M10 설계 B1·B4) =================

# M13 설계 F: 오프라인 도움말(도움말.html, build/help.ps1이 docs/guide에서 만든다)을 함께 싣는다
$script:ReleaseZipEntries = @('ClutchLink.exe', 'LICENSE.txt', 'TERMS.txt', 'THIRD-PARTY-NOTICES.txt', '읽어보기.txt', '도움말.html')

function Get-ReleaseVersion([string] $Root) {
    <# 버전의 유일한 출처: Directory.Build.props의 Version (MSBuild가 읽은 값) #>
    $v = (& dotnet msbuild (Join-Path $Root 'src/NetPulse.App/NetPulse.App.csproj') -getProperty:Version -p:Configuration=Release -nologo).Trim()
    if ($LASTEXITCODE -ne 0 -or $v -notmatch '^\d+\.\d+\.\d+$') { throw "버전을 읽지 못했습니다: $v" }
    return $v
}

function Get-ReleaseNames([string] $Version) {
    [ordered]@{ zip = "ClutchLink-$Version-win-x64.zip"; exe = "ClutchLink-$Version-win-x64.exe"; setup = "ClutchLink-$Version-setup.exe"; sums = 'SHA256SUMS.txt'; info = 'release.json' }
}

# ================= 설치 프로그램 (M13 설계 B) =================

# 고정 컴파일러 판 (설치 스크립트가 #error로 다시 막는다). 설치 방법은 build/installer/README.md
$script:InnoPin = '6.4.3'
# 설치기의 고정 AppId (갱신·제거 등록 키). 바꾸면 이전 설치를 갱신하지 못한다
$script:InstallerAppId = '{F0D20969-296C-4483-ABAF-37CA7EFEA358}'

function Find-Iscc {
    <# Inno Setup 명령줄 컴파일러. 환경 변수 CLUTCHLINK_ISCC가 있으면 그것, 아니면 기본 설치 위치들 #>
    $candidates = @($env:CLUTCHLINK_ISCC, (Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6\ISCC.exe'), (Join-Path $env:ProgramFiles 'Inno Setup 6\ISCC.exe'),
        (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe')) | Where-Object { $_ -and (Test-Path $_) }
    if (-not $candidates) { throw "Inno Setup $script:InnoPin 컴파일러(ISCC.exe)를 찾지 못했습니다. build/installer/README.md를 보세요." }
    return @($candidates)[0]
}

function New-DeterministicZip([string] $Path, [object[]] $Entries, [DateTimeOffset] $Stamp) {
    <#
      같은 입력이면 같은 zip (B1 [1-12]): 항목 순서는 주어진 순서, 시각은 Stamp(UTC)를 ZIP 2초 정밀도로 내림,
      압축 Optimal, 외부 속성 0, 주석 없음. Entries: @{ Name; Source }.
    #>
    Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
    $utc = $Stamp.ToUniversalTime()
    $time = New-Object DateTimeOffset ($utc.Year, $utc.Month, $utc.Day, $utc.Hour, $utc.Minute, ($utc.Second - ($utc.Second % 2)), [TimeSpan]::Zero)
    if (Test-Path $Path) { Remove-Item $Path }
    $fs = [IO.File]::Open($Path, [IO.FileMode]::CreateNew)
    try {
        $zip = New-Object IO.Compression.ZipArchive($fs, [IO.Compression.ZipArchiveMode]::Create, $false, [Text.Encoding]::UTF8)
        try {
            foreach ($e in $Entries) {
                $entry = $zip.CreateEntry($e.Name, [IO.Compression.CompressionLevel]::Optimal)
                $entry.LastWriteTime = $time
                $entry.ExternalAttributes = 0
                $out = $entry.Open()
                try { $in = [IO.File]::OpenRead($e.Source); try { $in.CopyTo($out) } finally { $in.Dispose() } } finally { $out.Dispose() }
            }
        } finally { $zip.Dispose() }
    } finally { $fs.Dispose() }
}

function Get-ZipEntryHashes([string] $Path) {
    Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
    $zip = [IO.Compression.ZipFile]::OpenRead($Path)
    try {
        $sha = [Security.Cryptography.SHA256]::Create()
        @($zip.Entries | ForEach-Object {
            $s = $_.Open()
            try { $h = [BitConverter]::ToString($sha.ComputeHash($s)).Replace('-', '') } finally { $s.Dispose() }
            [ordered]@{ name = $_.FullName; size = $_.Length; sha256 = $h }
        })
    } finally { $zip.Dispose() }
}

function Get-BannedValues {
    <#
      이 PC(또는 CI 실행기)의 식별 값 (B4): 사용자 이름, 컴퓨터 이름, 사용자 폴더, 저장소 절대 경로, NuGet 캐시, 임시 폴더.
      값 자체는 산출물·로그에 쓰지 않는다 (종류만).
    #>
    $sep = [string][char]92
    $list = New-Object System.Collections.Generic.List[object]
    $add = { param($kind, $value)
        if (-not $value -or $value.Length -lt 4) { return }
        $v = $value.TrimEnd($sep, '/')
        $list.Add(@{ Kind = $kind; Value = $v })
        if ($v.Contains($sep)) { $list.Add(@{ Kind = $kind; Value = $v.Replace($sep, '/') }) }
    }
    & $add 'user' $env:USERNAME
    & $add 'computer' $env:COMPUTERNAME
    & $add 'profile' $env:USERPROFILE
    & $add 'repo' ((Get-Location).Path)
    & $add 'temp' ([IO.Path]::GetTempPath())
    $nuget = $env:NUGET_PACKAGES
    if (-not $nuget) { $nuget = (((& dotnet nuget locals global-packages --list) | Select-Object -First 1) -replace '^\s*global-packages:\s*', '').Trim() }
    & $add 'nuget' $nuget
    return $list
}

function Find-BannedInBytes([byte[]] $Bytes, [object[]] $Banned) {
    <#
      바이트를 UTF-8 글과 UTF-16LE 글(짝수·홀수 시작 두 가지)로 각각 풀어 금지 값을 유니코드 대소문자 무시(OrdinalIgnoreCase)로 찾는다. 찾은 종류 목록.
      잘못된 바이트는 대체 문자로 풀리고 그 앞뒤의 올바른 글은 그대로 남는다 (UTF-8은 스스로 맞춰진다, UTF-16은 두 시작점을 다 본다).
      전에는 바이트를 Latin-1로 보고 찾아 ASCII 밖 글자의 대소문자 변형(예: o 움라우트 대·소문자가 섞인 이름)을 놓쳤다 (G4 M10 1·2라운드 a5).
    #>
    $utf8 = New-Object Text.UTF8Encoding($false, $false)
    $utf16 = New-Object Text.UnicodeEncoding($false, $false, $false)
    $views = New-Object System.Collections.Generic.List[object]
    $views.Add(@{ Enc = 'utf-8'; Text = $utf8.GetString($Bytes) })
    foreach ($start in 0, 1) {
        $count = $Bytes.Length - $start
        $count -= $count % 2
        if ($count -gt 0) { $views.Add(@{ Enc = 'utf-16'; Text = $utf16.GetString($Bytes, $start, $count) }) }
    }
    $found = New-Object System.Collections.Generic.List[string]
    foreach ($b in $Banned) {
        foreach ($v in $views) {
            if ($v.Text.IndexOf($b.Value, [StringComparison]::OrdinalIgnoreCase) -ge 0) { $found.Add("$($b.Kind)/$($v.Enc)") }
        }
    }
    return @($found | Sort-Object -Unique)
}

function Test-BannedScanner([object[]] $Banned) {
    <# 검사기 자체 시험 (B4): 표식 값을 UTF-8·UTF-16LE로 넣은 바이트와 zip 항목에서 모두 찾아야 한다 #>
    $marker = @(@{ Kind = 'marker'; Value = 'C:/np-marker-' + [guid]::NewGuid().ToString('N').Substring(0, 8) })
    foreach ($enc in @([Text.Encoding]::UTF8, [Text.Encoding]::Unicode)) {
        $bytes = [byte[]](@(0, 1, 2) + $enc.GetBytes('xx' + $marker[0].Value.ToUpperInvariant() + 'yy') + @(3, 4))
        if ((Find-BannedInBytes $bytes $marker).Count -eq 0) { throw "이진 검사기 자체 시험 실패: $($enc.WebName) 표식을 찾지 못했습니다." }
    }
    # 비ASCII 이름 (o 움라우트, A 움라우트): 대문자·소문자와, 두 글자를 서로 다른 방향으로 바꾼 혼합 표기를
    # UTF-8과 UTF-16LE(짝수·홀수 시작)로 넣어 모두 찾아야 한다 (G4 M10 1·2라운드 a5)
    $tag = [guid]::NewGuid().ToString('N').Substring(0, 6)
    $name = 'C:/np-home/J' + [char]0xF6 + 'rg' + [char]0xC4 + '-' + $tag
    $mixed = 'c:/NP-HOME/j' + [char]0xD6 + 'RG' + [char]0xE4 + '-' + $tag.ToUpperInvariant()
    $wide = @(@{ Kind = 'marker'; Value = $name })
    foreach ($enc in @([Text.Encoding]::UTF8, [Text.Encoding]::Unicode)) {
        foreach ($form in @($name.ToUpperInvariant(), $name.ToLowerInvariant(), $mixed)) {
            foreach ($pad in @(@(9), @(9, 9))) {
                $bytes = [byte[]]($pad + $enc.GetBytes($form) + @(9))
                if ((Find-BannedInBytes $bytes $wide).Count -eq 0) { throw "이진 검사기 자체 시험 실패: 비ASCII 이름의 $($enc.WebName) 대소문자 변형을 찾지 못했습니다." }
            }
        }
    }
    $tmp = Join-Path ([IO.Path]::GetTempPath()) ('np-scan-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
    New-Item -ItemType Directory $tmp | Out-Null
    try {
        $src = Join-Path $tmp 'a.txt'
        [IO.File]::WriteAllText($src, 'zz ' + $marker[0].Value, (New-Object Text.UTF8Encoding($false)))
        $zipPath = Join-Path $tmp 'a.zip'
        New-DeterministicZip $zipPath @(@{ Name = 'a.txt'; Source = $src }) ([DateTimeOffset]::new(2000, 1, 1, 0, 0, 0, [TimeSpan]::Zero))
        if ((Find-BannedInZip $zipPath $marker).Count -eq 0) { throw '이진 검사기 자체 시험 실패: zip 항목 안 표식을 찾지 못했습니다.' }
    } finally { Remove-Item -Recurse -Force $tmp }
}

function Find-BannedInZip([string] $Path, [object[]] $Banned) {
    Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
    $zip = [IO.Compression.ZipFile]::OpenRead($Path)
    $found = New-Object System.Collections.Generic.List[string]
    try {
        foreach ($e in $zip.Entries) {
            $ms = New-Object IO.MemoryStream
            $s = $e.Open(); try { $s.CopyTo($ms) } finally { $s.Dispose() }
            foreach ($k in (Find-BannedInBytes $ms.ToArray() $Banned)) { $found.Add("$($e.FullName):$k") }
        }
    } finally { $zip.Dispose() }
    return @($found)
}

function Test-OwnAssembliesHaveNoDebugInfo([string[]] $Paths) {
    <#
      자체 빌드 어셈블리(ClutchLink.dll, NetPulse.*.dll)에 디버그 정보가 없는지 (B4 [2-3], DebugType=none): CodeView(RSDS)·내장 PDB(MPDB) 표식이 없어야 한다.
      제3자 어셈블리의 CodeView 경로는 허용하고 금지 값 검사만 한다.
    #>
    $latin = [Text.Encoding]::GetEncoding(28591)
    foreach ($p in $Paths) {
        $hay = $latin.GetString([IO.File]::ReadAllBytes($p))
        if ($hay.Contains('RSDS') -or $hay.Contains('MPDB')) { throw "자체 어셈블리에 디버그 정보가 있습니다: $([IO.Path]::GetFileName($p))" }
    }
}

function Get-CommitVersion([string] $Commit) {
    <# 그 커밋의 Directory.Build.props에 적힌 Version (버전의 유일한 출처를 커밋에서 직접 읽는다, G4 M10 1라운드 a3) #>
    $props = (git show "${Commit}:Directory.Build.props") -join "`n"
    if ($LASTEXITCODE -ne 0) { throw "커밋 $Commit 의 Directory.Build.props를 읽지 못했습니다." }
    $m = [regex]::Matches($props, '<Version>\s*([^<\s]+)\s*</Version>')
    if ($m.Count -ne 1 -or $m[0].Groups[1].Value -notmatch '^\d+\.\d+\.\d+$') { throw "커밋 $Commit 의 Version을 하나로 정하지 못했습니다." }
    return $m[0].Groups[1].Value
}

function Test-Release([string] $Artifacts, [string] $Commit) {
    <#
      배포 묶음 검사 (B1 [1-4][2-8]). 빌드와 마감이 함께 쓴다. 하나라도 어긋나면 예외.
      manifest의 app 해시 재계산, release.json의 커밋·manifest 해시, 버전 = 그 커밋의 Directory.Build.props Version = exe 제품 버전(+커밋),
      release 파일 목록(정확히 5개)과 release.json의 파일 기록(정확히 4개, 이름별 크기·해시), SHA256SUMS(3줄),
      zip 항목(ReleaseZipEntries 6개, 순서)과 release.json의 zip 기록(같은 6개, 이름별 크기·해시), zip 안 exe = 따로 낸 exe = app/ClutchLink.exe,
      설치기 기록(M13 B5): 고정 컴파일러·AppId, 입력이 zip 항목과 같은 이름·순서·해시 (설치되는 파일 = zip 안 파일).
    #>
    $manifestPath = Join-Path $Artifacts 'manifest.json'
    $manifest = Get-Content $manifestPath -Encoding UTF8 -Raw | ConvertFrom-Json
    $actual = @(Get-FileManifest (Join-Path $Artifacts 'app'))
    $expected = @($manifest.files)
    if ($actual.Count -ne 1 -or $actual[0].path -ne 'ClutchLink.exe') { throw '배포 폴더(app)는 ClutchLink.exe 하나여야 합니다.' }
    if ($expected.Count -ne 1 -or $expected[0].sha256 -ne $actual[0].sha256) { throw '배포 exe가 manifest와 다릅니다.' }
    $releaseDir = Join-Path $Artifacts 'release'
    $info = Get-Content (Join-Path $releaseDir 'release.json') -Encoding UTF8 -Raw | ConvertFrom-Json
    if ($info.sourceCommit -ne $Commit) { throw "release.json의 커밋이 다릅니다: $($info.sourceCommit)" }
    if ($info.manifestSha256 -ne (Get-Sha256Text $manifestPath)) { throw 'release.json의 manifest 해시가 실제 manifest와 다릅니다.' }
    $version = Get-CommitVersion $Commit
    if ($info.version -ne $version) { throw "release.json의 버전($($info.version))이 커밋의 Version($version)과 다릅니다." }
    $exeVersion = [Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $Artifacts 'app/ClutchLink.exe'))
    if ($exeVersion.ProductVersion -ne "$version+$Commit") { throw "exe 제품 버전($($exeVersion.ProductVersion))이 $version+<커밋>이 아닙니다." }
    if ($exeVersion.FileVersion -ne "$version.0") { throw "exe 파일 버전($($exeVersion.FileVersion))이 $version.0이 아닙니다." }
    $names = Get-ReleaseNames $version
    $files = @(Get-ChildItem $releaseDir -File | Sort-Object Name | ForEach-Object Name)
    $want = @($names.zip, $names.exe, $names.setup, $names.sums, $names.info | Sort-Object)
    if (($files -join '|') -ne ($want -join '|')) { throw "release 파일 목록이 다릅니다: $($files -join ', ')" }
    $records = @($info.files)
    $recordNames = @($records | ForEach-Object { [string]$_.name })
    $wantRecords = @($names.zip, $names.exe, $names.setup, $names.sums)
    if ($records.Count -ne 4 -or (($recordNames | Sort-Object -Unique) -join '|') -ne (($wantRecords | Sort-Object) -join '|')) { throw "release.json의 파일 기록이 정해진 4개가 아닙니다: $($recordNames -join ', ')" }
    foreach ($name in $wantRecords) {
        $f = @($records | Where-Object { $_.name -eq $name })[0]
        $p = Join-Path $releaseDir $name
        if ((Get-Item $p).Length -ne [long]$f.size -or (Get-Sha256Text $p) -ne $f.sha256) { throw "release 파일이 기록과 다릅니다: $name" }
    }
    $sums = @(Get-Content (Join-Path $releaseDir $names.sums) -Encoding UTF8 | Where-Object { $_.Trim() })
    $wantSums = @($names.zip, $names.exe, $names.setup | ForEach-Object { "$((Get-Sha256Text (Join-Path $releaseDir $_)).ToLowerInvariant())  $_" })
    if (($sums -join '|') -ne ($wantSums -join '|')) { throw 'SHA256SUMS.txt가 파일과 맞지 않습니다.' }
    $entries = @(Get-ZipEntryHashes (Join-Path $releaseDir $names.zip))
    if ((($entries | ForEach-Object { $_.name }) -join '|') -ne ($script:ReleaseZipEntries -join '|')) { throw "zip 항목이 다릅니다: $(($entries | ForEach-Object { $_.name }) -join ', ')" }
    $zipRecords = @($info.zipEntries)
    if ((($zipRecords | ForEach-Object { [string]$_.name }) -join '|') -ne ($script:ReleaseZipEntries -join '|')) { throw "release.json의 zip 기록이 정해진 $($script:ReleaseZipEntries.Count)개(순서)가 아닙니다." }
    for ($i = 0; $i -lt $entries.Count; $i++) {
        if ($entries[$i].sha256 -ne $zipRecords[$i].sha256 -or [long]$entries[$i].size -ne [long]$zipRecords[$i].size) { throw "zip 항목이 기록과 다릅니다: $($entries[$i].name)" }
    }
    $exeHash = (Get-Sha256Text (Join-Path $releaseDir $names.exe))
    if ($entries[0].sha256 -ne $exeHash -or $exeHash -ne $actual[0].sha256) { throw 'zip 안 exe, 따로 낸 exe, app/ClutchLink.exe가 같지 않습니다.' }
    # 설치기 (M13 B5): 고정 컴파일러·AppId, 설치되는 파일 = zip 항목 (이름·순서·해시). 설치된 exe 대조는 노트북 설치 시험이 한다
    $inst = $info.installer
    if (-not $inst) { throw 'release.json에 설치기 기록이 없습니다.' }
    if ([string]$inst.compiler -ne "Inno Setup $script:InnoPin") { throw "설치기 컴파일러가 고정 판이 아닙니다: $($inst.compiler)" }
    if ([string]$inst.appId -ne $script:InstallerAppId) { throw "설치기 AppId가 다릅니다: $($inst.appId)" }
    $inputs = @($inst.inputs)
    if ((($inputs | ForEach-Object { [string]$_.name }) -join '|') -ne ($script:ReleaseZipEntries -join '|')) { throw '설치기 입력이 zip 항목과 다릅니다 (이름·순서).' }
    for ($i = 0; $i -lt $entries.Count; $i++) {
        if ($inputs[$i].sha256 -ne $entries[$i].sha256 -or [long]$inputs[$i].size -ne [long]$entries[$i].size) { throw "설치기 입력이 zip 항목과 다릅니다: $($entries[$i].name)" }
    }
    $setupRecord = @($records | Where-Object { $_.name -eq $names.setup })[0]
    if ([string]$inst.sha256 -ne [string]$setupRecord.sha256) { throw '설치기 기록의 해시가 파일 기록과 다릅니다.' }
    return $info
}

# M13 사용자 결정 "2/3 판정으로 진행" (DECISIONS "M13 기록 화면 후반 2/3 판정"): -PerfRepeat 4의 후반 3회에서
# 기록 화면 구간의 긴 간격만 회차 단위 3회 중 2회로 판정한다. 회차는 필수 8구간이 모두 있고 모두 pass(참)일 때만 기준 안이다.
# 최대 간격·주사율·표본·메모리는 시험이 매 회차 그대로 실패시킨다 (Perf.LongGapsDeferred).
# 증거가 빠지거나 맞지 않으면 판정하지 않고 실패다 (G4 18~20라운드):
# - 서로 다른 회차가 정확히 3개, 회차마다 읽을 수 있는 판정 파일 (최상위는 객체 하나, verdicts는 배열)
# - 필수 8구간이 각각 정확히 하나, 구간마다 불리언 pass, 유한·음수 아닌 max, 0~Int32 정수 longGaps, 객체 하나인 applied(max 숫자·longGaps 정수)
# - pass 참은 실측이 적용 기준 안이어야 하고, pass 거짓은 deferred 참이면서 max는 기준 안·longGaps만 기준 위여야 한다 (미룰 수 있는 경우)
# 빠지거나 맞지 않은 사유는 incomplete에 남는다. over에는 검증된 값([double] max, [int] longGaps)만 넣는다.
# 이 함수는 예외를 던지지 않는다 (읽기·해석 오류도 사유로 남긴다).
function Get-RecordsLateVerdict([object[]] $RunDirs, [int] $Required) {
    $segments = @('records-enter', 'records-open', 'records-timeline', 'records-switch', 'records-compare', 'records-nav-during-analysis', 'records-reenter', 'records-after-memo')
    # 유한하고 음수가 아닌 숫자, 0~Int32 최댓값의 정수만 받는다 (G4 21라운드: NaN·무한·음수·범위 밖 정수)
    $isNumber = { param($v) ($v -is [double] -and -not [double]::IsNaN($v) -and -not [double]::IsInfinity($v) -and $v -ge 0) -or (($v -is [int] -or $v -is [long] -or $v -is [decimal]) -and $v -ge 0) }
    $isInt = { param($v) ($v -is [int] -or $v -is [long]) -and $v -ge 0 -and $v -le [int]::MaxValue }
    $runs = @()
    $incomplete = @()
    $runIds = @(@($RunDirs) | ForEach-Object { $_.run })
    if ($runIds.Count -ne 3 -or @($runIds | Sort-Object -Unique).Count -ne 3) { $incomplete += "후반 회차 $($runIds -join ',') (서로 다른 3개여야 함)" }
    foreach ($r in $RunDirs) {
        $file = Join-Path $r.dir 'captures\g5\perf-records.json'
        $over = @()
        $ok = $false
        $notes = @()
        $verdicts = $null
        if (-not (Test-Path $file)) { $notes += '판정 파일 없음' }
        else {
            try {
                $parsed = Get-Content $file -Encoding UTF8 -Raw | ConvertFrom-Json
                if ($null -eq $parsed -or $parsed -is [array]) { $notes += '판정 파일 형식이 다름 (최상위가 객체 하나가 아님)' }
                elseif ($parsed.verdicts -isnot [array]) { $notes += '판정 파일 형식이 다름 (verdicts가 배열이 아님)' }
                else { $verdicts = @($parsed.verdicts | Where-Object { $null -ne $_ }) }
            } catch { $notes += "판정 파일을 읽지 못함: $($_.Exception.Message)" }
        }
        if ($null -ne $verdicts) {
            $names = @($verdicts | ForEach-Object { [string]$_.segment })
            $missing = @($segments | Where-Object { $_ -notin $names })
            if ($missing.Count -gt 0) { $notes += "구간 없음: $($missing -join ', ')" }
            $dups = @($names | Group-Object | Where-Object { $_.Count -gt 1 } | ForEach-Object { $_.Name })
            if ($dups.Count -gt 0) { $notes += "구간 중복: $($dups -join ', ')" }
            foreach ($v in $verdicts) {
              # 구간 하나를 보다가 예상 못 한 오류가 나도 멈추지 않고 사유로 남긴다 (G4 21라운드)
              try {
                $seg = [string]$v.segment
                if ($v.pass -isnot [bool]) { $notes += "$seg pass 값이 불리언이 아님"; continue }
                if (-not (& $isNumber $v.max) -or -not (& $isInt $v.longGaps) -or $v.applied -isnot [System.Management.Automation.PSCustomObject] -or -not (& $isNumber $v.applied.max) -or -not (& $isInt $v.applied.longGaps)) {
                    $notes += "$seg 최대·긴 간격·적용 기준 값이 없거나 형식이 다름"; continue
                }
                $max = [double]$v.max; $gaps = [int]$v.longGaps; $capMax = [double]$v.applied.max; $capGaps = [int]$v.applied.longGaps
                $deferred = ($v.deferred -is [bool] -and $v.deferred)
                if ($v.pass) {
                    if ($max -gt $capMax -or $gaps -gt $capGaps) { $notes += "$seg pass 참인데 실측이 기준 밖 ($($max) ms·$($gaps)회, 기준 $($capMax) ms·$($capGaps)회)" }
                } elseif (-not $deferred) { $notes += "$seg 미루지 않은 실패" }
                elseif ($max -gt $capMax -or $gaps -le $capGaps) { $notes += "$seg 미룸과 실측이 맞지 않음 ($($max) ms·$($gaps)회, 기준 $($capMax) ms·$($capGaps)회)" }
                else { $over += [ordered]@{ segment = $seg; max = $max; longGaps = $gaps; applied = [ordered]@{ max = $capMax; longGaps = $capGaps }; deferred = $true } }
              } catch { $notes += "$([string]$v.segment) 판정 값을 읽지 못함: $($_.Exception.Message)" }
            }
            $ok = ($notes.Count -eq 0 -and $over.Count -eq 0)
        }
        foreach ($n in $notes) { $incomplete += "$($r.run)회차 $n" }
        $runs += [ordered]@{ run = $r.run; ok = $ok; over = $over; notes = $notes }
    }
    $okCount = @($runs | Where-Object { $_.ok }).Count
    [ordered]@{
        rule       = 'records-long-gaps-2-of-3'
        required   = $Required
        runs       = $runs
        okCount    = $okCount
        incomplete = $incomplete
        passed     = [bool]($incomplete.Count -eq 0 -and $okCount -ge $Required)
    }
}
