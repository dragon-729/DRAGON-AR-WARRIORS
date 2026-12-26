using System;
using DAW.Core;
using UnityEngine;
using UnityEngine.UI;

namespace DAW.Game
{
    public partial class GameApp
    {
        Hud editor;
        GameObject previewRoot;
        RenderTexture previewTexture;
        Animator previewAnimator;
        int previewFighter;

        void Splash()
        {
            var p = NewPanel(new Color(0.03f, 0.02f, 0.08f, 1));
            UI.Label(p, "DRAGON AR WARRIORS", 130, Mid, new Vector2(0, 80), new Vector2(1800, 170)).color = UI.Cyan;
            LocLabel.Create(p, "loading", 44, Mid, new Vector2(0, -120), new Vector2(900, 80));
        }

        void Menu()
        {
            mode = Mode.Bot;
            var p = NewPanel(new Color(0.04f, 0.02f, 0.1f, 0.78f));
            var title = UI.Label(p, "DRAGON AR WARRIORS", 104, Mid, new Vector2(0, 410), new Vector2(1700, 140));
            title.color = UI.Cyan;
            var glow = title.gameObject.AddComponent<Outline>();
            glow.effectColor = UI.Purple;
            glow.effectDistance = new Vector2(5, -5);

            // the chosen fighter, tap to change
            var def = Characters.Get(Settings.Fighter);
            var card = UI.Button(p, "", Mid, new Vector2(-560, -40), new Vector2(520, 640), UI.Panel, OpenFighters);
            Portrait(card.transform, def, 0, 50, 460);
            UI.Label(card.transform, def.Name, 68, Mid, new Vector2(0, -250), new Vector2(500, 90)).color = UI.Cyan;

            Button Big(string key, float x, float y, float w, float h, Color color, int font, Action click)
                => UI.Button(p, key, Mid, new Vector2(x, y), new Vector2(w, h), color, click, font);

            var play = Big("menu_bot", 260, 170, 1000, 220, new Color(1f, 0.45f, 0.1f), 74, () => Show(Page.BotSetup));
            play.gameObject.AddComponent<Pulse>();
            Big("menu_friend", 260, -40, 1000, 150, UI.Blue, 54, () => Show(Page.FriendMenu));
            Big("menu_tutorial", 5, -205, 490, 120, Settings.TutorialDone ? UI.Purple : new Color(0.1f, 0.6f, 0.45f), 40, StartTutorial);
            Big("menu_fighters", 515, -205, 490, 120, UI.Purple, 40, OpenFighters);
            Big("menu_settings", 5, -345, 490, 120, UI.Purple, 40, () => Show(Page.Settings));
            Big("menu_graphics", 515, -345, 490, 120, UI.Purple, 40, () => Show(Page.Graphics));
            Item(p, "menu_about", -560, -440, 420, UI.Panel, () => Show(Page.About));
        }

        void StartTutorial()
        {
            mode = Mode.Tutorial;
            Show(Page.Placing);
        }

        /// <summary>A button that steps through a list of choices; its caption is the current choice.</summary>
        static void Cycle(Transform parent, string[] keys, int value, float x, float y, float width, Action<int> changed)
            => Item(parent, keys[value % keys.Length], x, y, width, UI.Purple, () => changed((value + 1) % keys.Length));

        void BotSetup()
        {
            mode = Mode.Bot;
            var p = NewPanel(UI.Panel);
            Title(p, "menu_bot");
            var def = Characters.Get(Settings.Fighter);

            Portrait(p, def, -520, 40, 420);
            UI.Label(p, def.Name, 60, Mid, new Vector2(-520, -220), new Vector2(400, 80));
            Item(p, "menu_fighters", -520, -320, 420, UI.Purple, OpenFighters);

            Cycle(p, Settings.DifficultyKeys, (int)Settings.Difficulty, 250, 230, 700, v => { Settings.Difficulty = (Difficulty)v; Show(Page.BotSetup); });
            Cycle(p, Settings.SizeKeys, Settings.Size, 250, 100, 700, v => { Settings.Size = v; Show(Page.BotSetup); });
            Cycle(p, Settings.ArenaKeys, Settings.Arena, 250, -30, 700, v => { Settings.Arena = v; Show(Page.BotSetup); });
            UI.Button(p, "start_fight", Mid, new Vector2(250, -220), new Vector2(700, 160), UI.Blue, () => Show(Page.Placing), 56);
            BackButton(p, () => Show(Page.Menu));
        }

        static void Portrait(Transform parent, CharacterDef def, float x, float y, float size)
        {
            var picture = UI.Rect("Portrait", parent, Mid, new Vector2(x, y), new Vector2(size, size)).gameObject.AddComponent<RawImage>();
            picture.texture = Resources.Load<Texture2D>($"Fighters/{def.Id}/portrait");
            picture.raycastTarget = false;
        }

