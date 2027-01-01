using CesiumLoader.SDK.Manifests;

[assembly: ModManifest(
    "死亡讯息",
    "1.0.0",
    "rekaime",
    "当手牌、主动技能或棋盘队友等触发源下次触发将导致自身阵亡时，为对应触发源泛红预警（综合计算畸变、筹码、自伤牌与增伤/减伤/护盾/锁血）。",
    Permissions = ModPermission.ReadGameState | ModPermission.UI,
    SdkVersion = "4.4.6",
    Platforms = ModPlatform.Windows | ModPlatform.Android)]