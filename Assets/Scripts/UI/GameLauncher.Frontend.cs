using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace SaltLine
{
    public sealed partial class GameLauncher
    {
        private static readonly Color Edge = new Color(.25f, .29f, .34f);
        private static readonly Color GoldDark = new Color(.24f, .19f, .12f);
        private Texture2D[] mapPreviews;
        private Texture2D backdrop, imageShade;
        private GUIStyle mapNameStyle, rightValueStyle, navStyle, quietStyle, imageNameStyle;
        private string search = "", selectedRoomCode = "", roomsError = "";
        private int mapFilter = -1;
        private int confirmedPlayers;
        private bool creatingRoom, codeEntry, choosingLoadout, roomsLoading, hideFull, showHudEditor;
        private float refreshAt;
        private string probingRoom="";
        private readonly Dictionary<string,(int ms,float until)> roomLatency=new Dictionary<string,(int,float)>();
        private readonly List<RoomRecord> visibleRooms = new List<RoomRecord>();
        IEnumerator CaptureMapPreviews()
        {
            if (menuCamera == null)
            {
                WorldFactory.Instance.Build(mapIndex);
                yield break;
            }
            mapPreviews = new Texture2D[Arenas.Count];
            RenderTexture originalTarget = menuCamera.targetTexture;
            var target = new RenderTexture(640, 360, 24) { name = "Lobby Map Capture" };
            try
            {
                for (int i = 0; i < Arenas.Count; i++)
                {
                    SetLoadingStage(10 + 75 * i / Arenas.Count,$"正在生成地图预览 {i + 1}/{Arenas.Count}");
                    yield return new WaitForEndOfFrame();
                    WorldFactory.Instance.Build(i);
                    UpdateMenuCamera();
                    menuCamera.targetTexture = target;
                    yield return new WaitForEndOfFrame();
                    if (!target.IsCreated()) continue;
                    RenderTexture previous = RenderTexture.active;
                    try
                    {
                        RenderTexture.active = target;
                        var preview = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
                        mapPreviews[i] = preview;
                        preview.name = Arenas.Id(i) + " Lobby Preview";
                        preview.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0, false);
                        preview.Apply(false, true);
                    }
                    finally { RenderTexture.active = previous; }
                }
            }
            finally
            {
                if (menuCamera != null) menuCamera.targetTexture = originalTarget;
                Destroy(target);
            }
            SetLoadingStage(90,"正在准备大厅地图");
            yield return new WaitForEndOfFrame();
            WorldFactory.Instance.Build(mapIndex);
            UpdateMenuCamera();
        }

        void ReleaseMapPreviews()
        {
            if (mapPreviews == null) return;
            foreach (var preview in mapPreviews)
                if (preview != null) Destroy(preview);
        }

        Texture2D Gradient(Color bottom, Color top)
        {
            var texture = new Texture2D(1, 64, TextureFormat.RGBA32, false)
            { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            for (int y = 0; y < texture.height; y++)
                texture.SetPixel(0, y, Color.Lerp(bottom, top, y / 63f));
            texture.Apply(false, true);
            uiTextures.Add(texture);
            return texture;
        }

        void CreateFrontendStyles()
        {
            backdrop = Gradient(new Color(.034f, .044f, .055f), new Color(.085f, .108f, .13f));
            imageShade = Gradient(new Color(.028f, .034f, .044f, .98f), new Color(.028f, .034f, .044f, 0f));
            mapNameStyle = new GUIStyle(sectionStyle) { fontSize = 23, clipping = TextClipping.Clip, wordWrap = false };
            imageNameStyle = new GUIStyle(titleStyle) { fontSize = 36 };
            rightValueStyle = new GUIStyle(captionStyle) { alignment = TextAnchor.MiddleRight, wordWrap = false };
            navStyle = new GUIStyle(menuSkin.button);
            quietStyle = new GUIStyle(menuSkin.button) { fontSize = 16, fontStyle = FontStyle.Normal };
            Paint(navStyle, new Color(.08f, .10f, .12f), Card, Muted);
            Paint(quietStyle, Card, Edge, Ink);
        }

        void Preview(Rect rect, int index)
        {
            if (Event.current.type != EventType.Repaint) return;
            Texture2D preview = index >= 0 && mapPreviews != null ? mapPreviews[index] : null;
            if (preview != null) GUI.DrawTexture(rect, preview, ScaleMode.ScaleAndCrop);
            else Fill(rect, Panel);
        }

        void FrontendBackdrop(float width, float height)
        {
            if (Event.current.type == EventType.Repaint) GUI.DrawTexture(new Rect(0, 0, width, height), backdrop);
        }

        void PanelFrame(Rect rect, Color fill, Color border)
        {
            Fill(rect, border);
            Fill(new Rect(rect.x + 1, rect.y + 1, rect.width - 2, rect.height - 2), fill);
        }

        void DrawHeader(float width, bool settings = false)
        {
            Fill(new Rect(0, 0, width, 78), new Color(.035f,.047f,.064f,.88f));
            Fill(new Rect(0, 77, width, 1), Edge);
            Fill(new Rect(25, 26, 3, 26), Accent);
            GUI.Label(new Rect(38, 20, 152, 44), "盐线", sectionStyle);
            if (manager.IsListening)
            {
                GUI.Label(new Rect(164, 22, 260, 40), "设置", sectionStyle);
                if (GUI.Button(new Rect(width - 126, 17, 102, 46), "返回", quietStyle)) CloseSettings();
                return;
            }

            DrawNav(new Rect(164, 12, 104, 56), "主页", !settings && !showOnline && !choosingLoadout, () =>
            {
                if (settings) CloseSettings();
                showOnline = creatingRoom = codeEntry = choosingLoadout = selectingTrainingMap = false;
            });
            DrawNav(new Rect(276, 12, 128, 56), "联机大厅", !settings && showOnline && !choosingLoadout, () =>
            {
                if (settings) CloseSettings();
                showOnline = true;
                creatingRoom = codeEntry = choosingLoadout = false;
                StartCoroutine(GetRooms());
            });
            DrawNav(new Rect(412,12,104,56),"配装",!settings && choosingLoadout,() =>
            {
                if(settings)CloseSettings();
                creatingRoom=codeEntry=false;
                choosingLoadout=true;
            });
            DrawNav(new Rect(524,12,104,56), "设置", settings, () =>
            {
                if (!settings) OpenSettings();
            });
            if (width > 900)
                GUI.Label(new Rect(width - 250, 25, 224, 30), PlayerName, rightValueStyle);
        }

        void DrawNav(Rect rect, string title, bool selected, Action pressed)
        {
            if (GUI.Button(rect, title, selected ? selectedStyle : navStyle)) pressed();
            if (selected) Fill(new Rect(rect.x + 10, rect.yMax - 1, rect.width - 20, 2), Accent);
        }

        bool selectingTrainingMap;
        GameObject lobbyOperator,lobbyGun;
        Transform lobbyHand;
        int displayedPrimary=-1;

        void UpdateLobbyOperator(bool visible)
        {
            if(menuCamera==null)return;
            if(!visible)
            {
                if(lobbyOperator!=null && lobbyOperator.activeSelf)lobbyOperator.SetActive(false);
                return;
            }
            if(lobbyOperator==null)
            {
                var prefab=Resources.Load<GameObject>("Models/Loadout/ct-sas");
                if(prefab==null)return;
                lobbyOperator=Instantiate(prefab,menuCamera.transform,false);
                lobbyOperator.transform.localPosition=new Vector3(.08f,-.98f,2.9f);
                lobbyOperator.transform.localRotation=Quaternion.Euler(0,161,0);
                lobbyOperator.SetActive(true);
                foreach(var node in lobbyOperator.GetComponentsInChildren<Transform>(true))
                    if(node.name=="hand_R"){lobbyHand=node;break;}
                var anim=lobbyOperator.GetComponentInChildren<Animation>();
                if(anim!=null && anim.GetClip("rifle_idle")!=null)
                {
                    anim["rifle_idle"].wrapMode=WrapMode.Loop;
                    anim.Play("rifle_idle");anim.Sample();
                }
            }
            if(!lobbyOperator.activeSelf)lobbyOperator.SetActive(true);
            byte selected=GameSettings.PrimaryWeapon;
            if(lobbyHand==null || displayedPrimary==selected)return;
            displayedPrimary=selected;
            if(lobbyGun!=null)Destroy(lobbyGun);
            var gun=Resources.Load<GameObject>("Models/Loadout/"+Weapons.Get(selected).Model);
            if(gun==null)return;
            lobbyGun=Instantiate(gun,lobbyHand,false);
            lobbyGun.SetActive(true);
            lobbyGun.transform.rotation=lobbyOperator.transform.rotation*Quaternion.Euler(0,180,0);
            foreach(var node in lobbyGun.GetComponentsInChildren<Transform>(true))
                if(node.name=="ag1_hand_r"){lobbyGun.transform.position+=lobbyHand.position-node.position;break;}
        }

        void DrawLobby(float w, float h)
        {
            if (showOnline)
            {
                if(!choosingLoadout)FrontendBackdrop(w, h);
                DrawHeader(w);
                if(choosingLoadout)DrawLoadout(w,h);
                else if (creatingRoom || codeEntry) DrawRoomDialog(w, h);
                else DrawRoomBrowser(w, h);
                return;
            }

            var scrim = new Rect(0, 0, w, h);
            if (Event.current.type == EventType.Repaint) GUI.DrawTexture(scrim, imageShade);
            DrawHeader(w);
            if(choosingLoadout){DrawLoadout(w,h);return;}
            if(selectingTrainingMap)
            {
                DrawTrainingMaps(w,h);
                return;
            }
            float width=Mathf.Clamp(w*.23f,184,302);
            var kit=new Rect(24,113,width,114);
            Fill(kit,new Color(.035f,.052f,.07f,.78f));
            GUI.Label(new Rect(40,125,width-32,26),"出战配装",captionStyle);
            DrawFeedWeapon(new Rect(40,162,60,23),GameSettings.PrimaryWeapon);
            GUI.Label(new Rect(108,158,width-90,39),Weapons.Get(GameSettings.PrimaryWeapon).Name,quietStyle);
            if(GUI.Button(kit,GUIContent.none,GUIStyle.none))choosingLoadout=true;

            var sector=new Rect(24,h-154,width,130);
            Preview(sector,mapIndex);
            GUI.DrawTexture(sector,imageShade);
            GUI.Label(new Rect(38,sector.y+59,width-22,36),Arenas.Name(mapIndex),mapNameStyle);
            GUI.Label(new Rect(39,sector.y+95,width-22,26),"更换作战区域  ›",captionStyle);
            if(GUI.Button(sector,GUIContent.none,GUIStyle.none))selectingTrainingMap=true;
            var deploy=new Rect(w-width-24,h-154,width,60);
            if(GUI.Button(deploy,"进入联机大厅",primaryStyle)){showOnline=true;StartCoroutine(GetRooms());}
            if(GUI.Button(new Rect(deploy.x,deploy.yMax+10,width,60),"单人训练",quietStyle))StartTraining();
        }

        void DrawTrainingMaps(float w,float h)
        {
            Fill(new Rect(0,78,w,h-78),new Color(.035f,.047f,.062f,.83f));
            GUI.Label(new Rect(24,105,w-180,44),"选择作战区域",sectionStyle);
            if(GUI.Button(new Rect(w-126,101,102,44),"返回",quietStyle))selectingTrainingMap=false;
            float width=(w-48-(Arenas.Count-1)*10f)/Arenas.Count;
            for(int i=0;i<Arenas.Count;i++)
            {
                var card=new Rect(24+i*(width+10),168,width,h-218);
                Preview(card,i);GUI.DrawTexture(card,imageShade);
                GUI.Label(new Rect(card.x+12,card.yMax-58,width-20,40),Arenas.Name(i),mapNameStyle);
                Fill(new Rect(card.x,card.yMax-4,width,4),i==mapIndex?Accent:Edge);
                if(GUI.Button(card,GUIContent.none,GUIStyle.none))
                {
                    selectingTrainingMap=false;
                    if(i!=mapIndex)SelectTrainingMap(i);
                }
            }
        }

        void DrawLoadout(float w,float h)
        {
            float width=Mathf.Min(320,w*.35f);
            var panel=new Rect(24,112,width,345);
            Fill(panel,new Color(.035f,.047f,.062f,.88f));
            GUI.Label(new Rect(40,127,width-32,44),"出战配装",sectionStyle);
            for(byte id=0;id<Weapons.FirstPistol;id++)
            {
                var row=new Rect(38,186+id*62,width-28,54);
                bool equipped=id==GameSettings.PrimaryWeapon;
                if(GUI.Button(row,Weapons.Get(id).Name,equipped?selectedStyle:quietStyle))GameSettings.PrimaryWeapon=id;
                if(equipped)Fill(new Rect(row.x,row.y,3,row.height),Accent);
            }
            if(GUI.Button(new Rect(38,panel.yMax-62,width-28,48),"完成",primaryStyle))choosingLoadout=false;
        }

        void DrawRoomBrowser(float w, float h)
        {
            const float inset = 24f, gap = 16f, top = 93f;
            float leftWidth = (w - inset * 2 - gap) * .59f;
            var left = new Rect(inset, top, leftWidth, h - top - 24);
            var right = new Rect(left.xMax + gap, top, w - left.xMax - gap - inset, left.height);
            var filter = new Rect(left.x, left.y, Mathf.Min(141, left.width * .26f), 42);
            if (GUI.Button(filter, mapFilter < 0 ? "全部地图" : Arenas.Name(mapFilter), quietStyle))
            {
                mapFilter = mapFilter + 1 >= Arenas.Count ? -1 : mapFilter + 1;
                lobbyScroll = Vector2.zero;
            }
            var searchBox = new Rect(filter.xMax + 8, left.y, left.width - filter.width - 166, 42);
            GUI.SetNextControlName("RoomSearch");
            string query = GUI.TextField(searchBox, search, 24);
            if (query != search) { search = query; lobbyScroll = Vector2.zero; }
            if (search.Length == 0 && GUI.GetNameOfFocusedControl() != "RoomSearch")
                GUI.Label(new Rect(searchBox.x + 11, searchBox.y + 8, searchBox.width - 18, 30), "搜索房主 / 房间码", captionStyle);
            if (GUI.Button(new Rect(left.xMax - 149, left.y, 85, 42), hideFull ? "隐藏满员" : "全部人数", hideFull ? selectedStyle : quietStyle))
                hideFull = !hideFull;
            if (GUI.Button(new Rect(left.xMax - 57, left.y, 57, 42), "刷新", quietStyle)) StartCoroutine(GetRooms());

            visibleRooms.Clear();
            foreach (var room in rooms)
            {
                if (room == null || (mapFilter >= 0 && room.map != Arenas.Id(mapFilter))) continue;
                if (hideFull && (room.full || room.players >= room.capacity)) continue;
                if (search.Length != 0 && !Contains(room.hostName, search) && !Contains(room.code, search)) continue;
                visibleRooms.Add(room);
            }
            RoomRecord selected = null;
            foreach (RoomRecord room in visibleRooms)
                if (room.code == selectedRoomCode) { selected = room; break; }
            var listArea = new Rect(left.x, top + 53, left.width, left.height - 102);
            if (selected == null && visibleRooms.Count > 0)
            {
                selected = visibleRooms[0];
                if (selectedRoomCode.Length == 0) selectedRoomCode = selected.code;
            }
            if (visibleRooms.Count == 0)
            {
                PanelFrame(listArea, Panel, Edge);
                string message = roomsLoading ? "正在查找房间" : roomsError.Length > 0 ? roomsError :
                    rooms.Length == 0 ? "暂无公开房间" : "没有符合条件的房间";
                GUI.Label(new Rect(listArea.x + 18, listArea.y + 22, listArea.width - 36, 42), message, sectionStyle);
            }
            else
            {
                const float stride = 91;
                Rect content = new Rect(0, 0, listArea.width - 16, visibleRooms.Count * stride - 7);
                lobbyScroll = GUI.BeginScrollView(listArea, lobbyScroll, content, false, content.height > listArea.height);
                for (int i = 0; i < visibleRooms.Count; i++)
                {
                    RoomRecord room = visibleRooms[i];
                    if (DrawRoomRow(new Rect(0, i * stride, content.width, 84), room, room == selected))
                    {
                        selected = room;
                        selectedRoomCode = room.code;
                    }
                }
                GUI.EndScrollView();
            }

            if (selected!=null &&
                Event.current.type==EventType.Repaint && probingRoom.Length==0 &&
                (!roomLatency.TryGetValue(selected.code,out var sample) || Time.unscaledTime>=sample.until))
            {
                probingRoom=selected.code;
                StartCoroutine(ProbeRoom(selected.code));
            }

            string notice = status.Length > 0 ? status : roomsError;
            GUI.Label(new Rect(left.x, left.yMax - 34, left.width - 92, 33), notice, captionStyle);
            if (GUI.Button(new Rect(left.xMax - 81, left.yMax - 39, 81, 39), "房间码", quietStyle)) codeEntry = true;
            DrawRoomDetail(right, selected);
        }

        static bool Contains(string value, string query) =>
            value != null && value.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;

        static string MapTitle(int index) => index < 0 ? "未知地图" : Arenas.Name(index);
        static string RoomState(RoomRecord room) =>
            Arenas.IndexOf(room.map) < 0 || room.protocol != NetworkProtocol ? "版本不兼容" :
            room.players >= room.capacity || room.full ? "已满" :
            room.phase != "lobby" ? "对局中 · 可加入" : "等待加入";

        bool DrawRoomRow(Rect rect, RoomRecord room, bool selected)
        {
            int index = Arenas.IndexOf(room.map);
            PanelFrame(rect, selected ? GoldDark : Card, selected ? Accent : Edge);
            float picture = rect.width * .32f;
            Preview(new Rect(rect.x + 2, rect.y + 2, picture - 2, rect.height - 4), index);
            float titleX = rect.x + picture + 10;
            GUI.Label(new Rect(titleX, rect.y + 11, rect.width - picture - 112, 32), MapTitle(index), mapNameStyle);
            string host = string.IsNullOrEmpty(room.hostName) ? "房主未知" : room.hostName;
            GUI.Label(new Rect(titleX, rect.y + 45, rect.width - picture - 104, 33), host, captionStyle);
            Fill(new Rect(rect.xMax - 95, rect.y + 15, 1, 53), Edge);
            GUI.Label(new Rect(rect.xMax - 89, rect.y + 11, 76, 28), $"{room.players}/{room.capacity}", rightValueStyle);
            GUI.Label(new Rect(rect.xMax - 89, rect.y + 43, 76, 28), ReadLatency(room.code), rightValueStyle);
            return GUI.Button(rect, GUIContent.none, GUIStyle.none);
        }

        void DrawRoomDetail(Rect rect, RoomRecord room)
        {
            PanelFrame(rect, Panel, Edge);
            float inner = rect.width - 26, x = rect.x + 13;
            float heroHeight = Mathf.Clamp(rect.height * .37f, 140, 220);
            var hero = new Rect(x, rect.y + 13, inner, heroHeight);
            if (room == null)
            {
                Fill(hero, Card);
                GUI.Label(new Rect(x + 12, hero.y + 12, inner - 24, 40), "房间详情", sectionStyle);
                GUI.Label(new Rect(x + 12, hero.y + 54, inner - 24, 68), "选择房间", captionStyle);
            }
            else
            {
                int index = Arenas.IndexOf(room.map);
                Preview(hero, index);
                if (Event.current.type == EventType.Repaint) GUI.DrawTexture(hero, imageShade);
                GUI.Label(new Rect(x + 11, hero.yMax - 58, inner - 22, 51), MapTitle(index), imageNameStyle);
                float y = hero.yMax + 12;
                DetailLine(x, y, inner, "房主", string.IsNullOrEmpty(room.hostName) ? "未知" : room.hostName);
                DetailLine(x, y + 27, inner, "人数", $"{room.players}/{room.capacity}");
                DetailLine(x, y + 54, inner, "房主 UDP 探测", ReadLatency(room.code));
                DetailLine(x, y + 81, inner, "状态", RoomState(room));
                Fill(new Rect(x, y + 115, inner, 1), Edge);
                if (room.roster != null)
                {
                    float seatsY = y + 145;
                    float row = Mathf.Min(33f, (rect.yMax - 81 - seatsY) / 4f);
                    if (row >= 24f)
                    {
                        GUI.Label(new Rect(x + 1, y + 117, inner, 26), "房间玩家", captionStyle);
                        float seatWidth = (inner - 8) / 2;
                        for (int i = 0; i < room.capacity && i < 8; i++)
                        {
                            var seat = new Rect(x + i % 2 * (seatWidth + 8), seatsY + i / 2 * row, seatWidth, row - 3);
                            Fill(seat, Card);
                            RoomPlayer player = i < room.roster.Length ? room.roster[i] : null;
                            string name = player == null ? "空位" : player.host ? player.name + "  ·  房主" : player.name;
                            GUI.Label(new Rect(seat.x + 6, seat.y, seat.width - 10, seat.height), name, captionStyle);
                        }
                    }
                }
            }

            float button = (inner - 8) / 2;
            if (GUI.Button(new Rect(x, rect.yMax - 63, button, 49), "创建房间", quietStyle)) creatingRoom = true;
            bool enabled = GUI.enabled;
            GUI.enabled = enabled && room != null && (RoomState(room) == "等待加入" || RoomState(room) == "对局中 · 可加入");
            if (GUI.Button(new Rect(x + button + 8, rect.yMax - 63, button, 49), "加入房间", GUI.enabled ? primaryStyle : quietStyle))
                JoinRoom(room.code);
            GUI.enabled = enabled;
        }

        string ReadLatency(string code)
        {
            if(roomLatency.TryGetValue(code,out var result) && result.ms>0 && Time.unscaledTime<result.until)
                return $"约 {result.ms} ms";
            return probingRoom==code?"检测中":"—";
        }

        IEnumerator ProbeRoom(string code)
        {
            RoomReply reply=null;
            yield return Post($"/v1/rooms/{code}/probe",new TokenRequest{protocol=NetworkProtocol},r=>reply=r);
            int ping=-1;
            if(reply!=null && reply.ok && reply.port>=1 && reply.port<=65535 && !string.IsNullOrEmpty(reply.challenge))
            {
                var sample=RoomLatency.Measure(reply.hostIp,reply.port,reply.challenge);
                while(!sample.IsCompleted)yield return null;
                if(sample.Status==System.Threading.Tasks.TaskStatus.RanToCompletion)ping=sample.Result;
            }
            if(roomLatency.Count>=128)roomLatency.Clear();
            roomLatency[code]=(ping,Time.unscaledTime+(ping<0?18f:10f));
            probingRoom="";
        }

        void DetailLine(float x, float y, float width, string label, string value)
        {
            GUI.Label(new Rect(x + 2, y, width * .5f, 25), label, captionStyle);
            GUI.Label(new Rect(x + width * .46f, y, width * .54f, 25), value, rightValueStyle);
        }

        void DrawRoomDialog(float w, float h)
        {
            float width = Mathf.Min(w - 48, creatingRoom ? 860 : 520);
            var rect = new Rect((w - width) * .5f, creatingRoom?70:106, width, creatingRoom ? 638 : 316);
            PanelFrame(rect, Panel, Edge);
            Fill(new Rect(rect.x, rect.y, width, 2), Accent);
            float x = rect.x + 22, y = rect.y + 16, inner = width - 44;
            string title = creatingRoom ? "创建房间" : "通过房间码加入";
            GUI.Label(new Rect(x, y + 4, inner - 110, 38), title, sectionStyle);
            if (GUI.Button(new Rect(rect.xMax - 109, y, 87, 44), "返回", quietStyle))
                creatingRoom = codeEntry = choosingLoadout = false;
            GUI.Label(new Rect(x, y + 62, inner, 25), "玩家代号", captionStyle);
            var nameField=new Rect(x,y+90,inner-78,42);
            GUI.SetNextControlName("PlayerNickname");
            nameText=GUI.TextField(nameField,nameText,18);
            if(nameText.Length==0 && GUI.GetNameOfFocusedControl()!="PlayerNickname")
                GUI.Label(new Rect(x+10,y+99,inner-96,27),"输入代号",captionStyle);
            if(GUI.Button(new Rect(nameField.xMax+8,nameField.y,70,nameField.height),"清空",quietStyle))
            {
                GUI.FocusControl(null);
                nameText="";
                SavePlayerName();
            }
            if (codeEntry)
            {
                GUI.Label(new Rect(x, y + 143, inner, 25), "房间码", captionStyle);
                codeText = GUI.TextField(new Rect(x, y + 169, inner, 42), codeText, 5);
                if (GUI.Button(new Rect(x, rect.yMax - 76, inner, 52), "加入房间", primaryStyle))
                {
                    SavePlayerName();
                    JoinRoom(codeText);
                }
                return;
            }

            GUI.Label(new Rect(x, y + 145, inner, 25), "地图", captionStyle);
            float cardWidth = (inner - 8*(Arenas.Count-1)) / Arenas.Count;
            for (int i = 0; i < Arenas.Count; i++)
            {
                var tile = new Rect(x + (cardWidth + 8) * i, y + 173, cardWidth, 139);
                PanelFrame(tile, i == mapIndex ? GoldDark : Card, i == mapIndex ? Accent : Edge);
                Preview(new Rect(tile.x + 2, tile.y + 2, tile.width - 4, tile.height - 36), i);
                GUI.Label(new Rect(tile.x + 10, tile.yMax - 31, tile.width - 20, 27), Arenas.Name(i), captionStyle);
                if (GUI.Button(tile, GUIContent.none, GUIStyle.none)) mapIndex = i;
            }

            GUI.Label(new Rect(x, y + 331, 114, 35), $"人数上限  {capacity}", captionStyle);
            capacity = Mathf.RoundToInt(GUI.HorizontalSlider(new Rect(x + 118, y + 340, inner * .32f, 24), capacity, 2, 8));
            listed = GUI.Toggle(new Rect(rect.xMax - 143, y + 331, 115, 35), listed, "公开房间");
            GUI.Label(new Rect(x,y+373,112,32),$"时长 {roomMinutes} 分",captionStyle);
            if(GUI.Button(new Rect(x+112,y+373,42,32),"−",quietStyle))roomMinutes=Mathf.Max(1,roomMinutes-1);
            if(GUI.Button(new Rect(x+158,y+373,42,32),"+",quietStyle))roomMinutes=Mathf.Min(30,roomMinutes+1);
            GUI.Label(new Rect(x+inner*.52f,y+373,126,32),$"击杀目标 {roomKillTarget}",captionStyle);
            if(GUI.Button(new Rect(x+inner*.52f+128,y+373,42,32),"−",quietStyle))roomKillTarget=Mathf.Max(5,roomKillTarget-1);
            if(GUI.Button(new Rect(x+inner*.52f+174,y+373,42,32),"+",quietStyle))roomKillTarget=Mathf.Min(100,roomKillTarget+1);
            GUI.Label(new Rect(x,y+417,88,36),"模式",captionStyle);
            for(int mode=0;mode<3;mode++)
            {
                float modeWidth=(inner-108)/3f;
                if(GUI.Button(new Rect(x+92+mode*(modeWidth+4),y+417,modeWidth,36),new[]{"阵营作战","个人乱斗","爆破"}[mode],roomMode==mode?primaryStyle:quietStyle))
                {roomMode=mode;if(mode==2){mapIndex=3;roomWeaponRule=0;}}
            }
            if(GUI.Button(new Rect(x,y+459,inner,36),"玩法  "+new[]{"标准","刀战","狙击战"}[roomWeaponRule],quietStyle))roomWeaponRule=(roomWeaponRule+1)%3;
            if (GUI.Button(new Rect(x, rect.yMax - 69, inner, 49), "创建房间", primaryStyle))
            {
                SavePlayerName();
                CreateRoom();
            }
        }

        void SavePlayerName()
        {
            nameText = nameText.Trim();
            PlayerPrefs.SetString(PlayerNameKey,nameText);
            PlayerPrefs.Save();
        }

        void DrawLoading(float w, float h)
        {
            FrontendBackdrop(w, h);
            Preview(new Rect(0, 0, w, h), mapIndex);
            if (Event.current.type == EventType.Repaint)
                GUI.DrawTexture(new Rect(0, 0, w, h), imageShade);
            Fill(new Rect(26, h - 180, 3, 86), Accent);
            GUI.Label(new Rect(46, h - 186, w - 92, 62), Arenas.Name(mapIndex), titleStyle);
            bool awaitingPlayer = !busy && !reconnecting;
            string stage = awaitingPlayer ? "已进入房间，正在同步玩家" :
                reconnecting ? "重连 · " + loadingStage : loadingStage;
            int percent = awaitingPlayer ? 95 : loadingPercent;
            float actionsWidth = reconnecting ? 112 : 0;
            GUI.Label(new Rect(48, h - 121, w - 96 - actionsWidth, 36), stage, sectionStyle);
            string detail = loadingMap ? "本地地图生成 · 阶段进度" : "阶段进度";
            float elapsed = Mathf.Max(0, Time.realtimeSinceStartup - loadingStartedAt);
            GUI.Label(new Rect(48, h - 87, w - 96, 24),
                detail + "　已用 " + elapsed.ToString("F1") + " 秒", captionStyle);
            var track = new Rect(46, h - 57, w - 160, 10);
            Fill(track, Edge);
            Fill(new Rect(track.x, track.y, track.width * percent / 100f, track.height), Accent);
            GUI.Label(new Rect(track.xMax + 12, h - 68, 56, 30), percent + "%", rightValueStyle);
            if (reconnecting && GUI.Button(new Rect(w - 142, h - 111, 96, 43), "返回", quietStyle)) LeaveGame();
        }

        void DrawReadyRoom(float w, float h)
        {
            Preview(new Rect(0, 0, w, h), mapIndex);
            Fill(new Rect(0, 0, w, h), new Color(.02f, .03f, .045f, .46f));
            Fill(new Rect(0, 0, w, 78), Panel);
            Fill(new Rect(26, 26, 3, 26), Accent);
            GUI.Label(new Rect(40, 20, 240, 46), "准备房间", sectionStyle);
            if (GUI.Button(new Rect(w - 135, 17, 111, 46), "离开房间", quietStyle)) LeaveGame();
            float width = Mathf.Min(w - 48, 496);
            var panel = new Rect(24, h - 406, width, 382);
            PanelFrame(panel, Panel, Edge);
            Fill(new Rect(panel.x, panel.y, 3, panel.height), Accent);
            float x = panel.x + 19, y = panel.y + 17;
            GUI.Label(new Rect(x, y, width - 38, 53), Arenas.Name(mapIndex), imageNameStyle);
            int players = manager.IsHost ? manager.ConnectedClientsIds.Count : Mathf.Max(1, confirmedPlayers);
            string connection = manager.IsHost || activeConnectionLabel.Length == 0 ? "" : "　·　" + activeConnectionLabel;
            GUI.Label(new Rect(x, y + 65, width - 38, 28), $"玩家  {players}/{capacity}{connection}", captionStyle);
            if (GUI.Button(new Rect(x, y + 102, width - 38, 46), $"房间码  {roomCode}   复制", quietStyle))
            {
                GUIUtility.systemCopyBuffer = roomCode;
                status = "房间码已复制";
            }
            var rules=NetworkRound.Instance;
            if(rules!=null && rules.IsSpawned)
            {
                bool enabled=GUI.enabled;
                GUI.enabled=enabled && manager.IsHost;
                float third=(width-54)/3f;
                for(int mode=0;mode<3;mode++)
                    if(GUI.Button(new Rect(x+mode*(third+8),y+153,third,36),new[]{"阵营作战","个人乱斗","爆破"}[mode],rules.Mode.Value==mode?primaryStyle:quietStyle))rules.SetHostMode(mode);
                if(GUI.Button(new Rect(x,y+195,width-38,36),"玩法  "+rules.RuleName,quietStyle))rules.SetHostWeaponRule((rules.WeaponRule.Value+1)%3);
                GUI.enabled=enabled;
            }
            if (manager.IsHost)
            {
                bool wasEnabled = GUI.enabled;
                GUI.enabled = wasEnabled && players >= 1;
                if (GUI.Button(new Rect(x, y + 245, width - 38, 48), "开始对局", primaryStyle)) StartOnlineMatch();
                GUI.enabled = wasEnabled;
            }
            else GUI.Label(new Rect(x, y + 247, width - 38, 44), "等待房主开始", sectionStyle);
            if(rules!=null && rules.IsSpawned)
                GUI.Label(new Rect(x,y+295,width-38,26),rules.Demolition?"爆破 · 先胜 7 回合 · 第 7 回合交换攻守":$"时长 {rules.DurationSeconds.Value/60} 分钟 · 击杀目标 {rules.KillTarget.Value}",captionStyle);
            if(status=="房间码已复制")
                GUI.Label(new Rect(x,y+326,width-38,26),status,captionStyle);
        }

        void DrawSettingsPanel(float w, float h)
        {
            FrontendBackdrop(w, h);
            DrawHeader(w, true);
            if (showHudEditor && MobileInput.Instance!=null)
            {
                MobileInput.Instance.DrawLayoutEditor(w,h);
                if(GUI.Button(new Rect((w-118)*.5f,h-61,118,43),"完成",primaryStyle))
                {
                    showHudEditor=false;
                    PlayerPrefs.Save();
                }
                return;
            }
            float side = Mathf.Clamp(w * .22f, 145, 230);
            var nav = new Rect(24, 96, side, h - 120);
            PanelFrame(nav, Panel, Edge);
            var settingsTitle=new Rect(nav.x+16,nav.y+18,nav.width-32,37);
            GUI.Label(settingsTitle,"设置",sectionStyle);
            DeveloperDiagnostics.SettingsGesture(settingsTitle);
            float tabStep=Mathf.Min(62f,(nav.height-76f)/SettingsTabs.Length);
            for (int i = 0; i < SettingsTabs.Length; i++)
                if (GUI.Button(new Rect(nav.x + 9, nav.y + 66 + tabStep * i, nav.width - 18, tabStep-8),
                    SettingsTabs[i], i == settingsTab ? selectedStyle : navStyle))
                    settingsTab = i;
            var panel = new Rect(nav.xMax + 16, nav.y, w - nav.xMax - 40, nav.height);
            PanelFrame(panel, Panel, Edge);
            GUI.Label(new Rect(panel.x + 22, panel.y + 16, panel.width - 44, 45), SettingsTabs[settingsTab], sectionStyle);
            Fill(new Rect(panel.x + 22, panel.y + 67, panel.width - 44, 1), Edge);
            GUILayout.BeginArea(new Rect(panel.x + 22, panel.y + 83, panel.width - 44, panel.height - 101));
            switch (settingsTab)
            {
                case 1: DrawViewSettings(); break;
                case 2: DrawButtonSettings(); break;
                case 3: DrawGyroSettings(); break;
                case 4: DrawAudioSettings(); break;
                case 5: DrawEffectsSettings(); break;
                default: DrawGraphicsSettings(); break;
            }
            GUILayout.EndArea();
        }

    }
}