        // ---------------------------------------------------------------- character select

        void OpenFighters()
        {
            previewFighter = Settings.Fighter;
            Show(Page.Fighters);
        }

        void FighterSelect()
        {
            var def = Characters.Get(previewFighter);
            var p = NewPanel(new Color(0.04f, 0.03f, 0.1f, 0.97f));
            Title(p, "menu_fighters");

            for (int i = 0; i < Characters.All.Length; i++)
            {
                int index = i;
                var other = Characters.All[i];
                var card = UI.Button(p, "", Mid, new Vector2(-700, 180 - i * 330), new Vector2(300, 310),
                                     previewFighter == i ? UI.Purple : UI.Panel, () =>
                                     {
                                         previewFighter = index;
                                         ClosePreview();
                                         Show(Page.Fighters);
                                     });
                Portrait(card.transform, other, 0, 25, 240);
                UI.Label(card.transform, other.Name, 40, Mid, new Vector2(0, -120), new Vector2(280, 50));
            }

            ShowPreview(p, def);

            UI.Label(p, def.Name, 80, Mid, new Vector2(520, 290), new Vector2(560, 100));
            LocLabel.Create(p, "style_" + def.Id, 38, Mid, new Vector2(520, 205), new Vector2(560, 70));
            void Stat(string key, float factor, float y)
            {
                LocLabel.Create(p, key, 34, Mid, new Vector2(380, y), new Vector2(240, 56), TextAnchor.MiddleRight);
                var track = UI.Rect("Track", p, Mid, new Vector2(670, y), new Vector2(300, 26));
                UI.Image(track, new Color(1, 1, 1, 0.14f));
                var fill = UI.Rect("Fill", track, new Vector2(0, 0.5f), Vector2.zero, new Vector2(300 * Mathf.Clamp01(factor / 1.2f), 26));
                UI.Image(fill, UI.Cyan);
            }
            Stat("stat_speed", def.SpeedFactor, 100);
            Stat("stat_attack", def.DamageFactor, 20);
            Stat("stat_defense", def.DefenseFactor, -60);
            LocLabel.Create(p, "power_level", 36, Mid, new Vector2(380, -150), new Vector2(300, 60), TextAnchor.MiddleRight);
            UI.Label(p, def.Power.ToString(), 56, Mid, new Vector2(670, -150), new Vector2(300, 70)).color = new Color(1f, 0.85f, 0.25f);

            bool chosen = Settings.Fighter == previewFighter;
            UI.Button(p, chosen ? "selected" : "select", Mid, new Vector2(520, -320), new Vector2(520, 130),
                      chosen ? UI.Panel : UI.Blue, () =>
                      {
                          Settings.Fighter = previewFighter;
                          if (previewAnimator != null) previewAnimator.CrossFade("victory", 0.15f);
                          Show(Page.Fighters);
                      }, 48);
            BackButton(p, () => Show(Page.Menu));
        }

        /// <summary>A real 3D, animated, slowly turning view of the fighter, drawn by its own camera.</summary>
        void ShowPreview(RectTransform parent, CharacterDef def)
        {
            if (previewRoot == null)
            {
                previewRoot = new GameObject("Preview");
                previewRoot.transform.position = new Vector3(0, -500, 0);   // far below the AR room
                var turntable = new GameObject("Turntable").transform;
                turntable.SetParent(previewRoot.transform, false);
                turntable.localRotation = Quaternion.Euler(0, 180, 0);
                turntable.gameObject.AddComponent<Spin>();
                var model = FighterView.CreateModel(def, turntable);
                previewAnimator = model.GetComponent<Animator>();

                previewTexture = new RenderTexture(768, 1024, 24) { antiAliasing = 2 };
                var camera = new GameObject("Preview Camera").AddComponent<Camera>();
                camera.transform.SetParent(previewRoot.transform, false);
                camera.transform.localPosition = new Vector3(0, 1.0f, -3.3f);
                camera.fieldOfView = 36;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color(0.1f, 0.07f, 0.2f);
                camera.targetTexture = previewTexture;
                camera.nearClipPlane = 0.1f;
                camera.farClipPlane = 20;
            }
            var view = UI.Rect("Preview", parent, Mid, new Vector2(-170, -60), new Vector2(600, 800)).gameObject.AddComponent<RawImage>();
            view.texture = previewTexture;
            view.raycastTarget = false;
        }

        void ClosePreview()
        {
            if (previewRoot == null) return;
            previewRoot.SetActive(false);
            Destroy(previewRoot);
            previewRoot = null;
            previewTexture.Release();
            Destroy(previewTexture);
        }

        // ---------------------------------------------------------------- settings

