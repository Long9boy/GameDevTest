using System;
using System.Collections;
using UnityEngine;

namespace Game.Networking
{
    /// <summary>
    /// Quản lý Đăng ký / Đăng nhập tài khoản người chơi lưu trữ trên Firebase Realtime Database
    /// tại nhánh `/accounts/{usernameKey}`. Mật khẩu được băm bằng SHA-256 kèm salt ngẫu nhiên.
    /// </summary>
    public static class FirebaseAuthService
    {
        private const string LastUsernamePrefKey = "FirebaseAuth_LastUsername";
        private const string SavedSessionActivePrefKey = "FirebaseAuth_SavedSession_Active";
        private const string SavedSessionUidPrefKey = "FirebaseAuth_SavedSession_Uid";
        private const string SavedSessionUsernamePrefKey = "FirebaseAuth_SavedSession_Username";
        private const string SavedSessionDisplayNamePrefKey = "FirebaseAuth_SavedSession_DisplayName";
        private const string SavedSessionHashPrefKey = "FirebaseAuth_SavedSession_Hash";

        [Serializable]
        public sealed class AccountRecord
        {
            public string uid;
            public string username;
            public string displayName;
            public string salt;
            public string passwordHash;
            public long createdAt;
            public long lastLoginAt;
        }

        [Serializable]
        public sealed class UserSession
        {
            public bool isLoggedIn;
            public string uid = string.Empty;
            public string username = string.Empty;
            public string displayName = string.Empty;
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
            string key = FirebaseRestClient.SanitizeKey(cleanUser);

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
            string key = FirebaseRestClient.SanitizeKey(cleanUser);
            string finalDisplay = string.IsNullOrWhiteSpace(displayName) ? cleanUser : displayName.Trim();
            string path = $"accounts/{key}";

            // 1. Kiểm tra tài khoản đã tồn tại hay chưa
            bool checkOk = false;
            string existingJson = string.Empty;
            string checkErr = string.Empty;
            yield return FirebaseRestClient.GetJson(path, (ok, body, err) =>
            {
                checkOk = ok;
                existingJson = body;
                checkErr = err;
            });

            if (!checkOk)
            {
                onCompleted?.Invoke(false, $"Không thể kết nối Firebase: {checkErr}");
                yield break;
            }

            if (!FirebaseRestClient.IsNullOrEmptyJson(existingJson))
            {
                onCompleted?.Invoke(false, $"Tên đăng nhập '{cleanUser}' đã tồn tại!");
                yield break;
            }

            // 2. Tạo bản ghi tài khoản mới với salt + SHA-256
            long now = FirebaseRestClient.UtcNowMs();
            string salt = FirebaseRestClient.GenerateSalt();
            var record = new AccountRecord
            {
                uid = Guid.NewGuid().ToString("N").Substring(0, 14),
                username = cleanUser,
                displayName = finalDisplay,
                salt = salt,
                passwordHash = FirebaseRestClient.ComputePasswordHash(salt, password),
                createdAt = now,
                lastLoginAt = now
            };

            bool writeOk = false;
            string writeErr = string.Empty;
            yield return FirebaseRestClient.PutJson(path, JsonUtility.ToJson(record), (ok, _, err) =>
            {
                writeOk = ok;
                writeErr = err;
            });

            if (!writeOk)
            {
                onCompleted?.Invoke(false, $"Đăng ký thất bại: {writeErr}");
                yield break;
            }

            ApplyLoggedInSession(record);
            onCompleted?.Invoke(true, $"Đăng ký thành công! Chào mừng {record.displayName}.");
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
            string key = FirebaseRestClient.SanitizeKey(cleanUser);
            string path = $"accounts/{key}";

            bool fetchOk = false;
            string body = string.Empty;
            string fetchErr = string.Empty;
            yield return FirebaseRestClient.GetJson(path, (ok, resp, err) =>
            {
                fetchOk = ok;
                body = resp;
                fetchErr = err;
            });

            if (!fetchOk)
            {
                onCompleted?.Invoke(false, $"Không thể kết nối Firebase: {fetchErr}");
                yield break;
            }

            if (FirebaseRestClient.IsNullOrEmptyJson(body))
            {
                onCompleted?.Invoke(false, "Tài khoản không tồn tại!");
                yield break;
            }

            AccountRecord record = null;
            try
            {
                record = JsonUtility.FromJson<AccountRecord>(body);
            }
            catch (Exception ex)
            {
                onCompleted?.Invoke(false, $"Dữ liệu tài khoản không hợp lệ: {ex.Message}");
                yield break;
            }

            if (record == null || string.IsNullOrEmpty(record.salt) || string.IsNullOrEmpty(record.passwordHash))
            {
                onCompleted?.Invoke(false, "Dữ liệu tài khoản bị thiếu thông tin xác thực.");
                yield break;
            }

            string expectedHash = FirebaseRestClient.ComputePasswordHash(record.salt, password);
            if (!FirebaseRestClient.ConstantTimeEquals(expectedHash, record.passwordHash))
            {
                onCompleted?.Invoke(false, "Sai mật khẩu!");
                yield break;
            }

            // Cập nhật thời điểm đăng nhập cuối (không chặn luồng nếu lỗi nhỏ)
            long now = FirebaseRestClient.UtcNowMs();
            yield return FirebaseRestClient.PatchJson(path, $"{{\"lastLoginAt\":{now}}}", null, timeoutSeconds: 5);

