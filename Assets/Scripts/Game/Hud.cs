using System;
using System.Collections.Generic;
using DAW.Core;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace DAW.Game
{
    /// <summary>In-match HUD and touch controls. The same class is used to move and resize the buttons.</summary>
    public class Hud
    {
        class Bar
        {
            public RectTransform Fill, Trail, EnergyFill;
            public Text Value, Name;
            public RawImage Picture;
            public float TrailAmount = 1;
        }

        class Floater { public RectTransform Rect; public CanvasGroup Group; public float Life; public Vector3 World; }

        public readonly GameObject Root;
        public Joystick Stick;

        HoldButton up, down, block, charge, shield, boost, fly, powers;
        readonly Dictionary<AttackId, HoldButton> attacks = new Dictionary<AttackId, HoldButton>();
        readonly Bar[] bars = new Bar[2];
        readonly List<Floater> floaters = new List<Floater>();
        readonly List<RectTransform> holders = new List<RectTransform>();
        readonly List<string> holderIds = new List<string>();
        readonly List<Vector2> defaults = new List<Vector2>();

        Text timer, comboNumber, fps, clock;
        LocLabel comboText, message;
        RectTransform arrow, drawer, comboRoot, clashRoot, clashFill, waitRoot;
        Text waitSeconds;
        float messageTime;
        int selected = -1;
        readonly bool editing, lefty;

        static readonly Vector2 TopLeft = new Vector2(0, 1), TopRight = new Vector2(1, 1), Top = new Vector2(0.5f, 1);
        static readonly Vector2 Middle = new Vector2(0.5f, 0.5f);

        /// <summary>Pass a null input to open the layout editor instead of a playable HUD.</summary>
        public Hud(Transform canvas, InputState input, Action<Vector2> tapped, Action pause)
        {
            editing = input == null;
            lefty = Settings.LeftHanded;
            Root = UI.Stretch(editing ? "HUD Editor" : "HUD", canvas).gameObject;

            var tap = UI.Stretch("Tap To Move", Root.transform);
            UI.Image(tap, new Color(0, 0, 0, 0), null, true);
            if (!editing) tap.gameObject.AddComponent<TapArea>().Tapped = tapped;

            Action Send(Press press) => editing ? (Action)null : () => input.Trigger(press);

            // Movement side: joystick, flight buttons, boost and dash.
            var pad = Holder("stick", false, 60, 60, 330);
            UI.Image(pad, new Color(0.3f, 0.2f, 0.7f, 0.55f), UI.Circle, true);
            Stick = pad.gameObject.AddComponent<Joystick>();
            Stick.Knob = UI.Rect("Knob", pad, Middle, Vector2.zero, new Vector2(140, 140));
            UI.Image(Stick.Knob, UI.Cyan, UI.Circle);
            if (editing) AddHandle(pad);
            up = Button("up", false, 420, 230, 150, "up", "btn_up", UI.Blue);
            down = Button("down", false, 420, 60, 150, "down", "btn_down", UI.Blue);
            boost = Button("boost", false, 60, 420, 140, "boost", "btn_boost", UI.Cyan, Send(Press.Boost));
            Button("dash", false, 220, 420, 140, "dash", "btn_dash", UI.Cyan, Send(Press.Dash));
            fly = Button("fly", false, 380, 420, 140, "fly", "btn_fly", UI.Purple, Send(Press.ToggleFlight));

            // Attack side.
            Button("punch", true, 50, 50, 230, "punch", "btn_punch", UI.Red, Send(Press.Punch));
            Button("kick", true, 295, 35, 195, "kick", "btn_kick", new Color(0.95f, 0.55f, 0.15f), Send(Press.Kick));
            block = Button("block", true, 505, 35, 165, "block", "btn_block", UI.Blue);
            Button("dodge", true, 465, 215, 150, "dodge", "btn_dodge", new Color(0.25f, 0.7f, 0.4f), Send(Press.Dodge));
            charge = Button("charge", true, 280, 250, 165, "charge", "btn_charge", new Color(0.8f, 0.68f, 0.05f));
            attacks[AttackId.EnergyBall] = Button("ball", true, 80, 305, 165, "ball", "btn_ball", UI.Purple, Send(Press.Blast));
            attacks[AttackId.EnergyBeam] = Button("beam", true, 60, 490, 165, "beam", "btn_beam", UI.Purple, Send(Press.Beam));
            attacks[AttackId.Ultimate] = Button("ultimate", true, 255, 440, 175, "ultimate", "btn_ultimate",
                                                new Color(0.95f, 0.3f, 0.55f), Send(Press.Ultimate));
            powers = Button("powers", true, 460, 390, 135, "powers", "btn_powers", UI.Purple);

            // The other powers sit in a drawer so that they do not cover the fight.
            drawer = Holder("drawer", true, 250, 665, 0);
            drawer.sizeDelta = new Vector2(750, 140);
            HoldButton Extra(int slot, string icon, string key, Action onPress)
            {
                var anchor = new Vector2(lefty ? 0 : 1, 0.5f);
                return UI.Round(drawer, icon, key, anchor, new Vector2((lefty ? 1 : -1) * slot * 150, 0), 140, UI.Purple, onPress);
            }
            attacks[AttackId.ChargedBlast] = Extra(0, "blast", "btn_blast", Send(Press.ChargedBlast));
            attacks[AttackId.EnergyWave] = Extra(1, "wave", "btn_wave", Send(Press.Wave));
            attacks[AttackId.Shockwave] = Extra(2, "shock", "btn_shock", Send(Press.Shockwave));
            attacks[AttackId.PowerAura] = Extra(3, "aura", "btn_aura", Send(Press.Aura));
            shield = Extra(4, "shield", "btn_shield", null);
            if (editing) AddHandle(drawer);
            else
            {
                drawer.gameObject.SetActive(false);
                powers.Pressed = () => drawer.gameObject.SetActive(!drawer.gameObject.activeSelf);
            }

            if (editing) BuildEditor(pause);
            else BuildStatus(pause);
        }

        // ---------------------------------------------------------------- layout

        /// <summary>A movable slot. x is the distance from the left or right edge, y from the bottom.</summary>
        RectTransform Holder(string id, bool attackSide, float x, float y, float size)
        {
            bool right = attackSide != lefty;
            var anchor = new Vector2(right ? 1 : 0, 0);
            var position = new Vector2(right ? -x : x, y);
            var holder = UI.Rect(id, Root.transform, anchor, position, new Vector2(size, size));
            var (offset, scale) = Settings.Layout(id);
            if (lefty) offset.x = -offset.x;   // offsets are saved for the right-handed layout
            holder.anchoredPosition = position + offset;
            holder.localScale = Vector3.one * scale;
            holders.Add(holder);
            holderIds.Add(id);
            defaults.Add(position);
            return holder;
        }

        HoldButton Button(string id, bool attackSide, float x, float y, float size, string icon, string key, Color color,
                          Action onPress = null)
        {
            var holder = Holder(id, attackSide, x, y, size);
            var button = UI.Round(holder, icon, key, Middle, Vector2.zero, size, color, onPress);
            if (editing) AddHandle(holder);
            return button;
        }

        void AddHandle(RectTransform holder)
        {
            var cover = UI.Stretch("Handle", holder);
            UI.Image(cover, new Color(1, 1, 1, 0.08f), null, true);
            var handle = cover.gameObject.AddComponent<LayoutHandle>();
            int index = holders.IndexOf(holder);
            handle.Selected = () => Select(index);
            handle.Dragged = delta =>
            {
                holder.anchoredPosition += delta / Root.GetComponentInParent<Canvas>().scaleFactor;
            };
            handle.Released = () => Save(index);
        }

        void Select(int index)
        {
            if (selected >= 0) holders[selected].Find("Handle").GetComponent<Image>().color = new Color(1, 1, 1, 0.08f);
            selected = index;
            if (index >= 0) holders[index].Find("Handle").GetComponent<Image>().color = new Color(1f, 0.9f, 0.2f, 0.35f);
        }

        void Save(int index)
        {
            var offset = holders[index].anchoredPosition - defaults[index];
            if (lefty) offset.x = -offset.x;
            Settings.SetLayout(holderIds[index], offset, holders[index].localScale.x);
        }

        void Resize(float step)
        {
            if (selected < 0) return;
            float scale = Mathf.Clamp(holders[selected].localScale.x + step, 0.6f, 1.6f);
            holders[selected].localScale = Vector3.one * scale;
            Save(selected);
        }

        void BuildEditor(Action done)
        {
            var box = UI.Rect("Toolbar", Root.transform, Top, new Vector2(0, -20), new Vector2(1500, 210));
            UI.Image(box, UI.Panel, null, true);
            LocLabel.Create(box, "edit_hint", 34, Top, new Vector2(0, -10), new Vector2(1440, 70));
            void Tool(string key, float x, Color color, Action click)
                => UI.Button(box, key, new Vector2(0.5f, 0), new Vector2(x, 15), new Vector2(330, 95), color, click);
            Tool("smaller", -540, UI.Purple, () => Resize(-0.1f));
            Tool("bigger", -180, UI.Purple, () => Resize(0.1f));
            Tool("reset", 180, UI.Red, () =>
            {
                for (int i = 0; i < holders.Count; i++)
                {
                    holders[i].anchoredPosition = defaults[i];
                    holders[i].localScale = Vector3.one;
                    Settings.SetLayout(holderIds[i], Vector2.zero, 1);
                }
            });
            Tool("done", 540, UI.Blue, done);
        }

        // ---------------------------------------------------------------- status

        void BuildStatus(Action pause)
        {
            bars[0] = BuildBar(TopLeft, 1, UI.Cyan);
            bars[1] = BuildBar(TopRight, -1, UI.Red);
            timer = UI.Label(Root.transform, "", 56, Top, new Vector2(0, -20), new Vector2(200, 70));

            var rect = UI.Rect("Pause", Root.transform, Top, new Vector2(0, -105), new Vector2(90, 80));
            var back = UI.Image(rect, UI.Panel, null, true);
            var button = rect.gameObject.AddComponent<Button>();
            button.targetGraphic = back;
            button.onClick.AddListener(() => { Audio.Click(); pause(); });
            UI.Image(UI.Rect("Icon", rect, Middle, Vector2.zero, new Vector2(54, 54)), Color.white, UI.Icon("pause"));

            comboRoot = UI.Rect("Combo", Root.transform, new Vector2(0, 0.5f), new Vector2(60, 170), new Vector2(520, 80));
            comboNumber = UI.Label(comboRoot, "", 70, new Vector2(0, 0.5f), Vector2.zero, new Vector2(110, 90), TextAnchor.MiddleLeft);
            comboNumber.color = new Color(1f, 0.85f, 0.25f);
            comboText = LocLabel.Create(comboRoot, "msg_combo", 44, new Vector2(0, 0.5f), new Vector2(115, 0), new Vector2(400, 80),
                                        TextAnchor.MiddleLeft);
            comboRoot.gameObject.SetActive(false);

            message = LocLabel.Create(Root.transform, "", 110, Middle, new Vector2(0, 140), new Vector2(1500, 190));
            fps = UI.Label(Root.transform, "", 26, TopLeft, new Vector2(40, -190), new Vector2(420, 34), TextAnchor.MiddleLeft);
            clock = UI.Label(Root.transform, "", 26, TopRight, new Vector2(-40, -190), new Vector2(420, 34), TextAnchor.MiddleRight);

            clashRoot = UI.Rect("Clash", Root.transform, Middle, new Vector2(0, 300), new Vector2(1000, 150));
            LocLabel.Create(clashRoot, "msg_clash", 46, Top, Vector2.zero, new Vector2(1000, 90));
            var track = UI.Rect("Track", clashRoot, new Vector2(0.5f, 0), Vector2.zero, new Vector2(800, 40));
            UI.Image(track, UI.Red);
            clashFill = UI.Rect("Fill", track, new Vector2(0, 0.5f), Vector2.zero, new Vector2(800, 40));
            UI.Image(clashFill, UI.Cyan);
            clashRoot.gameObject.SetActive(false);

            waitRoot = UI.Rect("Waiting", Root.transform, Middle, new Vector2(0, -20), new Vector2(1300, 200));
            UI.Image(waitRoot, UI.Panel);
            LocLabel.Create(waitRoot, "reconnecting", 44, Middle, new Vector2(0, 30), new Vector2(1260, 90));
            waitSeconds = UI.Label(waitRoot, "", 40, Middle, new Vector2(0, -55), new Vector2(300, 60));
            waitRoot.gameObject.SetActive(false);

            arrow = UI.Rect("Offscreen Arrow", Root.transform, Middle, Vector2.zero, new Vector2(110, 110));
            UI.Image(arrow, UI.Red, UI.Icon("arrow"));
        }

        Bar BuildBar(Vector2 anchor, float direction, Color color)
        {
            var bar = new Bar();
            var portrait = UI.Rect("Portrait", Root.transform, anchor, new Vector2(direction * 30, -25), new Vector2(120, 120));
            UI.Image(portrait, UI.Purple);
            bar.Picture = UI.Rect("Picture", portrait, Middle, Vector2.zero, new Vector2(110, 110)).gameObject.AddComponent<RawImage>();
            bar.Picture.raycastTarget = false;

            var back = UI.Rect("Health", Root.transform, anchor, new Vector2(direction * 165, -55), new Vector2(560, 46));
            UI.Image(back, UI.Panel);
            RectTransform Strip(RectTransform parent, float width, float height, Color c)
            {
                var strip = UI.Rect("Strip", parent, new Vector2(anchor.x, 0.5f), new Vector2(direction * 4, 0), new Vector2(width, height));
                UI.Image(strip, c);
                return strip;
            }
            bar.Trail = Strip(back, 552, 38, new Color(1f, 0.85f, 0.35f));
            bar.Fill = Strip(back, 552, 38, color);
            bar.Value = UI.Label(back, "100", 30, Middle, Vector2.zero, new Vector2(560, 46));

            var energyBack = UI.Rect("Energy", Root.transform, anchor, new Vector2(direction * 165, -108), new Vector2(420, 20));
            UI.Image(energyBack, UI.Panel);
            bar.EnergyFill = Strip(energyBack, 412, 14, UI.Purple);

            bar.Name = UI.Label(Root.transform, "", 30, anchor, new Vector2(direction * 165, -132), new Vector2(520, 40),
                                direction > 0 ? TextAnchor.MiddleLeft : TextAnchor.MiddleRight);
            return bar;
        }

        /// <summary>Side 0 is always the local player.</summary>
        public void SetFighter(int side, CharacterDef def, string playerName)
        {
            var bar = bars[side];
            bar.Name.text = string.IsNullOrEmpty(playerName) ? def.Name : def.Name + "  (" + playerName + ")";
            bar.Picture.texture = Resources.Load<Texture2D>($"Fighters/{def.Id}/portrait");
            bar.TrailAmount = 1;
            message.Set("");
            messageTime = 0;
        }

        /// <summary>Copies joystick and held buttons into the input. Joystick directions follow the camera.</summary>
        public void ReadControls(InputState input, Transform arena, Camera camera)
        {
            var stick = Vector2.ClampMagnitude(Stick.Value * Settings.Sensitivity, 1);
            var forward = arena.InverseTransformDirection(camera.transform.forward);
            forward.y = 0;
            if (forward.sqrMagnitude < 0.01f)
            {
                forward = arena.InverseTransformDirection(camera.transform.up);
                forward.y = 0;
            }
            forward.Normalize();
            var right = Vector3.Cross(Vector3.up, forward);
            var move = right * stick.x + forward * stick.y;
            input.Move = new Vec3(move.x, 0, move.z);
            input.Vertical = (up.Held ? 1 : 0) - (down.Held ? 1 : 0);
            input.Held = (block.Held ? Held.Block : 0) | (charge.Held ? Held.Charge : 0)
                       | (shield.Held ? Held.Shield : 0) | (Settings.LockOn ? 0 : Held.FreeLook);
        }

        public void Message(string key, float seconds)
        {
            message.Set(key);
            messageTime = seconds;
        }

        /// <summary>A number or word that floats up from a point in the world.</summary>
        public void Damage(Vector3 world, int amount, Color color)
        {
            var rect = Float(world);
            UI.Label(rect, amount.ToString(), 56, Middle, Vector2.zero, new Vector2(300, 80)).color = color;
        }

        public void Say(Vector3 world, string key, Color color)
        {
            var rect = Float(world);
            LocLabel.Create(rect, key, 52, Middle, Vector2.zero, new Vector2(460, 90)).Color = color;
        }

        RectTransform Float(Vector3 world)
        {
            var rect = UI.Rect("Floater", Root.transform, Vector2.zero, Vector2.zero, new Vector2(10, 10));
            rect.pivot = Middle;
            var group = rect.gameObject.AddComponent<CanvasGroup>();
            group.blocksRaycasts = false;
            group.alpha = 0;
            floaters.Add(new Floater { Rect = rect, Group = group, Life = 0.9f, World = world });
            return rect;
        }

        /// <param name="ping">Milliseconds in friend mode, negative against the bot.</param>
        /// <param name="waiting">Seconds left to reconnect, or negative when the link is fine.</param>
        public void Refresh(Match match, int local, Camera camera, Vector3 opponentWorld, float ping, float waiting, float dt)
        {
            for (int side = 0; side < 2; side++)
            {
                var f = match.Fighters[side == 0 ? local : 1 - local];
                var bar = bars[side];
                float amount = Mathf.Clamp01(f.Health / Rules.MaxHealth);
                bar.TrailAmount = Mathf.Max(amount, Mathf.MoveTowards(bar.TrailAmount, amount, dt * 0.35f));
                bar.Fill.localScale = new Vector3(amount, 1, 1);
                bar.Trail.localScale = new Vector3(bar.TrailAmount, 1, 1);
                bar.Value.text = Mathf.CeilToInt(f.Health).ToString();
                bar.EnergyFill.localScale = new Vector3(Mathf.Clamp01(f.Energy / Rules.MaxEnergy), 1, 1);
            }

            var me = match.Fighters[local];
            timer.text = Mathf.CeilToInt(match.TimeLeft).ToString();
            comboRoot.gameObject.SetActive(me.Combo > 1);
            if (me.Combo > 1) comboNumber.text = me.Combo.ToString();
            comboText.Set("msg_combo");
            fly.Caption.Set(me.Flying ? "btn_land" : "btn_fly");
            fly.IconImage.sprite = UI.Icon(me.Flying ? "land" : "fly");
            fps.text = Settings.ShowFps ? Mathf.RoundToInt(Settings.Fps) + " FPS" : "";
            clock.text = ping >= 0 ? "PING " + Mathf.RoundToInt(ping) + " ms" : "";

            foreach (var pair in attacks)
            {
                var def = Attacks.Get(pair.Key);
                float wait = def.Cooldown > 0 ? match.CooldownLeft(local, pair.Key) / def.Cooldown : 0;
                if (def.EnergyCost > 0 && me.Energy < def.EnergyCost) wait = Mathf.Max(wait, 1 - me.Energy / def.EnergyCost);
                pair.Value.Cooldown.fillAmount = Mathf.Clamp01(wait);
            }
            boost.Cooldown.fillAmount = me.BoostCooldown / Rules.BoostCooldown;

            clashRoot.gameObject.SetActive(match.Clashing);
            if (match.Clashing)
            {
                float mine = local == 0 ? match.ClashBalance : -match.ClashBalance;
                clashFill.localScale = new Vector3(Mathf.Clamp01(0.5f + mine * 0.5f), 1, 1);
            }

            waitRoot.gameObject.SetActive(waiting >= 0);
            if (waiting >= 0) waitSeconds.text = waiting > 0 ? Mathf.CeilToInt(waiting).ToString() : "";

            messageTime -= dt;
            if (messageTime <= 0) message.Set("");

            for (int i = floaters.Count - 1; i >= 0; i--)
            {
                var floater = floaters[i];
                floater.Life -= dt;
                if (floater.Life <= 0)
                {
                    UnityEngine.Object.Destroy(floater.Rect.gameObject);
                    floaters.RemoveAt(i);
                    continue;
                }
                var screen = camera.WorldToScreenPoint(floater.World);
                floater.Group.alpha = screen.z > 0 ? Mathf.Clamp01(floater.Life * 2) : 0;
                floater.Rect.position = new Vector3(screen.x, screen.y + (0.9f - floater.Life) * 120, 0);
            }

            PointAt(camera, opponentWorld);
        }

        void PointAt(Camera camera, Vector3 world)
        {
            var view = camera.WorldToViewportPoint(world);
            bool visible = view.z > 0 && view.x > 0 && view.x < 1 && view.y > 0 && view.y < 1;
            arrow.gameObject.SetActive(!visible);
            if (visible) return;
            var local = camera.transform.InverseTransformPoint(world);
            var direction = new Vector2(local.x, local.y);
            if (direction.sqrMagnitude < 0.0001f) direction = Vector2.down;
            direction.Normalize();
            var half = ((RectTransform)Root.transform).rect.size * 0.38f;
            arrow.anchoredPosition = Vector2.Scale(direction, half);
            arrow.localRotation = Quaternion.Euler(0, 0, Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg - 90);
        }
    }

    /// <summary>Drag handle shown over a control in the layout editor.</summary>
    public class LayoutHandle : MonoBehaviour, IPointerDownHandler, IDragHandler, IPointerUpHandler
    {
        public Action Selected, Released;
        public Action<Vector2> Dragged;

        public void OnPointerDown(PointerEventData e) => Selected();
        public void OnDrag(PointerEventData e) => Dragged(e.delta);
        public void OnPointerUp(PointerEventData e) => Released();
    }
}
