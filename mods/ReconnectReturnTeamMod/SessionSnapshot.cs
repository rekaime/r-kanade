using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using CesiumLoader.SDK;
using CesiumLoader.SDK.Configuration;
using CesiumLoader.SDK.Logging;

namespace ReconnectReturnTeamMod
{
    /// <summary>
    /// 在正常匹配成功/开局时于本地留存当前对局的房间与队伍快照（<c>mods/ReconnectReturnTeamMod/session.json</c>）。
    /// 闪退重启重连时，即便服务端下发的 <c>Player.MatchTeamId</c> 为 0，也能按精确 <c>roomId</c> 匹配找回崩溃前真实队号与房密。
    /// 正常结束对局、主动退房/退队或完成重连回队后立即清空，避免脏数据残留。
    /// </summary>
    internal sealed class SessionSnapshot
    {
        public long PlayerId;
        public long RoomId;
        public bool IsMatchRoom;
        public long TeamId;
        public int TeamPlayerCount;
        public string RoomPwd = string.Empty;
        public int RoomServerId;

        public static SessionSnapshot Load(string filePath, ModLogger log)
        {
            if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath)) return null;

            try
            {
                string raw = File.ReadAllText(filePath);
                if (string.IsNullOrEmpty(raw)) return null;

                var root = CesiumJson.Deserialize(raw) as IDictionary<string, object>;
                if (root == null) return null;

                long roomId = ReadLongString(root, "roomId");
                if (roomId <= 0) return null;

                return new SessionSnapshot
                {
                    PlayerId = ReadLongString(root, "playerId"),
                    RoomId = roomId,
                    IsMatchRoom = CesiumJson.GetBool(root, "isMatchRoom", false),
                    TeamId = ReadLongString(root, "teamId"),
                    TeamPlayerCount = CesiumJson.GetInt(root, "teamPlayerCount", 0),
                    RoomPwd = CesiumJson.GetString(root, "roomPwd", string.Empty) ?? string.Empty,
                    RoomServerId = CesiumJson.GetInt(root, "roomServerId", 0)
                };
            }
            catch (Exception ex)
            {
                log?.Warn("读取 session.json 失败，已忽略旧快照：" + ex.Message);
                return null;
            }
        }

        public bool Save(string filePath, ModLogger log)
        {
            if (string.IsNullOrEmpty(filePath) || RoomId <= 0) return false;

            try
            {
                string dir = SdkPath.GetDirectoryName(filePath);
                if (!string.IsNullOrEmpty(dir))
                {
                    SdkPath.EnsureDirectoryExists(dir);
                }

                // 64 位 roomId / teamId 一律按字符串落盘，避免 JSON double 精度截断雪花 ID
                var root = new Dictionary<string, object>
                {
                    ["playerId"] = PlayerId.ToString(CultureInfo.InvariantCulture),
                    ["roomId"] = RoomId.ToString(CultureInfo.InvariantCulture),
                    ["isMatchRoom"] = IsMatchRoom,
                    ["teamId"] = TeamId.ToString(CultureInfo.InvariantCulture),
                    ["teamPlayerCount"] = TeamPlayerCount,
                    ["roomPwd"] = RoomPwd ?? string.Empty,
                    ["roomServerId"] = RoomServerId
                };

                File.WriteAllText(filePath, CesiumJson.SerializePretty(root));
                return true;
            }
            catch (Exception ex)
            {
                log?.Warn("保存 session.json 失败：" + ex.Message);
                return false;
            }
        }

        public static void Clear(string filePath, ModLogger log)
        {
            if (string.IsNullOrEmpty(filePath)) return;
            try
            {
                if (File.Exists(filePath))
                {
                    File.Delete(filePath);
                }
            }
            catch (Exception ex)
            {
                log?.Warn("清理 session.json 失败：" + ex.Message);
            }
        }

        private static long ReadLongString(IDictionary<string, object> map, string key)
        {
            if (map == null || !map.ContainsKey(key) || map[key] == null) return 0;

            string text = CesiumJson.GetString(map, key, string.Empty);
            if (!string.IsNullOrEmpty(text)
                && long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out long parsed))
            {
                return parsed;
            }

            object raw = map[key];
            if (raw is double d) return (long)d;
            if (raw is long l) return l;
            if (raw is int i) return i;
            return 0;
        }
    }
}
