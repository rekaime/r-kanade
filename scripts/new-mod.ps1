<#
.SYNOPSIS
    一键创建符合仓库规范的新模组骨架，并自动注册到 AstralPartyMods.sln 及同步 sidecar/config.json。
.EXAMPLE
    .\scripts\new-mod.ps1 -ModId SampleEnhanceMod -Name "示例增强模组" -Description "一句话说明用途"
    .\scripts\new-mod.ps1 -ModId SampleUiMod -Name "示例界面模组" -Permissions "ModPermission.ReadGameState | ModPermission.UI"
#>
param(
    [Parameter(Mandatory = $true)]
    [ValidatePattern("^[A-Z][A-Za-z0-9]{2,60}$")]
    [string]$ModId,

    [Parameter(Mandatory = $true)]
    [string]$Name,

    [string]$Description = "请补充面向玩家的一句话模组简介。",
    [string]$Author = "rekaime",
    [string]$Permissions = "ModPermission.ReadGameState",
    [string]$SdkVersion = "",
    [string]$RepoRoot = "",
    [switch]$SkipSync
)

$ErrorActionPreference = "Stop"
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$OutputEncoding = [System.Text.Encoding]::UTF8

if ([string]::IsNullOrWhiteSpace($RepoRoot)) {
    $RepoRoot = Split-Path -Parent $PSScriptRoot
}

if ([string]::IsNullOrWhiteSpace($SdkVersion)) {
    $SdkVersion = "4.4.0"
    $sdkCandidates = New-Object System.Collections.Generic.List[string]
    $sdkCandidates.Add((Join-Path $RepoRoot "refs\sdk\CesiumLoader.SDK.dll"))
    $gitCmd = (Get-Command git -ErrorAction SilentlyContinue).Source
    if (-not $gitCmd -and (Test-Path -LiteralPath "C:\Program Files\Git\cmd\git.exe")) { $gitCmd = "C:\Program Files\Git\cmd\git.exe" }
    if ($gitCmd) {
        $prevEap = $ErrorActionPreference
        $ErrorActionPreference = "Continue"
        try {
            $commonGitDir = (& $gitCmd -C $RepoRoot rev-parse --git-common-dir 2>$null)
            if ($LASTEXITCODE -eq 0 -and -not [string]::IsNullOrWhiteSpace($commonGitDir)) {
                $trimmed = $commonGitDir.Trim()
                $resolvedGitDir = if ([System.IO.Path]::IsPathRooted($trimmed)) { [System.IO.Path]::GetFullPath($trimmed) } else { [System.IO.Path]::GetFullPath((Join-Path $RepoRoot $trimmed)) }
                $mainRoot = Split-Path -Parent $resolvedGitDir
                if (-not [string]::IsNullOrWhiteSpace($mainRoot)) {
                    $sdkCandidates.Add((Join-Path $mainRoot "refs\sdk\CesiumLoader.SDK.dll"))
                }
            }
        } catch {}
        finally { $ErrorActionPreference = $prevEap }
    }
    $sdkDll = $sdkCandidates | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
    if (-not [string]::IsNullOrWhiteSpace($sdkDll)) {
        try {
            $vi = [System.Diagnostics.FileVersionInfo]::GetVersionInfo((Resolve-Path -LiteralPath $sdkDll).Path)
            $pvMatch = [regex]::Match([string]$vi.ProductVersion, '^(\d+\.\d+\.\d+)')
            if ($pvMatch.Success) {
                $SdkVersion = $pvMatch.Groups[1].Value
            } elseif (-not [string]::IsNullOrWhiteSpace($vi.FileVersion)) {
                $fvMatch = [regex]::Match([string]$vi.FileVersion, '^(\d+\.\d+\.\d+)')
                if ($fvMatch.Success) { $SdkVersion = $fvMatch.Groups[1].Value }
            }
        } catch {}
    }
}

$modDir = Join-Path $RepoRoot ("mods\{0}" -f $ModId)
if (Test-Path -LiteralPath $modDir) {
    throw "目标模组目录已存在：$modDir"
}

$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
function Write-Utf8File {
    param([string]$Path, [string]$Text)
    $parent = Split-Path -Parent $Path
    if (-not (Test-Path -LiteralPath $parent)) {
        New-Item -ItemType Directory -Path $parent -Force | Out-Null
    }
    [System.IO.File]::WriteAllText($Path, $Text, $utf8NoBom)
}

function Escape-CSharpString {
    param([string]$Value)
    return ($Value -replace '\\', '\\' -replace '"', '\"')
}

