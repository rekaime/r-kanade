using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using CesiumLoader.SDK;
using CesiumLoader.SDK.Configuration;
using CesiumLoader.SDK.Logging;

namespace RoomSettingMemoryMod
{
    internal sealed class RoomModeMemory
    {
        public bool HasDifficulty;
        public int Difficulty;

        public bool HasMapId;
        public int MapId;

        public bool HasThinkTimeIndex;
        public int ThinkTimeIndex;

        public bool HasGameSpeedIndex;
        public int GameSpeedIndex;

        public bool HasUpgradeIndex;
        public int UpgradeIndex;

        public bool HasLabelIndex;
        public int LabelIndex;

        public bool HasPassword;
        public string Password = string.Empty;
    }

    internal sealed class MatchModeMemory
    {
        public bool HasDifficulty;
        public int Difficulty;

        public bool HasMap;
        public int MapId;
        public bool IsExtreme;
    }

    /// <summary>
    /// 按游戏模式（<c>MapModeType</c> 数值）独立保存上次开局记录（<c>mods/RoomSettingMemoryMod/state.json</c>）。
    /// 与用户开关 <c>config.json</c> 分离，仅在开局时写入一次，零轮询。
    /// </summary>
    internal sealed class MemoryState
    {
        private const int CurrentSchemaVersion = 2;

        public readonly Dictionary<int, RoomModeMemory> RoomModes = new Dictionary<int, RoomModeMemory>();
        public readonly Dictionary<int, MatchModeMemory> MatchModes = new Dictionary<int, MatchModeMemory>();

        public bool HasLastPveMatchMode;
        public int LastPveMatchMode;

        public bool HasLastPvpMatchMode;
        public int LastPvpMatchMode;

        public bool HasLastRoomDifficulty;
        public int LastRoomDifficulty;

        public bool HasLastMatchDifficulty;
        public int LastMatchDifficulty;

        public bool PrunedStaleEntries { get; private set; }

        public bool PruneSinglePlayerModes()
        {
            bool changed = false;

            List<int> staleRoomKeys = null;
            foreach (int mode in RoomModes.Keys)
            {
                if (mode <= 0 || ModePolicy.IsSinglePlayerMode(mode))
                {
                    if (staleRoomKeys == null) staleRoomKeys = new List<int>();
                    staleRoomKeys.Add(mode);
                }
            }
            if (staleRoomKeys != null)
            {
                for (int i = 0; i < staleRoomKeys.Count; i++)
                {
                    RoomModes.Remove(staleRoomKeys[i]);
                }
                if (RoomModes.Count == 0 && HasLastRoomDifficulty)
                {
                    HasLastRoomDifficulty = false;
                    LastRoomDifficulty = 0;
                }
                changed = true;
            }

            List<int> staleMatchKeys = null;
            foreach (int mode in MatchModes.Keys)
            {
                if (mode <= 0 || ModePolicy.IsSinglePlayerMode(mode))
                {
                    if (staleMatchKeys == null) staleMatchKeys = new List<int>();
                    staleMatchKeys.Add(mode);
                }
            }
            if (staleMatchKeys != null)
            {
                for (int i = 0; i < staleMatchKeys.Count; i++)
                {
                    MatchModes.Remove(staleMatchKeys[i]);
                }
                if (MatchModes.Count == 0 && HasLastMatchDifficulty)
                {
                    HasLastMatchDifficulty = false;
                    LastMatchDifficulty = 0;
                }
                changed = true;
            }

            if (HasLastPveMatchMode && (LastPveMatchMode <= 0 || ModePolicy.IsSinglePlayerMode(LastPveMatchMode)))
            {
                HasLastPveMatchMode = false;
                LastPveMatchMode = 0;
                changed = true;
            }

            if (HasLastPvpMatchMode && (LastPvpMatchMode <= 0 || ModePolicy.IsSinglePlayerMode(LastPvpMatchMode)))
            {
                HasLastPvpMatchMode = false;
                LastPvpMatchMode = 0;
                changed = true;
            }

            return changed;
        }

        public RoomModeMemory GetOrCreateRoomMode(int mode)
        {
            if (!RoomModes.TryGetValue(mode, out RoomModeMemory mem))
            {
                mem = new RoomModeMemory();
                RoomModes[mode] = mem;
            }
            return mem;
        }

        public MatchModeMemory GetOrCreateMatchMode(int mode)
        {
            if (!MatchModes.TryGetValue(mode, out MatchModeMemory mem))
            {
                mem = new MatchModeMemory();
                MatchModes[mode] = mem;
            }
            return mem;
        }

        public bool ClearAllPasswords()
        {
            bool changed = false;
            foreach (RoomModeMemory mem in RoomModes.Values)
            {
                if (mem.HasPassword || !string.IsNullOrEmpty(mem.Password))
                {
                    mem.HasPassword = false;
                    mem.Password = string.Empty;
                    changed = true;
                }
            }
            return changed;
        }

        public static MemoryState Load(string filePath, ModLogger log)
        {
            var state = new MemoryState();
            if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath))
            {
                return state;
            }

