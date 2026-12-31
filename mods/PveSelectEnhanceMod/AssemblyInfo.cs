using CesiumLoader.SDK.Manifests;

[assembly: ModManifest(
    "PVE 对局选择增强",
    "1.2.0",
    "rekaime",
    "突击门、ex 技能、效果牌等可能触发怪物选框的场景，可以直接点选地图怪物，按怪物行动顺序排列并支持顶部种类筛选，同一格怪物按挑战顺序排序（园林偶现怪海找不到怪物于是做了这个 mod）",
    Permissions = ModPermission.ReadGameState | ModPermission.ModifyGameState | ModPermission.Input | ModPermission.UI,
    SdkVersion = "4.4.6",
    Platforms = ModPlatform.Windows | ModPlatform.Android)]