            ApplyLoggedInSession(record);
            onCompleted?.Invoke(true, $"Đăng nhập thành công! Xin chào {record.displayName}.");
        }

        /// <summary>
        /// Khôi phục ngay phiên đăng nhập đã lưu từ lần trước để người chơi không phải đăng nhập lại.
        /// </summary>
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
                uid = string.IsNullOrEmpty(savedUid) ? FirebaseRestClient.SanitizeKey(savedUsername) : savedUid,
                username = savedUsername,
                displayName = string.IsNullOrEmpty(savedDisplay) ? savedUsername : savedDisplay
            };
            return true;
        }

        /// <summary>
        /// Xác thực nền phiên đăng nhập đã lưu với Firebase RTDB (cập nhật displayName/lastLoginAt,
        /// chỉ trả về invalidated = true nếu tài khoản đã bị xóa hoặc mật khẩu bị đổi).
        /// </summary>
        public static IEnumerator VerifySavedSessionRoutine(Action<bool, bool, string> onCompleted)
        {
            if (!HasSavedSession)
            {
                onCompleted?.Invoke(false, true, "Không có phiên đăng nhập đã lưu.");
                yield break;
            }

            string savedUsername = PlayerPrefs.GetString(SavedSessionUsernamePrefKey, string.Empty).Trim();
            string savedHash = PlayerPrefs.GetString(SavedSessionHashPrefKey, string.Empty);
            string key = FirebaseRestClient.SanitizeKey(savedUsername);
            if (string.IsNullOrEmpty(key) || string.IsNullOrEmpty(savedHash))
            {
                ClearSavedSession();
                onCompleted?.Invoke(false, true, "Phiên đăng nhập đã lưu không hợp lệ.");
                yield break;
            }

            string path = $"accounts/{key}";
            bool fetchOk = false;
            string body = string.Empty;
            string fetchErr = string.Empty;
            yield return FirebaseRestClient.GetJson(path, (ok, resp, err) =>
            {
                fetchOk = ok;
                body = resp;
                fetchErr = err;
            });

            if (!fetchOk)
            {
                // Lỗi mạng tạm thời -> giữ nguyên phiên local, không buộc đăng xuất
                onCompleted?.Invoke(false, false, fetchErr);
                yield break;
            }

            if (FirebaseRestClient.IsNullOrEmptyJson(body))
            {
                Logout();
                onCompleted?.Invoke(false, true, "Tài khoản không còn tồn tại trên hệ thống. Vui lòng đăng nhập lại.");
                yield break;
            }

            AccountRecord record = null;
            try
            {
                record = JsonUtility.FromJson<AccountRecord>(body);
            }
            catch
            {
                record = null;
            }

            if (record == null
                || string.IsNullOrEmpty(record.passwordHash)
                || !FirebaseRestClient.ConstantTimeEquals(savedHash, record.passwordHash))
            {
                Logout();
                onCompleted?.Invoke(false, true, "Phiên đăng nhập đã hết hạn hoặc mật khẩu đã thay đổi. Vui lòng đăng nhập lại.");
                yield break;
            }

            long now = FirebaseRestClient.UtcNowMs();
            yield return FirebaseRestClient.PatchJson(path, $"{{\"lastLoginAt\":{now}}}", null, timeoutSeconds: 5);

            ApplyLoggedInSession(record);
            onCompleted?.Invoke(true, false, $"Đã tự động đăng nhập: {CurrentSession.displayName}.");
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

        public static void ResetInMemorySessionForTest()
        {
            CurrentSession = new UserSession();
        }

        public static void SaveSessionForTest(string uid, string username, string displayName, string passwordHash)
        {
            var record = new AccountRecord
            {
                uid = uid ?? "test_uid",
                username = username ?? "tester",
                displayName = displayName ?? "Tester",
                passwordHash = string.IsNullOrEmpty(passwordHash) ? "test_hash" : passwordHash
            };
            ApplyLoggedInSession(record);
        }

        public static void SetSessionForTest(string uid, string username, string displayName)
        {
            CurrentSession = new UserSession
            {
                isLoggedIn = true,
                uid = uid ?? "test_uid",
                username = username ?? "tester",
                displayName = displayName ?? "Tester"
            };
        }

        private static void ApplyLoggedInSession(AccountRecord record)
        {
            string resolvedUid = string.IsNullOrEmpty(record.uid) ? FirebaseRestClient.SanitizeKey(record.username) : record.uid;
            string resolvedDisplay = string.IsNullOrWhiteSpace(record.displayName) ? record.username : record.displayName;

            CurrentSession = new UserSession
            {
                isLoggedIn = true,
                uid = resolvedUid,
                username = record.username,
                displayName = resolvedDisplay
            };

            PlayerPrefs.SetString(LastUsernamePrefKey, record.username);
            PlayerPrefs.SetInt(SavedSessionActivePrefKey, 1);
            PlayerPrefs.SetString(SavedSessionUidPrefKey, resolvedUid);
            PlayerPrefs.SetString(SavedSessionUsernamePrefKey, record.username);
            PlayerPrefs.SetString(SavedSessionDisplayNamePrefKey, resolvedDisplay);
            if (!string.IsNullOrEmpty(record.passwordHash))
                PlayerPrefs.SetString(SavedSessionHashPrefKey, record.passwordHash);
            PlayerPrefs.Save();
        }
    }
}
