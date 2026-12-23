using Game.Entity.Player;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Khởi tạo LobbyManager trong scene Lobby và MatchManager trong scene World.
/// </summary>
public static class GameBootstrapper
{
    private const string LobbySceneName = "Lobby";
    private const string WorldSceneName = "World";

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void AutoInitializeGameManagers()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;

        // RuntimeInitializeOnLoadMethod runs after the startup scene is already loaded,
        // so initialize that scene explicitly as well as listening for later changes.
        InitializeScene(SceneManager.GetActiveScene());
    }

    private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        InitializeScene(scene);
    }

    private static void InitializeScene(Scene scene)
    {
        if (scene.name == LobbySceneName)
        {
            var existingLobby = Object.FindAnyObjectByType<LobbyManager>();
            if (existingLobby == null)
            {
                var lobbyGo = new GameObject("LobbyManager");
                lobbyGo.AddComponent<LobbyManager>();
                Debug.Log("[GameBootstrapper] Đã tự động tạo LobbyManager.");
            }
            else
            {
                existingLobby.OnReturnedToLobbyScene();
            }

            return;
        }

        if (scene.name != WorldSceneName)
        {
            if (Object.FindAnyObjectByType<DamageScreenBorderHUD>() == null
                && Object.FindAnyObjectByType<PlayerEntity>() != null)
            {
                var borderGo = new GameObject("DamageScreenBorderHUD");
                borderGo.AddComponent<DamageScreenBorderHUD>();
                Debug.Log("[GameBootstrapper] Đã tự động tạo DamageScreenBorderHUD.");
            }
            if (Object.FindAnyObjectByType<StaminaArcHUD>() == null
                && Object.FindAnyObjectByType<PlayerEntity>() != null)
            {
                var staminaHudGo = new GameObject("StaminaArcHUD");
                staminaHudGo.AddComponent<StaminaArcHUD>();
                Debug.Log("[GameBootstrapper] Đã tự động tạo StaminaArcHUD.");
            }
            if (Object.FindAnyObjectByType<MinimapHUD>() == null
                && Object.FindAnyObjectByType<PlayerEntity>() != null)
            {
                var minimapGo = new GameObject("MinimapHUD");
                minimapGo.AddComponent<MinimapHUD>();
                Debug.Log("[GameBootstrapper] Đã tự động tạo MinimapHUD.");
            }
            if (Object.FindAnyObjectByType<SkillCooldownHUD>() == null
                && Object.FindAnyObjectByType<PlayerEntity>() != null)
            {
                var skillHudGo = new GameObject("SkillCooldownHUD");
                skillHudGo.AddComponent<SkillCooldownHUD>();
                Debug.Log("[GameBootstrapper] Đã tự động tạo SkillCooldownHUD.");
            }
            return;
        }

        if (Object.FindAnyObjectByType<MatchManager>() == null)
        {
            var matchGo = new GameObject("MatchManager");
            matchGo.AddComponent<MatchManager>();
            Debug.Log("[GameBootstrapper] Đã tự động tạo MatchManager.");
        }

        if (LobbyManager.Instance != null)
            LobbyManager.Instance.OnWorldSceneLoaded();
    }
}
