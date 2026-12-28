using System;
using System.Collections;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

namespace Game.Networking
{
    /// <summary>
    /// Quản lý Đăng ký / Đăng nhập / Tự động khôi phục phiên người chơi thông qua Dedicated Server
    /// (POST /api/auth/register, /api/auth/login, /api/auth/verify).
    /// </summary>
    public static class ServerAuthService
    {
        private const string LastUsernamePrefKey = "ServerAuth_LastUsername";
        private const string SavedSessionActivePrefKey = "ServerAuth_SavedSession_Active";
        private const string SavedSessionUidPrefKey = "ServerAuth_SavedSession_Uid";
        private const string SavedSessionUsernamePrefKey = "ServerAuth_SavedSession_Username";
        private const string SavedSessionDisplayNamePrefKey = "ServerAuth_SavedSession_DisplayName";
        private const string SavedSessionHashPrefKey = "ServerAuth_SavedSession_Hash";

        [Serializable]
        public sealed class UserSession
        {
            public bool isLoggedIn;
            public string uid = string.Empty;
            public string username = string.Empty;
            public string displayName = string.Empty;
        }

        [Serializable]
        private sealed class AuthResponseDto
        {
            public bool ok;
            public bool invalidated;
            public string uid;
            public string username;
            public string displayName;
            public string sessionHash;
            public string message;
            public string error;
        }

        public static UserSession CurrentSession { get; private set; } = new UserSession();

        public static string LastSavedUsername => PlayerPrefs.GetString(LastUsernamePrefKey, string.Empty);

        public static bool HasSavedSession =>
            PlayerPrefs.GetInt(SavedSessionActivePrefKey, 0) == 1
            && !string.IsNullOrWhiteSpace(PlayerPrefs.GetString(SavedSessionUsernamePrefKey, string.Empty))
            && !string.IsNullOrWhiteSpace(PlayerPrefs.GetString(SavedSessionHashPrefKey, string.Empty));

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            CurrentSession = new UserSession();
        }

        public static bool ValidateCredentials(
            string username,
            string password,
            bool isRegister,
            string displayName,
            string confirmPassword,
            out string error)
        {
            error = string.Empty;
            string cleanUser = string.IsNullOrWhiteSpace(username) ? string.Empty : username.Trim();
            string key = GameServerConfig.SanitizeKey(cleanUser);

            if (cleanUser.Length < 3 || cleanUser.Length > 20 || key != cleanUser.ToLowerInvariant())
            {
                error = "Tên đăng nhập phải từ 3-20 ký tự (chỉ gồm chữ cái, số, '_' hoặc '-').";
                return false;
            }

            if (string.IsNullOrEmpty(password) || password.Length < 6)
            {
                error = "Mật khẩu phải có ít nhất 6 ký tự.";
                return false;
            }

            if (isRegister)
            {
                string cleanDisplay = string.IsNullOrWhiteSpace(displayName) ? cleanUser : displayName.Trim();
                if (cleanDisplay.Length < 2 || cleanDisplay.Length > 24)
                {
                    error = "Tên hiển thị phải từ 2-24 ký tự.";
                    return false;
                }

                if (!string.Equals(password, confirmPassword, StringComparison.Ordinal))
                {
                    error = "Mật khẩu xác nhận không khớp.";
                    return false;
                }
            }

            return true;
        }

        public static IEnumerator RegisterRoutine(
            string username,
            string displayName,
            string password,
            string confirmPassword,
            Action<bool, string> onCompleted)
        {
            if (!ValidateCredentials(username, password, isRegister: true, displayName, confirmPassword, out string validationError))
            {
                onCompleted?.Invoke(false, validationError);
                yield break;
            }

            string cleanUser = username.Trim();
            string finalDisplay = string.IsNullOrWhiteSpace(displayName) ? cleanUser : displayName.Trim();
            string bodyJson =
                $"{{\"username\":\"{GameServerConfig.EscapeJson(cleanUser)}\"," +
                $"\"displayName\":\"{GameServerConfig.EscapeJson(finalDisplay)}\"," +
                $"\"password\":\"{GameServerConfig.EscapeJson(password)}\"}}";

            yield return PostAuthRequest("/api/auth/register", bodyJson, (netOk, dto, errMsg) =>
            {
                if (!netOk || dto == null || !dto.ok)
                {
                    onCompleted?.Invoke(false, !string.IsNullOrEmpty(errMsg) ? errMsg : "Đăng ký thất bại.");
                    return;
                }

                ApplyLoggedInSession(dto.uid, dto.username, dto.displayName, dto.sessionHash);
                onCompleted?.Invoke(true, string.IsNullOrEmpty(dto.message) ? $"Đăng ký thành công! Chào mừng {CurrentSession.displayName}." : dto.message);
            });
        }

