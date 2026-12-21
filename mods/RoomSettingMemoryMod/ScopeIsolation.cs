using System;

namespace RoomSettingMemoryMod
{
    /// <summary>
    /// 房间/匹配配置记忆允许生效的白名单场景作用域。
    /// 离开对应作用域面板后立即回滚本模组注入的 <c>RoomDefaultSetting</c> 字段，杜绝跨场景串值。
    /// </summary>
    public enum MemoryScope
    {
        None = 0,
        CustomRoom = 1,
        Match = 2
    }

    /// <summary>
    /// 本模组可能向 <c>RoomDefaultSetting</c> 写入的字段位图，用于按字段所有权精确回滚。
    /// </summary>
    [Flags]
    public enum InjectedSettingField
    {
        None = 0,
        RoomDifficulty = 1 << 0,
        RoomMapId = 1 << 1,
        RoomThinkTime = 1 << 2,
        RoomGameSpeed = 1 << 3,
        RoomUpgrade = 1 << 4,
        RoomLabel = 1 << 5,
        RoomPassword = 1 << 6,
        MatchDifficulty = 1 << 7,
        MatchMap = 1 << 8,
        MatchGameMode = 1 << 9,

        AllRoom = RoomDifficulty
            | RoomMapId
            | RoomThinkTime
            | RoomGameSpeed
            | RoomUpgrade
            | RoomLabel
            | RoomPassword,

        AllMatch = MatchDifficulty
            | MatchMap
            | MatchGameMode,

        All = AllRoom | AllMatch
    }

    /// <summary>
    /// 某个房间模式在配置表与交互规则下的选框能力快照。
    /// <see cref="IsEditable"/> 为 <c>false</c> 时（如单人训练/战役/过期模式/缺配置），拒绝任何写入。
    /// </summary>
    public struct RoomSettingCapabilities
    {
        public bool IsEditable;
        public bool HasMap;
        public bool HasChoosingTime;
        public bool HasGameSpeed;
        public bool HasDifficulty;
        public bool HasUpgrade;
        public bool HasLabel;
        public bool HasPassword;

        public static RoomSettingCapabilities NonEditable => default(RoomSettingCapabilities);
    }

    /// <summary>
    /// 零 Unity 依赖的场景与模式纯策略判定（与游戏 <c>BattleConfig</c> / <c>UIPanelType</c> 权威枚举一致）。
    /// </summary>
    public static class ModePolicy
    {
        // UIPanelType 权威枚举值（AstralParty.Runtime）
        public const int PanelRoomList = 15;
        public const int PanelMatchEntrance = 30;
        public const int PanelMatch = 31;

        // MapModeType 权威枚举值（AstralParty.Runtime）
        private const int ModeStandard = 1;
        private const int ModeNovice = 2;
        private const int ModeUltra = 3;
        private const int ModePve = 4;
        private const int ModeCampaignPvp = 5;
        private const int ModeCampaignPve = 6;
        private const int ModeAsymmetricalBattle = 7;
        private const int ModePracticePvp = 8;
        private const int ModePracticePve = 9;
        private const int ModePveNovice = 10;
        private const int ModeLuckyStarBattle = 11;
        private const int ModeMutatorPve = 12;
        private const int ModeHeroTrial = 13;

        public static bool IsSinglePlayerMode(int mode)
        {
            return mode == ModeNovice
                || mode == ModeCampaignPvp
                || mode == ModeCampaignPve
                || mode == ModePracticePvp
                || mode == ModePracticePve
                || mode == ModePveNovice
                || mode == ModeHeroTrial;
        }

        public static bool IsMultiplayerPveMode(int mode)
        {
            return mode == ModePve || mode == ModeMutatorPve;
        }

