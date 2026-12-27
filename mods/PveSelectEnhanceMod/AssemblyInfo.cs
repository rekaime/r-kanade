using CesiumLoader.SDK.Manifests;

[assembly: ModManifest(
    "PVE 对局选择增强",
    "1.1.0",
    "rekaime",
    "突击门、EX 技能、效果牌等触发怪物选框时支持按怪物种类原地折叠与棋盘直点选怪，并可在 PVE 中按挑战顺序从左到右排列同格堆叠怪物。",
    Permissions = ModPermission.ReadGameState | ModPermission.ModifyGameState | ModPermission.Input | ModPermission.UI,
    SdkVersion = "4.4.6",
    Platforms = ModPlatform.Windows | ModPlatform.Android)]
