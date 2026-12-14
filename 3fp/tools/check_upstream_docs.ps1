[CmdletBinding()]
param(
    [string]$RepoPath = (Get-Location).Path,
    [string]$BaseRef = 'upstream/main',
    [switch]$Staged
)

$ErrorActionPreference = 'Stop'

if (-not (Test-Path -LiteralPath (Join-Path $RepoPath '.git'))) {
    Write-Host "FAIL: not a git repository: $RepoPath" -ForegroundColor Red
    exit 2
}

# 仓库只保留核心文档与法律文本；组件介绍、性能/验证报告、过程稿一律不进上游。
$allowedCoreDocs = @(
    'README.md',
    'docs/ai-subtitles/PACK_FORMAT.md',
    'docs/ai-subtitles/USER_GUIDE.md',
    'tools/ai-subtitles/pack-sample/README.md'
)
$allowedLegalDocs = @(
    'LICENSING.md',
    'THIRD-PARTY-NOTICES.md',
    'ASSETS.md'
)
$allowedLegalText = @(
    'LICENSE.txt',
    'NOTICE',
    'tools/ai-subtitles/AI字幕包声明.txt'
)

function Test-AllowedDoc([string]$File) {
    if ($allowedCoreDocs -contains $File) { return $true }
    if ($allowedLegalDocs -contains $File) { return $true }
    if ($File -match '^licenses/') { return $true }
    if ($allowedLegalText -contains $File) { return $true }
    return $false
}

function Test-CoreDoc([string]$File) {
    return ($allowedCoreDocs -contains $File)
}

$forbiddenName = '审查|计划|规划|实施|修复报告|实测|测量|交接|台账|草稿|TODO|20\d{6}'
$forbiddenBody = 'C:\\PLAN|3FCompare\\_|TODO|TBD|待补|待重跑|未完成|草稿'
$forbiddenLegalStatus = '仍未闭环|不是[“"]已合规|当前缺口|待办|TODO|TBD'
$docRefPattern = 'docs[/\\]'

$diffArgs = @('diff')
if ($Staged) {
    $diffArgs += '--cached'
} else {
    $diffArgs += "$BaseRef...HEAD"
}

$changed = @(& git -C $RepoPath @diffArgs --name-only --diff-filter=ACMR)
$added = @(& git -C $RepoPath @diffArgs --name-only --diff-filter=A)
$patch = @(& git -C $RepoPath @diffArgs -U0 --no-color -- .)

if ($LASTEXITCODE -ne 0) {
    Write-Host "FAIL: git diff failed; check -RepoPath and -BaseRef '$BaseRef'." -ForegroundColor Red
    exit 2
}

$errors = [System.Collections.Generic.List[string]]::new()

foreach ($file in $changed) {
    $looksLikeDoc = ($file -match '\.md$') -or ($file -like 'docs/*') -or ($file -match '^[^/]+\.md$')
    if (-not $looksLikeDoc) { continue }

    if (-not (Test-AllowedDoc $file)) {
        if ($file -like 'docs/*') {
            $errors.Add("docs 下只允许核心文档: $file")
        } elseif ($file -match '^tools/.*\.md$') {
            $errors.Add("tools 下只允许打包样例 README: $file")
        } elseif ($file -match '^[^/]+\.md$') {
            $errors.Add("根目录只允许 README/法律文本: $file")
        } else {
            $errors.Add("非白名单文档: $file")
        }
        continue
    }

    if ($added -contains $file) {
        $leaf = Split-Path -Leaf $file
        if ($leaf -match $forbiddenName) {
            $errors.Add("文档文件名命中过程稿关键词: $file")
        }
    }
}

# 核心文档正文只查新增内容；法律文本允许包含路径与历史声明。
foreach ($file in $changed) {
    if (-not (Test-CoreDoc $file)) { continue }

    if ($added -contains $file) {
        $path = Join-Path $RepoPath $file
        if (Test-Path -LiteralPath $path) {
            $body = Get-Content -LiteralPath $path -Raw -Encoding UTF8
            if ($body -match $forbiddenBody) {
                $errors.Add("文档正文命中本机路径/未完成标记: $file")
            }
            if ($body -match $docRefPattern) {
                $errors.Add("文档正文引用 docs/ 路径: $file")
            }
        }
        continue
    }

    $filePatch = @(& git -C $RepoPath @diffArgs -U0 --no-color -- $file)
    foreach ($line in $filePatch) {
        if ($line -notmatch '^\+' -or $line -match '^\+\+\+') { continue }
        if ($line -match $forbiddenBody) {
            $errors.Add("文档新增内容命中本机路径/未完成标记: $file")
        }
        if ($line -match $docRefPattern) {
            $errors.Add("文档新增内容引用 docs/ 路径: $file")
        }
    }
}

# 法律文本只允许事实性许可/归属/分发边界；过程审查状态不得混入。
foreach ($file in $changed) {
    if ($file -notin @('LICENSING.md', 'THIRD-PARTY-NOTICES.md', 'ASSETS.md')) { continue }
    $filePatch = @(& git -C $RepoPath @diffArgs -U0 --no-color -- $file)
    foreach ($line in $filePatch) {
        if ($line -notmatch '^\+' -or $line -match '^\+\+\+') { continue }
        if ($line -match $forbiddenLegalStatus) {
            $errors.Add("法律文本新增内容混入过程审查状态: $file")
        }
    }
}

if ($errors.Count -gt 0) {
    Write-Host "FAIL: $($errors.Count) issue(s)" -ForegroundColor Red
    foreach ($e in $errors) { Write-Host " - $e" -ForegroundColor Red }
    exit 1
}

Write-Host "PASS: $($changed.Count) changed file(s); docs policy clean." -ForegroundColor Green
exit 0