        static void Toggle(Transform parent, string on, string off, bool value, float x, float y, Action<bool> changed)
            => Item(parent, value ? on : off, x, y, 800, UI.Purple, () => changed(!value));

        static void Level(Transform parent, string key, string shown, float x, float y, Action click)
        {
            var button = Item(parent, "", x, y, 800, UI.Purple, click);
            LocLabel.Create(button.transform, key, 34, new Vector2(0, 0.5f), new Vector2(40, 0), new Vector2(560, 90), TextAnchor.MiddleLeft);
            UI.Label(button.transform, shown, 40, new Vector2(1, 0.5f), new Vector2(-40, 0), new Vector2(180, 60), TextAnchor.MiddleRight);
        }

        static float NextVolume(float v) => v >= 0.99f ? 0 : Mathf.Min(1, v + 0.2f);

        void SettingsPage()
        {
            var p = NewPanel(UI.Panel);
            Title(p, "menu_settings");
            void Again() => Show(Page.Settings);

            Item(p, "language", -430, 270, 800, UI.Blue, () => { Settings.Language = 1 - Settings.Language; Again(); });
            Level(p, "vol_music", Mathf.RoundToInt(Settings.MusicVolume * 100) + "%", 430, 270, () =>
            {
                Settings.MusicVolume = NextVolume(Settings.MusicVolume);
                Audio.RefreshVolume();
                Again();
            });
            Level(p, "vol_effects", Mathf.RoundToInt(Settings.EffectsVolume * 100) + "%", -430, 140,
                  () => { Settings.EffectsVolume = NextVolume(Settings.EffectsVolume); Again(); });
            Level(p, "sensitivity", Settings.Sensitivity.ToString("0.0"), 430, 140,
                  () => { Settings.Sensitivity = Settings.Sensitivity >= 1.55f ? 0.7f : Settings.Sensitivity + 0.3f; Again(); });
            Toggle(p, "lefty_on", "lefty_off", Settings.LeftHanded, -430, 10, v => { Settings.LeftHanded = v; Again(); });
            Toggle(p, "lockon_on", "lockon_off", Settings.LockOn, 430, 10, v => { Settings.LockOn = v; Again(); });
            Toggle(p, "vibration_on", "vibration_off", Settings.Vibration, -430, -120, v =>
            {
                Settings.Vibration = v;
                Audio.Vibrate(60);
                Again();
            });
            Item(p, "edit_buttons", 430, -120, 800, UI.Blue, () => Show(Page.Layout));
            BackButton(p, () => Show(Page.Menu));
        }

        void GraphicsPage()
        {
            var p = NewPanel(UI.Panel);
            Title(p, "menu_graphics");
            Cycle(p, Settings.QualityKeys, Settings.Quality, 0, 220, 900, v => { Settings.Quality = v; Settings.Apply(); Show(Page.Graphics); });
            Toggle(p, "occlusion_on", "occlusion_off", Settings.Occlusion, 0, 80, v => { Settings.Occlusion = v; stage.ApplyOcclusion(); Show(Page.Graphics); });
            Toggle(p, "fps_on", "fps_off", Settings.ShowFps, 0, -60, v => { Settings.ShowFps = v; Show(Page.Graphics); });
            UI.Label(p, Mathf.RoundToInt(Settings.Fps) + " FPS", 40, Mid, new Vector2(0, -200), new Vector2(400, 60));
            BackButton(p, () => Show(Page.Menu));
        }

        void AboutPage()
        {
            var p = NewPanel(UI.Panel);
            Title(p, "menu_about");
            LocLabel.Create(p, "about_text", 38, Mid, new Vector2(0, 180), new Vector2(1760, 240));
            UI.Label(p, "Fighters: Microsoft Rocketbox Avatar Library (MIT)\n" +
                        "Motion capture: Rocketbox and mocap.cs.cmu.edu\n" +
                        "Announcer voice: SVOX Pico (Apache 2.0).  Font: Noto Sans (OFL)\n" +
                        "Full list: ASSETS.md in the project\n\n" +
                        "Version " + Application.version,
                     34, Mid, new Vector2(0, -130), new Vector2(1600, 360));
            BackButton(p, () => Show(Page.Menu));
        }

        void LayoutEditor()
        {
            var p = NewPanel(UI.Panel);
            p.GetComponent<Image>().raycastTarget = false;
            editor = new Hud(canvas.transform, null, null, () => Show(Page.Settings));
        }

        void CloseEditor()
        {
            if (editor == null) return;
            editor.Root.SetActive(false);
            Destroy(editor.Root);
            editor = null;
        }
    }

    /// <summary>Turns the character select model slowly.</summary>
    public class Spin : MonoBehaviour
    {
        void Update() => transform.Rotate(0, 25f * Time.unscaledDeltaTime, 0, Space.Self);
    }
}
