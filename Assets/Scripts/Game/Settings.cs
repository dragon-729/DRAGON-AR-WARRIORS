using DAW.Core;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace DAW.Game
{
    /// <summary>Saved player preferences plus the graphics presets.</summary>
    public static class Settings
    {
        public static readonly float[] SizeScales = { 0.2f, 0.5f, 1f };
        public static readonly float[] ArenaRadii = { 4f, 6f, 8f };
        public static readonly string[] SizeKeys = { "scale_table", "scale_half", "scale_life" };
        public static readonly string[] ArenaKeys = { "arena_small", "arena_medium", "arena_large" };
        public static readonly string[] QualityKeys = { "q_auto", "q_low", "q_medium", "q_high" };
        public static readonly string[] DifficultyKeys = { "diff_easy", "diff_medium", "diff_hard" };

        public static int Language { get => Get("language", 0); set => Set("language", value); }
        public static int Quality { get => Get("quality", 0); set => Set("quality", value); }
        public static int Size { get => Get("size", 1); set => Set("size", value); }
        public static int Arena { get => Get("arena", 1); set => Set("arena", value); }
        public static int Fighter { get => Get("fighter", 0); set => Set("fighter", value); }
        public static Difficulty Difficulty { get => (Difficulty)Get("difficulty", 1); set => Set("difficulty", (int)value); }
        public static bool LeftHanded { get => Get("lefty", 0) == 1; set => Set("lefty", value ? 1 : 0); }
        public static bool LockOn { get => Get("lockon", 1) == 1; set => Set("lockon", value ? 1 : 0); }
        public static bool Vibration { get => Get("vibrate", 1) == 1; set => Set("vibrate", value ? 1 : 0); }
        public static bool Occlusion { get => Get("occlusion", 1) == 1; set => Set("occlusion", value ? 1 : 0); }
        public static bool ShowFps { get => Get("showfps", 1) == 1; set => Set("showfps", value ? 1 : 0); }
        public static bool Marker { get => Get("marker", 0) == 1; set => Set("marker", value ? 1 : 0); }
        public static bool TutorialDone { get => Get("tutorial", 0) == 1; set => Set("tutorial", value ? 1 : 0); }
        public static float MusicVolume { get => PlayerPrefs.GetFloat("music", 0.6f); set => SetFloat("music", value); }
        public static float EffectsVolume { get => PlayerPrefs.GetFloat("effects", 0.9f); set => SetFloat("effects", value); }
        public static float Sensitivity { get => PlayerPrefs.GetFloat("sensitivity", 1f); set => SetFloat("sensitivity", value); }
        public static string Relay { get => PlayerPrefs.GetString("relay", ""); set { PlayerPrefs.SetString("relay", value); PlayerPrefs.Save(); } }

        /// <summary>Custom position (in reference pixels) and size factor of one HUD control.</summary>
        public static (Vector2 offset, float scale) Layout(string id)
            => (new Vector2(PlayerPrefs.GetFloat("x_" + id, 0), PlayerPrefs.GetFloat("y_" + id, 0)), PlayerPrefs.GetFloat("s_" + id, 1));

        public static void SetLayout(string id, Vector2 offset, float scale)
        {
            PlayerPrefs.SetFloat("x_" + id, offset.x);
            PlayerPrefs.SetFloat("y_" + id, offset.y);
            SetFloat("s_" + id, scale);
        }

        static int Get(string key, int fallback) => PlayerPrefs.GetInt(key, fallback);
        static void Set(string key, int value) { PlayerPrefs.SetInt(key, value); PlayerPrefs.Save(); }
        static void SetFloat(string key, float value) { PlayerPrefs.SetFloat(key, value); PlayerPrefs.Save(); }

        static int autoLevel = 2;
        static float windowTime;
        static int windowFrames, slowWindows;
        public static float Fps { get; private set; } = 30;

        public static void Apply() => ApplyLevel(Quality == 0 ? autoLevel : Quality);

        static void ApplyLevel(int level)
        {
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = level >= 3 ? 60 : 30;
            QualitySettings.globalTextureMipmapLimit = level >= 3 ? 0 : 1;   // 2K on High, 1K otherwise
            QualitySettings.skinWeights = level <= 1 ? SkinWeights.TwoBones : SkinWeights.FourBones;
            QualitySettings.lodBias = level <= 1 ? 0.5f : level == 2 ? 1f : 2f;          // which model detail level
            QualitySettings.maximumLODLevel = level <= 1 ? 1 : 0;                         // Low never draws LOD0
            if (GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urp)
            {
                urp.renderScale = level <= 1 ? 0.7f : level == 2 ? 0.85f : 1f;
                urp.msaaSampleCount = level >= 3 ? 4 : 1;
            }
        }

        /// <summary>Tracks the frame rate; in AUTO it steps the preset down when the phone struggles or heats up.</summary>
        public static void Tick(float unscaledDelta)
        {
            windowTime += unscaledDelta;
            windowFrames++;
            if (windowTime < 4f) return;
            Fps = windowFrames / windowTime;
            windowTime = 0;
            windowFrames = 0;
            slowWindows = Fps < 26f ? slowWindows + 1 : 0;
            if (Quality == 0 && slowWindows >= 2 && autoLevel > 1)
            {
                autoLevel--;
                slowWindows = 0;
                ApplyLevel(autoLevel);
            }
        }
    }
}
