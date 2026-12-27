using CesiumLoader.SDK.Manifests;

[assembly: ModManifest(
    "PVE 对局选择增强",
    "1.1.0",
    "rekaime",
    "突击门、EX 技能、效果牌等触发怪物选框时支持按怪物种类原地折叠，并可在棋盘上直接悬停高亮与点选目标。",
    Permissions = ModPermission.ReadGameState | ModPermission.Input | ModPermission.UI,
    SdkVersion = "4.4.0",
    Platforms = ModPlatform.Windows | ModPlatform.Android)]