        public static IEnumerator LoginRoutine(
            string username,
            string password,
            Action<bool, string> onCompleted)
        {
            if (!ValidateCredentials(username, password, isRegister: false, string.Empty, string.Empty, out string validationError))
            {
                onCompleted?.Invoke(false, validationError);
                yield break;
            }

            string cleanUser = username.Trim();
            string bodyJson =
                $"{{\"username\":\"{GameServerConfig.EscapeJson(cleanUser)}\"," +
                $"\"password\":\"{GameServerConfig.EscapeJson(password)}\"}}";

            yield return PostAuthRequest("/api/auth/login", bodyJson, (netOk, dto, errMsg) =>
            {
                if (!netOk || dto == null || !dto.ok)
                {
                    onCompleted?.Invoke(false, !string.IsNullOrEmpty(errMsg) ? errMsg : "Đăng nhập thất bại.");
                    return;
                }

                ApplyLoggedInSession(dto.uid, dto.username, dto.displayName, dto.sessionHash);
                onCompleted?.Invoke(true, string.IsNullOrEmpty(dto.message) ? $"Đăng nhập thành công! Xin chào {CurrentSession.displayName}." : dto.message);
            });
        }

        public static bool TryRestoreSavedSessionImmediate()
        {
            if (CurrentSession != null && CurrentSession.isLoggedIn)
                return true;

            if (!HasSavedSession)
                return false;

            string savedUsername = PlayerPrefs.GetString(SavedSessionUsernamePrefKey, string.Empty).Trim();
            string savedUid = PlayerPrefs.GetString(SavedSessionUidPrefKey, string.Empty).Trim();
            string savedDisplay = PlayerPrefs.GetString(SavedSessionDisplayNamePrefKey, string.Empty).Trim();

            if (string.IsNullOrEmpty(savedUsername))
                return false;

            CurrentSession = new UserSession
            {
                isLoggedIn = true,
                uid = string.IsNullOrEmpty(savedUid) ? GameServerConfig.SanitizeKey(savedUsername) : savedUid,
                username = savedUsername,
                displayName = string.IsNullOrEmpty(savedDisplay) ? savedUsername : savedDisplay
            };
            return true;
        }

        public static IEnumerator VerifySavedSessionRoutine(Action<bool, bool, string> onCompleted)
        {
            if (!HasSavedSession)
            {
                onCompleted?.Invoke(false, true, "Không có phiên đăng nhập đã lưu.");
                yield break;
            }

            string savedUsername = PlayerPrefs.GetString(SavedSessionUsernamePrefKey, string.Empty).Trim();
            string savedHash = PlayerPrefs.GetString(SavedSessionHashPrefKey, string.Empty);
            if (string.IsNullOrEmpty(savedUsername) || string.IsNullOrEmpty(savedHash))
            {
                ClearSavedSession();
                onCompleted?.Invoke(false, true, "Phiên đăng nhập đã lưu không hợp lệ.");
                yield break;
            }

            string bodyJson =
                $"{{\"username\":\"{GameServerConfig.EscapeJson(savedUsername)}\"," +
                $"\"sessionHash\":\"{GameServerConfig.EscapeJson(savedHash)}\"}}";

            yield return PostAuthRequest("/api/auth/verify", bodyJson, (netOk, dto, errMsg) =>
            {
                if (!netOk && dto == null)
                {
                    // Lỗi mạng tạm thời -> giữ nguyên phiên local
                    onCompleted?.Invoke(false, false, errMsg);
                    return;
                }

                if (dto == null || !dto.ok)
                {
                    if (dto != null && dto.invalidated)
                    {
                        Logout();
                        onCompleted?.Invoke(false, true, !string.IsNullOrEmpty(errMsg) ? errMsg : "Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại.");
                        return;
                    }
                    onCompleted?.Invoke(false, false, errMsg);
                    return;
                }

                ApplyLoggedInSession(dto.uid, dto.username, dto.displayName, dto.sessionHash);
                onCompleted?.Invoke(true, false, $"Đã tự động đăng nhập: {CurrentSession.displayName}.");
            });
        }

