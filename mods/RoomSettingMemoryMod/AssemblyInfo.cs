using CesiumLoader.SDK.Manifests;

[assembly: ModManifest(
    "记到起房间配置",
    "1.1.0",
    "rekaime",
    "记住你每个模式上次开局的难度、地图和房间规则，重启游戏也不用每次重选；不同模式分开记录互不打架，想自动填回哪些项全由你勾选。",
    Permissions = ModPermission.ReadGameState | ModPermission.GameActions | ModPermission.FileWrite,
    SdkVersion = "4.4.0",
    Platforms = ModPlatform.Windows | ModPlatform.Android)]
