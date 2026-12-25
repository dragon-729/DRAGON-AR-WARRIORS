using System.Collections.Generic;
using UnityEngine;

namespace DAW.Game
{
    /// <summary>Sounds made by Tools/make_audio.py, plus music, announcer and vibration.</summary>
    public class Audio : MonoBehaviour
    {
        static readonly Dictionary<string, AudioClip> clips = new Dictionary<string, AudioClip>();
        static Audio instance;
        AudioSource music, voice;
        string track;

        public static AudioClip Clip(string name)
        {
            if (!clips.TryGetValue(name, out var clip)) clips[name] = clip = Resources.Load<AudioClip>("Audio/" + name);
            return clip;
        }

        public static Audio Create(GameObject owner)
        {
            instance = owner.AddComponent<Audio>();
            instance.music = owner.AddComponent<AudioSource>();
            instance.music.loop = true;
            instance.voice = owner.AddComponent<AudioSource>();
            return instance;
        }

        public static void Music(string name)
        {
            if (instance == null) return;
            instance.music.volume = Settings.MusicVolume * 0.7f;
            if (instance.track == name) return;
            instance.track = name;
            instance.music.clip = Clip(name);
            instance.music.Play();
        }

        public static void RefreshVolume()
        {
            if (instance != null) instance.music.volume = Settings.MusicVolume * 0.7f;
        }

        /// <summary>Announcer and interface sounds (not placed in the world).</summary>
        public static void Play(string name, float volume = 1f)
        {
            var clip = Clip(name);
            if (instance != null && clip != null) instance.voice.PlayOneShot(clip, volume * Settings.EffectsVolume);
        }

        public static void Click() => Play("click", 0.6f);

        public static void Vibrate(long milliseconds)
        {
            if (!Settings.Vibration) return;
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
                using var activity = player.GetStatic<AndroidJavaObject>("currentActivity");
                using var vibrator = activity.Call<AndroidJavaObject>("getSystemService", "vibrator");
                using var effects = new AndroidJavaClass("android.os.VibrationEffect");
                using var effect = effects.CallStatic<AndroidJavaObject>("createOneShot", milliseconds, -1);
                vibrator.Call("vibrate", effect);
            }
            catch (AndroidJavaException) { }
#endif
        }
    }
}
