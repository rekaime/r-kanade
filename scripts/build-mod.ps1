<#
.SYNOPSIS
    编译指定模组并按 AstralParty.Toys / Forge 标准布局打包到 dist/，可选部署到游戏 mods/ 目录。
.EXAMPLE
    .\scripts\build-mod.ps1 -ModId RoomSettingMemoryMod
    .\scripts\build-mod.ps1 -ModId ReconnectReturnTeamMod -Deploy
#>
param(
    [Parameter(Mandatory = $true)]
    [string]$ModId,
    [ValidateSet("Release", "Debug")]
    [string]$Configuration = "Release",
    [switch]$Deploy,
    [string]$GameDir = ""
)

$ErrorActionPreference = "Stop"

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw "未检测到 dotnet 命令，请先安装 .NET 10 SDK（例如：winget install Microsoft.DotNet.SDK.10）并重启终端。"
}

$repoRoot = Split-Path -Parent $PSScriptRoot
$modDir = Join-Path $repoRoot "mods\$ModId"
$csproj = Join-Path $modDir "$ModId.csproj"
if (-not (Test-Path $csproj)) {
    throw "找不到模组项目文件：$csproj"
}

$outDir = Join-Path $modDir "bin\$Configuration\netstandard2.0"
if ($Configuration -eq "Release") {
    $stalePdb = Join-Path $outDir "$ModId.pdb"
    if (Test-Path -LiteralPath $stalePdb) { Remove-Item -LiteralPath $stalePdb -Force }
}

Write-Host "=== 编译 $ModId ($Configuration) ==="
dotnet build $csproj -c $Configuration
if ($LASTEXITCODE -ne 0) {
    throw "编译失败（退出码 $LASTEXITCODE）。"
}

$dllPath = Join-Path $outDir "$ModId.dll"
if (-not (Test-Path $dllPath)) {
    throw "编译完成但未找到主程序集：$dllPath"
}

$sidecarSrc = Join-Path $modDir "$ModId.json"
$version = "1.0.0"
if (Test-Path $sidecarSrc) {
    $meta = Get-Content $sidecarSrc -Raw -Encoding UTF8 | ConvertFrom-Json
    if ($meta.version) { $version = $meta.version }
}

$stageRoot = Join-Path $repoRoot "dist\_stage\$ModId"
$stageModDir = Join-Path $stageRoot $ModId
if (Test-Path $stageRoot) { Remove-Item $stageRoot -Recurse -Force }
New-Item -ItemType Directory -Force -Path $stageModDir | Out-Null

Copy-Item $dllPath $stageModDir -Force
$pdbPath = Join-Path $outDir "$ModId.pdb"
if ($Configuration -ne "Release" -and (Test-Path $pdbPath)) { Copy-Item $pdbPath $stageModDir -Force }
if (Test-Path $sidecarSrc) { Copy-Item $sidecarSrc $stageModDir -Force }

$defaultConfig = Join-Path $modDir "config.json"
if (Test-Path $defaultConfig) { Copy-Item $defaultConfig $stageModDir -Force }

$modReadme = Join-Path $modDir "README.md"
if (Test-Path $modReadme) { Copy-Item $modReadme $stageModDir -Force }

$rootLicense = Join-Path $repoRoot "LICENSE"
if (Test-Path $rootLicense) { Copy-Item $rootLicense $stageModDir -Force }

foreach ($assetDirName in @("data", "sounds")) {
    $assetSrc = Join-Path $modDir $assetDirName
    if (Test-Path $assetSrc) {
        Copy-Item $assetSrc (Join-Path $stageModDir $assetDirName) -Recurse -Force
    }
}

