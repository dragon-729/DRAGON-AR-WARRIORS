using DAW.Core;
using UnityEngine;
using UnityEngine.UI;
using EventType = DAW.Core.EventType;

namespace DAW.Game
{
    public partial class GameApp
    {
        Hud hud;
        Tutorial tutorial;
        Match match;
        BotAI bot;
        readonly InputState idle = new InputState();
        readonly FighterView[] views = new FighterView[2];
        float accumulator, resultDelay;
        int lastEvent;
        bool announcedFight;

        LocLabel placingHint;
        Button placeButton;

        int Local => net != null ? net.LocalIndex : 0;

        // ---------------------------------------------------------------- placing

        void Placing()
        {
            stage.UseMarker = UseMarker;
            stage.Unplace();     // choosing a new spot always starts from scratch
            if (net?.Guest != null && match == null) net.Guest.Ready = false;
            var p = NewPanel(Color.clear);
            var box = UI.Rect("Hint", p, new Vector2(0.5f, 1), new Vector2(0, -40), new Vector2(1600, 170));
            UI.Image(box, UI.Panel);
            placingHint = LocLabel.Create(box, stage.StatusKey, 40, Mid, Vector2.zero, new Vector2(1540, 150));
            placeButton = UI.Button(p, "place_arena", new Vector2(0.5f, 0), new Vector2(0, 60), new Vector2(620, 140), UI.Blue, PlaceArena, 46);
            BackButton(p, LeavePlacing);
        }

        void UpdatePlacing()
        {
            placingHint.Set(stage.StatusKey);
            placeButton.interactable = stage.HasReticle && !stage.Unsupported;
        }

        void PlaceArena()
        {
            if (!stage.Place(Settings.SizeScales[Settings.Size], mode == Mode.Guest)) return;
            if (match != null)
            {
                ShowBoundary();
                Show(match.Phase == MatchPhase.Over ? Page.Result : Page.Fight);
            }
            else if (mode == Mode.Host) Show(Page.HostLobby);
            else if (mode == Mode.Guest) Show(Page.GuestLobby);
            else BeginFight(NewBotMatch());
        }

        void LeavePlacing()
        {
            if (match != null) Show(Page.Pause);
            else if (mode == Mode.Host) Show(Page.HostLobby);
            else if (mode == Mode.Guest) Show(Page.GuestLobby);
            else Show(mode == Mode.Tutorial ? Page.Menu : Page.BotSetup);
        }

        void ShowBoundary()
        {
            float radius = match.ArenaRadius;
            stage.ArenaRadius = radius;
            boundary.transform.localScale = new Vector3(radius, radius, radius);
            boundary.widthMultiplier = 0.04f * Settings.SizeScales[Settings.Size];
            boundary.gameObject.SetActive(true);
        }

        // ---------------------------------------------------------------- start and end

        Match NewBotMatch()
        {
            int mine = Settings.Fighter % Characters.All.Length;
            int theirs = (mine + 1) % Characters.All.Length;
            bot = new BotAI(1, Settings.Difficulty);
            var next = new Match(mine, theirs) { ArenaRadius = Settings.ArenaRadii[Settings.Arena] };
            if (mode == Mode.Tutorial)
            {
                next.Countdown = 0.1f;
                next.ArenaRadius = Settings.ArenaRadii[0];
            }
            return next;
        }

        void BeginFight(Match next)
        {
            ClearFighters();
            match = next;
            lastEvent = 0;
            accumulator = 0;
            resultDelay = 0;
            announcedFight = false;

            for (int i = 0; i < 2; i++)
            {
                views[i] = FighterView.Create(match.Fighters[i].Def, stage.Content, effects);
                views[i].Index = i;
                views[i].transform.localPosition = ToUnity(match.Fighters[i].Position);
            }
            for (int i = 0; i < 2; i++) views[i].Bind(match.Fighters[i], match.Fighters[1 - i], views[1 - i]);
            ShowBoundary();

            string rival = net == null ? "BOT" : net.Host != null ? net.Host.GuestName : net.Guest.HostName;
            hud = new Hud(canvas.transform, input, Tapped, () => Show(Page.Pause));
            hud.SetFighter(0, match.Fighters[Local].Def, "");
            hud.SetFighter(1, match.Fighters[1 - Local].Def, rival);
            if (mode == Mode.Tutorial) tutorial = new Tutorial(canvas.transform, FinishTutorial);
            else
            {
                hud.Message("msg_ready", 2.9f);
                Audio.Play("say_ready");
            }
            Show(stage.Placed ? Page.Fight : Page.Placing);
        }