        /// <summary>
        /// 与游戏原生 <c>MatchData.GetMatchMode</c> 白名单一致的可匹配模式集合。
        /// </summary>
        public static bool IsSupportedMatchMode(int mode)
        {
            return mode == ModeStandard
                || mode == ModeUltra
                || mode == ModePve
                || mode == ModeAsymmetricalBattle
                || mode == ModeLuckyStarBattle
                || mode == ModeMutatorPve;
        }

        public static MemoryScope ResolveScopeForPanelType(int panelType)
        {
            if (panelType == PanelRoomList) return MemoryScope.CustomRoom;
            if (panelType == PanelMatchEntrance || panelType == PanelMatch) return MemoryScope.Match;
            return MemoryScope.None;
        }

        public static InjectedSettingField ComputeDisabledFieldsMask(MemoryConfig cfg)
        {
            if (cfg == null || !cfg.Enabled) return InjectedSettingField.All;

            InjectedSettingField mask = InjectedSettingField.None;
            if (!cfg.RememberRoomDifficulty) mask |= InjectedSettingField.RoomDifficulty;
            if (!cfg.RememberRoomMap) mask |= InjectedSettingField.RoomMapId;
            if (!cfg.RememberRoomThinkTime) mask |= InjectedSettingField.RoomThinkTime;
            if (!cfg.RememberRoomGameSpeed) mask |= InjectedSettingField.RoomGameSpeed;
            if (!cfg.RememberRoomUpgrade) mask |= InjectedSettingField.RoomUpgrade;
            if (!cfg.RememberRoomLabel) mask |= InjectedSettingField.RoomLabel;
            if (!cfg.RememberRoomPassword) mask |= InjectedSettingField.RoomPassword;
            if (!cfg.RememberMatchDifficulty) mask |= InjectedSettingField.MatchDifficulty;
            if (!cfg.RememberMatchMap) mask |= InjectedSettingField.MatchMap;
            if (!cfg.RememberMatchGameMode) mask |= InjectedSettingField.MatchGameMode;
            return mask;
        }

        public static InjectedSettingField ComputeUnsupportedRoomFieldsMask(RoomSettingCapabilities caps)
        {
            if (!caps.IsEditable) return InjectedSettingField.AllRoom;

            InjectedSettingField mask = InjectedSettingField.None;
            if (!caps.HasDifficulty) mask |= InjectedSettingField.RoomDifficulty;
            if (!caps.HasMap) mask |= InjectedSettingField.RoomMapId;
            if (!caps.HasChoosingTime) mask |= InjectedSettingField.RoomThinkTime;
            if (!caps.HasGameSpeed) mask |= InjectedSettingField.RoomGameSpeed;
            if (!caps.HasUpgrade) mask |= InjectedSettingField.RoomUpgrade;
            if (!caps.HasLabel) mask |= InjectedSettingField.RoomLabel;
            if (!caps.HasPassword) mask |= InjectedSettingField.RoomPassword;
            return mask;
        }
    }

    /// <summary>
    /// 追踪当前 <c>RoomDefaultSetting</c> 实例上由本模组实际写入的字段与写入值。
    /// 回滚时仅在当前值仍等于本模组写入值时触发还原，避免误伤玩家在同会话内的手动修改。
    /// </summary>
    public sealed class InjectionTracker
    {
        public InjectedSettingField ActiveMask { get; private set; }

        private int _roomDifficulty;
        private int _roomMapId;
        private int _roomThinkTime;
        private int _roomGameSpeed;
        private int _roomUpgrade;
        private int _roomLabel;
        private string _roomPassword = string.Empty;

        private int _matchDifficulty;
        private int _matchMapId;
        private bool _matchMapIsExtreme;
        private int _matchGameMode;

        public void MarkRoomDifficulty(int value)
        {
            _roomDifficulty = value;
            ActiveMask |= InjectedSettingField.RoomDifficulty;
        }

        public void MarkRoomMapId(int value)
        {
            _roomMapId = value;
            ActiveMask |= InjectedSettingField.RoomMapId;
        }

