<#
.SYNOPSIS
    为当前仓库启用 .githooks/ 下的 Git 提交审查钩子（首次克隆或换机执行一次即可）。
.EXAMPLE
    .\scripts\setup-hooks.ps1
#>
$ErrorActionPreference = "Stop"
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8

$git = (Get-Command git -ErrorAction SilentlyContinue).Source
if (-not $git) { $git = "C:\Program Files\Git\cmd\git.exe" }

$repoRoot = Split-Path -Parent $PSScriptRoot
$hooksDir = Join-Path $repoRoot ".githooks"

foreach ($name in @("pre-commit", "pre-push")) {
    $p = Join-Path $hooksDir $name
    if (-not (Test-Path -LiteralPath $p)) {
        throw "缺少钩子文件：$p"
    }
    # 确保 Windows 下钩子脚本为纯 LF，防止 Git Bash 报 \r 错误
    $bytes = [System.IO.File]::ReadAllBytes($p)
    if ($bytes -contains 13) {
        $text = [System.Text.Encoding]::UTF8.GetString($bytes) -replace "`r`n", "`n" -replace "`r", "`n"
        $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
        [System.IO.File]::WriteAllText($p, $text, $utf8NoBom)
        Write-Host "[FIX] 已将 .githooks/$name 规范为 LF 换行。" -ForegroundColor Yellow
    }
}

Push-Location $repoRoot
try {
    & $git config core.hooksPath .githooks
    if ($LASTEXITCODE -ne 0) { throw "设置 git core.hooksPath 失败。" }
    $current = (& $git config --get core.hooksPath).Trim()
    Write-Host "[OK] 已启用仓库 Git Hooks：core.hooksPath = $current" -ForegroundColor Green
    Write-Host "     - pre-commit：暂存区隐私/路径/权限一致性/高危模式/高分图片快速审查"
    Write-Host "     - pre-push  ：针对本次推送涉及的模组自动编译、apcsm check/verify 与包内容审查"
} finally {
    Pop-Location
}