            try
            {
                string raw = File.ReadAllText(filePath);
                if (string.IsNullOrEmpty(raw)) return state;

                var root = CesiumJson.Deserialize(raw) as IDictionary<string, object>;
                if (root == null) return state;

                state.HasLastPveMatchMode = TryReadInt(root, "lastPveMatchMode", out state.LastPveMatchMode);
                state.HasLastPvpMatchMode = TryReadInt(root, "lastPvpMatchMode", out state.LastPvpMatchMode);
                state.HasLastRoomDifficulty = TryReadInt(root, "lastRoomDifficulty", out state.LastRoomDifficulty);
                state.HasLastMatchDifficulty = TryReadInt(root, "lastMatchDifficulty", out state.LastMatchDifficulty);

                if (root.TryGetValue("roomModes", out object roomObj) && roomObj is IDictionary<string, object> roomMap)
                {
                    foreach (KeyValuePair<string, object> kv in roomMap)
                    {
                        if (!int.TryParse(kv.Key, NumberStyles.Integer, CultureInfo.InvariantCulture, out int mode)) continue;
                        if (!(kv.Value is IDictionary<string, object> entry)) continue;

                        var mem = new RoomModeMemory();
                        mem.HasDifficulty = TryReadInt(entry, "difficulty", out mem.Difficulty);
                        mem.HasMapId = TryReadInt(entry, "mapId", out mem.MapId);
                        mem.HasThinkTimeIndex = TryReadInt(entry, "thinkTimeIndex", out mem.ThinkTimeIndex);
                        mem.HasGameSpeedIndex = TryReadInt(entry, "gameSpeedIndex", out mem.GameSpeedIndex);
                        mem.HasUpgradeIndex = TryReadInt(entry, "upgradeIndex", out mem.UpgradeIndex);
                        mem.HasLabelIndex = TryReadInt(entry, "labelIndex", out mem.LabelIndex);
                        if (entry.ContainsKey("password"))
                        {
                            mem.HasPassword = true;
                            mem.Password = CesiumJson.GetString(entry, "password", string.Empty) ?? string.Empty;
                        }
                        state.RoomModes[mode] = mem;
                    }
                }

                if (root.TryGetValue("matchModes", out object matchObj) && matchObj is IDictionary<string, object> matchMap)
                {
                    foreach (KeyValuePair<string, object> kv in matchMap)
                    {
                        if (!int.TryParse(kv.Key, NumberStyles.Integer, CultureInfo.InvariantCulture, out int mode)) continue;
                        if (!(kv.Value is IDictionary<string, object> entry)) continue;

                        var mem = new MatchModeMemory();
                        mem.HasDifficulty = TryReadInt(entry, "difficulty", out mem.Difficulty);
                        if (TryReadInt(entry, "mapId", out mem.MapId))
                        {
                            mem.HasMap = true;
                            mem.IsExtreme = CesiumJson.GetBool(entry, "isExtreme", false);
                        }
                        state.MatchModes[mode] = mem;
                    }
                }

                state.PrunedStaleEntries = state.PruneSinglePlayerModes();
            }
            catch (Exception ex)
            {
                log?.Warn("读取 state.json 失败，将使用空记忆状态：" + ex.Message);
            }

            return state;
        }

        public bool Save(string filePath, ModLogger log)
        {
            if (string.IsNullOrEmpty(filePath)) return false;

            try
            {
                string dir = SdkPath.GetDirectoryName(filePath);
                if (!string.IsNullOrEmpty(dir))
                {
                    SdkPath.EnsureDirectoryExists(dir);
                }

                var roomModesDict = new Dictionary<string, object>();
                foreach (KeyValuePair<int, RoomModeMemory> kv in RoomModes)
                {
                    var item = new Dictionary<string, object>();
                    RoomModeMemory m = kv.Value;
                    if (m.HasDifficulty) item["difficulty"] = m.Difficulty;
                    if (m.HasMapId) item["mapId"] = m.MapId;
                    if (m.HasThinkTimeIndex) item["thinkTimeIndex"] = m.ThinkTimeIndex;
                    if (m.HasGameSpeedIndex) item["gameSpeedIndex"] = m.GameSpeedIndex;
                    if (m.HasUpgradeIndex) item["upgradeIndex"] = m.UpgradeIndex;
                    if (m.HasLabelIndex) item["labelIndex"] = m.LabelIndex;
                    if (m.HasPassword) item["password"] = m.Password ?? string.Empty;

                    if (item.Count > 0)
                    {
                        roomModesDict[kv.Key.ToString(CultureInfo.InvariantCulture)] = item;
                    }
                }

                var matchModesDict = new Dictionary<string, object>();
                foreach (KeyValuePair<int, MatchModeMemory> kv in MatchModes)
                {
                    var item = new Dictionary<string, object>();
                    MatchModeMemory m = kv.Value;
                    if (m.HasDifficulty) item["difficulty"] = m.Difficulty;
                    if (m.HasMap)
                    {
                        item["mapId"] = m.MapId;
                        item["isExtreme"] = m.IsExtreme;
                    }

                    if (item.Count > 0)
                    {
                        matchModesDict[kv.Key.ToString(CultureInfo.InvariantCulture)] = item;
                    }
                }

                var root = new Dictionary<string, object>
                {
                    ["schemaVersion"] = CurrentSchemaVersion,
                    ["roomModes"] = roomModesDict,
                    ["matchModes"] = matchModesDict
                };

                if (HasLastPveMatchMode) root["lastPveMatchMode"] = LastPveMatchMode;
                if (HasLastPvpMatchMode) root["lastPvpMatchMode"] = LastPvpMatchMode;
                if (HasLastRoomDifficulty) root["lastRoomDifficulty"] = LastRoomDifficulty;
                if (HasLastMatchDifficulty) root["lastMatchDifficulty"] = LastMatchDifficulty;

                File.WriteAllText(filePath, CesiumJson.SerializePretty(root));
                return true;
            }
            catch (Exception ex)
            {
                log?.Warn("保存 state.json 失败：" + ex.Message);
                return false;
            }
        }

        private static bool TryReadInt(IDictionary<string, object> map, string key, out int value)
        {
            value = 0;
            if (!map.ContainsKey(key) || map[key] == null) return false;
            value = CesiumJson.GetInt(map, key, 0);
            return true;
        }
    }
}
