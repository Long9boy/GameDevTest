using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace Game.Networking
{
    /// <summary>
    /// Cấu hình địa chỉ Dedicated Server cho mô hình Server - Client & Auto-Update kiểu Liên Minh.
    /// Thứ tự ưu tiên đọc cấu hình:
    ///   1. Tham số dòng lệnh: -serverUrl https://game.example.com
    ///   2. File server_config.json cạnh file .exe (Standalone) hoặc thư mục gốc project (Editor)
    ///   3. PlayerPrefs (khi người chơi đổi Server trong màn hình Patcher / Cài đặt)
    ///   4. Resources/server_config.json (nếu có)
    ///   5. Mặc định: https://long9boy.expsolution.io
    /// </summary>
    public static class GameServerConfig
    {
        public const string DefaultServerUrl = "https://long9boy.expsolution.io";
        public const string ConfigFileName = "server_config.json";
        public const string ServerUrlPrefKey = "GameServer_BaseUrl";

        [Serializable]
        public sealed class ServerConfigFileData
        {
            public string serverUrl = DefaultServerUrl;
            public string gameVersion = "1.0.0";
            public bool autoUpdateEnabled = true;
            public string wadDirectory = string.Empty;
        }

        private static bool initialized;
        private static string cachedBaseHttpUrl = DefaultServerUrl;
        private static bool cachedAutoUpdateEnabled = true;
        private static string cachedCustomWadDirectory = string.Empty;

        public static string BaseHttpUrl
        {
            get
            {
                EnsureInitialized();
                return cachedBaseHttpUrl;
            }
        }

        public static bool AutoUpdateEnabled
        {
            get
            {
                EnsureInitialized();
                return cachedAutoUpdateEnabled;
            }
        }

        public static string CustomWadDirectory
        {
            get
            {
                EnsureInitialized();
                return cachedCustomWadDirectory;
            }
        }

        public static string WebSocketUrl
        {
            get
            {
                string http = BaseHttpUrl;
                if (http.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                    return "wss://" + http.Substring("https://".Length) + "/ws";
                if (http.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
                    return "ws://" + http.Substring("http://".Length) + "/ws";
                if (http.StartsWith("wss://", StringComparison.OrdinalIgnoreCase)
                    || http.StartsWith("ws://", StringComparison.OrdinalIgnoreCase))
                    return http + "/ws";
                return "ws://" + http + "/ws";
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            initialized = false;
            cachedBaseHttpUrl = DefaultServerUrl;
            cachedAutoUpdateEnabled = true;
            cachedCustomWadDirectory = string.Empty;
        }

        public static void EnsureInitialized()
        {
            if (initialized) return;
            initialized = true;

            // 1. CLI override: -serverUrl
            string cliUrl = TryGetCliArg("-serverUrl");
            if (!string.IsNullOrWhiteSpace(cliUrl))
            {
                cachedBaseHttpUrl = NormalizeBaseUrl(cliUrl);
                Debug.Log($"[GameServerConfig] Dùng Server URL từ CLI (-serverUrl): {cachedBaseHttpUrl}");
                return;
            }

            // 2. Runtime file <GameRoot>/server_config.json
            string runtimeFile = ResolveRuntimeConfigFilePath();
            if (!string.IsNullOrEmpty(runtimeFile) && File.Exists(runtimeFile))
            {
                if (TryLoadConfigFile(runtimeFile, out ServerConfigFileData fileData)
                    && !string.IsNullOrWhiteSpace(fileData.serverUrl))
                {
                    cachedBaseHttpUrl = NormalizeBaseUrl(fileData.serverUrl);
                    cachedAutoUpdateEnabled = fileData.autoUpdateEnabled;
                    cachedCustomWadDirectory = string.IsNullOrWhiteSpace(fileData.wadDirectory)
                        ? string.Empty
                        : fileData.wadDirectory.Trim();
                    // Nếu PlayerPrefs có override chủ động của người chơi khác mặc định thì vẫn tôn trọng
                    string prefOverride = PlayerPrefs.GetString(ServerUrlPrefKey, string.Empty);
                    if (!string.IsNullOrWhiteSpace(prefOverride))
                        cachedBaseHttpUrl = NormalizeBaseUrl(prefOverride);
                    Debug.Log($"[GameServerConfig] Server URL: {cachedBaseHttpUrl} (file: {runtimeFile}, wadDir: '{cachedCustomWadDirectory}')");
                    return;
                }
            }

            // 3. PlayerPrefs override
            string savedPref = PlayerPrefs.GetString(ServerUrlPrefKey, string.Empty);
            if (!string.IsNullOrWhiteSpace(savedPref))
            {
                cachedBaseHttpUrl = NormalizeBaseUrl(savedPref);
                Debug.Log($"[GameServerConfig] Dùng Server URL từ PlayerPrefs: {cachedBaseHttpUrl}");
                return;
            }

            // 4. Resources/server_config.json
            TextAsset resAsset = Resources.Load<TextAsset>("server_config");
            if (resAsset != null && !string.IsNullOrWhiteSpace(resAsset.text))
            {
                try
                {
                    var resData = JsonUtility.FromJson<ServerConfigFileData>(resAsset.text);
                    if (resData != null && !string.IsNullOrWhiteSpace(resData.serverUrl))
                    {
                        cachedBaseHttpUrl = NormalizeBaseUrl(resData.serverUrl);
                        cachedAutoUpdateEnabled = resData.autoUpdateEnabled;
                        Debug.Log($"[GameServerConfig] Dùng Server URL từ Resources/server_config: {cachedBaseHttpUrl}");
                        return;
                    }
                }
                catch { }
            }

            cachedBaseHttpUrl = DefaultServerUrl;
            Debug.Log($"[GameServerConfig] Dùng Server URL mặc định: {cachedBaseHttpUrl}");
        }

        public static void SetRuntimeUrl(string url, bool persistToPrefs = true)
        {
            string normalized = NormalizeBaseUrl(url);
            if (string.IsNullOrEmpty(normalized))
                return;

            initialized = true;
            cachedBaseHttpUrl = normalized;
            if (persistToPrefs)
            {
                PlayerPrefs.SetString(ServerUrlPrefKey, normalized);
                PlayerPrefs.Save();
            }
            Debug.Log($"[GameServerConfig] Đã đổi Server URL -> {cachedBaseHttpUrl}");
        }

        public static string NormalizeBaseUrl(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return DefaultServerUrl;

            string trimmed = raw.Trim().TrimEnd('/');
            if (!trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                && !trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                // Tự chọn https cho tên miền công khai, http cho localhost / IP nội bộ
                bool isLocal = trimmed.StartsWith("127.", StringComparison.Ordinal)
                    || trimmed.StartsWith("localhost", StringComparison.OrdinalIgnoreCase)
                    || trimmed.StartsWith("10.", StringComparison.Ordinal)
                    || trimmed.StartsWith("192.168.", StringComparison.Ordinal);
                trimmed = (isLocal ? "http://" : "https://") + trimmed;
            }
            return trimmed;
        }

        public static string BuildHttpUrl(string relativePath)
        {
            string baseUrl = BaseHttpUrl;
            if (string.IsNullOrEmpty(relativePath))
                return baseUrl;
            if (relativePath.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                || relativePath.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                return relativePath;
            return relativePath.StartsWith("/", StringComparison.Ordinal)
                ? baseUrl + relativePath
                : baseUrl + "/" + relativePath;
        }

        public static string GetShortServerHostLabel()
        {
            try
            {
                var uri = new Uri(BaseHttpUrl);
                return uri.IsDefaultPort ? uri.Host : $"{uri.Host}:{uri.Port}";
            }
            catch
            {
                return BaseHttpUrl;
            }
        }

        public static string ResolveInstallRootDirectory()
        {
#if UNITY_EDITOR
            DirectoryInfo parent = Directory.GetParent(Application.dataPath);
            return parent != null ? parent.FullName : Application.dataPath;
#else
            DirectoryInfo parent = Directory.GetParent(Application.dataPath);
            return parent != null ? parent.FullName : Application.dataPath;
#endif
        }

        public static string ResolveRuntimeConfigFilePath()
        {
            string root = ResolveInstallRootDirectory();
            return string.IsNullOrEmpty(root) ? string.Empty : Path.Combine(root, ConfigFileName);
        }

        public static void WriteConfigFile(string directoryPath, string serverUrl, string gameVersion = "1.0.0", bool autoUpdateEnabled = true, string wadDirectory = "")
        {
            if (string.IsNullOrWhiteSpace(directoryPath))
                return;

            Directory.CreateDirectory(directoryPath);
            var data = new ServerConfigFileData
            {
                serverUrl = NormalizeBaseUrl(serverUrl),
                gameVersion = string.IsNullOrWhiteSpace(gameVersion) ? "1.0.0" : gameVersion.Trim(),
                autoUpdateEnabled = autoUpdateEnabled,
                wadDirectory = string.IsNullOrWhiteSpace(wadDirectory) ? string.Empty : wadDirectory.Trim()
            };
            string json = JsonUtility.ToJson(data, prettyPrint: true);
            string path = Path.Combine(directoryPath, ConfigFileName);
            File.WriteAllText(path, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }

        private static bool TryLoadConfigFile(string path, out ServerConfigFileData data)
        {
            data = null;
            try
            {
                string json = File.ReadAllText(path, Encoding.UTF8);
                data = JsonUtility.FromJson<ServerConfigFileData>(json);
                return data != null;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[GameServerConfig] Không đọc được '{path}': {ex.Message}");
                return false;
            }
        }

        public static string TryGetCliArg(string argName)
        {
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                for (int i = 0; i < args.Length - 1; i++)
                {
                    if (string.Equals(args[i], argName, StringComparison.OrdinalIgnoreCase))
                        return args[i + 1];
                }
            }
            catch { }
            return null;
        }

        public static bool HasCliFlag(string flagName)
        {
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                for (int i = 0; i < args.Length; i++)
                {
                    if (string.Equals(args[i], flagName, StringComparison.OrdinalIgnoreCase))
                        return true;
                }
            }
            catch { }
            return false;
        }

        // ═════════════════════════ Shared JSON & String Helpers ═════════════════════════

        public static long UtcNowMs()
        {
            return DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        }

        public static string SanitizeKey(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return string.Empty;

            var sb = new StringBuilder(raw.Length);
            string lowered = raw.Trim().ToLowerInvariant();
            for (int i = 0; i < lowered.Length; i++)
            {
                char c = lowered[i];
                if ((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '_' || c == '-')
                    sb.Append(c);
            }
            return sb.ToString();
        }

        public static string EscapeJson(string s)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            var sb = new StringBuilder(s.Length + 8);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                switch (c)
                {
                    case '\\': sb.Append("\\\\"); break;
                    case '"': sb.Append("\\\""); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 32) sb.Append($"\\u{(int)c:x4}");
                        else sb.Append(c);
                        break;
                }
            }
            return sb.ToString();
        }

        public static bool IsNullOrEmptyJson(string body)
        {
            if (string.IsNullOrWhiteSpace(body)) return true;
            string t = body.Trim();
            return t == "null" || t == "{}" || t == "[]";
        }

        public static Dictionary<string, string> SplitTopLevelJsonObject(string json)
        {
            var dict = new Dictionary<string, string>(StringComparer.Ordinal);
            if (string.IsNullOrWhiteSpace(json))
                return dict;

            int idx = 0;
            int len = json.Length;
            while (idx < len && json[idx] != '{') idx++;
            if (idx >= len) return dict;
            idx++; // skip '{'

            while (idx < len)
            {
                SkipWsAndComma(json, ref idx);
                if (idx >= len || json[idx] == '}') break;

                if (json[idx] != '"') break;
                string key = ReadQuotedString(json, ref idx);

                SkipWs(json, ref idx);
                if (idx >= len || json[idx] != ':') break;
                idx++; // skip ':'
                SkipWs(json, ref idx);
                if (idx >= len) break;

                int valStart = idx;
                SkipJsonValue(json, ref idx);
                string rawVal = json.Substring(valStart, idx - valStart).Trim();
                if (!string.IsNullOrEmpty(key))
                    dict[key] = rawVal;
            }

            return dict;
        }

        public static List<string> SplitTopLevelJsonArray(string json)
        {
            var list = new List<string>();
            if (string.IsNullOrWhiteSpace(json))
                return list;

            int idx = 0;
            int len = json.Length;
            while (idx < len && json[idx] != '[') idx++;
            if (idx >= len) return list;
            idx++; // skip '['

            while (idx < len)
            {
                SkipWsAndComma(json, ref idx);
                if (idx >= len || json[idx] == ']') break;

                int valStart = idx;
                SkipJsonValue(json, ref idx);
                string rawVal = json.Substring(valStart, idx - valStart).Trim();
                if (!string.IsNullOrEmpty(rawVal))
                    list.Add(rawVal);
            }

            return list;
        }

        public static string UnquoteJsonString(string rawJsonValue)
        {
            if (string.IsNullOrWhiteSpace(rawJsonValue)) return string.Empty;
            string t = rawJsonValue.Trim();
            if (t == "null") return string.Empty;
            if (t.Length >= 2 && t[0] == '"' && t[t.Length - 1] == '"')
            {
                int idx = 0;
                return ReadQuotedString(t, ref idx);
            }
            return t;
        }

        private static void SkipWs(string s, ref int idx)
        {
            while (idx < s.Length && char.IsWhiteSpace(s[idx])) idx++;
        }

        private static void SkipWsAndComma(string s, ref int idx)
        {
            while (idx < s.Length && (char.IsWhiteSpace(s[idx]) || s[idx] == ',')) idx++;
        }

        private static string ReadQuotedString(string s, ref int idx)
        {
            if (idx >= s.Length || s[idx] != '"') return string.Empty;
            idx++;
            var sb = new StringBuilder();
            while (idx < s.Length)
            {
                char c = s[idx++];
                if (c == '\\' && idx < s.Length)
                {
                    char esc = s[idx++];
                    switch (esc)
                    {
                        case '"': sb.Append('"'); break;
                        case '\\': sb.Append('\\'); break;
                        case '/': sb.Append('/'); break;
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case 'u':
                            if (idx + 4 <= s.Length
                                && int.TryParse(s.Substring(idx, 4), System.Globalization.NumberStyles.HexNumber, null, out int code))
                            {
                                sb.Append((char)code);
                                idx += 4;
                            }
                            break;
                        default: sb.Append(esc); break;
                    }
                    continue;
                }
                if (c == '"') break;
                sb.Append(c);
            }
            return sb.ToString();
        }

        private static void SkipJsonValue(string s, ref int idx)
        {
            if (idx >= s.Length) return;
            char c = s[idx];
            if (c == '"')
            {
                ReadQuotedString(s, ref idx);
                return;
            }
            if (c == '{' || c == '[')
            {
                char open = c;
                char close = c == '{' ? '}' : ']';
                int depth = 0;
                bool inStr = false;
                while (idx < s.Length)
                {
                    char ch = s[idx++];
                    if (ch == '\\' && inStr && idx < s.Length)
                    {
                        idx++;
                        continue;
                    }
                    if (ch == '"') inStr = !inStr;
                    if (inStr) continue;
                    if (ch == open) depth++;
                    else if (ch == close)
                    {
                        depth--;
                        if (depth <= 0) break;
                    }
                }
                return;
            }

            while (idx < s.Length && s[idx] != ',' && s[idx] != '}' && s[idx] != ']' && !char.IsWhiteSpace(s[idx]))
                idx++;
        }
    }
}
