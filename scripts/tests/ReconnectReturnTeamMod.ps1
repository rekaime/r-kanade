# ReconnectReturnTeamMod 关键纯逻辑回归用例（由 scripts/test-logic.ps1 自动加载）

$snapType = $asm.GetType("ReconnectReturnTeamMod.SessionSnapshot")
$snapFile = Join-Path $tempDir "reconnect_session.json"

# 1) 超出 IEEE-754 double 53 位精度的大 64 位雪花 ID 往返无损
$snap = [Activator]::CreateInstance($snapType)
$snap.PlayerId = [long]9007199254740993
$snap.RoomId = [long]9007199254740997
$snap.TeamId = [long]9007199254740999
$snap.IsMatchRoom = $true
$snap.TeamPlayerCount = 2
$snap.RoomPwd = "abc"
$snap.RoomServerId = 7
$saved = $snap.Save($snapFile, $null)
$loaded = $snapType.GetMethod("Load").Invoke($null, [object[]]@([string]$snapFile, $null))
$idOk = $saved -and ($null -ne $loaded) -and ($loaded.PlayerId -eq 9007199254740993) -and ($loaded.RoomId -eq 9007199254740997) -and ($loaded.TeamId -eq 9007199254740999) -and ($loaded.TeamPlayerCount -eq 2)
Assert-True $idOk "SessionSnapshot 64 位大雪花 ID 字符串序列化往返零截断"

# 2) 损坏 JSON 安全降级返回 null
$badFile = Join-Path $tempDir "reconnect_bad.json"
[System.IO.File]::WriteAllText($badFile, "{{{not_json")
$badLoaded = $snapType.GetMethod("Load").Invoke($null, [object[]]@([string]$badFile, $null))
Assert-True ($null -eq $badLoaded) "SessionSnapshot 损坏 JSON 安全返回 null（零异常）"

# 3) Clear 清理与幂等
$clearMethod = $snapType.GetMethod("Clear")
$clearMethod.Invoke($null, [object[]]@([string]$snapFile, $null))
$clearMethod.Invoke($null, [object[]]@([string]$snapFile, $null))
Assert-True (-not (Test-Path -LiteralPath $snapFile)) "SessionSnapshot.Clear 清理与重复调用安全"
