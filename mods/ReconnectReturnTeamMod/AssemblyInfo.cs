using CesiumLoader.SDK.Manifests;

[assembly: ModManifest(
    "不要把我一个人留在这绝望的地方口牙",
    "1.0.3",
    "rekaime",
    "闪退重连打完这局后，别把我一个人丢在大厅！自动帮你把断掉的队伍或房间状态接回来，无缝回到原组队房间。",
    Permissions = ModPermission.ReadGameState | ModPermission.FileWrite | ModPermission.GameActions,
    SdkVersion = "4.4.0",
    Platforms = ModPlatform.Windows | ModPlatform.Android)]
