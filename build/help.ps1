<#
.SYNOPSIS
  사용 설명서(docs/guide/*.md)를 오프라인 도움말 한 파일(도움말.html)로 만든다 (M13 설계 F).
  이미지는 파일 안에 넣고(data URI), 문서 사이 링크는 파일 안 앵커로 바꾼다. 같은 입력이면 같은 바이트 (시각을 넣지 않는다).

.DESCRIPTION
  지원하는 마크다운은 설명서가 쓰는 만큼만: 제목(#·##·###), 문단, 글머리(- ), 번호 목록(1. ), 표, 굵게(**), 코드(`), 링크, 이미지.
  그 밖의 문법(인용 >, 코드 블록 ```, 중첩 목록)을 만나면 멈춘다 (조용히 틀리게 바꾸지 않게).
  링크: 다른 설명서(.md)는 그 절의 앵커로, https 주소는 그대로. 그 밖(상대 파일 등)은 멈춘다. 이미지는 저장소 안 파일만.

.PARAMETER Out
  만들 파일 경로.
.PARAMETER Version
  꼬리말에 적을 앱 버전.
#>
param([Parameter(Mandatory)] [string] $Out, [Parameter(Mandatory)] [string] $Version)
$ErrorActionPreference = 'Stop'
$guide = Join-Path (Split-Path $PSScriptRoot -Parent) 'docs\guide'

# 순서: 목차(README) 다음 처음 읽을 것부터
$order = @('README', 'getting-started', 'quick-check', 'record-while-gaming', 'send-report', 'read-results', 'troubleshooting', 'faq', 'offline-download')
$present = @(Get-ChildItem $guide -Filter *.md | ForEach-Object { $_.BaseName } | Sort-Object)
$missingDocs = @($order | Where-Object { $present -notcontains $_ })
$extraDocs = @($present | Where-Object { $order -notcontains $_ })
if ($missingDocs.Count -or $extraDocs.Count) { throw "설명서 목록이 다릅니다 (없음: $($missingDocs -join ', '); 순서에 없음: $($extraDocs -join ', '))" }

function Get-Slug([string] $Name) { if ($Name -eq 'README') { 'index' } else { $Name } }

function ConvertTo-Html([string] $Text) { [Net.WebUtility]::HtmlEncode($Text) }

$mime = @{ '.webp' = 'image/webp'; '.png' = 'image/png'; '.jpg' = 'image/jpeg'; '.jpeg' = 'image/jpeg'; '.svg' = 'image/svg+xml' }
$images = @{}

function Convert-Inline([string] $Text, [string] $Doc) {
    $s = ConvertTo-Html $Text
    # 이미지 (줄 안): 저장소 안 파일을 data URI로
    $s = [regex]::Replace($s, '!\[([^\]]*)\]\(([^)\s]+)\)', {
        param($m)
        $rel = [Net.WebUtility]::HtmlDecode($m.Groups[2].Value)
        $path = [IO.Path]::GetFullPath((Join-Path $guide $rel))
        if (-not (Test-Path $path)) { throw "${Doc}: 이미지가 없습니다: $rel" }
        $ext = [IO.Path]::GetExtension($path).ToLowerInvariant()
        if (-not $mime.ContainsKey($ext)) { throw "${Doc}: 넣을 수 없는 이미지 형식: $rel" }
        $script:images[$rel] = (Get-Item $path).Length
        $data = [Convert]::ToBase64String([IO.File]::ReadAllBytes($path))
        "<img alt=""$($m.Groups[1].Value)"" src=""data:$($mime[$ext]);base64,$data"" />"
    })
    # 링크: 설명서 → 앵커, https → 그대로
    $s = [regex]::Replace($s, '\[([^\]]+)\]\(([^)\s]+)\)', {
        param($m)
        $target = [Net.WebUtility]::HtmlDecode($m.Groups[2].Value)
        if ($target -match '^https://') { return "<a href=""$(ConvertTo-Html $target)"">$($m.Groups[1].Value)</a>" }
        if ($target -match '^([a-z0-9-]+|README)\.md$') {
            if ($order -notcontains $Matches[1]) { throw "${Doc}: 없는 설명서로 가는 링크: $target" }
            return "<a href=""#$(Get-Slug $Matches[1])"">$($m.Groups[1].Value)</a>"
        }
        throw "${Doc}: 바꿀 수 없는 링크: $target"
    })
    $s = [regex]::Replace($s, '`([^`]+)`', '<code>$1</code>')
    $s = [regex]::Replace($s, '\*\*(.+?)\*\*', '<strong>$1</strong>')
    return $s
}

function Convert-Doc([string] $Name) {
    $slug = Get-Slug $Name
    $lines = @(Get-Content (Join-Path $guide "$Name.md") -Encoding UTF8)
    $sb = New-Object Text.StringBuilder
    $para = New-Object Collections.Generic.List[string]
    $st = @{ list = $null }   # 지금 모으는 목록 종류 (ul·ol). 아래 블록들이 함께 쓴다
    $listItems = New-Object Collections.Generic.List[string]
    $table = New-Object Collections.Generic.List[string]
    $titled = $false
    $flushPara = {
        if ($para.Count) { [void]$sb.Append("<p>" + (Convert-Inline ($para -join ' ') $Name) + "</p>`n"); $para.Clear() }
    }
    $flushList = {
        if ($listItems.Count) {
            [void]$sb.Append("<$($st.list)>`n")
            foreach ($i in $listItems) { [void]$sb.Append("<li>" + (Convert-Inline $i $Name) + "</li>`n") }
            [void]$sb.Append("</$($st.list)>`n"); $listItems.Clear(); $st.list = $null
        }
    }
    $flushTable = {
        if ($table.Count) {
            if ($table.Count -lt 2 -or $table[1] -notmatch '^\|(\s*:?-+:?\s*\|)+\s*$') { throw "${Name}: 표의 둘째 줄이 구분선이 아닙니다" }
            $cells = { param($row) @($row.Trim().Trim('|').Split('|') | ForEach-Object { $_.Trim() }) }
            $head = & $cells $table[0]
            [void]$sb.Append("<table>`n<thead><tr>")
            foreach ($c in $head) { [void]$sb.Append("<th>" + (Convert-Inline $c $Name) + "</th>") }
            [void]$sb.Append("</tr></thead>`n<tbody>`n")
            foreach ($row in $table[2..($table.Count - 1)]) {
                $r = & $cells $row
                if ($r.Count -ne $head.Count) { throw "${Name}: 표 칸 수가 다릅니다: $row" }
                [void]$sb.Append("<tr>")
                foreach ($c in $r) { [void]$sb.Append("<td>" + (Convert-Inline $c $Name) + "</td>") }
                [void]$sb.Append("</tr>`n")
            }
            [void]$sb.Append("</tbody>`n</table>`n"); $table.Clear()
        }
    }
    [void]$sb.Append("<section id=""$slug"">`n")
    foreach ($raw in $lines) {
        $line = $raw.TrimEnd()
        if ($line -match '^(>|```|\s+[-*]|\s+\d+\.)') { throw "${Name}: 지원하지 않는 문법: $line" }
        if ($line -eq '') { & $flushPara; & $flushList; & $flushTable; continue }
        if ($line.StartsWith('|')) { & $flushPara; & $flushList; $table.Add($line); continue }
        & $flushTable
        if ($line -match '^(#{1,3}) (.+)$') {
            & $flushPara; & $flushList
            $level = $Matches[1].Length
            $text = Convert-Inline $Matches[2] $Name
            if ($level -eq 1) {
                if ($titled) { throw "${Name}: 제목(#)이 둘입니다" }
                $titled = $true
                if ($slug -eq 'index') { [void]$sb.Append("<h1>$text</h1>`n") } else { [void]$sb.Append("<h2>$text</h2>`n") }
            } else { [void]$sb.Append("<h$($level + 1)>$text</h$($level + 1)>`n") }
            continue
        }
        if ($line -match '^- (.+)$') { $item = $Matches[1]; & $flushPara; if ($st.list -eq 'ol') { & $flushList }; $st.list = 'ul'; $listItems.Add($item); continue }
        if ($line -match '^\d+\. (.+)$') { $item = $Matches[1]; & $flushPara; if ($st.list -eq 'ul') { & $flushList }; $st.list = 'ol'; $listItems.Add($item); continue }
        if ($line -match '^!\[[^\]]*\]\([^)]+\)$') { & $flushPara; & $flushList; [void]$sb.Append("<figure>" + (Convert-Inline $line $Name) + "</figure>`n"); continue }
        & $flushList
        $para.Add($line)
    }
    & $flushPara; & $flushList; & $flushTable
    if (-not $titled) { throw "${Name}: 제목(#)이 없습니다" }
    if ($slug -ne 'index') { [void]$sb.Append("<p class=""top""><a href=""#index"">처음으로</a></p>`n") }
    [void]$sb.Append("</section>`n")
    return $sb.ToString()
}

$body = New-Object Text.StringBuilder
$toc = New-Object Text.StringBuilder
foreach ($name in $order) {
    $title = (@(Get-Content (Join-Path $guide "$name.md") -Encoding UTF8) | Where-Object { $_ -match '^# ' } | Select-Object -First 1).Substring(2)
    if ($name -ne 'README') { [void]$toc.Append("<li><a href=""#$(Get-Slug $name)"">$(ConvertTo-Html $title)</a></li>") }
    [void]$body.Append((Convert-Doc $name))
}

$css = @'
:root { color-scheme: light dark; --bg: #ffffff; --ink: #1b1d22; --muted: #50555f; --line: #d9dce2; --accent: #0b62c4; --code: #f1f3f6; }
@media (prefers-color-scheme: dark) { :root { --bg: #14161a; --ink: #eceef2; --muted: #a9afba; --line: #343842; --accent: #7db7ff; --code: #22262e; } }
* { box-sizing: border-box; }
body { margin: 0; background: var(--bg); color: var(--ink); font-family: "Malgun Gothic", "Segoe UI", sans-serif; font-size: 17px; line-height: 1.7; word-break: keep-all; }
main { max-width: 860px; margin: 0 auto; padding: 24px 20px 64px; }
h1 { font-size: 30px; margin: 8px 0 12px; } h2 { font-size: 24px; margin: 56px 0 8px; padding-top: 16px; border-top: 1px solid var(--line); }
h3 { font-size: 19px; margin: 28px 0 6px; } h4 { font-size: 17px; margin: 20px 0 4px; }
a { color: var(--accent); } a:focus-visible { outline: 3px solid var(--accent); outline-offset: 2px; }
code { background: var(--code); padding: 1px 5px; border-radius: 4px; font-size: 15px; }
table { border-collapse: collapse; width: 100%; margin: 12px 0; } th, td { border: 1px solid var(--line); padding: 8px 10px; text-align: left; vertical-align: top; }
th { background: var(--code); } figure { margin: 16px 0; } img { max-width: 100%; height: auto; border: 1px solid var(--line); border-radius: 8px; }
nav { border: 1px solid var(--line); border-radius: 8px; padding: 8px 20px; margin: 16px 0; } nav ul { margin: 6px 0; padding-left: 20px; }
.top { margin-top: 24px; font-size: 15px; } footer { margin-top: 48px; color: var(--muted); font-size: 14px; }
'@

$html = New-Object Text.StringBuilder
[void]$html.Append("<!doctype html>`n<html lang=""ko"">`n<head>`n<meta charset=""utf-8"" />`n<meta name=""viewport"" content=""width=device-width, initial-scale=1"" />`n")
[void]$html.Append("<title>ClutchLink 도움말</title>`n<style>`n$css</style>`n</head>`n<body>`n<main>`n")
[void]$html.Append("<nav aria-label=""차례""><strong>차례</strong><ul>$toc</ul></nav>`n")
[void]$html.Append($body.ToString())
[void]$html.Append("<footer>ClutchLink $(ConvertTo-Html $Version) 도움말. 인터넷 없이 볼 수 있는 사본입니다. 최신 설명서: <a href=""https://github.com/Ow-wL/NetPulse/tree/main/docs/guide"">https://github.com/Ow-wL/NetPulse/tree/main/docs/guide</a></footer>`n")
[void]$html.Append("</main>`n</body>`n</html>`n")
$text = $html.ToString().Replace("`r`n", "`n")
[IO.File]::WriteAllText($Out, $text, (New-Object Text.UTF8Encoding($false)))
Write-Host "도움말: 설명서 $($order.Count)개, 이미지 $($images.Count)개, $([math]::Round((Get-Item $Out).Length / 1KB)) KB"