        public void MarkRoomThinkTime(int value)
        {
            _roomThinkTime = value;
            ActiveMask |= InjectedSettingField.RoomThinkTime;
        }

        public void MarkRoomGameSpeed(int value)
        {
            _roomGameSpeed = value;
            ActiveMask |= InjectedSettingField.RoomGameSpeed;
        }

        public void MarkRoomUpgrade(int value)
        {
            _roomUpgrade = value;
            ActiveMask |= InjectedSettingField.RoomUpgrade;
        }

        public void MarkRoomLabel(int value)
        {
            _roomLabel = value;
            ActiveMask |= InjectedSettingField.RoomLabel;
        }

        public void MarkRoomPassword(string value)
        {
            _roomPassword = value ?? string.Empty;
            ActiveMask |= InjectedSettingField.RoomPassword;
        }

        public void MarkMatchDifficulty(int value)
        {
            _matchDifficulty = value;
            ActiveMask |= InjectedSettingField.MatchDifficulty;
        }

        public void MarkMatchMap(int mapId, bool isExtreme)
        {
            _matchMapId = mapId;
            _matchMapIsExtreme = isExtreme;
            ActiveMask |= InjectedSettingField.MatchMap;
        }

        public void MarkMatchGameMode(int mode)
        {
            _matchGameMode = mode;
            ActiveMask |= InjectedSettingField.MatchGameMode;
        }

        public void Reset()
        {
            ActiveMask = InjectedSettingField.None;
            _roomDifficulty = 0;
            _roomMapId = 0;
            _roomThinkTime = 0;
            _roomGameSpeed = 0;
            _roomUpgrade = 0;
            _roomLabel = 0;
            _roomPassword = string.Empty;
            _matchDifficulty = 0;
            _matchMapId = 0;
            _matchMapIsExtreme = false;
            _matchGameMode = 0;
        }

        public bool ConsumeShouldRevertInt(InjectedSettingField field, InjectedSettingField targetMask, int currentValue)
        {
            if ((targetMask & field) == 0 || (ActiveMask & field) == 0)
            {
                return false;
            }

            int injected;
            switch (field)
            {
                case InjectedSettingField.RoomDifficulty: injected = _roomDifficulty; break;
                case InjectedSettingField.RoomMapId: injected = _roomMapId; break;
                case InjectedSettingField.RoomThinkTime: injected = _roomThinkTime; break;
                case InjectedSettingField.RoomGameSpeed: injected = _roomGameSpeed; break;
                case InjectedSettingField.RoomUpgrade: injected = _roomUpgrade; break;
                case InjectedSettingField.RoomLabel: injected = _roomLabel; break;
                case InjectedSettingField.MatchDifficulty: injected = _matchDifficulty; break;
                case InjectedSettingField.MatchGameMode: injected = _matchGameMode; break;
                default: return false;
            }

            ActiveMask &= ~field;
            return currentValue == injected;
        }

        public bool ConsumeShouldRevertPassword(InjectedSettingField targetMask, string currentPassword)
        {
            if ((targetMask & InjectedSettingField.RoomPassword) == 0
                || (ActiveMask & InjectedSettingField.RoomPassword) == 0)
            {
                return false;
            }

            string injected = _roomPassword ?? string.Empty;
            string current = currentPassword ?? string.Empty;
            ActiveMask &= ~InjectedSettingField.RoomPassword;
            _roomPassword = string.Empty;
            return string.Equals(current, injected, StringComparison.Ordinal);
        }

        public bool ConsumeShouldRevertMatchMap(InjectedSettingField targetMask, int currentMapId, bool currentIsExtreme)
        {
            if ((targetMask & InjectedSettingField.MatchMap) == 0
                || (ActiveMask & InjectedSettingField.MatchMap) == 0)
            {
                return false;
            }

            ActiveMask &= ~InjectedSettingField.MatchMap;
            return currentMapId == _matchMapId && currentIsExtreme == _matchMapIsExtreme;
        }
    }
}
