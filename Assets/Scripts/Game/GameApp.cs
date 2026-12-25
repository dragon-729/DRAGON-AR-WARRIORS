using System;
using DAW.Core;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace DAW.Game
{
    /// <summary>
    /// Entry point and page switching. Menus are in GameApp.Menus.cs, friend mode in GameApp.Friend.cs,
    /// placement and the fight itself in GameApp.Fight.cs.
    /// </summary>
    public partial class GameApp : MonoBehaviour
    {
        enum Page
        {
            Splash, Menu, BotSetup, Fighters, Settings, Graphics, About, Layout,
            FriendMenu, HostLobby, Join, GuestLobby, Placing, Fight, Pause, Result
        }

        enum Mode { Bot, Tutorial, Host, Guest }

        ARStage stage;
        LineRenderer boundary;
        Effects effects;
        Canvas canvas;
        RectTransform panel;
        Page page;
        Mode mode;
        float splashTime = 2f;
        readonly InputState input = new InputState();

        static readonly Vector2 Mid = new Vector2(0.5f, 0.5f);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            if (FindAnyObjectByType<GameApp>() == null) new GameObject("Dragon AR Warriors").AddComponent<GameApp>();
        }

        void Awake()
        {
            UnityEngine.Screen.sleepTimeout = SleepTimeout.NeverSleep;
            UnityEngine.Screen.orientation = ScreenOrientation.LandscapeLeft;
            Application.runInBackground = true;
            Settings.Apply();
            Audio.Create(gameObject);

            var sun = new GameObject("Sun").AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.transform.rotation = Quaternion.Euler(48, -28, 0);
            sun.shadows = LightShadows.None;   // contact shadows are drawn under each fighter instead
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.55f, 0.55f, 0.6f);

            var additive = Resources.Load<Material>("Generated/fx_add");
            var alpha = Resources.Load<Material>("Generated/fx_alpha");
            var line = Resources.Load<Material>("Generated/fx_line");

            stage = gameObject.AddComponent<ARStage>();
            stage.Build(sun, line);

            effects = gameObject.AddComponent<Effects>();
            effects.Additive = additive;
            effects.Alpha = alpha;
            effects.LineMaterial = line;
            effects.Build(stage.Content);

            boundary = ARStage.Ring("Arena Edge", 1f, 0.02f, line, new Color(0.55f, 0.25f, 0.95f, 0.8f));
            boundary.transform.SetParent(stage.Content, false);

            BuildCanvas();
            Show(Page.Splash);
        }

        void BuildCanvas()
        {
            var go = new GameObject("Canvas");
            canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = go.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 1f;
            go.AddComponent<GraphicRaycaster>();

            var events = new GameObject("EventSystem");
            events.AddComponent<EventSystem>();
            events.AddComponent<InputSystemUIInputModule>().AssignDefaultActions();
        }

        // ---------------------------------------------------------------- pages

        void Show(Page next)
        {
            page = next;
            Time.timeScale = next == Page.Pause && !Networked ? 0 : 1;   // a friend's fight never freezes
            if (panel != null) Destroy(panel.gameObject);
            panel = null;
            ClearPageReferences();
            if (next != Page.Layout) CloseEditor();
            if (next != Page.Fighters) ClosePreview();
            if (hud != null) hud.Root.SetActive(next == Page.Fight);
            if (tutorial != null) tutorial.SetVisible(next == Page.Fight);
            stage.Aiming = next == Page.Placing;
            Audio.Music(next == Page.Fight || next == Page.Pause ? "music_battle" : "music_menu");

            switch (next)
            {
                case Page.Splash: Splash(); break;
                case Page.Menu: Menu(); break;
                case Page.BotSetup: BotSetup(); break;
                case Page.Fighters: FighterSelect(); break;
                case Page.Settings: SettingsPage(); break;
                case Page.Graphics: GraphicsPage(); break;
                case Page.About: AboutPage(); break;
                case Page.Layout: LayoutEditor(); break;
                case Page.FriendMenu: FriendMenu(); break;
                case Page.HostLobby: HostLobby(); break;
                case Page.Join: JoinPage(); break;
                case Page.GuestLobby: GuestLobby(); break;
                case Page.Placing: Placing(); break;
                case Page.Pause: PausePage(); break;
                case Page.Result: ResultPage(); break;
            }
        }

        void Back()
        {
            switch (page)
            {
                case Page.Menu: Application.Quit(); break;
                case Page.BotSetup:
                case Page.Fighters:
                case Page.Settings:
                case Page.Graphics:
                case Page.About:
                case Page.FriendMenu: Show(Page.Menu); break;
                case Page.Layout: Show(Page.Settings); break;
                case Page.HostLobby:
                case Page.Join:
                case Page.GuestLobby: LeaveFriend(Page.FriendMenu); break;
                case Page.Placing: LeavePlacing(); break;
                case Page.Fight: Show(Page.Pause); break;
                case Page.Pause: Show(Page.Fight); break;   // goes to placing by itself if the arena was lifted
                case Page.Result: ExitMatch(); break;
            }
        }

        RectTransform NewPanel(Color color)
        {
            panel = UI.Stretch("Screen", canvas.transform);
            if (color.a > 0) UI.Image(panel, color, null, true);
            return panel;
        }

        static void Title(Transform parent, string key, float y = 430, int size = 72)
            => LocLabel.Create(parent, key, size, Mid, new Vector2(0, y), new Vector2(1500, 120)).Color = UI.Cyan;

        static Button Item(Transform parent, string key, float x, float y, float width, Color color, Action click)
            => UI.Button(parent, key, Mid, new Vector2(x, y), new Vector2(width, 100), color, click);

        static void BackButton(Transform parent, Action click)
            => UI.Button(parent, "back", Vector2.zero, new Vector2(40, 40), new Vector2(260, 100), UI.Purple, click);

        /// <summary>A short message that stays on screen whatever page is open.</summary>
        void Notice(string key)
        {
            var box = UI.Rect("Notice", canvas.transform, new Vector2(0.5f, 0), new Vector2(0, 180), new Vector2(1500, 130));
            UI.Image(box, new Color(0.45f, 0.08f, 0.12f, 0.95f));
            var front = box.gameObject.AddComponent<Canvas>();   // above any page opened after it
            front.overrideSorting = true;
            front.sortingOrder = 10;
            LocLabel.Create(box, key, 40, Mid, Vector2.zero, new Vector2(1460, 120));
            Destroy(box.gameObject, 3.5f);
        }

        void Update()
        {
            Settings.Tick(Time.unscaledDeltaTime);

            if (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame) Back();   // Android back button

            if (page == Page.Splash)
            {
                splashTime -= Time.unscaledDeltaTime;
                if (splashTime <= 0) Show(Page.Menu);
                return;
            }

            UpdateControls();
            UpdateNetwork();
            UpdateFight();
            if (page == Page.Placing) UpdatePlacing();
        }

        void OnDestroy() => CloseNetwork();
        void OnApplicationQuit() => CloseNetwork();
    }
}
