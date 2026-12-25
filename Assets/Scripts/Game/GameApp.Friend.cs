using System.Linq;
using DAW.Core;
using DAW.Core.Net;
using UnityEngine;
using UnityEngine.UI;

namespace DAW.Game
{
    public partial class GameApp
    {
        NetPlay net;
        bool online;

        // Parts of the current lobby page that change while it is open.
        LocLabel statusLabel;
        Button startButton, readyButton, lobbyPlaceButton;
        RectTransform roomList;
        InputField codeField;
        string shownRooms;
        HostState shownHostState;
        int shownHostCharacter;

        bool Networked => mode == Mode.Host || mode == Mode.Guest;

        void ClearPageReferences()
        {
            statusLabel = null;
            startButton = readyButton = lobbyPlaceButton = null;
            roomList = null;
            codeField = null;
            shownRooms = null;
            placeButton = null;
            placingHint = null;
        }

        void CloseNetwork()
        {
            net?.Dispose();
            net = null;
        }

        /// <summary>Ends friend mode completely.</summary>
        void LeaveFriend(Page then)
        {
            EndFight();
            stage.Unplace();
            CloseNetwork();
            mode = Mode.Bot;
            Show(then);
        }

        void FriendMenu()
        {
            mode = Mode.Bot;
            CloseNetwork();
            var p = NewPanel(UI.Panel);
            Title(p, "menu_friend");
            LocLabel.Create(p, online ? "online_help" : "friend_help", 36, Mid, new Vector2(0, 310), new Vector2(1600, 80));

            Item(p, online ? "net_online" : "net_local", 0, 200, 700, UI.Purple, () => { online = !online; Show(Page.FriendMenu); });
            if (online)
            {
                LocLabel.Create(p, "server_address", 34, Mid, new Vector2(-560, 70), new Vector2(380, 60), TextAnchor.MiddleRight);
                var field = UI.Input(p, Mid, new Vector2(40, 70), new Vector2(760, 90), Settings.Relay, 80);
                field.onEndEdit.AddListener(text => Settings.Relay = text.Trim());
            }
            else
            {
                Item(p, Settings.Marker ? "marker_on" : "marker_off", 0, 70, 700, UI.Purple,
                     () => { Settings.Marker = !Settings.Marker; Show(Page.FriendMenu); });
            }

            UI.Button(p, "host_room", Mid, new Vector2(-370, -130), new Vector2(660, 150), UI.Blue, CreateRoom, 46);
            UI.Button(p, "join_room", Mid, new Vector2(370, -130), new Vector2(660, 150), UI.Blue, () =>
            {
                mode = Mode.Guest;
                Show(Page.Join);
            }, 46);
            BackButton(p, () => Show(Page.Menu));
        }

        bool UseMarker => Networked && !online && Settings.Marker;

        // ---------------------------------------------------------------- host

        void CreateRoom()
        {
            net = NetPlay.CreateHost(online, Settings.Fighter);
            if (net == null)
            {
                Notice("err_start");
                return;
            }
            net.Host.ArenaRadius = Settings.ArenaRadii[Settings.Arena];
            mode = Mode.Host;
            Show(Page.HostLobby);
        }