$escapedName = Escape-CSharpString $Name
$escapedDesc = Escape-CSharpString $Description
$escapedAuthor = Escape-CSharpString $Author
$tag = if ($ModId.EndsWith("Mod") -and $ModId.Length -gt 3) { $ModId.Substring(0, $ModId.Length - 3) } else { $ModId }
$controllerName = "${tag}Controller"

New-Item -ItemType Directory -Path $modDir -Force | Out-Null

# 1. <ModId>.csproj
$csprojContent = @"
<Project Sdk="Microsoft.NET.Sdk">

  <PropertyGroup>
    <TargetFramework>netstandard2.0</TargetFramework>
    <AssemblyName>$ModId</AssemblyName>
    <RootNamespace>$ModId</RootNamespace>
    <Version>1.0.0</Version>
  </PropertyGroup>

  <ItemGroup>
    <Reference Include="CesiumLoader.SDK">
      <HintPath>`$(CesiumSdkDir)CesiumLoader.SDK.dll</HintPath>
      <Private>false</Private>
    </Reference>
    <Reference Include="AstralParty.Runtime">
      <HintPath>`$(GameRefsDir)AstralParty.Runtime.dll</HintPath>
      <Private>false</Private>
    </Reference>
    <Reference Include="Google.Protobuf.Runtime">
      <HintPath>`$(GameRefsDir)Google.Protobuf.Runtime.dll</HintPath>
      <Private>false</Private>
    </Reference>
    <Reference Include="UnityEngine.CoreModule">
      <HintPath>`$(GameRefsDir)UnityEngine.CoreModule.dll</HintPath>
      <Private>false</Private>
    </Reference>
  </ItemGroup>

  <ItemGroup>
    <None Update="$ModId.json">
      <CopyToOutputDirectory>PreserveNewest</CopyToOutputDirectory>
    </None>
    <None Update="config.json">
      <CopyToOutputDirectory>PreserveNewest</CopyToOutputDirectory>
    </None>
  </ItemGroup>

</Project>
"@
Write-Utf8File -Path (Join-Path $modDir "$ModId.csproj") -Text $csprojContent

# 2. AssemblyInfo.cs（唯一元数据真源）
$asmInfoContent = @"
using CesiumLoader.SDK.Manifests;

[assembly: ModManifest(
    "$escapedName",
    "1.0.0",
    "$escapedAuthor",
    "$escapedDesc",
    Permissions = $Permissions,
    SdkVersion = "$SdkVersion",
    Platforms = ModPlatform.Windows | ModPlatform.Android)]
"@
Write-Utf8File -Path (Join-Path $modDir "AssemblyInfo.cs") -Text $asmInfoContent

# 3. ModConfigModel.cs
$configModelContent = @"
using CesiumLoader.SDK.Configuration;

namespace $ModId
{
    public sealed class ModConfigModel
    {
        public bool Enabled { get; private set; } = true;

        [ModConfigDefaults]
        public static void PopulateDefaults(ModConfig cfg)
        {
            if (cfg == null) return;

            cfg.SetDefault("enabled", true, ConfigDoc.Of(
                "启用模组",
                zhHant: "啟用模組",
                en: "Enable mod",
                ja: "MODを有効にする"));
        }

        public void LoadFrom(ModConfig cfg)
        {
            if (cfg == null) return;
            Enabled = cfg.GetBool("enabled", true);
        }
    }
}
"@
Write-Utf8File -Path (Join-Path $modDir "ModConfigModel.cs") -Text $configModelContent

# 4. ModEntry.cs（默认零轮询骨架；按需再订阅 GameEvents / RpcCallbackHub / SceneManager.currentType）
$modEntryContent = @"
using CesiumLoader.SDK;
using CesiumLoader.SDK.Manifests;
using CesiumLoader.SDK.Mods;

namespace $ModId
{
    public static class ModEntry
    {
        public static void Main()
        {
            SdkManifest.ExportSidecar();
            ModBase.Run(new $controllerName(), tag: "$tag");
        }
    }

    public sealed class $controllerName : ModBase
    {
        private readonly ModConfigModel _cfg = new ModConfigModel();

        public override string Name => "$escapedName";
        public override string Version => "1.0.0";
        public override string Author => "$escapedAuthor";
        public override string Description => "$escapedDesc";

        public override void OnInitialize()
        {
            if (Config != null)
            {
                ModConfigModel.PopulateDefaults(Config);
                Config.SaveIfDirty();
                _cfg.LoadFrom(Config);
            }

            Log.Info("$escapedName v" + Version + " 已就绪（enabled=" + _cfg.Enabled + "）。");
        }

