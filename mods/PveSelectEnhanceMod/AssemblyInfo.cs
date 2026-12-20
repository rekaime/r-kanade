using CesiumLoader.SDK.Manifests;

[assembly: ModManifest(
    "PVE 对局选择增强",
    "1.0.0",
    "rekaime",
    "突击门、EX 技能、效果牌等触发怪物选框时按怪物种类原地折叠；同类多只怪以扇形叠影与自定义颜色展示，单只怪不折叠。",
    Permissions = ModPermission.ReadGameState | ModPermission.UI,
    SdkVersion = "4.4.0",
    Platforms = ModPlatform.Windows | ModPlatform.Android)]