        void HostLobby()
        {
            var p = NewPanel(UI.Panel);
            var host = net.Host;
            shownHostState = host.State;

            LocLabel.Create(p, "room_code", 40, Mid, new Vector2(0, 450), new Vector2(600, 60));
            UI.Label(p, host.RoomCode, 120, Mid, new Vector2(0, 360), new Vector2(900, 140)).color = UI.Cyan;
            if (!net.Online)
            {
                LocLabel.Create(p, "your_address", 30, Mid, new Vector2(-260, 265), new Vector2(380, 50), TextAnchor.MiddleRight);
                UI.Label(p, NetPlay.MyAddresses(), 34, Mid, new Vector2(330, 265), new Vector2(760, 50), TextAnchor.MiddleLeft);
            }

            statusLabel = LocLabel.Create(p, HostStatus(), 46, Mid, new Vector2(0, 170), new Vector2(1500, 90));
            if (host.GuestName != null) UI.Label(p, host.GuestName, 30, Mid, new Vector2(0, 105), new Vector2(900, 44));

            Cycle(p, Settings.ArenaKeys, Settings.Arena, -370, 0, 660, v =>
            {
                Settings.Arena = v;
                host.ArenaRadius = Settings.ArenaRadii[v];
                Show(Page.HostLobby);
            });
            Cycle(p, Settings.SizeKeys, Settings.Size, 370, 0, 660, v =>
            {
                Settings.Size = v;
                stage.Unplace();      // the size is applied when the arena is placed
                Show(Page.HostLobby);
            });
            FighterSwitch(p, -370, -130, host.Character, next =>
            {
                host.Character = next;
                Show(Page.HostLobby);
            });
            lobbyPlaceButton = Item(p, "place_arena", 370, -130, 660, stage.Placed ? UI.Panel : UI.Blue, () => Show(Page.Placing));
            startButton = UI.Button(p, "start_fight", Mid, new Vector2(0, -300), new Vector2(700, 150), UI.Blue,
                                    () => net?.Host.StartMatch(), 52);
            startButton.interactable = host.CanStart && stage.Placed;
            BackButton(p, () => LeaveFriend(Page.FriendMenu));
        }

        string HostStatus()
            => net.Host.GuestName == null ? "waiting_friend" : net.Host.GuestReady ? "friend_ready" : "friend_joined";

        void FighterSwitch(Transform parent, float x, float y, int character, System.Action<int> changed)
        {
            var button = Item(parent, "", x, y, 660, UI.Purple, () =>
            {
                Settings.Fighter = (character + 1) % Characters.All.Length;
                changed(Settings.Fighter);
            });
            UI.Label(button.transform, "< " + Characters.Get(character).Name + " >", 40, Mid, Vector2.zero, new Vector2(600, 80));
        }

        // ---------------------------------------------------------------- guest

        void JoinPage()
        {
            var p = NewPanel(UI.Panel);
            Title(p, "join_room", 440, 60);

            if (!online)
            {
                if (net == null) net = NetPlay.Search(Settings.Fighter);
                statusLabel = LocLabel.Create(p, "searching", 36, Mid, new Vector2(0, 340), new Vector2(1500, 70));
                roomList = UI.Rect("Rooms", p, Mid, new Vector2(0, 120), new Vector2(1200, 340));
            }
            else statusLabel = LocLabel.Create(p, "online_help", 36, Mid, new Vector2(0, 300), new Vector2(1600, 80));

            LocLabel.Create(p, "room_code", 34, Mid, new Vector2(-580, -110), new Vector2(340, 60), TextAnchor.MiddleRight);
            codeField = UI.Input(p, Mid, new Vector2(-190, -110), new Vector2(380, 90), "", 6);

            InputField address = null;
            if (!online)
            {
                LocLabel.Create(p, "host_address", 30, Mid, new Vector2(-560, -230), new Vector2(520, 60), TextAnchor.MiddleRight);
                address = UI.Input(p, Mid, new Vector2(20, -230), new Vector2(600, 90), "", 40);
            }
            else
            {
                LocLabel.Create(p, "server_address", 30, Mid, new Vector2(-560, -230), new Vector2(520, 60), TextAnchor.MiddleRight);
                var server = UI.Input(p, Mid, new Vector2(20, -230), new Vector2(600, 90), Settings.Relay, 80);
                server.onEndEdit.AddListener(text => Settings.Relay = text.Trim());
            }

            Item(p, "connect", 560, -170, 340, UI.Blue, () =>
            {
                string code = codeField.text.Trim().ToUpperInvariant();
                if (online)
                {
                    CloseNetwork();
                    net = NetPlay.JoinOnline(code, Settings.Fighter);
                    if (net == null) Notice("err_start");
                }
                else if (net != null && NetPlay.TryResolve(address.text, out var endpoint, Wire.Port))
                    net.Guest.Join(endpoint, code);
                else Notice("err_start");
            });
            BackButton(p, () => LeaveFriend(Page.FriendMenu));
        }

