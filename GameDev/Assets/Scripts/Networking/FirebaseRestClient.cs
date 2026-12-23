using System;
using System.Collections;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

namespace Game.Networking
{
    /// <summary>
    /// Client REST nhẹ kết nối trực tiếp tới Firebase Realtime Database bằng UnityWebRequest
    /// (không cần SDK ngoài, chạy ổn định trên Unity 6 Editor & Windows Standalone).
    /// </summary>
    public static class FirebaseRestClient
    {
        public const string DatabaseBaseUrl = "https://chessgame-2b11c-default-rtdb.asia-southeast1.firebasedatabase.app";
        public const int DefaultTimeoutSeconds = 10;

        public static string BuildUrl(string relativePath)
        {
            string trimmed = string.IsNullOrEmpty(relativePath) ? string.Empty : relativePath.Trim('/');
            if (trimmed.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                return $"{DatabaseBaseUrl}/{trimmed}";
            return string.IsNullOrEmpty(trimmed)
                ? $"{DatabaseBaseUrl}/.json"
                : $"{DatabaseBaseUrl}/{trimmed}.json";
        }

        public static IEnumerator GetJson(string relativePath, Action<bool, string, string> callback, int timeoutSeconds = DefaultTimeoutSeconds)
        {
            string url = BuildUrl(relativePath);
            using (UnityWebRequest req = UnityWebRequest.Get(url))
            {
                req.timeout = timeoutSeconds;
                req.SetRequestHeader("Accept", "application/json");
                yield return req.SendWebRequest();

                if (req.result == UnityWebRequest.Result.Success)
                {
                    callback?.Invoke(true, req.downloadHandler != null ? req.downloadHandler.text : string.Empty, string.Empty);
                }
                else
                {
                    callback?.Invoke(false, string.Empty, FormatNetworkError(req));
                }
            }
        }

        public static IEnumerator PutJson(string relativePath, string jsonBody, Action<bool, string, string> callback, int timeoutSeconds = DefaultTimeoutSeconds)
        {
            yield return SendBodyRequest(relativePath, UnityWebRequest.kHttpVerbPUT, jsonBody, callback, timeoutSeconds);
        }

        public static IEnumerator PatchJson(string relativePath, string jsonBody, Action<bool, string, string> callback, int timeoutSeconds = DefaultTimeoutSeconds)
        {
            yield return SendBodyRequest(relativePath, "PATCH", jsonBody, callback, timeoutSeconds);
        }

        public static IEnumerator Delete(string relativePath, Action<bool, string> callback = null, int timeoutSeconds = DefaultTimeoutSeconds)
        {
            string url = BuildUrl(relativePath);
            using (UnityWebRequest req = UnityWebRequest.Delete(url))
            {
                req.timeout = timeoutSeconds;
                yield return req.SendWebRequest();

                if (req.result == UnityWebRequest.Result.Success)
                    callback?.Invoke(true, string.Empty);
                else
                    callback?.Invoke(false, FormatNetworkError(req));
            }
        }

        private static IEnumerator SendBodyRequest(string relativePath, string method, string jsonBody, Action<bool, string, string> callback, int timeoutSeconds)
        {
            string url = BuildUrl(relativePath);
            byte[] bodyBytes = Encoding.UTF8.GetBytes(string.IsNullOrEmpty(jsonBody) ? "null" : jsonBody);

            using (var req = new UnityWebRequest(url, method))
            {
                req.uploadHandler = new UploadHandlerRaw(bodyBytes);
                req.downloadHandler = new DownloadHandlerBuffer();
                req.timeout = timeoutSeconds;
                req.SetRequestHeader("Content-Type", "application/json; charset=utf-8");
                req.SetRequestHeader("Accept", "application/json");
                yield return req.SendWebRequest();

                if (req.result == UnityWebRequest.Result.Success)
                {
                    callback?.Invoke(true, req.downloadHandler != null ? req.downloadHandler.text : string.Empty, string.Empty);
                }
                else
                {
                    callback?.Invoke(false, string.Empty, FormatNetworkError(req));
                }
            }
        }

        private static string FormatNetworkError(UnityWebRequest req)
        {
            if (req == null) return "Lỗi kết nối không xác định.";
            long code = req.responseCode;
            if (code == 401 || code == 403)
                return "Firebase từ chối quyền truy cập (kiểm tra Realtime Database Rules).";
            return string.IsNullOrEmpty(req.error) ? $"HTTP {code}" : $"{req.error} (HTTP {code})";
        }

        // ═════════════════════════ Bảo mật & Tiện ích ═════════════════════════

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

        public static string GenerateSalt(int byteCount = 16)
        {
            byte[] bytes = new byte[Mathf.Max(8, byteCount)];
            using (var rng = RandomNumberGenerator.Create())
            {
                rng.GetBytes(bytes);
            }
            return BytesToHex(bytes);
        }

        public static string ComputePasswordHash(string salt, string password)
        {
            using (var sha = SHA256.Create())
            {
                byte[] input = Encoding.UTF8.GetBytes($"{salt ?? string.Empty}:{password ?? string.Empty}:GameDevChessRTDB");
                byte[] hash = sha.ComputeHash(input);
                return BytesToHex(hash);
            }
        }

        public static bool ConstantTimeEquals(string a, string b)
        {
            if (a == null || b == null || a.Length != b.Length)
                return false;

            int diff = 0;
            for (int i = 0; i < a.Length; i++)
                diff |= a[i] ^ b[i];
            return diff == 0;
        }

        private static string BytesToHex(byte[] bytes)
        {
            var sb = new StringBuilder(bytes.Length * 2);
            for (int i = 0; i < bytes.Length; i++)
                sb.Append(bytes[i].ToString("x2"));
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

        /// <summary>
        /// Tách các cặp key -> raw JSON value ở cấp 1 của một JSON object (phục vụ đọc map động từ Firebase như /rooms hoặc /peers).
        /// </summary>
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
            idx++; // skip opening quote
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
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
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