        void ClearFighters()
        {
            for (int i = 0; i < 2; i++)
            {
                if (views[i] != null)
                {
                    views[i].gameObject.SetActive(false);
                    Destroy(views[i].gameObject);
                }
                views[i] = null;
            }
            effects.Clear();
            if (hud != null) Destroy(hud.Root);
            hud = null;
            tutorial?.Destroy();
            tutorial = null;
        }

        /// <summary>Removes the fight but leaves the arena where it is.</summary>
        void EndFight()
        {
            ClearFighters();
            boundary.gameObject.SetActive(false);
            match = null;
        }

        /// <summary>Leave the current match from the pause or result page.</summary>
        void ExitMatch()
        {
            if (mode == Mode.Host)
            {
                EndFight();
                net.Host.LeaveMatch();
                Show(Page.HostLobby);
            }
            else if (mode == Mode.Guest) LeaveFriend(Page.FriendMenu);
            else
            {
                EndFight();
                stage.Unplace();
                Show(Page.Menu);
            }
        }

        void Restart()
        {
            if (mode == Mode.Tutorial || mode == Mode.Bot) BeginFight(NewBotMatch());
        }

        void FinishTutorial()
        {
            Settings.TutorialDone = true;
            ExitMatch();
        }

        // ---------------------------------------------------------------- pause and result

        void PausePage()
        {
            var p = NewPanel(UI.Panel);
            Title(p, "paused", 310, 90);
            Item(p, "resume", 0, 140, 620, UI.Blue, () => Show(Page.Fight));
            if (!Networked) Item(p, "restart", 0, 20, 620, UI.Purple, Restart);
            Item(p, "move_arena", 0, -100, 620, UI.Purple, () => Show(Page.Placing));
            Item(p, "exit_match", 0, -220, 620, UI.Red, ExitMatch);
        }

        void ResultPage()
        {
            var p = NewPanel(new Color(0, 0, 0, 0.45f));
            int winner = match.Winner;
            string title = winner == Local ? "victory" : winner < 0 ? "draw" : "defeat";
            LocLabel.Create(p, title, 160, Mid, new Vector2(0, 270), new Vector2(1500, 240)).Color = winner == Local ? UI.Cyan : UI.Red;
            Item(p, "rematch", -330, -260, 560, UI.Blue, () =>
            {
                if (Networked)
                {
                    net.RequestRematch();
                    LocLabel.Create(p, "waiting_rematch", 40, Mid, new Vector2(0, -120), new Vector2(1500, 80));
                }
                else Restart();
            });
            Item(p, "exit_match", 330, -260, 560, UI.Purple, ExitMatch);
        }

        // ---------------------------------------------------------------- every frame

        static Vector3 ToUnity(Vec3 v) => new Vector3(v.x, v.y, v.z);

        static Color Aura(FighterState f) => new Color(f.Def.AuraR, f.Def.AuraG, f.Def.AuraB);

        /// <summary>Joystick and held buttons; released whenever the HUD is not on screen.</summary>
        void UpdateControls()
        {
            if (page == Page.Fight && hud != null && match != null)
            {
                hud.ReadControls(input, stage.Arena, stage.Camera);
                return;
            }
            // Press counters must never be reset, only the continuous controls.
            input.Move = Vec3.Zero;
            input.Vertical = 0;
            input.Held = Held.None;
        }

        void Tapped(Vector2 point)
        {
            if (match == null) return;
            var me = match.Fighters[Local];
            // Tapping the marker again cancels the movement.
            if (me.HasDestination && Vector2.Distance(point, stage.Camera.WorldToScreenPoint(stage.Arena.TransformPoint(ToUnity(me.Destination)))) < Screen.width * 0.04f)
            {
                input.Trigger(Press.CancelTap);
                return;
            }
            if (stage.TryTapTarget(point, ToUnity(me.Position), out var local))
                input.TapTo(new Vec3(local.x, local.y, local.z));
        }