        public override void OnConfigChanged()
        {
            if (Config == null) return;

            ModConfigModel.PopulateDefaults(Config);
            Config.SaveIfDirty();
            _cfg.LoadFrom(Config);

            if (!_cfg.Enabled)
            {
                // TODO: 在此处即时清理活动会话或恢复原版 UI 状态
            }

            Log.Info("配置已热重载（enabled=" + _cfg.Enabled + "）。");
        }

        public override void OnUnload()
        {
            // TODO: 释放自建资源并解绑所有事件订阅
        }
    }
}
"@
Write-Utf8File -Path (Join-Path $modDir "ModEntry.cs") -Text $modEntryContent

# 5. README.md（面向玩家）
$readmeContent = @"
# $Name

$Description

## 怎么用

- 请用自然简短的语言说明触发条件与实际效果。

## 配置说明

在工具箱的模组配置里可随时热重载修改：
- **启用模组**：总开关
"@
Write-Utf8File -Path (Join-Path $modDir "README.md") -Text $readmeContent

# 6. 自动挂载到 AstralPartyMods.sln
$slnPath = Join-Path $RepoRoot "AstralPartyMods.sln"
if (Test-Path -LiteralPath $slnPath) {
    $slnText = [System.IO.File]::ReadAllText($slnPath, $utf8NoBom)
    if ($slnText -notmatch [regex]::Escape("`"$ModId`"")) {
        $newGuid = "{" + ([Guid]::NewGuid().ToString().ToUpperInvariant()) + "}"
        $modsFolderGuid = "{9D6B5F27-5E5E-4C16-9D38-2C4B0C20A001}"
        $nl = if ($slnText.Contains("`r`n")) { "`r`n" } else { "`n" }

        $projBlock = "Project(`"{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}`") = `"$ModId`", `"mods\$ModId\$ModId.csproj`", `"$newGuid`"$nl" + "EndProject$nl"
        $slnText = $slnText -replace "(?m)^Global\r?$", ($projBlock + "Global")

        $cfgBlock = @(
            "`t`t$newGuid.Debug|Any CPU.ActiveCfg = Debug|Any CPU",
            "`t`t$newGuid.Debug|Any CPU.Build.0 = Debug|Any CPU",
            "`t`t$newGuid.Release|Any CPU.ActiveCfg = Release|Any CPU",
            "`t`t$newGuid.Release|Any CPU.Build.0 = Release|Any CPU"
        ) -join $nl
        $slnText = $slnText -replace "(\tEndGlobalSection\r?\n\tGlobalSection\(SolutionProperties\))", ($cfgBlock + $nl + '$1')

        if ($slnText -match [regex]::Escape($modsFolderGuid)) {
            $nestLine = "`t`t$newGuid = $modsFolderGuid$nl"
            $slnText = $slnText -replace "(?s)(GlobalSection\(NestedProjects\) = preSolution\r?\n.*?)(\tEndGlobalSection)", ('$1' + $nestLine + '$2')
        }

        [System.IO.File]::WriteAllText($slnPath, $slnText, $utf8NoBom)
        Write-Host "[OK] 已将 $ModId 注册到 AstralPartyMods.sln ($newGuid)" -ForegroundColor Green
    }
}

# 7. 可选执行首次编译 + apcsm sync 生成初始 sidecar 与 config.json
if (-not $SkipSync) {
    $dotnetCmd = Get-Command dotnet -ErrorAction SilentlyContinue
    if ($null -ne $dotnetCmd) {
        & dotnet build (Join-Path $modDir "$ModId.csproj") -c Release -v quiet --nologo
        if ($LASTEXITCODE -ne 0) {
            throw "新模组首次编译失败（退出码 $LASTEXITCODE）。"
        }
    }

    $apcsmCmd = Get-Command apcsm -ErrorAction SilentlyContinue
    if ($null -ne $apcsmCmd) {
        & apcsm sync $modDir
        if ($LASTEXITCODE -ne 0) {
            throw "apcsm sync 执行失败（退出码 $LASTEXITCODE）。"
        }
    } else {
        Write-Warning "未检测到 apcsm CLI，请安装后运行 apcsm sync mods\$ModId。"
    }
}

Write-Host "[OK] 新模组骨架已创建：$modDir" -ForegroundColor Green
Write-Host "下一步：" -ForegroundColor Cyan
Write-Host "  1. 按需补充业务逻辑与 README.md；若新增图标请放 mods\$ModId\data\ 并遵守 <=512px / <=256KB；"
Write-Host "  2. 如需把新模组列出到仓库目录，记得更新根目录 README.md；"
Write-Host "  3. 发版前执行 .\scripts\preflight.ps1 -ModId $ModId -CheckLogs。"
exit 0