        public static void Logout()
        {
            CurrentSession = new UserSession();
            ClearSavedSession();
        }

        public static void ClearSavedSession()
        {
            PlayerPrefs.SetInt(SavedSessionActivePrefKey, 0);
            PlayerPrefs.DeleteKey(SavedSessionUidPrefKey);
            PlayerPrefs.DeleteKey(SavedSessionUsernamePrefKey);
            PlayerPrefs.DeleteKey(SavedSessionDisplayNamePrefKey);
            PlayerPrefs.DeleteKey(SavedSessionHashPrefKey);
            PlayerPrefs.Save();
        }

        private static void ApplyLoggedInSession(string uid, string username, string displayName, string sessionHash)
        {
            string resolvedUid = string.IsNullOrEmpty(uid) ? GameServerConfig.SanitizeKey(username) : uid;
            string resolvedDisplay = string.IsNullOrWhiteSpace(displayName) ? username : displayName;

            CurrentSession = new UserSession
            {
                isLoggedIn = true,
                uid = resolvedUid,
                username = username ?? string.Empty,
                displayName = resolvedDisplay ?? string.Empty
            };

            PlayerPrefs.SetString(LastUsernamePrefKey, CurrentSession.username);
            PlayerPrefs.SetInt(SavedSessionActivePrefKey, 1);
            PlayerPrefs.SetString(SavedSessionUidPrefKey, CurrentSession.uid);
            PlayerPrefs.SetString(SavedSessionUsernamePrefKey, CurrentSession.username);
            PlayerPrefs.SetString(SavedSessionDisplayNamePrefKey, CurrentSession.displayName);
            if (!string.IsNullOrEmpty(sessionHash))
                PlayerPrefs.SetString(SavedSessionHashPrefKey, sessionHash);
            PlayerPrefs.Save();
        }

        private static IEnumerator PostAuthRequest(string path, string jsonBody, Action<bool, AuthResponseDto, string> callback)
        {
            string url = GameServerConfig.BuildHttpUrl(path);
            byte[] bytes = Encoding.UTF8.GetBytes(jsonBody ?? "{}");

            using (var req = new UnityWebRequest(url, UnityWebRequest.kHttpVerbPOST))
            {
                req.uploadHandler = new UploadHandlerRaw(bytes);
                req.downloadHandler = new DownloadHandlerBuffer();
                req.timeout = 10;
                req.SetRequestHeader("Content-Type", "application/json; charset=utf-8");
                req.SetRequestHeader("Accept", "application/json");
                yield return req.SendWebRequest();

                string respText = req.downloadHandler != null ? req.downloadHandler.text : string.Empty;
                AuthResponseDto dto = null;
                if (!string.IsNullOrWhiteSpace(respText))
                {
                    try { dto = JsonUtility.FromJson<AuthResponseDto>(respText); } catch { dto = null; }
                }

                if (req.result == UnityWebRequest.Result.Success && dto != null && dto.ok)
                {
                    callback?.Invoke(true, dto, string.Empty);
                }
                else
                {
                    string serverErr = dto != null && !string.IsNullOrEmpty(dto.error)
                        ? dto.error
                        : $"Không thể kết nối máy chủ ({GameServerConfig.GetShortServerHostLabel()}): {req.error}";
                    callback?.Invoke(false, dto, serverErr);
                }
            }
        }
    }
}
