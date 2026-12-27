<#
.SYNOPSIS
    模组发版/投稿前一键轻体检脚本：
    版本一致性 -> 与上一版本（git HEAD）配置/权限/SDK 兼容速览 -> Release 构建与包审查 -> apcsm check/verify -> 关键纯逻辑回归 -> 发版档案（docs/releases/<ModId>）与封面图核检 -> 可选游戏日志抽查 -> 输出含玩家文案快照与 SHA-256 的交付清单。
.EXAMPLE
    .\scripts\preflight.ps1 -ModId PveSelectEnhanceMod
    .\scripts\preflight.ps1 -ModId PveSelectEnhanceMod -CoverPath path\to\cover.png -CheckLogs
#>
param(
    [Parameter(Mandatory = $true)]
    [string]$ModId,
    [string]$CoverPath = "",
    [switch]$CheckLogs,
    [switch]$ResetConfig,
    [string]$GameDir = ""
)

$ErrorActionPreference = "Stop"
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$OutputEncoding = [System.Text.Encoding]::UTF8

$repoRoot = Split-Path -Parent $PSScriptRoot
$modDir = Join-Path $repoRoot ("mods\{0}" -f $ModId)
if (-not (Test-Path -LiteralPath $modDir)) {
    throw "找不到模组目录：$modDir"
}

$warnings = New-Object System.Collections.Generic.List[string]

function Strip-CSharpComments {
    param([string]$Code)
    if ([string]::IsNullOrEmpty($Code)) { return "" }
    $noBlock = [regex]::Replace($Code, "/\*[\s\S]*?\*/", " ")
    return [regex]::Replace($noBlock, "//[^\r\n]*", "")
}

function Read-SharedText {
    param([string]$FilePath)
    $fs = [System.IO.File]::Open($FilePath, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::ReadWrite)
    try {
        $sr = New-Object System.IO.StreamReader($fs, [System.Text.Encoding]::UTF8)
        try { return $sr.ReadToEnd() } finally { $sr.Close() }
    } finally {
        $fs.Close()
    }
}

function Read-GitHeadText {
    param([string]$GitExe, [string]$RepoPath, [string]$RelPath)
    if ([string]::IsNullOrWhiteSpace($GitExe)) { return $null }
    $prevEap = $ErrorActionPreference
    $ErrorActionPreference = "Continue"
    try {
        $lines = & $GitExe -C $RepoPath show ("HEAD:{0}" -f $RelPath) 2>$null
        if ($LASTEXITCODE -ne 0) { return $null }
        return ($lines -join "`n")
    } catch {
        return $null
    } finally {
        $ErrorActionPreference = $prevEap
    }
}

function Get-JsonValueKind {
    param($Value)
    if ($null -eq $Value) { return "null" }
    if ($Value -is [bool]) { return "bool" }
    if ($Value -is [string]) { return "string" }
    if ($Value -is [int] -or $Value -is [long] -or $Value -is [double] -or $Value -is [decimal] -or $Value -is [single]) { return "number" }
    if ($Value -is [System.Collections.IList] -or $Value -is [array]) { return "array" }
    return "object"
}