$zipDir = Join-Path $repoRoot "dist"
New-Item -ItemType Directory -Force -Path $zipDir | Out-Null
$zipPath = Join-Path $zipDir "$ModId-$version.zip"
if (Test-Path $zipPath) { Remove-Item $zipPath -Force }
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$stageModFull = (Resolve-Path -LiteralPath $stageModDir).Path.TrimEnd('\', '/')
$za = [System.IO.Compression.ZipFile]::Open($zipPath, [System.IO.Compression.ZipArchiveMode]::Create)
try {
    $stageFiles = @(Get-ChildItem -LiteralPath $stageModFull -Recurse -File | Sort-Object FullName)
    foreach ($sf in $stageFiles) {
        $rel = $sf.FullName.Substring($stageModFull.Length).TrimStart('\', '/') -replace "\\", "/"
        $entryName = "$ModId/$rel"
        [void][System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($za, $sf.FullName, $entryName, [System.IO.Compression.CompressionLevel]::Optimal)
    }
} finally {
    $za.Dispose()
}

# 规范 ZIP 中央目录条目权限为标准 Unix 0644（Host OS = Unix），避免 Windows 下默认 0 权限
$zipBytes = [System.IO.File]::ReadAllBytes($zipPath)
$eocdPos = -1
for ($i = $zipBytes.Length - 22; $i -ge [Math]::Max(0, $zipBytes.Length - 65557); $i--) {
    if ($zipBytes[$i] -eq 0x50 -and $zipBytes[$i + 1] -eq 0x4B -and $zipBytes[$i + 2] -eq 0x05 -and $zipBytes[$i + 3] -eq 0x06) {
        $eocdPos = $i
        break
    }
}
if ($eocdPos -lt 0) {
    throw "规范 ZIP 权限失败：未找到 EOCD 头部（$zipPath）。"
}
$cdCount = [BitConverter]::ToUInt16($zipBytes, $eocdPos + 10)
$cdOffset = [int][BitConverter]::ToUInt32($zipBytes, $eocdPos + 16)
$pos = $cdOffset
for ($k = 0; $k -lt $cdCount; $k++) {
    if ($zipBytes[$pos] -ne 0x50 -or $zipBytes[$pos + 1] -ne 0x4B -or $zipBytes[$pos + 2] -ne 0x01 -or $zipBytes[$pos + 3] -ne 0x02) {
        throw "规范 ZIP 权限失败：中央目录签名异常（offset=$pos）。"
    }
    $nameLen = [BitConverter]::ToUInt16($zipBytes, $pos + 28)
    $extraLen = [BitConverter]::ToUInt16($zipBytes, $pos + 30)
    $commLen = [BitConverter]::ToUInt16($zipBytes, $pos + 32)
    $isDir = ($nameLen -gt 0 -and $zipBytes[$pos + 46 + $nameLen - 1] -eq 0x2F)
    $zipBytes[$pos + 5] = 3 # Host OS = Unix
    $zipBytes[$pos + 38] = 0x00
    $zipBytes[$pos + 39] = 0x00
    if ($isDir) {
        # 040755 (0x41ED)
        $zipBytes[$pos + 40] = 0xED
        $zipBytes[$pos + 41] = 0x41
    } else {
        # 0100644 (0x81A4)
        $zipBytes[$pos + 40] = 0xA4
        $zipBytes[$pos + 41] = 0x81
    }
    $pos += 46 + $nameLen + $extraLen + $commLen
}
[System.IO.File]::WriteAllBytes($zipPath, $zipBytes)
Write-Host "[OK] 已生成标准分发包：$zipPath"

$pkgCheckScript = Join-Path $PSScriptRoot "checks\check-package.ps1"
if (Test-Path $pkgCheckScript) {
    $pkgCheckArgs = @{
        ModId    = $ModId
        ZipPath  = $zipPath
        StageDir = $stageModDir
    }
    if ($Configuration -ne "Release") {
        $pkgCheckArgs["AllowDebugSymbols"] = $true
    }
    & $pkgCheckScript @pkgCheckArgs
    if ($LASTEXITCODE -ne 0) {
        throw "分发包审查未通过：$zipPath"
    }
}

if ($Deploy) {
    if ([string]::IsNullOrWhiteSpace($GameDir)) { $GameDir = $env:ASTRAL_PARTY_GAME_DIR }
    if ([string]::IsNullOrWhiteSpace($GameDir)) {
        $lpCandidates = New-Object System.Collections.Generic.List[string]
        $lpCandidates.Add((Join-Path $repoRoot "local.props"))
        $gitCmd = (Get-Command git -ErrorAction SilentlyContinue).Source
        if (-not $gitCmd -and (Test-Path -LiteralPath "C:\Program Files\Git\cmd\git.exe")) { $gitCmd = "C:\Program Files\Git\cmd\git.exe" }
        if ($gitCmd) {
            $prevEap = $ErrorActionPreference
            $ErrorActionPreference = "Continue"
            try {
                $commonGitDir = (& $gitCmd -C $repoRoot rev-parse --git-common-dir 2>$null)
                if ($LASTEXITCODE -eq 0 -and -not [string]::IsNullOrWhiteSpace($commonGitDir)) {
                    $trimmed = $commonGitDir.Trim()
                    $resolvedGitDir = if ([System.IO.Path]::IsPathRooted($trimmed)) { [System.IO.Path]::GetFullPath($trimmed) } else { [System.IO.Path]::GetFullPath((Join-Path $repoRoot $trimmed)) }
                    $mainRoot = Split-Path -Parent $resolvedGitDir
                    if (-not [string]::IsNullOrWhiteSpace($mainRoot)) { $lpCandidates.Add((Join-Path $mainRoot "local.props")) }
                }
            } catch {}
            finally { $ErrorActionPreference = $prevEap }
        }
        foreach ($localPropsPath in $lpCandidates) {
            if (-not (Test-Path -LiteralPath $localPropsPath)) { continue }
            try {
                [xml]$doc = Get-Content -LiteralPath $localPropsPath -Raw -Encoding UTF8
                $node = $doc.SelectSingleNode("//PropertyGroup/AstralPartyGameDir")
                if ($node -and -not [string]::IsNullOrWhiteSpace($node.InnerText)) {
                    $GameDir = $node.InnerText.Trim()
                    break
                }
            } catch {}
        }
    }
    if ([string]::IsNullOrWhiteSpace($GameDir)) {
        $defaultSteam = "C:\Program Files (x86)\Steam\steamapps\common\Astral Party\8vJXn6CN"
        if (Test-Path $defaultSteam) { $GameDir = $defaultSteam }
    }
    if ([string]::IsNullOrWhiteSpace($GameDir) -or -not (Test-Path $GameDir)) {
        throw "未找到游戏目录，请传入 -GameDir、设置 ASTRAL_PARTY_GAME_DIR 或配置 local.props。"
    }

    $running = Get-Process -Name "AstralParty_CN", "AstralParty" -ErrorAction SilentlyContinue
    if ($running) {
        Write-Warning "检测到游戏正在运行，请先退出游戏再执行 -Deploy（或改用 AstralParty.Toys 导入 $zipPath）。"
        return
    }

    $destModDir = Join-Path $GameDir "AstralParty_ModLoader\mods\$ModId"
    New-Item -ItemType Directory -Force -Path $destModDir | Out-Null

    Copy-Item $dllPath $destModDir -Force
    if (Test-Path $pdbPath) { Copy-Item $pdbPath $destModDir -Force }
    if (Test-Path $sidecarSrc) { Copy-Item $sidecarSrc $destModDir -Force }

    foreach ($assetDirName in @("data", "sounds")) {
        $assetSrc = Join-Path $modDir $assetDirName
        if (Test-Path $assetSrc) {
            Copy-Item $assetSrc (Join-Path $destModDir $assetDirName) -Recurse -Force
        }
    }

    # 与 AstralParty.Toys 导入语义一致：已有玩家 config.json 时保留不覆盖
    $destConfig = Join-Path $destModDir "config.json"
    if ((Test-Path $defaultConfig) -and -not (Test-Path $destConfig)) {
        Copy-Item $defaultConfig $destModDir -Force
    }
    Write-Host "[OK] 已部署至：$destModDir"
}