        void UpdateFight()
        {
            if (match == null) return;

            // Against the bot the game stops whenever another page is open; a friend's fight goes on.
            if (!Networked && (page == Page.Fight || page == Page.Result))
            {
                accumulator = Mathf.Min(accumulator + Time.deltaTime, Rules.Tick * 6);
                while (accumulator >= Rules.Tick)
                {
                    accumulator -= Rules.Tick;
                    match.Step(input, mode == Mode.Tutorial ? idle : bot.Think(match, Rules.Tick));
                    HandleEvents();
                }
            }
            HandleEvents();

            if (!announcedFight && match.Phase == MatchPhase.Fighting)
            {
                announcedFight = true;
                if (mode != Mode.Tutorial)
                {
                    hud.Message("msg_fight", 1f);
                    Audio.Play("say_fight");
                }
            }

            if (match.Phase == MatchPhase.Over && page == Page.Fight)
            {
                resultDelay += Time.deltaTime;
                if (resultDelay > 2.2f)
                {
                    Audio.Play(match.Winner == Local ? "say_victory" : match.Winner < 0 ? "say_draw" : "say_defeat");
                    Show(Page.Result);
                }
            }
            if (match.Phase != MatchPhase.Over) resultDelay = 0;

            if (!stage.Placed)
            {
                if (page == Page.Fight) Show(Page.Placing);
                return;
            }
            UpdateBeams();
            effects.SyncProjectiles(match.Projectiles, match);
            var me = match.Fighters[Local];
            effects.Destination(me.HasDestination, ToUnity(me.Destination));

            float waiting = -1;
            if (net != null && net.Interrupted) waiting = net.Host != null ? net.Host.ReconnectLeft : 0;
            hud.Refresh(match, Local, stage.Camera, views[1 - Local].transform.TransformPoint(Vector3.up),
                        net != null ? net.Ping : -1, waiting, Time.deltaTime);

            if (page != Page.Fight) return;
            if (stage.StatusKey != "") hud.Message(stage.StatusKey, 0.2f);   // tracking lost
            tutorial?.Update(match, Time.deltaTime);
        }

        void UpdateBeams()
        {
            bool clash = match.Clashing;
            var c0 = match.Fighters[0].Center;
            var c1 = match.Fighters[1].Center;
            var meeting = Vec3.Lerp(c0, c1, 0.5f + match.ClashBalance * 0.38f);

            for (int i = 0; i < 2; i++)
            {
                var f = match.Fighters[i];
                views[i].Clashing = clash;
                Vec3 from, to;
                float radius;
                if (clash)
                {
                    var toward = (meeting - f.Center).Normalized;
                    from = f.Center + toward * 0.6f;
                    to = meeting;
                    radius = 0.4f;
                }
                else if (match.Phase == MatchPhase.Fighting && Match.TryGetBeam(f, match.Fighters[1 - i], out var start, out float length, out radius))
                {
                    var direction = match.BeamDirection(i);
                    from = start + direction * 0.65f;
                    to = start + direction * length;
                }
                else
                {
                    effects.SetBeam(i, false, Vector3.zero, Vector3.zero, Color.white, 1);
                    continue;
                }
                effects.SetBeam(i, true, stage.Content.TransformPoint(ToUnity(from)), stage.Content.TransformPoint(ToUnity(to)),
                                Aura(f), radius * 1.8f);
            }
            effects.Clash(clash, stage.Content.TransformPoint(ToUnity(meeting)), 1.3f * stage.Arena.localScale.x);
        }

        void HandleEvents()
        {
            foreach (var e in match.Events)
            {
                if (e.Sequence <= lastEvent) continue;
                lastEvent = e.Sequence;
                if (stage.Placed) React(e);
            }
        }

