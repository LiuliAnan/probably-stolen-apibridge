using UnityEngine;

namespace APIbridge
{
    public sealed class ModEntry : IMod
    {
        internal const string Id = "apibridge";
        internal const string Version = "0.11.0";
        private GameObject root;
        private ModLog log;
        private ConfigEntry<bool> enabled, developer;

        public void Init(ModManifest manifest)
        {
            log = new ModLog(manifest);
            var config = ModHelper.GetConfig(Id);
            enabled = config.Define("bridge_enabled", true, "APIbridge", () => "启用本地 API 桥接");
            developer = config.Define("developer_tools", true, "开发测试", () => "允许开发功能（需要原版 dev.txt）");
        }

        public void OnEnable()
        {
            root = new GameObject("APIbridge.Runtime");
            Object.DontDestroyOnLoad(root);
            var runtime = root.AddComponent<ApiRuntime>();
            runtime.Configure(log, () => enabled.Value, () => developer.Value && DevTools.IsEnabled);
            ModHook.OnGameLoadedInit += runtime.Loading;
            ModHook.OnGameLoadedLate += runtime.Loaded;
            ModHook.OnNewGameStarted += runtime.NewGame;
            ModHook.OnModItemDirectoryInit += StorageFixture.Register;
            ModHook.OnHandlingNightlyServicesEarly += runtime.NightlyBefore;
            ModHook.OnHandlingNightlyServicesLate += runtime.NightlyAfter;
            ModHook.OnGoingSleepEarly += runtime.SleepBefore;
            ModHook.OnGoingSleepLate += runtime.SleepAfter;
            ModHook.OnNetworkUpgradeUnlocked += runtime.NetworkUnlocked;
            ModHelper.AddDebugFunction(Id, ModHelper.DEBUG_CATEGORY_SPECIAL, "APIbridge: Refresh State", runtime.Publish);
            log.Log("APIbridge " + Version + " ready. Local file bridge; F11 stops requests, F10 resumes.");
        }

        public void OnDisable()
        {
            if (root == null) return;
            var runtime = root.GetComponent<ApiRuntime>();
            ModHook.OnGameLoadedInit -= runtime.Loading;
            ModHook.OnGameLoadedLate -= runtime.Loaded;
            ModHook.OnNewGameStarted -= runtime.NewGame;
            ModHook.OnModItemDirectoryInit -= StorageFixture.Register;
            ModHook.OnHandlingNightlyServicesEarly -= runtime.NightlyBefore;
            ModHook.OnHandlingNightlyServicesLate -= runtime.NightlyAfter;
            ModHook.OnGoingSleepEarly -= runtime.SleepBefore;
            ModHook.OnGoingSleepLate -= runtime.SleepAfter;
            ModHook.OnNetworkUpgradeUnlocked -= runtime.NetworkUnlocked;
            runtime.Shutdown();
            ModHelper.RemoveDebugFunctions(Id);
            Object.Destroy(root);
            root = null;
        }
    }
}