function Resolve-MainRepoRoot {
    param([string]$CurrentRoot)
    $gitCmd = (Get-Command git -ErrorAction SilentlyContinue).Source
    if (-not $gitCmd -and (Test-Path -LiteralPath "C:\Program Files\Git\cmd\git.exe")) {
        $gitCmd = "C:\Program Files\Git\cmd\git.exe"
    }
    if ([string]::IsNullOrWhiteSpace($gitCmd)) { return $null }
    $prevEap = $ErrorActionPreference
    $ErrorActionPreference = "Continue"
    try {
        $commonGitDir = (& $gitCmd -C $CurrentRoot rev-parse --git-common-dir 2>$null)
        if ($LASTEXITCODE -eq 0 -and -not [string]::IsNullOrWhiteSpace($commonGitDir)) {
            $trimmed = $commonGitDir.Trim()
            $resolvedGitDir = if ([System.IO.Path]::IsPathRooted($trimmed)) {
                [System.IO.Path]::GetFullPath($trimmed)
            } else {
                [System.IO.Path]::GetFullPath((Join-Path $CurrentRoot $trimmed))
            }
            $mainRoot = Split-Path -Parent $resolvedGitDir
            if (-not [string]::IsNullOrWhiteSpace($mainRoot) -and ($mainRoot.TrimEnd('\', '/') -ne $CurrentRoot.TrimEnd('\', '/'))) {
                return $mainRoot
            }
        }
    } catch {}
    finally { $ErrorActionPreference = $prevEap }
    return $null
}

$mainRepoRoot = Resolve-MainRepoRoot -CurrentRoot $repoRoot

function Try-GetLocalSdkVersion {
    param([string]$RepoPath, [string]$FallbackRepoPath = "")
    $sdkCandidates = New-Object System.Collections.Generic.List[string]
    $sdkCandidates.Add((Join-Path $RepoPath "refs\sdk\CesiumLoader.SDK.dll"))
    if (-not [string]::IsNullOrWhiteSpace($FallbackRepoPath)) {
        $sdkCandidates.Add((Join-Path $FallbackRepoPath "refs\sdk\CesiumLoader.SDK.dll"))
    }
    $sdkDll = $sdkCandidates | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
    if ([string]::IsNullOrWhiteSpace($sdkDll)) { return $null }
    try {
        $vi = [System.Diagnostics.FileVersionInfo]::GetVersionInfo((Resolve-Path -LiteralPath $sdkDll).Path)
        $m = [regex]::Match([string]$vi.ProductVersion, '^(\d+\.\d+\.\d+)')
        if ($m.Success) { return $m.Groups[1].Value }
        $m2 = [regex]::Match([string]$vi.FileVersion, '^(\d+\.\d+\.\d+)')
        if ($m2.Success) { return $m2.Groups[1].Value }
    } catch {}
    return $null
}

Write-Host ("================ Preflight 发版体检：{0} ================" -f $ModId) -ForegroundColor Cyan

if ($ResetConfig) {
    Write-Host "[0/7] 按 -ResetConfig 清理旧 config.json 并重新编译同步默认值..." -ForegroundColor Cyan
    $cfgToReset = Join-Path $modDir "config.json"
    if (Test-Path -LiteralPath $cfgToReset) {
        Remove-Item -LiteralPath $cfgToReset -Force
    }
    $csprojToReset = Join-Path $modDir ("{0}.csproj" -f $ModId)
    & dotnet build $csprojToReset -c Release -v quiet --nologo
    if ($LASTEXITCODE -ne 0) { throw "-ResetConfig 编译失败" }
    $apcsmReset = Get-Command apcsm -ErrorAction SilentlyContinue
    if ($null -eq $apcsmReset) { throw "-ResetConfig 需要安装 apcsm CLI" }
    & apcsm sync $modDir
    if ($LASTEXITCODE -ne 0) { throw "-ResetConfig 执行 apcsm sync 失败" }
}

# 1. 元数据与四处版本号一致性检查
Write-Host "[1/7] 检查元数据与版本号一致性..." -ForegroundColor Cyan
$asmPath = Join-Path $modDir "AssemblyInfo.cs"
$sidecarPath = Join-Path $modDir ("{0}.json" -f $ModId)
$csprojPath = Join-Path $modDir ("{0}.csproj" -f $ModId)
$entryPath = Join-Path $modDir "ModEntry.cs"

if (-not (Test-Path -LiteralPath $asmPath)) { throw "缺少 AssemblyInfo.cs" }
if (-not (Test-Path -LiteralPath $sidecarPath)) { throw "缺少 $ModId.json，请先运行 apcsm sync mods\$ModId" }

$asmNoComments = Strip-CSharpComments (Get-Content -LiteralPath $asmPath -Raw -Encoding UTF8)
$manifestMatch = [regex]::Match($asmNoComments, "\[\s*assembly\s*:\s*ModManifest\s*\(([\s\S]*?)\)\s*\]")
if (-not $manifestMatch.Success) { throw "未在 AssemblyInfo.cs 解析到 [assembly: ModManifest(...)]" }

$posStrings = [regex]::Matches($manifestMatch.Groups[1].Value, '"([^"\\]*(?:\\.[^"\\]*)*)"')
$asmName = if ($posStrings.Count -ge 1) { $posStrings[0].Groups[1].Value } else { "" }
$asmVer = if ($posStrings.Count -ge 2) { $posStrings[1].Groups[1].Value } else { "" }

$sidecar = Get-Content -LiteralPath $sidecarPath -Raw -Encoding UTF8 | ConvertFrom-Json
if ($sidecar.version -ne $asmVer) { throw "sidecar version($($sidecar.version)) != AssemblyInfo($asmVer)，请运行 apcsm sync mods\$ModId" }
if ($sidecar.name -ne $asmName) { throw "sidecar name 与 AssemblyInfo 不一致，请运行 apcsm sync mods\$ModId" }

[xml]$projXml = Get-Content -LiteralPath $csprojPath -Raw -Encoding UTF8
$verNode = $projXml.SelectSingleNode("//PropertyGroup/Version")
if ($null -ne $verNode -and $verNode.InnerText.Trim() -ne $asmVer) {
    throw "$ModId.csproj <Version>($($verNode.InnerText.Trim())) != AssemblyInfo($asmVer)"
}

if (Test-Path -LiteralPath $entryPath) {
    $entryNoComments = Strip-CSharpComments (Get-Content -LiteralPath $entryPath -Raw -Encoding UTF8)
    $ev = [regex]::Match($entryNoComments, 'override\s+string\s+Version\s*=>\s*"([^"]+)"')
    if ($ev.Success -and $ev.Groups[1].Value -ne $asmVer) {
        throw "ModEntry.cs Version($($ev.Groups[1].Value)) != AssemblyInfo($asmVer)"
    }
}

$rootReadme = Join-Path $repoRoot "README.md"
if (Test-Path -LiteralPath $rootReadme) {
    $rootReadmeText = Get-Content -LiteralPath $rootReadme -Raw -Encoding UTF8
    if ($rootReadmeText -notmatch [regex]::Escape($ModId)) {
        $warnings.Add("根目录 README.md 尚未列出 $ModId/，提交前可顺手补入目录树。")
    }
}

# 检查是否残留 new-mod.ps1 默认占位文案
if ([string]::IsNullOrWhiteSpace($sidecar.description) -or $sidecar.description -match "请补充面向玩家的一句话模组简介") {
    $warnings.Add("一句话简介为空或仍为骨架占位文本，发版前请先替换为面向玩家的描述。")
}
$modReadmePath = Join-Path $modDir "README.md"
if (Test-Path -LiteralPath $modReadmePath) {
    $modReadmeText = Get-Content -LiteralPath $modReadmePath -Raw -Encoding UTF8
    if ($modReadmeText -match "请用自然简短的语言说明触发条件与实际效果|请补充面向玩家的一句话模组简介") {
        $warnings.Add("mods/$ModId/README.md 仍残留骨架占位文本，发版前请先完善。")
    }
}
Write-Host ("  [OK] 版本一致：{0} v{1}（permissions={2}, sdk={3}）" -f $sidecar.name, $asmVer, $sidecar.permissions, $sidecar.sdkVersion) -ForegroundColor Green

# 1b. 本机编译 SDK 基线与声明 SdkVersion 差距核对（不硬编码具体 API，通用防低版本声明越界）
$localSdkVerStr = Try-GetLocalSdkVersion -RepoPath $repoRoot -FallbackRepoPath $mainRepoRoot
if (-not [string]::IsNullOrWhiteSpace($localSdkVerStr) -and -not [string]::IsNullOrWhiteSpace($sidecar.sdkVersion)) {
    try {
        $declVer = [Version]$sidecar.sdkVersion
        $localVer = [Version]$localSdkVerStr
        if ($declVer -lt $localVer) {
            Write-Host ("  [INFO] 当前以本机 SDK {0} 编译、声明最低支持 {1}；若调用了 {1} 之后新增的 SDK API，请抬高 SdkVersion 以免旧加载器运行期失败。" -f $localSdkVerStr, $sidecar.sdkVersion) -ForegroundColor Cyan
        }
    } catch {}
}

# 1c. 源码 [ModConfigDefaults] SetDefault 键集合与 config.json 一致性核对（防改完代码忘同步或残留旧键）
$curCfgCheckPath = Join-Path $modDir "config.json"
$allModCodeForCfg = (Get-ChildItem -LiteralPath $modDir -Filter "*.cs" -File | ForEach-Object { Strip-CSharpComments (Get-Content -LiteralPath $_.FullName -Raw -Encoding UTF8) }) -join "`n"
if ($allModCodeForCfg -match "\[\s*ModConfigDefaults\s*\]") {
    $codeDefaultKeys = New-Object System.Collections.Generic.HashSet[string]([System.StringComparer]::Ordinal)
    foreach ($km in [regex]::Matches($allModCodeForCfg, '\bSetDefault\s*\(\s*"([^"]+)"')) {
        [void]$codeDefaultKeys.Add($km.Groups[1].Value)
    }
    if ($codeDefaultKeys.Count -gt 0 -and (Test-Path -LiteralPath $curCfgCheckPath)) {
        try {
            $jsonCfgObj = Get-Content -LiteralPath $curCfgCheckPath -Raw -Encoding UTF8 | ConvertFrom-Json
            $jsonKeys = New-Object System.Collections.Generic.HashSet[string]([System.StringComparer]::Ordinal)
            foreach ($p in $jsonCfgObj.PSObject.Properties) {
                if ($p.Name -ne "_comments") { [void]$jsonKeys.Add($p.Name) }
            }
            $missingInJson = @($codeDefaultKeys | Where-Object { -not $jsonKeys.Contains($_) } | Sort-Object)
            $extraInJson = @($jsonKeys | Where-Object { -not $codeDefaultKeys.Contains($_) } | Sort-Object)
            if ($missingInJson.Count -gt 0) {
                $warnings.Add("源码 SetDefault 声明了但 config.json 缺失配置键：$($missingInJson -join ', ')（请运行 apcsm sync mods\$ModId）。")
            }
            if ($extraInJson.Count -gt 0) {
                $warnings.Add("config.json 存在源码 SetDefault 未声明的冗余旧键：$($extraInJson -join ', ')（可用 -ResetConfig 重建干净默认配置）。")
            }
        } catch {}
    }
}

# 2. 与上一版本（git HEAD）的配置、权限及 SDK 兼容性速览
Write-Host "[2/7] 检查与上一版本（git HEAD）兼容性..." -ForegroundColor Cyan
$gitCmd = (Get-Command git -ErrorAction SilentlyContinue).Source
if (-not $gitCmd -and (Test-Path -LiteralPath "C:\Program Files\Git\cmd\git.exe")) {
    $gitCmd = "C:\Program Files\Git\cmd\git.exe"
}
$headSidecarRaw = Read-GitHeadText -GitExe $gitCmd -RepoPath $repoRoot -RelPath ("mods/{0}/{0}.json" -f $ModId)
$headConfigRaw = Read-GitHeadText -GitExe $gitCmd -RepoPath $repoRoot -RelPath ("mods/{0}/config.json" -f $ModId)
if ([string]::IsNullOrWhiteSpace($headSidecarRaw) -and [string]::IsNullOrWhiteSpace($headConfigRaw)) {
    Write-Host "  [SKIP] git HEAD 无该模组历史记录（首次发版或无 Git），跳过兼容性对比。" -ForegroundColor DarkGray
} else {
    $compatNotes = New-Object System.Collections.Generic.List[string]
    $baseVerLabel = "HEAD"

    if (-not [string]::IsNullOrWhiteSpace($headSidecarRaw)) {
        try {
            $oldSidecar = $headSidecarRaw | ConvertFrom-Json
            if (-not [string]::IsNullOrWhiteSpace($oldSidecar.version)) { $baseVerLabel = "v" + $oldSidecar.version }
            if ($oldSidecar.id -ne $sidecar.id) {
                throw ("检测到 ModId 变更（{0} -> {1}），会导致老用户重复安装并丢失配置！" -f $oldSidecar.id, $sidecar.id)
            }
            if ([int]$oldSidecar.permissions -ne [int]$sidecar.permissions) {
                $msg = "权限掩码变化：{0} -> {1}（请确认 Forge 说明与源码一致）" -f $oldSidecar.permissions, $sidecar.permissions
                $warnings.Add($msg)
                $compatNotes.Add($msg)
            }
            if ($oldSidecar.sdkVersion -ne $sidecar.sdkVersion) {
                $msg = "SDK 版本要求变化：{0} -> {1}（老加载器用户可能需要升级 SDK）" -f $oldSidecar.sdkVersion, $sidecar.sdkVersion
                $warnings.Add($msg)
                $compatNotes.Add($msg)
            }
        } catch {
            if ($_.Exception.Message -match "ModId 变更") { throw }
            $warnings.Add("解析 git HEAD 旧版 sidecar 失败：$($_.Exception.Message)")
        }
    }

    $curConfigPath = Join-Path $modDir "config.json"
    if (-not [string]::IsNullOrWhiteSpace($headConfigRaw) -and (Test-Path -LiteralPath $curConfigPath)) {
        try {
            $oldCfg = $headConfigRaw | ConvertFrom-Json
            $newCfg = Get-Content -LiteralPath $curConfigPath -Raw -Encoding UTF8 | ConvertFrom-Json
            $oldProps = @{}
            foreach ($p in $oldCfg.PSObject.Properties) {
                if ($p.Name -ne "_comments") { $oldProps[$p.Name] = $p.Value }
            }
            $newProps = @{}
            foreach ($p in $newCfg.PSObject.Properties) {
                if ($p.Name -ne "_comments") { $newProps[$p.Name] = $p.Value }
            }

            $removedKeys = @($oldProps.Keys | Where-Object { -not $newProps.ContainsKey($_) } | Sort-Object)
            $addedKeys = @($newProps.Keys | Where-Object { -not $oldProps.ContainsKey($_) } | Sort-Object)
            $typeChanged = New-Object System.Collections.Generic.List[string]
            foreach ($k in ($oldProps.Keys | Sort-Object)) {
                if ($newProps.ContainsKey($k)) {
                    $oldKind = Get-JsonValueKind $oldProps[$k]
                    $newKind = Get-JsonValueKind $newProps[$k]
                    if ($oldKind -ne $newKind) {
                        $typeChanged.Add("$k($oldKind -> $newKind)")
                    }
                }
            }

            if ($removedKeys.Count -gt 0) {
                $msg = "config.json 移除旧配置键（$($removedKeys -join ', ')），请确认不会影响老用户配置迁移。"
                $warnings.Add($msg)
                $compatNotes.Add($msg)
            }
            if ($typeChanged.Count -gt 0) {
                $msg = "config.json 配置键类型变更（$($typeChanged -join ', ')），可能导致老配置反序列化异常。"
                $warnings.Add($msg)
                $compatNotes.Add($msg)
            }
            if ($addedKeys.Count -gt 0) {
                Write-Host ("  [INFO] config.json 新增配置键：{0}" -f ($addedKeys -join ", ")) -ForegroundColor Cyan
                $modCsCode = (Get-ChildItem -LiteralPath $modDir -Filter "*.cs" -File | ForEach-Object { Strip-CSharpComments (Get-Content -LiteralPath $_.FullName -Raw -Encoding UTF8) }) -join "`n"
                if ($modCsCode -notmatch "\bSaveIfDirty\s*\(") {
                    $msg = "本次新增了 config.json 配置键，但源码未检测到 SaveIfDirty()，老用户升级后新键不会自动落盘。"
                    $warnings.Add($msg)
                    $compatNotes.Add($msg)
                }
            }
        } catch {
            $warnings.Add("对比 git HEAD 旧版 config.json 失败：$($_.Exception.Message)")
        }
    }

    if ($compatNotes.Count -eq 0) {
        Write-Host ("  [OK] 相对上一版（{0}）无破坏性兼容变更（ModId、权限、SDK 及既有配置键类型均保持兼容）。" -f $baseVerLabel) -ForegroundColor Green
    } else {
        foreach ($note in $compatNotes) {
            Write-Host ("  [WARN] {0}" -f $note) -ForegroundColor Yellow
        }
        Write-Host ("  [WARN] 相对上一版（{0}）存在 {1} 项兼容性变更，请核对上方提醒。" -f $baseVerLabel, $compatNotes.Count) -ForegroundColor Yellow
    }
}

# 3. Release 构建 + 打包 + check-package（含默认配置摘要与图片规格）
Write-Host "[3/7] 执行 Release 构建与包审查..." -ForegroundColor Cyan
& (Join-Path $PSScriptRoot "build-mod.ps1") -ModId $ModId
if ($LASTEXITCODE -ne 0) { throw "build-mod.ps1 失败" }

$zipPath = Join-Path $repoRoot ("dist\{0}-{1}.zip" -f $ModId, $asmVer)
if (-not (Test-Path -LiteralPath $zipPath)) { throw "未找到生成的安装包：$zipPath" }

# 4. apcsm check + apcsm verify
Write-Host "[4/7] 执行 apcsm check 与 apcsm verify..." -ForegroundColor Cyan
$hasApcsm = $null -ne (Get-Command apcsm -ErrorAction SilentlyContinue)
if ($hasApcsm) {
    $checkJsonRaw = (& apcsm check $modDir --json) -join "`n"
    if ($LASTEXITCODE -ne 0) {
        Write-Host $checkJsonRaw -ForegroundColor Red
        throw "apcsm check 未通过"
    }
    $checkRes = $checkJsonRaw | ConvertFrom-Json
    if (-not $checkRes.ok -or $checkRes.errors -gt 0 -or $checkRes.warnings -gt 0) {
        Write-Host $checkJsonRaw -ForegroundColor Yellow
        throw ("apcsm check 存在告警或错误（errors={0}, warnings={1}）" -f $checkRes.errors, $checkRes.warnings)
    }
    Write-Host "  [OK] apcsm check: 0 errors, 0 warnings" -ForegroundColor Green

    $stageModDir = Join-Path $repoRoot ("dist\_stage\{0}\{0}" -f $ModId)
    & apcsm verify $stageModDir
    if ($LASTEXITCODE -ne 0) { throw "apcsm verify 未通过" }
} else {
    $warnings.Add("未检测到 apcsm CLI，跳过 apcsm check / verify。")
}

# 5. 关键纯逻辑回归
Write-Host "[5/7] 执行关键纯逻辑回归..." -ForegroundColor Cyan
$logicScript = Join-Path $PSScriptRoot "test-logic.ps1"
if (Test-Path -LiteralPath $logicScript) {
    & $logicScript -Mods $ModId -SkipBuild
    if ($LASTEXITCODE -ne 0) { throw "关键纯逻辑回归失败" }
}

# 6. 发版档案（docs/releases/<ModId>）与封面图核检
Write-Host "[6/7] 发版档案与封面图规格检查..." -ForegroundColor Cyan
$releaseDir = Join-Path $repoRoot ("docs\releases\{0}" -f $ModId)
$releaseJsonPath = Join-Path $releaseDir "release.json"
$releaseDescPath = Join-Path $releaseDir "description.txt"
$releaseObj = $null
$releaseExists = Test-Path -LiteralPath $releaseDir
$releaseDescLines = 0
$releaseChangelogItems = @()
$releaseMediaSummary = New-Object System.Collections.Generic.List[string]

if (Test-Path -LiteralPath $releaseJsonPath) {
    try {
        $releaseObj = Get-Content -LiteralPath $releaseJsonPath -Raw -Encoding UTF8 | ConvertFrom-Json
        if ($null -ne $releaseObj.PSObject.Properties["modId"] -and -not [string]::IsNullOrWhiteSpace([string]$releaseObj.modId) -and ([string]$releaseObj.modId -ne $ModId)) {
            $warnings.Add("docs/releases/$ModId/release.json 的 modId($($releaseObj.modId)) 与当前模组($ModId)不一致。")
        }
        if ([string]::IsNullOrWhiteSpace($CoverPath) -and $null -ne $releaseObj.PSObject.Properties["cover"] -and -not [string]::IsNullOrWhiteSpace([string]$releaseObj.cover)) {
            $relCover = ([string]$releaseObj.cover).Trim()
            $candCover = Join-Path $releaseDir ($relCover -replace "/", "\")
            if (Test-Path -LiteralPath $candCover) {
                $CoverPath = $candCover
                Write-Host ("  [INFO] 从 docs/releases/{0}/release.json 自动加载封面图：{1}" -f $ModId, $relCover) -ForegroundColor Cyan
            } else {
                $warnings.Add("docs/releases/$ModId/release.json 指定的封面文件不存在：$relCover")
            }
        }
        if ($null -ne $releaseObj.PSObject.Properties["changelog"] -and $null -ne $releaseObj.changelog) {
            if ($releaseObj.changelog -is [System.Collections.IList] -or $releaseObj.changelog -is [array]) {
                $clEntries = @($releaseObj.changelog | Where-Object { $null -ne $_ })
                if ($clEntries.Count -eq 0) {
                    $warnings.Add("docs/releases/$ModId/release.json 的 changelog 列表为空，请在列表最前面插入 v$asmVer 更新说明。")
                } else {
                    $headVer = if ($null -ne $clEntries[0].PSObject.Properties["version"]) { ([string]$clEntries[0].version).Trim() } else { "" }
                    $matchedEntry = $null
                    if ($headVer -eq $asmVer) {
                        $matchedEntry = $clEntries[0]
                    } else {
                        $matchedEntry = $clEntries | Where-Object { $null -ne $_.PSObject.Properties["version"] -and ([string]$_.version).Trim() -eq $asmVer } | Select-Object -First 1
                        if ($null -ne $matchedEntry) {
                            $warnings.Add("docs/releases/$ModId/release.json 的 changelog 首项版本(v$headVer) != 当前源码版本(v$asmVer)；新版本更新说明应插入列表最前面（若线上已有更高版本记录，请核对分支版本是否对齐）。")
                        } else {
                            $warnings.Add("docs/releases/$ModId/release.json 的 changelog 尚未在列表最前面插入当前版本 v$asmVer 的更新说明（当前首项为 v$headVer）。")
                        }
                    }
                    if ($null -ne $matchedEntry -and $null -ne $matchedEntry.PSObject.Properties["notes"] -and $null -ne $matchedEntry.notes) {
                        if ($matchedEntry.notes -is [string]) {
                            if (-not [string]::IsNullOrWhiteSpace($matchedEntry.notes)) { $releaseChangelogItems = @($matchedEntry.notes) }
                        } else {
                            $releaseChangelogItems = @($matchedEntry.notes | ForEach-Object { [string]$_ } | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
                        }
                    }
                    if ($null -ne $matchedEntry -and $releaseChangelogItems.Count -eq 0) {
                        $warnings.Add("docs/releases/$ModId/release.json 中 v$asmVer 的 changelog notes 为空。")
                    }
                }
            } else {
                # 兼容旧版版本号键值对象，并提醒迁移为头插有序列表
                $warnings.Add("docs/releases/$ModId/release.json 的 changelog 仍为旧版对象结构，建议改为按版本从新到旧头插的数组列表 [{ version, notes }]。")
                $verProp = $releaseObj.changelog.PSObject.Properties[$asmVer]
                if ($null -ne $verProp -and $null -ne $verProp.Value) {
                    if ($verProp.Value -is [string]) {
                        if (-not [string]::IsNullOrWhiteSpace($verProp.Value)) { $releaseChangelogItems = @($verProp.Value) }
                    } else {
                        $releaseChangelogItems = @($verProp.Value | ForEach-Object { [string]$_ } | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
                    }
                }
                if ($releaseChangelogItems.Count -eq 0) {
                    $warnings.Add("docs/releases/$ModId/release.json 的 changelog 尚未记录当前版本 v$asmVer 的更新说明。")
                }
            }
        } else {
            $warnings.Add("docs/releases/$ModId/release.json 缺少 changelog 字段（建议以数组列表头插记录 v$asmVer 更新说明）。")
        }
        if ($null -ne $releaseObj.PSObject.Properties["media"] -and $null -ne $releaseObj.media) {
            foreach ($mItem in @($releaseObj.media)) {
                if ($null -eq $mItem) { continue }
                $mTitle = if ($null -ne $mItem.PSObject.Properties["title"]) { [string]$mItem.title } else { "(未命名素材)" }
                $mFile = if ($null -ne $mItem.PSObject.Properties["file"]) { ([string]$mItem.file).Trim() } else { "" }
                $mUrl = if ($null -ne $mItem.PSObject.Properties["url"]) { ([string]$mItem.url).Trim() } else { "" }
                if (-not [string]::IsNullOrWhiteSpace($mFile)) {
                    $mFull = Join-Path $releaseDir ($mFile -replace "/", "\")
                    if (-not (Test-Path -LiteralPath $mFull)) {
                        $warnings.Add("docs/releases/$ModId/release.json 的 media 本地文件不存在：$mFile")
                    }
                }
                if ([string]::IsNullOrWhiteSpace($mFile) -and [string]::IsNullOrWhiteSpace($mUrl)) {
                    $warnings.Add("docs/releases/$ModId/release.json 的 media 条目 '$mTitle' 同时缺少 file 与 url。")
                } else {
                    $parts = New-Object System.Collections.Generic.List[string]
                    if (-not [string]::IsNullOrWhiteSpace($mFile)) { $parts.Add("file=$mFile") }
                    if (-not [string]::IsNullOrWhiteSpace($mUrl)) { $parts.Add("url=$mUrl") }
                    $releaseMediaSummary.Add(("{0} ({1})" -f $mTitle, ($parts -join ", ")))
                }
            }
        }
    } catch {
        $warnings.Add("解析 docs/releases/$ModId/release.json 失败：$($_.Exception.Message)")
    }
}

if (Test-Path -LiteralPath $releaseDescPath) {
    $descText = Get-Content -LiteralPath $releaseDescPath -Raw -Encoding UTF8
    if ([string]::IsNullOrWhiteSpace($descText)) {
        $warnings.Add("docs/releases/$ModId/description.txt 内容为空。")
    } else {
        $releaseDescLines = @($descText -split "`r?`n").Count
        $mdHits = New-Object System.Collections.Generic.List[string]
        if ([regex]::IsMatch($descText, '(?m)^\s*#{1,6}\s+\S')) { $mdHits.Add("标题(#)") }
        if ([regex]::IsMatch($descText, '\*\*[^*\r\n]+\*\*')) { $mdHits.Add("加粗(**)") }
        if ([regex]::IsMatch($descText, '```|`[^`\r\n]+`')) { $mdHits.Add("反引号(`)") }
        if ([regex]::IsMatch($descText, '!?\[[^\]\r\n]+\]\([^\)\r\n]+\)')) { $mdHits.Add("Markdown链接/图片") }
        if ([regex]::IsMatch($descText, '(?m)^\s*(?:---+|\*\*\*+|===+|>\s)')) { $mdHits.Add("分割线/引用") }
        if ($mdHits.Count -gt 0) {
            $warnings.Add("docs/releases/$ModId/description.txt 疑似包含 Markdown 语法（$($mdHits -join '、')）；AstralParty.Toys 市场按纯文本渲染，建议改为纯文本排版。")
        } else {
            Write-Host ("  [OK] 纯文本市场说明检查通过：docs/releases/{0}/description.txt（{1} 行，无 Markdown 语法）" -f $ModId, $releaseDescLines) -ForegroundColor Green
        }
    }
} elseif ($null -ne $releaseObj) {
    $warnings.Add("已创建 docs/releases/$ModId/release.json，但缺少纯文本市场说明 description.txt。")
}

if (-not [string]::IsNullOrWhiteSpace($CoverPath)) {
    if (-not (Test-Path -LiteralPath $CoverPath)) {
        throw "找不到指定的封面图：$CoverPath"
    }
    & (Join-Path $PSScriptRoot "checks\check-image.ps1") -Paths @($CoverPath)
    Add-Type -AssemblyName System.Drawing
    $img = [System.Drawing.Image]::FromFile((Resolve-Path -LiteralPath $CoverPath).Path)
    try {
        $sizeKB = [Math]::Round((Get-Item -LiteralPath $CoverPath).Length / 1KB, 1)
        Write-Host ("  封面图：{0}x{1}, {2} KB" -f $img.Width, $img.Height, $sizeKB) -ForegroundColor Green
        if ($img.Width -ne $img.Height) {
            $warnings.Add(("封面图非 1:1 正方形（{0}x{1}），工坊可能会居中裁切边缘。" -f $img.Width, $img.Height))
        }
    } finally {
        $img.Dispose()
    }
} else {
    Write-Host "  [SKIP] 未传入 -CoverPath 且未在 docs/releases/$ModId/release.json 配置封面，跳过封面图检查。" -ForegroundColor DarkGray
}

# 7. 游戏日志抽查（可选）
Write-Host "[7/7] 最近一次游戏日志抽查..." -ForegroundColor Cyan
if ($CheckLogs) {
    if ([string]::IsNullOrWhiteSpace($GameDir)) { $GameDir = $env:ASTRAL_PARTY_GAME_DIR }
    if ([string]::IsNullOrWhiteSpace($GameDir)) {
        $lpCandidates = New-Object System.Collections.Generic.List[string]
        $lpCandidates.Add((Join-Path $repoRoot "local.props"))
        if (-not [string]::IsNullOrWhiteSpace($mainRepoRoot)) {
            $lpCandidates.Add((Join-Path $mainRepoRoot "local.props"))
        }
        foreach ($lpPath in $lpCandidates) {
            if (-not (Test-Path -LiteralPath $lpPath)) { continue }
            try {
                [xml]$lpDoc = Get-Content -LiteralPath $lpPath -Raw -Encoding UTF8
                $gNode = $lpDoc.SelectSingleNode("//PropertyGroup/AstralPartyGameDir")
                if ($gNode -and -not [string]::IsNullOrWhiteSpace($gNode.InnerText)) {
                    $GameDir = $gNode.InnerText.Trim()
                    break
                }
            } catch {}
        }
    }
    $logDir = if (-not [string]::IsNullOrWhiteSpace($GameDir)) { Join-Path $GameDir "AstralParty_ModLoader\logs" } else { "" }
    if ([string]::IsNullOrWhiteSpace($logDir) -or -not (Test-Path -LiteralPath $logDir)) {
        $warnings.Add("未定位到游戏日志目录，跳过 -CheckLogs。")
    } else {
        $latestLoader = Get-ChildItem -LiteralPath $logDir -Filter "cesium-loader-*.log" -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending | Select-Object -First 1
        if ($null -ne $latestLoader) {
            $loaderText = Read-SharedText $latestLoader.FullName
            $hit = ($loaderText -split "`r?`n") | Where-Object { $_ -match ("\b" + [regex]::Escape($ModId) + "\b") } | Select-Object -Last 1
            if ($null -ne $hit) {
                Write-Host ("  最近加载记录 ({0})：{1}" -f $latestLoader.Name, $hit.Trim()) -ForegroundColor Green
                if ($hit -notmatch ("\b" + [regex]::Escape($asmVer) + "\b")) {
                    $warnings.Add("最近一次游戏日志中加载的 $ModId 版本与当前源码 v$asmVer 不一致，请注意是否已完成本版本实机验证。")
                }
            } else {
                $warnings.Add("最近一次加载日志 ($($latestLoader.Name)) 中未发现 $ModId（尚未在游戏内实机加载）。")
            }
        }
        $recentErrs = @(Get-ChildItem -LiteralPath $logDir -Filter "mod-errors-*.log" -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending | Select-Object -First 3)
        foreach ($ef in $recentErrs) {
            $eText = Read-SharedText $ef.FullName
            if ($eText -match [regex]::Escape($ModId)) {
                $warnings.Add("在错误日志 $($ef.Name) 中检测到 $ModId 相关异常记录，发版前请先排查！")
            }
        }
    }
} else {
    Write-Host "  [SKIP] 未传入 -CheckLogs，跳过实机日志抽查。" -ForegroundColor DarkGray
}

# 交付摘要
$zipInfo = Get-Item -LiteralPath $zipPath
$sha256 = (Get-FileHash -LiteralPath $zipPath -Algorithm SHA256).Hash.ToLowerInvariant()

Write-Host "`n================ 交付摘要 ================" -ForegroundColor Cyan
Write-Host ("  模组名称  ：{0} ({1} v{2})" -f $sidecar.name, $ModId, $asmVer)
Write-Host ("  一句话简介：{0}" -f $(if ([string]::IsNullOrWhiteSpace($sidecar.description)) { "(空)" } else { $sidecar.description }))
Write-Host ("  权限掩码  ：{0} | SDK：{1}" -f $sidecar.permissions, $sidecar.sdkVersion)
Write-Host ("  分发包路径：{0}" -f $zipPath)
Write-Host ("  分发包体积：{0} KB ({1} bytes)" -f [Math]::Round($zipInfo.Length / 1KB, 1), $zipInfo.Length)
Write-Host ("  SHA-256   ：{0}" -f $sha256)

if ($releaseExists) {
    $tagList = if ($null -ne $releaseObj -and $null -ne $releaseObj.PSObject.Properties["tags"] -and $null -ne $releaseObj.tags) { (@($releaseObj.tags | ForEach-Object { [string]$_ }) -join ", ") } else { "(未填)" }
    $pubState = ""
    if ($null -ne $releaseObj -and $null -ne $releaseObj.PSObject.Properties["forge"] -and $null -ne $releaseObj.forge -and $null -ne $releaseObj.forge.PSObject.Properties["published"]) {
        $pubState = if ($releaseObj.forge.published) { " | 状态：已上架" } else { " | 状态：未上架/已下架" }
    }
    Write-Host ("  发版档案  ：docs/releases/{0}/（标签：{1}{2}）" -f $ModId, $tagList, $pubState)
    if ($null -ne $releaseObj -and $null -ne $releaseObj.PSObject.Properties["forge"] -and $null -ne $releaseObj.forge -and $null -ne $releaseObj.forge.PSObject.Properties["workUrl"] -and -not [string]::IsNullOrWhiteSpace([string]$releaseObj.forge.workUrl)) {
        Write-Host ("  工坊链接  ：{0}" -f [string]$releaseObj.forge.workUrl)
    }
    if ($null -ne $releaseObj -and $null -ne $releaseObj.PSObject.Properties["summaryOverride"] -and -not [string]::IsNullOrWhiteSpace([string]$releaseObj.summaryOverride)) {
        Write-Host ("  线上简介覆写：{0}" -f [string]$releaseObj.summaryOverride) -ForegroundColor Cyan
    }
    if (Test-Path -LiteralPath $releaseDescPath) {
        Write-Host ("  市场说明  ：docs/releases/{0}/description.txt（{1} 行纯文本）" -f $ModId, $releaseDescLines)
    }
    if ($releaseMediaSummary.Count -gt 0) {
        Write-Host "  媒体/外链 ：" -ForegroundColor Cyan
        foreach ($ms in $releaseMediaSummary) {
            Write-Host ("    - {0}" -f $ms)
        }
    }
    if ($releaseChangelogItems.Count -gt 0) {
        Write-Host ("  本版更新日志（v{0}）：" -f $asmVer) -ForegroundColor Cyan
        foreach ($cl in $releaseChangelogItems) {
            Write-Host ("    - {0}" -f $cl)
        }
    }
} else {
    Write-Host ("  发版档案  ：未创建（可选按 docs/RELEASE-WORKFLOW.md 建立 docs/releases/{0}/）" -f $ModId) -ForegroundColor DarkGray
}

$cfgSnapshotPath = Join-Path $modDir "config.json"
if (Test-Path -LiteralPath $cfgSnapshotPath) {
    try {
        $cfgObj = Get-Content -LiteralPath $cfgSnapshotPath -Raw -Encoding UTF8 | ConvertFrom-Json
        $commentsProp = $cfgObj.PSObject.Properties["_comments"]
        $commentsObj = if ($null -ne $commentsProp) { $commentsProp.Value } else { $null }
        $cfgKeys = @($cfgObj.PSObject.Properties | Where-Object { $_.Name -ne "_comments" })
        if ($cfgKeys.Count -gt 0) {
            $totalKeys = $cfgKeys.Count
            $cntZhHans = 0; $cntZhHant = 0; $cntEn = 0; $cntJa = 0
            Write-Host "  配置展示名（发版前核对是否与 README 一致）：" -ForegroundColor Cyan
            foreach ($prop in $cfgKeys) {
                $k = $prop.Name
                $valText = if ($null -eq $prop.Value) { "null" } elseif ($prop.Value -is [string]) { '"{0}"' -f $prop.Value } else { "$($prop.Value)" }
                $zhLabel = ""
                if ($null -ne $commentsObj -and $null -ne $commentsObj.PSObject.Properties[$k]) {
                    $cVal = $commentsObj.PSObject.Properties[$k].Value
                    if ($cVal -is [string]) {
                        $zhLabel = $cVal
                        if (-not [string]::IsNullOrWhiteSpace($zhLabel)) { $cntZhHans++ }
                    } elseif ($null -ne $cVal) {
                        if ($null -ne $cVal.PSObject.Properties["zh-Hans"] -and -not [string]::IsNullOrWhiteSpace([string]$cVal."zh-Hans")) { $zhLabel = [string]$cVal."zh-Hans"; $cntZhHans++ }
                        if ($null -ne $cVal.PSObject.Properties["zh-Hant"] -and -not [string]::IsNullOrWhiteSpace([string]$cVal."zh-Hant")) { $cntZhHant++ }
                        if ($null -ne $cVal.PSObject.Properties["en"] -and -not [string]::IsNullOrWhiteSpace([string]$cVal."en")) { $cntEn++ }
                        if ($null -ne $cVal.PSObject.Properties["ja"] -and -not [string]::IsNullOrWhiteSpace([string]$cVal."ja")) { $cntJa++ }
                    }
                }
                if ([string]::IsNullOrWhiteSpace($zhLabel)) {
                    $zhLabel = "(未声明中文展示名)"
                    $warnings.Add("config.json 配置项 '$k' 缺少 zh-Hans 中文展示名。")
                }
                Write-Host ("    - {0} = {1}  |  {2}" -f $k, $valText, $zhLabel)
            }
            Write-Host ("  多语注释  ：zh-Hans {0}/{4} | zh-Hant {1}/{4} | en {2}/{4} | ja {3}/{4}" -f $cntZhHans, $cntZhHant, $cntEn, $cntJa, $totalKeys) -ForegroundColor DarkCyan
        }
    } catch {
        $warnings.Add("读取 config.json 配置展示名快照失败：$($_.Exception.Message)")
    }
}

foreach ($w in $warnings) {
    Write-Host ("[WARN][Preflight] {0}" -f $w) -ForegroundColor Yellow
}
Write-Host ("[OK][Preflight] {0} v{1} 体检通过（{2} 条提醒）。" -f $ModId, $asmVer, $warnings.Count) -ForegroundColor Green
exit 0