        void ListRooms()
        {
            if (roomList == null || net == null) return;
            var rooms = net.Guest.Rooms.Where(r => r.Open).Take(3).ToArray();
            string signature = string.Join("|", rooms.Select(r => r.Code + r.Host));
            if (signature == shownRooms) return;
            shownRooms = signature;
            foreach (Transform child in roomList) Destroy(child.gameObject);
            for (int i = 0; i < rooms.Length; i++)
            {
                var room = rooms[i];
                var button = UI.Button(roomList, "", new Vector2(0.5f, 1), new Vector2(0, -i * 115), new Vector2(1100, 100),
                                       UI.Blue, () => net?.Guest.Join(room.Address, room.Code));
                UI.Label(button.transform, room.Host + "    " + room.Code, 44, Mid, Vector2.zero, new Vector2(1060, 80));
            }
        }

        void GuestLobby()
        {
            var p = NewPanel(UI.Panel);
            var guest = net.Guest;
            shownHostCharacter = guest.HostCharacter;
            Title(p, "menu_friend");
            UI.Label(p, guest.HostName + "  -  " + Characters.Get(guest.HostCharacter).Name, 44, Mid,
                     new Vector2(0, 270), new Vector2(1400, 70));
            statusLabel = LocLabel.Create(p, guest.Ready ? "waiting_host" : stage.Placed ? "ready_off" : "st_move", 38, Mid,
                                          new Vector2(0, 170), new Vector2(1500, 80));
            if (!stage.Placed) statusLabel.Set("place_arena");

            Cycle(p, Settings.SizeKeys, Settings.Size, -370, 20, 660, v =>
            {
                Settings.Size = v;
                stage.Unplace();
                guest.Ready = false;
                Show(Page.GuestLobby);
            });
            FighterSwitch(p, 370, 20, guest.Character, next =>
            {
                guest.Character = next;
                Show(Page.GuestLobby);
            });
            lobbyPlaceButton = Item(p, "place_arena", -370, -130, 660, stage.Placed ? UI.Panel : UI.Blue, () => Show(Page.Placing));
            readyButton = Item(p, guest.Ready ? "ready_on" : "ready_off", 370, -130, 660, guest.Ready ? new Color(0.1f, 0.6f, 0.4f) : UI.Blue, () =>
            {
                guest.Ready = !guest.Ready;
                Show(Page.GuestLobby);
            });
            readyButton.interactable = stage.Placed;
            BackButton(p, () => LeaveFriend(Page.FriendMenu));
        }

        // ---------------------------------------------------------------- every frame

        void UpdateNetwork()
        {
            if (net == null) return;
            net.Update(Mathf.Min(Time.unscaledDeltaTime, 0.25f), input);
            if (net.Host != null) UpdateHost(net.Host);
            else UpdateGuest(net.Guest);
        }

        void UpdateHost(HostSession host)
        {
            if (host.State == HostState.Waiting && match != null)   // the friend has gone
            {
                EndFight();
                Notice("err_closed");
                Show(Page.HostLobby);
                return;
            }
            if (host.Match != null && host.Match != match)
            {
                BeginFight(host.Match);
                return;
            }
            if (page != Page.HostLobby) return;
            if (host.State != shownHostState) Show(Page.HostLobby);
            else
            {
                statusLabel.Set(HostStatus());
                startButton.interactable = host.CanStart && stage.Placed;
            }
        }

        void UpdateGuest(ClientSession guest)
        {
            if (guest.State == ClientState.Failed)
            {
                string error = "err_" + guest.Error;
                bool wasFighting = match != null || page == Page.GuestLobby || page == Page.Placing;
                EndFight();
                CloseNetwork();
                Notice(error);
                Show(wasFighting ? Page.FriendMenu : Page.Join);
                return;
            }
            if (guest.Match != null && guest.Match != match)
            {
                BeginFight(guest.Match);
                return;
            }
            if (guest.State == ClientState.Lobby)
            {
                if (match != null)   // the host went back to the lobby
                {
                    EndFight();
                    Show(Page.GuestLobby);
                }
                else if (page == Page.Join || page == Page.GuestLobby && guest.HostCharacter != shownHostCharacter)
                    Show(Page.GuestLobby);
            }
            if (page == Page.Join)
            {
                ListRooms();
                if (!online) statusLabel.Set(guest.State == ClientState.Joining ? "connecting" : "searching");
                else if (guest.State == ClientState.Joining) statusLabel.Set("connecting");
            }
        }
    }
}
