<#
.SYNOPSIS
    Git pre-commit 快速审查脚本（< 2 秒，仅扫描暂存区变更）。
    阻断项：隐私/凭据/本机路径泄漏、禁入产物、sidecar 与 AssemblyInfo 不一致、Network 权限误标/漏标、缺少 <Private>false</Private>。
    告警项：高危/资产 RPC、风险运行模式、测试膨胀提醒、高分辨率图片提示。
#>
param(
    [switch]$AllTracked
)

$ErrorActionPreference = "Stop"
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$OutputEncoding = [System.Text.Encoding]::UTF8

$git = (Get-Command git -ErrorAction SilentlyContinue).Source
if (-not $git) { $git = "C:\Program Files\Git\cmd\git.exe" }

$repoRoot = (& $git rev-parse --show-toplevel).Trim()
if ([string]::IsNullOrWhiteSpace($repoRoot)) {
    throw "无法定位 Git 仓库根目录。"
}
$repoRoot = $repoRoot -replace "/", "\"

$errors = New-Object System.Collections.Generic.List[string]
$warnings = New-Object System.Collections.Generic.List[string]

$stagedFiles = @()
if ($AllTracked) {
    $stagedFiles = @(& $git -c core.quotepath=false ls-files | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
} else {
    $stagedFiles = @(& $git -c core.quotepath=false diff --cached --name-only --diff-filter=ACMR | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
}

if ($stagedFiles.Count -eq 0) {
    exit 0
}

function Strip-CSharpComments {
    param([string]$Code)
    if ([string]::IsNullOrEmpty($Code)) { return "" }
    $noBlock = [regex]::Replace($Code, "/\*[\s\S]*?\*/", " ")
    $noLine = [regex]::Replace($noBlock, "//[^\r\n]*", "")
    return $noLine
}

$permMap = @{
    "None"                 = 0
    "ReadGameState"        = 1
    "GameActions"          = 2
    "SpeedHack"            = 4
    "FileWrite"            = 8
    "ModifyGameState"      = 16
    "Camera"               = 32
    "Input"                = 64
    "UI"                   = 128
    "FileSystem"           = 256
    "Network"              = 512
    "Debug"                = 1024
    "InterceptOutgoingRpc" = 2048
}

$forbiddenFileNames = @("local.props", "state.json", "session.json", "account.json", "account.auth", "account.key", "usercredentials")
$forbiddenFileExts = @(".dll", ".pdb", ".zip", ".exe", ".msi")
$imageExts = @(".png", ".jpg", ".jpeg", ".bmp", ".gif", ".webp")
$textExts = @(".cs", ".csproj", ".props", ".json", ".md", ".ps1", ".sh", ".yml", ".yaml", ".txt", ".xml", ".sln", ".gitattributes", ".gitignore")

$stagedImages = New-Object System.Collections.Generic.List[string]
$stagedTestFiles = New-Object System.Collections.Generic.List[string]
$touchedMods = New-Object System.Collections.Generic.HashSet[string]([System.StringComparer]::OrdinalIgnoreCase)

# 1. 文件级拦截（禁入文件、二进制/大文件、收集图片/测试/受影响模组）
foreach ($rel in $stagedFiles) {
    $normRel = $rel -replace "\\", "/"
    $fullPath = Join-Path $repoRoot ($normRel -replace "/", "\")
    $fileName = [System.IO.Path]::GetFileName($normRel)
    $lowerName = $fileName.ToLowerInvariant()
    $ext = [System.IO.Path]::GetExtension($fileName).ToLowerInvariant()

    if ($forbiddenFileNames -contains $lowerName) {
        $errors.Add("禁止提交运行态、凭据或本机覆盖文件：$normRel")
    }
    if ($forbiddenFileExts -contains $ext) {
        $errors.Add("禁止向仓库提交编译或打包二进制文件：$normRel")
    }
    if ($imageExts -contains $ext -and (Test-Path -LiteralPath $fullPath)) {
        $stagedImages.Add($fullPath)
    }
    if ($normRel -match "(^|/)tests?/" -or $fileName -match "Tests?\.(cs|csproj)$") {
        $stagedTestFiles.Add($normRel)
    }
    if ($normRel -match "^mods/([^/]+)/") {
        [void]$touchedMods.Add($Matches[1])
    }

    # .csproj 依赖收束检查
    if ($ext -eq ".csproj" -and (Test-Path -LiteralPath $fullPath)) {
        try {
            [xml]$projXml = Get-Content -LiteralPath $fullPath -Raw -Encoding UTF8
            foreach ($ref in $projXml.SelectNodes("//Reference")) {
                $inc = $ref.GetAttribute("Include")
                $privNode = $ref.SelectSingleNode("Private")
                $privVal = if ($null -ne $privNode) { $privNode.InnerText.Trim().ToLowerInvariant() } else { "" }
                if ($privVal -ne "false") {
                    $errors.Add("[$normRel] <Reference Include=`"$inc`"> 缺少 <Private>false</Private>，会导致游戏/SDK DLL 被打包。")
                }
            }
            $pkgRefs = $projXml.SelectNodes("//PackageReference")
            if ($null -ne $pkgRefs -and $pkgRefs.Count -gt 0) {
                $warnings.Add("[$normRel] 检测到 NuGet PackageReference（共 $($pkgRefs.Count) 项），请确认是否确有必要以免增大模组体积或引入 HybridCLR 兼容问题。")
            }
        } catch {
            $warnings.Add("[$normRel] XML 解析失败：$($_.Exception.Message)")
        }
    }
}

# 2. 暂存区新增行内容扫描（隐私/路径/Token 阻断 + 高危行为告警）
$secretRules = @(
    @{ Name = "本机用户绝对路径"; Pattern = "(?i)[A-Za-z]:\\Users\\(?!<|your|user\b|username\b|example\b|\$|%)[A-Za-z0-9._-]+" },
    @{ Name = "Forge API Token (fhy_)"; Pattern = "fhy_[A-Za-z0-9_-]{12,}" },
    @{ Name = "GitHub Token"; Pattern = "(ghp_[A-Za-z0-9]{20,}|github_pat_[A-Za-z0-9_]{20,})" },
    @{ Name = "私钥内容"; Pattern = "-----BEGIN [A-Z ]*PRIVATE KEY-----" },
    @{ Name = "观战码硬编码"; Pattern = "(?i)watchCode\s*[:=]\s*[`"'][A-Za-z0-9_-]{4,}[`"']" }
)

$riskRules = @(
    @{ Name = "敏感资产/房间管理 RPC 关键字"; Pattern = "(?i)\b(Request|Send)[A-Za-z0-9_]*(Buy|Shop|Purchase|Gacha|DrawCard|Consume|Pay|KickPlayer|DismissRoom)[A-Za-z0-9_]*C2S\b" },
    @{ Name = "阻塞或裸线程调用"; Pattern = "\b(Thread\.Sleep|new\s+Thread\s*\()" },
    @{ Name = "无条件死循环"; Pattern = "\bwhile\s*\(\s*true\s*\)" },
    @{ Name = "覆写 OnUpdate 轮询"; Pattern = "\boverride\s+(?:protected|public)\s+void\s+OnUpdate\s*\(|\b(?:protected|public)\s+override\s+void\s+OnUpdate\s*\(" },
    @{ Name = "直造基础 GLoader（加载游戏贴图请用 UI.TextureLoader / UIObjectFactory）"; Pattern = "\bnew\s+GLoader\s*\(" },
    @{ Name = "覆写 OnSceneLoaded（追踪战斗态优先订阅 SceneManager.currentType.AddListener）"; Pattern = "\b(?:protected|public)\s+override\s+void\s+OnSceneLoaded\s*\(" },
    @{ Name = "覆写 OnConfigChanged（确认关闭 enabled 时会即时清理活动状态）"; Pattern = "\b(?:protected|public)\s+override\s+void\s+OnConfigChanged\s*\(" }
)

foreach ($rel in $stagedFiles) {
    $normRel = $rel -replace "\\", "/"
    $ext = [System.IO.Path]::GetExtension($normRel).ToLowerInvariant()
    if ($textExts -notcontains $ext) { continue }

    $linesToScan = @()
    if ($AllTracked) {
        $fullPath = Join-Path $repoRoot ($normRel -replace "/", "\")
        if (Test-Path -LiteralPath $fullPath) {
            $linesToScan = @(Get-Content -LiteralPath $fullPath -Encoding UTF8)
        }
    } else {
        $diffOut = & $git -c core.quotepath=false diff --cached -U0 -- $normRel
        $linesToScan = @($diffOut | Where-Object { $_.StartsWith("+") -and -not $_.StartsWith("+++") } | ForEach-Object { $_.Substring(1) })
    }

    foreach ($line in $linesToScan) {
        foreach ($rule in $secretRules) {
            if ($line -match $rule.Pattern) {
                $errors.Add("[$normRel] 疑似包含$($rule.Name)：$($line.Trim())")
            }
        }
        if ($ext -eq ".cs" -and -not ($line.Trim().StartsWith("//"))) {
            foreach ($rule in $riskRules) {
                if ($line -match $rule.Pattern) {
                    $warnings.Add("[$normRel] 风险行为自检提示（$($rule.Name)）：$($line.Trim())")
                }
            }
        }
    }

    # 文件级零误报提醒：访问 SimpleSingletonProvider<T>.inst 却同文件无 hasInstance 判空
    if ($ext -eq ".cs") {
        $csFullPath = Join-Path $repoRoot ($normRel -replace "/", "\")
        if (Test-Path -LiteralPath $csFullPath) {
            $csBody = Strip-CSharpComments -Code (Get-Content -LiteralPath $csFullPath -Raw -Encoding UTF8)
            if ($csBody -match "\b(SceneManager|GameLogicManager)\.inst\b" -and $csBody -notmatch "\bhasInstance\b") {
                $warnings.Add("[$normRel] 访问了 SceneManager/GameLogicManager.inst 但同文件未检出 hasInstance 判空，建议访问前先查 hasInstance 防提前构造宿主单例。")
            }
        }
    }
}

# 3. 针对本次涉及的模组：检查 AssemblyInfo.cs <-> sidecar 一致性 + 统一能力-权限矩阵一致性
$capabilityMatrix = @(
    @{
        Name          = "Network"
        Bit           = 512
        Severity      = "Error"
        Bidirectional = $true
        Pattern       = "\b(UnityWebRequest|HttpClient|WebClient|HttpWebRequest|TcpClient|UdpClient|ClientWebSocket|System\.Net\.Sockets)\b"
        MissingMsg    = "源码存在外部网络调用，但未在 AssemblyInfo.cs 声明 ModPermission.Network（同时需在 README 中披露目标域名与开关）。"
        UnusedMsg     = "AssemblyInfo.cs 声明了 ModPermission.Network，但源码中未发现任何外部网络调用（游戏原生 RPC 请改用 ModPermission.GameActions）。"
    },
    @{
        Name          = "GameActions"
        Bit           = 2
        Severity      = "Error"
        Bidirectional = $false
        Pattern       = "\b(Request[A-Za-z0-9_]+C2S|Send[A-Za-z0-9_]+C2S)\b"
        MissingMsg    = "源码调用了游戏上行 RPC（{0}），但未在 AssemblyInfo.cs 声明 ModPermission.GameActions。"
    },
    @{
        Name          = "SpeedHack"
        Bit           = 4
        Severity      = "Error"
        Bidirectional = $false
        Pattern       = "\bSpeedHack\.SetSpeed\s*\(|\bTime\.timeScale\s*="
        MissingMsg    = "源码存在变速写入（{0}），但未在 AssemblyInfo.cs 声明 ModPermission.SpeedHack。"
    },
    @{
        Name          = "Input"
        Bit           = 64
        Severity      = "Warn"
        Bidirectional = $false
        Pattern       = "\bInputService\.|\bUnityEngine\.Input\b|`"UnityEngine\.Input`""
        MissingMsg    = "源码引用了输入接口（{0}），建议核对是否应在 AssemblyInfo.cs 补充普通权限 ModPermission.Input。"
    },
    @{
        Name          = "FileWrite"
        Bit           = 8
        Severity      = "Warn"
        Bidirectional = $false
        Pattern       = "\b(File|SdkFile)\.(WriteAllText|WriteAllBytes|WriteAllLines|AppendAllText|Delete)\s*\("
        MissingMsg    = "源码存在本地文件写删调用（{0}），建议核对是否应在 AssemblyInfo.cs 声明 ModPermission.FileWrite。"
    },
    @{
        Name          = "Camera"
        Bit           = 32
        Severity      = "Warn"
        Bidirectional = $false
        Pattern       = "\b(CameraService|FreeCamera)\."
        MissingMsg    = "源码引用了相机控制服务（{0}），建议核对是否应在 AssemblyInfo.cs 声明 ModPermission.Camera。"
    }
)

foreach ($modId in $touchedMods) {
    $modDir = Join-Path $repoRoot ("mods\{0}" -f $modId)
    $asmInfoPath = Join-Path $modDir "AssemblyInfo.cs"
    $sidecarPath = Join-Path $modDir ("{0}.json" -f $modId)

    if (-not (Test-Path -LiteralPath $asmInfoPath)) { continue }

    $asmText = Strip-CSharpComments -Code (Get-Content -LiteralPath $asmInfoPath -Raw -Encoding UTF8)
    $manifestMatch = [regex]::Match($asmText, "\[\s*assembly\s*:\s*ModManifest\s*\(([\s\S]*?)\)\s*\]")
    if (-not $manifestMatch.Success) {
        $warnings.Add("[mods/$modId] 未在 AssemblyInfo.cs 中解析到 [assembly: ModManifest(...)]。")
        continue
    }

    $body = $manifestMatch.Groups[1].Value
    $posStrings = [regex]::Matches($body, '"([^"\\]*(?:\\.[^"\\]*)*)"')
    $asmName = if ($posStrings.Count -ge 1) { $posStrings[0].Groups[1].Value } else { "" }
    $asmVersion = if ($posStrings.Count -ge 2) { $posStrings[1].Groups[1].Value } else { "" }
    $asmAuthor = if ($posStrings.Count -ge 3) { $posStrings[2].Groups[1].Value } else { "" }

    $sdkMatch = [regex]::Match($body, 'SdkVersion\s*=\s*"([^"]+)"')
    $asmSdk = if ($sdkMatch.Success) { $sdkMatch.Groups[1].Value } else { "" }

    $permFlags = New-Object System.Collections.Generic.List[string]
    $asmPermMask = 0
    $permMatch = [regex]::Match($body, 'Permissions\s*=\s*([^,\)]+)')
    if ($permMatch.Success) {
        foreach ($m in [regex]::Matches($permMatch.Groups[1].Value, 'ModPermission\.(\w+)')) {
            $flag = $m.Groups[1].Value
            $permFlags.Add($flag)
            if ($permMap.ContainsKey($flag)) {
                $asmPermMask = $asmPermMask -bor $permMap[$flag]
            }
        }
    }

    # 3a. 四处版本号一致性（AssemblyInfo.cs <-> sidecar <-> .csproj <-> ModEntry.Version）
    if (Test-Path -LiteralPath $sidecarPath) {
        try {
            $sidecar = Get-Content -LiteralPath $sidecarPath -Raw -Encoding UTF8 | ConvertFrom-Json
            $mismatch = New-Object System.Collections.Generic.List[string]
            if ($sidecar.version -ne $asmVersion) { $mismatch.Add("version($($sidecar.version) != $asmVersion)") }
            if ($sidecar.name -ne $asmName) { $mismatch.Add("name") }
            if ($sidecar.author -ne $asmAuthor) { $mismatch.Add("author") }
            if (-not [string]::IsNullOrEmpty($asmSdk) -and $sidecar.sdkVersion -ne $asmSdk) { $mismatch.Add("sdkVersion($($sidecar.sdkVersion) != $asmSdk)") }
            if ([int]$sidecar.permissions -ne $asmPermMask) { $mismatch.Add("permissions($($sidecar.permissions) != $asmPermMask)") }
            if ($mismatch.Count -gt 0) {
                $errors.Add("[mods/$modId] AssemblyInfo.cs 与 $modId.json 不同步：$($mismatch -join ', ')。请先运行 apcsm sync mods\$modId。")
            }
        } catch {
            $errors.Add("[mods/$modId] $modId.json 解析失败：$($_.Exception.Message)")
        }
    } else {
        $errors.Add("[mods/$modId] 缺少 sidecar 清单文件 $modId.json，请运行 apcsm sync mods\$modId。")
    }

    $modCsprojPath = Join-Path $modDir ("{0}.csproj" -f $modId)
    if ((Test-Path -LiteralPath $modCsprojPath) -and -not [string]::IsNullOrEmpty($asmVersion)) {
        try {
            [xml]$modProjXml = Get-Content -LiteralPath $modCsprojPath -Raw -Encoding UTF8
            $verNode = $modProjXml.SelectSingleNode("//PropertyGroup/Version")
            if ($null -ne $verNode) {
                $csprojVer = $verNode.InnerText.Trim()
                if (-not [string]::IsNullOrEmpty($csprojVer) -and $csprojVer -ne $asmVersion) {
                    $errors.Add("[mods/$modId] $modId.csproj <Version>($csprojVer) 与 AssemblyInfo.cs($asmVersion) 不一致。")
                }
            }
        } catch {}
    }

    $modEntryPath = Join-Path $modDir "ModEntry.cs"
    if ((Test-Path -LiteralPath $modEntryPath) -and -not [string]::IsNullOrEmpty($asmVersion)) {
        $entryNoComments = Strip-CSharpComments -Code (Get-Content -LiteralPath $modEntryPath -Raw -Encoding UTF8)
        $entryVerMatch = [regex]::Match($entryNoComments, 'override\s+string\s+Version\s*=>\s*"([^"]+)"')
        if ($entryVerMatch.Success -and $entryVerMatch.Groups[1].Value -ne $asmVersion) {
            $errors.Add("[mods/$modId] ModEntry.cs Version($($entryVerMatch.Groups[1].Value)) 与 AssemblyInfo.cs($asmVersion) 不一致。")
        }
    }

    # 3b. 统一能力-权限矩阵核对（高确定性 Error 阻断，中确定性 Warn 提醒）
    $csFiles = @(Get-ChildItem -LiteralPath $modDir -Filter "*.cs" -File | Where-Object { $_.Name -ne "AssemblyInfo.cs" })
    $allCode = ($csFiles | ForEach-Object { Strip-CSharpComments -Code (Get-Content -LiteralPath $_.FullName -Raw -Encoding UTF8) }) -join "`n"

    foreach ($cap in $capabilityMatrix) {
        $declared = ($asmPermMask -band [int]$cap.Bit) -ne 0
        $hits = @([regex]::Matches($allCode, $cap.Pattern) | ForEach-Object { $_.Value } | Sort-Object -Unique)
        $detected = $hits.Count -gt 0

        if ($detected -and -not $declared) {
            $detail = ($hits | Select-Object -First 4) -join ", "
            $msg = "[mods/$modId] " + ($cap.MissingMsg -f $detail)
            if ($cap.Severity -eq "Error") { $errors.Add($msg) } else { $warnings.Add($msg) }
        }
        if ($cap.Bidirectional -and $declared -and -not $detected) {
            $msg = "[mods/$modId] " + $cap.UnusedMsg
            if ($cap.Severity -eq "Error") { $errors.Add($msg) } else { $warnings.Add($msg) }
        }
    }

    $sensitive = @($permFlags | Where-Object { @("Network", "FileSystem", "SpeedHack", "InterceptOutgoingRpc") -contains $_ })
    if ($sensitive.Count -gt 0) {
        $warnings.Add("[mods/$modId] 声明了高敏权限（$($sensitive -join ', ')），请确保符合 Forge 规范并在说明中透明披露。")
    }

    # 3c. 配置默认值同步检查（存在 [ModConfigDefaults] 却未调用 SaveIfDirty 时提醒，补齐即消，零常驻噪声）
    $hasConfigDefaults = $allCode -match "\[\s*ModConfigDefaults\s*\]"
    $hasSaveIfDirty = $allCode -match "\bSaveIfDirty\s*\("
    if ($hasConfigDefaults -and -not $hasSaveIfDirty) {
        $warnings.Add("[mods/$modId] 声明了 [ModConfigDefaults]，但源码未调用 Config.SaveIfDirty()，老版本升级时新增配置项不会自动写回 config.json。")
    }
}

# 4. Test 膨胀提醒（仅提示，不阻断）
if ($stagedTestFiles.Count -gt 0) {
    $warnings.Add("本次暂存包含 $($stagedTestFiles.Count) 个测试文件（$($stagedTestFiles -join ', ')）。请按 AGENTS.md「关键链路原则」确认均为高价值纯逻辑防回归测试，避免为胶水代码堆砌脆弱单测。")
}

# 5. 暂存图片分辨率检查（仅告警，不修改原图）
$imageChecker = Join-Path $PSScriptRoot "check-image.ps1"
if ($stagedImages.Count -gt 0 -and (Test-Path -LiteralPath $imageChecker)) {
    & $imageChecker -Paths $stagedImages.ToArray()
}

foreach ($w in $warnings) {
    Write-Host ("[WARN][pre-commit] $w") -ForegroundColor Yellow
}
foreach ($err in $errors) {
    Write-Host ("[FAIL][pre-commit] $err") -ForegroundColor Red
}

if ($errors.Count -gt 0) {
    Write-Host ("[FAIL] pre-commit 审查未通过（{0} 项阻断）。请修复后重试，禁止使用 --no-verify 绕过。" -f $errors.Count) -ForegroundColor Red
    exit 1
}

Write-Host ("[OK] pre-commit 快速审查通过（检查 {0} 个文件，{1} 条提醒）。" -f $stagedFiles.Count, $warnings.Count) -ForegroundColor Green
exit 0