        void React(GameEvent e)
        {
            var actor = views[e.Actor];
            var fighter = match.Fighters[e.Actor];
            var at = ToUnity(e.Position);
            var world = stage.Content.TransformPoint(at);
            var colour = Aura(fighter);
            var def = Attacks.Get(e.Attack < AttackId.Count ? e.Attack : AttackId.None);

            switch (e.Type)
            {
                case EventType.Swing:
                    actor.Play("swing", 0.7f);
                    break;

                case EventType.Hit:
                {
                    int victim = 1 - e.Actor;
                    bool beam = def.Kind == AttackKind.Beam;
                    bool kick = e.Attack == AttackId.LeftKick || e.Attack == AttackId.RightKick
                                || e.Attack == AttackId.HeavyKick || e.Attack == AttackId.ComboFinisher;
                    views[victim].OnHit(def.Heavy);
                    if (!beam)
                    {
                        float stop = def.Heavy ? Rules.HitStopHeavy : Rules.HitStopLight;
                        views[0].Freeze(stop);
                        views[1].Freeze(stop);
                        if (def.Kind == AttackKind.Melee) views[victim].Play(kick ? "kick" : "punch");
                        if (def.Heavy) views[victim].Play("hitheavy");
                        hud.Damage(world, Mathf.Max(1, Mathf.RoundToInt(e.Value)), victim == Local ? UI.Red : Color.white);
                    }
                    effects.Burst(at, new Color(1f, 0.8f, 0.4f), beam ? 3 : def.Heavy ? 24 : 12);
                    if (def.Heavy) stage.Shake(0.05f);
                    if (def.Heavy && !beam && victim == Local) Audio.Vibrate(70);
                    break;
                }

                case EventType.Blocked:
                    actor.Play("block");
                    effects.Burst(at, UI.Cyan, 8);
                    break;

                case EventType.Counter:
                    actor.Play("block");
                    actor.OneShot("counter", 0.5f);
                    hud.Say(world, "msg_counter", UI.Cyan);
                    break;

                case EventType.Dodged:
                    hud.Say(world, "msg_dodge", UI.Cyan);
                    break;

                case EventType.Fire:
                    actor.Play(e.Attack == AttackId.Ultimate ? "ultimate" : "fire");
                    effects.Flash(at, colour, 0.3f, e.Attack == AttackId.Ultimate ? 3f : 1.1f);
                    if (e.Attack == AttackId.Ultimate) stage.Shake(0.08f);
                    break;

                case EventType.Explode:
                    PlayAt("explosion", world, 0.9f);
                    effects.Flash(at, colour, 0.3f, 1.2f + e.Value * 2f, 0.4f);
                    effects.Burst(at, colour, 30, true);
                    stage.Shake(0.04f);
                    break;

                case EventType.Burst:
                    actor.Play("shockwave");
                    effects.Wave(at + Vector3.down * 0.8f, colour, e.Value);
                    effects.Flash(at, colour, 0.5f, e.Value);
                    stage.Shake(0.07f);
                    break;

                case EventType.Boost:
                    actor.Play("boost");
                    effects.Burst(at, colour, 14);
                    break;

                case EventType.Dash:
                    actor.Play("dash");
                    effects.Burst(at, colour, 10);
                    break;

                case EventType.Aura:
                    actor.Play("aura");
                    effects.Flash(at, colour, 0.5f, 2.6f, 0.5f);
                    break;

                case EventType.TakeOff:
                    actor.Play("takeoff");
                    actor.OneShot("takeoff", 0.4f);
                    effects.Burst(new Vector3(at.x, 0.05f, at.z), new Color(0.7f, 0.65f, 0.55f, 0.6f), 12, true);
                    break;

                case EventType.Land:
                    actor.Play("land");
                    actor.OneShot("land", 0.35f);
                    effects.Burst(new Vector3(at.x, 0.05f, at.z), new Color(0.7f, 0.65f, 0.55f, 0.6f), 16, true);
                    break;

                case EventType.Clash:
                    PlayAt("clash", world, 1f);
                    break;

                case EventType.ClashEnd:
                    PlayAt("explosion", world, 1f);
                    effects.Flash(at, Color.white, 0.5f, 3.5f, 0.45f);
                    effects.Burst(at, colour, 40, true);
                    stage.Shake(0.09f);
                    break;

                case EventType.KO:
                    hud.Message("msg_ko", 2f);
                    Audio.Play("ko");
                    Audio.Play("say_ko");
                    Audio.Vibrate(200);
                    break;

                case EventType.TimeUp:
                    hud.Message("msg_timeup", 2f);
                    Audio.Play("say_timeup");
                    break;
            }
        }

        static void PlayAt(string sound, Vector3 world, float volume)
        {
            var clip = Audio.Clip(sound);
            if (clip != null) AudioSource.PlayClipAtPoint(clip, world, volume * Settings.EffectsVolume);
        }
    }
}
