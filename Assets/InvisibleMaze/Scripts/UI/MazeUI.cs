using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace InvisibleMaze
{
    /// <summary>
    /// 画面表示（uGUI）。起動時にコードで全部の画面を組み立て、毎フレーム UiState の内容を表示する。
    /// ボタンが押されたら Act で知らせるだけで、ゲームの処理はしない。
    /// </summary>
    public class MazeUI : MonoBehaviour
    {
        public event Action<UiAct, int> Act;
        void Fire(UiAct a, int arg = 0) => Act?.Invoke(a, arg);

        RectTransform root, safe;
        Image backdrop;
        readonly Dictionary<UiScreen, GameObject> screens = new Dictionary<UiScreen, GameObject>();
        UiScreen current = (UiScreen)(-1);
        Rect lastSafe;
        Vector2Int lastScreenSize;

        public static MazeUI Create()
        {
            EnsureEventSystem();
            var go = new GameObject("MazeUI", typeof(RectTransform));
            go.layer = 5;
            var canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 100;
            var scaler = go.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1080f, 1920f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;
            go.AddComponent<GraphicRaycaster>();
            var ui = go.AddComponent<MazeUI>();
            ui.Build();
            return ui;
        }

        static void EnsureEventSystem()
        {
            if (FindFirstObjectByType<EventSystem>() != null) return;
            var es = new GameObject("EventSystem", typeof(EventSystem));
#if ENABLE_INPUT_SYSTEM
            var module = es.AddComponent<UnityEngine.InputSystem.UI.InputSystemUIInputModule>();
            module.AssignDefaultActions();
#else
            es.AddComponent<StandaloneInputModule>();
#endif
        }

        // ================================================================
        // 組み立て

        void Build()
        {
            root = (RectTransform)transform;
            backdrop = UiKit.Img(UiKit.Node("Backdrop", root), null, new Color(0f, 0f, 0f, 0f));
            UiKit.Fill(backdrop.rectTransform);
            safe = UiKit.Node("SafeArea", root);
            UiKit.Fill(safe);

            BuildTitle();
            BuildSettings();
            BuildMarkerCheck();
            BuildPlacer();
            BuildLobby();
            BuildPositioning();
            BuildCountdown();
            BuildPlaying();
            BuildResult();
            BuildEffects();
            BuildToast();
            foreach (var s in screens.Values) s.SetActive(false);
            ApplySafeArea();
        }

        void Update() => ApplySafeArea();

        /// <summary>iPhoneの切り欠きやホームバーにかからない範囲に、画面の中身を収める</summary>
        void ApplySafeArea()
        {
            var sa = Screen.safeArea;
            var size = new Vector2Int(Screen.width, Screen.height);
            if (sa == lastSafe && size == lastScreenSize) return;
            lastSafe = sa;
            lastScreenSize = size;
            if (size.x <= 0 || size.y <= 0) return;
            safe.anchorMin = new Vector2(sa.xMin / size.x, sa.yMin / size.y);
            safe.anchorMax = new Vector2(sa.xMax / size.x, sa.yMax / size.y);
            safe.offsetMin = safe.offsetMax = Vector2.zero;
        }

        RectTransform NewScreen(UiScreen s)
        {
            var rt = UiKit.Node(s.ToString(), safe);
            UiKit.Fill(rt);
            screens[s] = rt.gameObject;
            return rt;
        }

        /// <summary>画面の上から下へ並べる列</summary>
        static RectTransform TopColumn(RectTransform screen, float spacing = 24f)
        {
            var rt = UiKit.Node("Top", screen);
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.anchoredPosition = Vector2.zero;
            rt.sizeDelta = Vector2.zero;
            UiKit.Vertical(rt.gameObject, spacing, new RectOffset((int)UiTheme.Side, (int)UiTheme.Side, 20, 0));
            rt.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            return rt;
        }

        /// <summary>画面の下に寄せて並べる列（押すべきボタンは親指が届くここに置く）</summary>
        static RectTransform BottomColumn(RectTransform screen, float spacing = 20f)
        {
            var rt = UiKit.Node("Bottom", screen);
            rt.anchorMin = new Vector2(0f, 0f);
            rt.anchorMax = new Vector2(1f, 0f);
            rt.pivot = new Vector2(0.5f, 0f);
            rt.anchoredPosition = Vector2.zero;
            rt.sizeDelta = Vector2.zero;
            UiKit.Vertical(rt.gameObject, spacing, new RectOffset((int)UiTheme.Side, (int)UiTheme.Side, 0, 44), TextAnchor.LowerCenter);
            rt.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            return rt;
        }

        /// <summary>見出しの行：左に戻るボタン、右に自分の役</summary>
        RoleChip Header(RectTransform column, string backLabel, UiAct backAct, out Text backText)
        {
            var row = UiKit.Node("Header", column);
            UiKit.Horizontal(row.gameObject, 0f, null, TextAnchor.MiddleLeft);
            UiKit.Size(row, -1f, 112f);
            backText = null;
            if (backLabel != null)
            {
                UiKit.Pill(row, backLabel, "back", out backText).onClick.AddListener(() => Fire(backAct));
            }
            UiKit.Spacer(row, -1f, 1f);
            return new RoleChip(row);
        }

        static Text ScreenTitle(Transform column, string text, string step = null)
        {
            if (step != null) UiKit.Shadowed(UiKit.Label(column, step, UiTheme.Caption, UiTheme.SubText));
            return UiKit.Shadowed(UiKit.Label(column, text, UiTheme.Heading, UiTheme.Text, TextAnchor.MiddleLeft, true));
        }

        // ---- タイトル ----
        Text titleSummary;

        void BuildTitle()
        {
            var s = NewScreen(UiScreen.Title);
            var top = TopColumn(s);
            UiKit.Spacer(top, 300f);
            var mark = UiKit.Label(top, "INVISIBLE\nMAZE", 124, UiTheme.Text, TextAnchor.MiddleCenter, true);
            mark.lineSpacing = 0.92f;
            UiKit.Shadowed(mark);

            var bottom = BottomColumn(s, 22f);
            UiKit.Shadowed(UiKit.Label(bottom, "役を選ぶ", UiTheme.Caption, UiTheme.SubText));
            // 2つの役は同じ大きさで横に並べる（上下で差がつかないように）
            var roles = UiKit.Node("Roles", bottom);
            UiKit.Horizontal(roles.gameObject, 24f, null, TextAnchor.MiddleCenter).childForceExpandWidth = true;
            RoleCard(roles, "鬼\n部屋を作る", UiTheme.Oni, UiAct.RoleOni);
            RoleCard(roles, "参加する", UiTheme.SubText, UiAct.RoleRunner); // 役は人数に合わせて自動で決まる
            UiKit.Spacer(bottom, 8f);

            var links = UiKit.Node("Links", bottom);
            var h = UiKit.Horizontal(links.gameObject, 0f, null, TextAnchor.MiddleCenter);
            h.childForceExpandWidth = true;
            LinkButton(links, "デモ", UiAct.RoleDemo);
            LinkButton(links, "配置係", UiAct.RolePlacer);
            LinkButton(links, "マーカー確認", UiAct.OpenMarkerCheck);
            LinkButton(links, "迷路の設定", UiAct.OpenSettings);
            titleSummary = UiKit.Shadowed(UiKit.Label(bottom, "", UiTheme.Caption, UiTheme.SubText, TextAnchor.MiddleCenter));
        }

        void RoleCard(Transform parent, string label, Color color, UiAct act)
        {
            var rt = UiKit.Node("Role_" + label, parent);
            var img = UiKit.Img(rt, UiSprites.Rounded, UiTheme.Panel);
            img.raycastTarget = true;
            var b = rt.gameObject.AddComponent<Button>();
            b.targetGraphic = img;
            var cb = ColorBlock.defaultColorBlock;
            cb.pressedColor = new Color(0.7f, 0.7f, 0.7f, 1f);
            cb.highlightedColor = cb.selectedColor = Color.white;
            b.colors = cb;
            rt.gameObject.AddComponent<PressScale>();
            UiKit.Vertical(rt.gameObject, 36f, new RectOffset(24, 24, 0, 0), TextAnchor.MiddleCenter);
            UiKit.Size(rt, 0f, 420f, 1f); // 幅は文字の長さに関係なく、2つで半分ずつ
            UiKit.Icon(rt, "dot", color, 64f);
            UiKit.Label(rt, label, UiTheme.Heading, UiTheme.Text, TextAnchor.MiddleCenter, true);
            b.onClick.AddListener(() => Fire(act));
        }

        void LinkButton(Transform parent, string label, UiAct act)
        {
            var b = UiKit.TextButton(parent, label, out var t, null, UiTheme.Caption, UiTheme.Text, TextAnchor.MiddleCenter);
            UiKit.Shadowed(t);
            b.onClick.AddListener(() => Fire(act));
        }

        // ---- 迷路の設定 ----
        Stepper sizeStepper, cellsStepper, timeStepper, playersStepper;
        Image hintIcon;
        Text hintText;

        void BuildSettings()
        {
            var s = NewScreen(UiScreen.Settings);
            var top = TopColumn(s);
            Header(top, "戻る", UiAct.CloseSub, out _);
            ScreenTitle(top, "迷路の設定");

            var card = UiKit.Card(top, 14f);
            playersStepper = new Stepper(card, "人数", () => Fire(UiAct.PlayersMinus), () => Fire(UiAct.PlayersPlus));
            UiKit.Divider(card);
            sizeStepper = new Stepper(card, "迷路の大きさ", () => Fire(UiAct.SizeMinus), () => Fire(UiAct.SizePlus));
            UiKit.Divider(card);
            cellsStepper = new Stepper(card, "マス数", () => Fire(UiAct.CellsMinus), () => Fire(UiAct.CellsPlus));
            UiKit.Divider(card);
            timeStepper = new Stepper(card, "制限時間", () => Fire(UiAct.TimeMinus), () => Fire(UiAct.TimePlus));

            var hint = UiKit.Node("Hint", top);
            UiKit.Horizontal(hint.gameObject, 18f, new RectOffset(8, 0, 16, 16), TextAnchor.MiddleLeft);
            hintIcon = UiKit.Icon(hint, "check", UiTheme.Text, 40f);
            hintText = UiKit.Label(hint, "", UiTheme.Body, UiTheme.Text);
            UiKit.Size(hintText, -1f, -1f, 1f);

            // 説明は話ごとに段落を分ける
            var notes = UiKit.Node("Notes", top);
            UiKit.Vertical(notes.gameObject, 22f, new RectOffset(8, 8, 0, 0));
            UiKit.Label(notes, "おすすめは 5m・5×5（通路1m）。簡単すぎたら、広さはそのままでマス数を6に。広い場所なら 6m・6×6。", UiTheme.Caption, UiTheme.SubText);
            UiKit.Label(notes, "迷路を大きくしたら、制限時間も少し延ばすとバランスが取りやすくなります。", UiTheme.Caption, UiTheme.SubText);
            UiKit.Label(notes, "部屋を作った鬼のスマホの設定が、参加者全員に使われます。", UiTheme.Caption, UiTheme.SubText);
        }

        // ---- マーカー確認 ----
        Text vuforiaLine, markerError;
        Transform markerRowsParent;
        readonly List<RowView> markerRows = new List<RowView>();
        Stepper markerStepper;

        void BuildMarkerCheck()
        {
            var s = NewScreen(UiScreen.MarkerCheck);
            var top = TopColumn(s, 20f);
            Header(top, "戻る", UiAct.CloseSub, out _);
            ScreenTitle(top, "マーカー確認");
            vuforiaLine = UiKit.Shadowed(UiKit.Label(top, "", UiTheme.Caption, UiTheme.SubText));
            markerRowsParent = UiKit.Card(top, 4f);
            markerError = UiKit.Label(top, "", UiTheme.Caption, UiTheme.Danger);

            var bottom = BottomColumn(s);
            var card = UiKit.Card(bottom, 10f);
            markerStepper = new Stepper(card, "マーカーの大きさ", () => Fire(UiAct.MarkerMinus), () => Fire(UiAct.MarkerPlus));
            UiKit.Label(card, "マーカーの一辺を定規で測って合わせてください。距離が実際と大きく違うときは、大きさが合っていません。",
                UiTheme.Caption, UiTheme.SubText);
        }

        // ---- 配置係 ----
        Text placerInfo, placerEmpty, placerArea, placerCells;
        GameObject placerMaze;
        Transform placerList;
        readonly List<MarkerLine> placerLines = new List<MarkerLine>();

        void BuildPlacer()
        {
            var s = NewScreen(UiScreen.Placer);
            var top = TopColumn(s);
            Header(top, "タイトルへ", UiAct.ToTitle, out _);
            ScreenTitle(top, "マーカーを置く");
            var info = UiKit.Card(top);
            placerInfo = UiKit.Label(info, "", UiTheme.Body, UiTheme.Text);

            // 迷路が出ているとき：範囲を大きく、色の意味は1行ずつ、補足は小さく
            var maze = UiKit.Node("Maze", info);
            UiKit.Vertical(maze.gameObject, 16f, null);
            placerMaze = maze.gameObject;
            UiKit.Label(maze, "迷路の範囲", UiTheme.Caption, UiTheme.SubText);
            placerArea = UiKit.Label(maze, "", UiTheme.Heading, UiTheme.Text, TextAnchor.MiddleLeft, true);
            placerCells = UiKit.Label(maze, "", UiTheme.Caption, UiTheme.SubText);
            UiKit.Spacer(maze, 4f);
            UiKit.Divider(maze);
            UiKit.Spacer(maze, 4f);
            Legend(maze, "dot", UiTheme.Oni, "鬼のスタート（朱色の丸）");
            Legend(maze, "dot", UiTheme.Runner, "逃げる役のスタート（緑の丸）");
            Legend(maze, "arrow", UiTheme.Text, "入口（手前左のすき間）");
            UiKit.Spacer(maze, 4f);
            UiKit.Label(maze, "壁は本番で毎回変わるので、ここには出ません", UiTheme.Caption, UiTheme.SubText);

            var list = UiKit.Card(top, 24f);
            UiKit.Label(list, "カメラに映っているマーカー", UiTheme.Caption, UiTheme.SubText);
            placerList = list;
            placerEmpty = UiKit.Label(list, "置いたマーカーを映すと、迷路のどこにあるかを表示します", UiTheme.Body, UiTheme.SubText);
        }

        static void Legend(Transform parent, string icon, Color color, string text)
        {
            var row = UiKit.Node("Legend", parent);
            UiKit.Horizontal(row.gameObject, 22f, null, TextAnchor.MiddleLeft);
            UiKit.MinHeight(row, 64f);
            UiKit.Icon(row, icon, color, 36f);
            var t = UiKit.Label(row, text, UiTheme.Body, UiTheme.Text);
            UiKit.Size(t, -1f, -1f, 1f);
        }

        /// <summary>映っているマーカー1つ：名前と、迷路のどこにあるか</summary>
        class MarkerLine
        {
            public readonly GameObject go;
            readonly Text name, where;

            public MarkerLine(Transform parent)
            {
                var rt = UiKit.Node("Marker", parent);
                UiKit.Vertical(rt.gameObject, 6f, null);
                name = UiKit.Label(rt, "", UiTheme.Body, UiTheme.Text, TextAnchor.MiddleLeft, true);
                where = UiKit.Label(rt, "", UiTheme.Caption, UiTheme.SubText);
                go = rt.gameObject;
            }

            public void Set(UiRow r)
            {
                name.text = r.label;
                where.text = r.value;
            }
        }

        // ---- 画面1：迷路の確認と接続 ----
        RoleChip lobbyChip;
        GameObject hostCard, ipCard, peerCard, diagCard;
        Text hostIp, hostOther, peerText, lobbyObstacle, lobbyWaiting, diagText, nextText, connectText;
        InputField ipField;
        readonly List<RowView> lobbyRows = new List<RowView>();
        Button nextButton, connectButton;

        void BuildLobby()
        {
            var s = NewScreen(UiScreen.Lobby);
            var top = TopColumn(s);
            lobbyChip = Header(top, "役を選び直す", UiAct.ToTitle, out _);
            ScreenTitle(top, "迷路の確認と接続", "1 / 2");

            // 鬼：自分のIPアドレスを大きく見せる。番号と説明の間は線で区切る
            var hc = UiKit.Card(top, 16f);
            hostCard = hc.gameObject;
            UiKit.Label(hc, "このスマホのIPアドレス", UiTheme.Caption, UiTheme.SubText);
            hostIp = IpNumber(hc);
            UiKit.Spacer(hc, 2f);
            UiKit.Divider(hc);
            UiKit.Spacer(hc, 2f);
            UiKit.Label(hc, "逃げる役のスマホに、この番号を入力してもらいます", UiTheme.Caption, UiTheme.SubText);
            hostOther = UiKit.Label(hc, "", UiTheme.Caption, UiTheme.SubText);

            // 逃げる役：鬼のIPアドレスを入力する
            var ic = UiKit.Card(top, 20f);
            ipCard = ic.gameObject;
            UiKit.Label(ic, "鬼のスマホに出ているIPアドレス", UiTheme.Caption, UiTheme.SubText);
            ipField = UiKit.Input(ic, "192.168.1.23");

            // 逃げる役：入力したIPアドレス（鬼の画面と同じ見せ方）
            var pc = UiKit.Card(top, 16f);
            peerCard = pc.gameObject;
            UiKit.Label(pc, "接続先（鬼のIPアドレス）", UiTheme.Caption, UiTheme.SubText);
            peerText = IpNumber(pc);
            var peerRow = UiKit.Node("PeerRow", pc);
            UiKit.Horizontal(peerRow.gameObject, 0f, null, TextAnchor.MiddleLeft);
            UiKit.Pill(peerRow, "入力し直す", null, out _, 80f, UiTheme.Control, UiTheme.Caption)
                .onClick.AddListener(() => Fire(UiAct.ReenterIp));

            var rowsCard = UiKit.Card(top, 4f);
            for (int i = 0; i < 3; i++) lobbyRows.Add(new RowView(rowsCard));
            lobbyObstacle = UiKit.Shadowed(UiKit.Label(top, "迷路が出る範囲に、机や柱などの障害物がないか確かめてください", UiTheme.Caption, UiTheme.SubText));

            var diagToggle = UiKit.TextButton(top, "診断情報", out var diagLabel, null, UiTheme.Caption, UiTheme.SubText);
            UiKit.Shadowed(diagLabel);
            diagToggle.onClick.AddListener(() => Fire(UiAct.ToggleDiagnostics));
            var dc = UiKit.Card(top);
            diagCard = dc.gameObject;
            diagText = UiKit.Label(dc, "", 26, UiTheme.SubText);

            var bottom = BottomColumn(s);
            lobbyWaiting = UiKit.Shadowed(UiKit.Label(bottom, "", UiTheme.Body, UiTheme.SubText, TextAnchor.MiddleCenter));
            connectButton = UiKit.Primary(bottom, "接続", out connectText);
            connectButton.onClick.AddListener(() => Fire(UiAct.Connect));
            nextButton = UiKit.Primary(bottom, "次へ（スタート地点へ）", out nextText);
            nextButton.onClick.AddListener(() => Fire(UiAct.Next));
        }

        /// <summary>IPアドレスの数字：大きく太く。長い番号は枠に収まるよう小さくなる</summary>
        static Text IpNumber(Transform parent)
        {
            var t = UiKit.Label(parent, "", 92, UiTheme.Text, TextAnchor.MiddleLeft, true);
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.resizeTextForBestFit = true;
            t.resizeTextMinSize = UiTheme.Body;
            t.resizeTextMaxSize = 92;
            UiKit.Size(t, -1f, 112f);
            return t;
        }

        public string IpText
        {
            get => ipField.text;
            set => ipField.text = value;
        }

        // ---- 画面2：スタート地点へ移動 ----
        RoleChip posChip;
        Text posBack, posInstruction, posWaiting, startText;
        readonly List<RowView> posRows = new List<RowView>();
        Guide posGuide;
        Button startButton;

        void BuildPositioning()
        {
            var s = NewScreen(UiScreen.Positioning);
            var top = TopColumn(s);
            posChip = Header(top, "戻る", UiAct.PositioningBack, out posBack);
            ScreenTitle(top, "スタート地点へ移動", "2 / 2");
            posInstruction = UiKit.Label(top, "", UiTheme.Body, UiTheme.Text);
            UiKit.Shadowed(posInstruction);
            var rowsCard = UiKit.Card(top, 4f);
            for (int i = 0; i < 2; i++) posRows.Add(new RowView(rowsCard));

            posGuide = new Guide(s, 0.36f);

            var bottom = BottomColumn(s);
            posWaiting = UiKit.Label(bottom, "", UiTheme.Body, UiTheme.SubText, TextAnchor.MiddleCenter);
            UiKit.Shadowed(posWaiting);
            startButton = UiKit.Primary(bottom, "スタート", out startText);
            startButton.onClick.AddListener(() => Fire(UiAct.StartGame));
        }

        // ---- カウントダウン ----
        RoleChip countChip;
        Text countText;

        void BuildCountdown()
        {
            var s = NewScreen(UiScreen.Countdown);
            var top = TopColumn(s);
            countChip = Header(top, null, UiAct.ToTitle, out _);
            countText = UiKit.Label(s, "", 320, UiTheme.Text, TextAnchor.MiddleCenter, true);
            UiKit.Place(countText.rectTransform, new Vector2(0.5f, 0.55f), new Vector2(800f, 420f));
            UiKit.Shadowed(countText);
        }

        // ---- プレイ中 ----
        RoleChip playChip;
        Image abortIcon;
        Text abortText, timeText, lostText, overviewText, demoText, aimText, overviewStatus, counters;
        GameObject lostRow, overviewPill, demoCard, aimGroup, catcher, itemBar, cancelButton;
        Image reticle;
        readonly ItemView[] items = new ItemView[4];

        void BuildPlaying()
        {
            var s = NewScreen(UiScreen.Playing);

            // 照準を出している間、ボタン以外の場所をタップしたら実行する
            var c = UiKit.Node("TapToConfirm", s);
            UiKit.Fill(c);
            var cImg = UiKit.Img(c, null, new Color(0f, 0f, 0f, 0f));
            cImg.raycastTarget = true;
            var cBtn = c.gameObject.AddComponent<Button>();
            cBtn.transition = Selectable.Transition.None;
            cBtn.onClick.AddListener(() => Fire(UiAct.ConfirmAim));
            catcher = c.gameObject;

            var top = TopColumn(s, 8f);
            var bar = UiKit.Node("Header", top);
            UiKit.Horizontal(bar.gameObject, 0f, null, TextAnchor.MiddleLeft);
            UiKit.Size(bar, -1f, 112f);
            playChip = new RoleChip(bar);
            UiKit.Spacer(bar, -1f, 1f);
            UiKit.Pill(bar, "中断", "close", out abortText, out abortIcon).onClick.AddListener(() => Fire(UiAct.Abort));

            timeText = UiKit.Label(top, "", UiTheme.Display, UiTheme.Text, TextAnchor.MiddleCenter, true);
            UiKit.Shadowed(timeText);

            var lr = UiKit.Node("Lost", top);
            UiKit.Horizontal(lr.gameObject, 14f, null, TextAnchor.MiddleCenter);
            UiKit.Icon(lr, "warn", UiTheme.Danger, 40f);
            lostText = UiKit.Shadowed(UiKit.Label(lr, "相手との通信が切れています", UiTheme.Body, UiTheme.Danger));
            lostRow = lr.gameObject;

            var pillRow = UiKit.Node("OverviewRow", top);
            UiKit.Horizontal(pillRow.gameObject, 0f, null, TextAnchor.MiddleCenter);
            var pill = UiKit.Node("OverviewPill", pillRow);
            UiKit.Img(pill, UiSprites.Rounded, UiTheme.PanelStrong, 46f);
            UiKit.Horizontal(pill.gameObject, 16f, new RectOffset(34, 40, 0, 0), TextAnchor.MiddleCenter);
            UiKit.Size(pill, -1f, 92f);
            UiKit.Icon(pill, "eye", UiTheme.Text, 44f);
            overviewText = UiKit.Label(pill, "", UiTheme.Body, UiTheme.Text);
            overviewPill = pillRow.gameObject;

            var dc = UiKit.Node("DemoHint", s);
            UiKit.Place(dc, new Vector2(0.5f, 0.55f), new Vector2(900f, 220f));
            UiKit.Img(dc, UiSprites.Rounded, UiTheme.Panel);
            demoText = UiKit.Label(dc, "スタートマーカーを映すと\n迷路が出ます", UiTheme.Body, UiTheme.Text, TextAnchor.MiddleCenter);
            UiKit.Fill(demoText.rectTransform, 40f, 20f, 40f, 20f);
            demoCard = dc.gameObject;

            var ag = UiKit.Node("Aim", s);
            UiKit.Fill(ag);
            reticle = UiKit.Icon(ag, "reticle", UiTheme.Text);
            UiKit.Place(reticle.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(260f, 260f));
            UiKit.Shadowed(reticle);
            aimText = UiKit.Label(ag, "", UiTheme.Body, UiTheme.Text, TextAnchor.UpperCenter, true);
            UiKit.Place(aimText.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(920f, 200f), new Vector2(0f, -260f));
            UiKit.Shadowed(aimText);
            aimGroup = ag.gameObject;

            var bottom = BottomColumn(s, 12f);
            overviewStatus = UiKit.Shadowed(UiKit.Label(bottom, "", UiTheme.Caption, UiTheme.Text));
            counters = UiKit.Shadowed(UiKit.Label(bottom, "", UiTheme.Caption, UiTheme.SubText));
            UiKit.Spacer(bottom, 4f);
            var ib = UiKit.Node("Items", bottom);
            var ibh = UiKit.Horizontal(ib.gameObject, 18f, null, TextAnchor.MiddleCenter);
            ibh.childForceExpandWidth = true;
            items[0] = new ItemView(ib, "hammer", "ハンマー", () => Fire(UiAct.Item, 1));
            items[1] = new ItemView(ib, "wall", "壁", () => Fire(UiAct.Item, 2));
            items[2] = new ItemView(ib, "smoke", "煙幕", () => Fire(UiAct.Item, 3));
            items[3] = new ItemView(ib, "trap", "トラップ", () => Fire(UiAct.Item, 4));
            itemBar = ib.gameObject;
            var cancel = UiKit.Pill(bottom, "キャンセル", "close", out _, 128f, null, UiTheme.Body);
            cancel.onClick.AddListener(() => Fire(UiAct.CancelAim));
            cancelButton = cancel.gameObject;
        }

        // ---- 結果 ----
        RoleChip resultChip;
        Text resultTitle, resultWinner, resultMine, resultWaiting, againText;
        readonly List<RowView> resultRows = new List<RowView>();
        Button againButton;

        void BuildResult()
        {
            var s = NewScreen(UiScreen.Result);
            var top = TopColumn(s);
            resultChip = Header(top, null, UiAct.ToTitle, out _);
            UiKit.Spacer(top, 120f);
            var card = UiKit.Card(top, 8f);
            resultTitle = UiKit.Label(card, "", 112, UiTheme.Text, TextAnchor.MiddleCenter, true);
            resultWinner = UiKit.Label(card, "", UiTheme.Heading, UiTheme.Text, TextAnchor.MiddleCenter, true);
            resultMine = UiKit.Label(card, "", UiTheme.Body, UiTheme.SubText, TextAnchor.MiddleCenter);
            UiKit.Spacer(card, 12f);
            UiKit.Divider(card);
            for (int i = 0; i < 8; i++) resultRows.Add(new RowView(card));

            var bottom = BottomColumn(s, 12f);
            resultWaiting = UiKit.Shadowed(UiKit.Label(bottom, "鬼が「もう一度」を押すのを待っています", UiTheme.Body, UiTheme.SubText, TextAnchor.MiddleCenter));
            againButton = UiKit.Primary(bottom, "もう一度", out againText);
            againButton.onClick.AddListener(() => Fire(UiAct.Again));
            UiKit.Pill(bottom, "タイトルへ", null, out _, 128f, null, UiTheme.Body)
                .onClick.AddListener(() => Fire(UiAct.ToTitle));
        }

        // ---- 画面全体にかかる効果（壁の中・すり抜け・罠・煙幕） ----
        GameObject wallFx, passFx, trapFx, smokeFx;
        Text passText, trapText, smokeText;
        Image smokeImage;
        Guide passGuide;

        void BuildEffects()
        {
            var fx = UiKit.Node("Effects", root);
            UiKit.Fill(fx);

            wallFx = FullScreen(fx, "Wall", new Color(UiTheme.Danger.r, UiTheme.Danger.g, UiTheme.Danger.b, 0.35f)).gameObject;
            var wt = UiKit.Shadowed(UiKit.Label(wallFx.transform, "壁の中", UiTheme.Display, UiTheme.Text, TextAnchor.MiddleCenter, true));
            UiKit.Place(wt.rectTransform, new Vector2(0.5f, 0.55f), new Vector2(1000f, 200f));

            passFx = FullScreen(fx, "PassThrough", new Color(0f, 0f, 0f, 0.82f)).gameObject;
            passText = UiKit.Label(passFx.transform, "", UiTheme.Heading, UiTheme.Text, TextAnchor.MiddleCenter, true);
            UiKit.Place(passText.rectTransform, new Vector2(0.5f, 0.72f), new Vector2(960f, 260f));
            passGuide = new Guide((RectTransform)passFx.transform, 0.42f);

            trapFx = FullScreen(fx, "Trap", new Color(0f, 0f, 0f, 0.97f)).gameObject;
            trapText = UiKit.Label(trapFx.transform, "", UiTheme.Heading, UiTheme.Text, TextAnchor.MiddleCenter, true);
            UiKit.Place(trapText.rectTransform, new Vector2(0.5f, 0.55f), new Vector2(960f, 300f));

            smokeImage = FullScreen(fx, "Smoke", new Color(0.92f, 0.93f, 0.95f, 0.96f));
            smokeFx = smokeImage.gameObject;
            smokeText = UiKit.Label(smokeFx.transform, "煙幕", UiTheme.Heading, new Color(0.35f, 0.38f, 0.45f), TextAnchor.MiddleCenter, true);
            UiKit.Place(smokeText.rectTransform, new Vector2(0.5f, 0.55f), new Vector2(960f, 200f));

            wallFx.SetActive(false);
            passFx.SetActive(false);
            trapFx.SetActive(false);
            smokeFx.SetActive(false);
        }

        static Image FullScreen(Transform parent, string name, Color color)
        {
            var rt = UiKit.Node(name, parent);
            UiKit.Fill(rt);
            return UiKit.Img(rt, null, color);
        }

        // ---- 短いお知らせ ----
        CanvasGroup toastGroup;
        Text toastText;

        void BuildToast()
        {
            var rt = UiKit.Node("Toast", root);
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.66f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(920f, 0f);
            UiKit.Img(rt, UiSprites.Rounded, UiTheme.PanelStrong);
            UiKit.Vertical(rt.gameObject, 0f, new RectOffset(44, 44, 30, 30));
            rt.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            toastText = UiKit.Label(rt, "", UiTheme.Body, UiTheme.Text, TextAnchor.MiddleCenter);
            toastGroup = rt.gameObject.AddComponent<CanvasGroup>();
            toastGroup.blocksRaycasts = false;
            toastGroup.alpha = 0f;
        }

        // ================================================================
        // 表示

        public void Render(UiState s)
        {
            if (current != s.screen)
            {
                foreach (var kv in screens) kv.Value.SetActive(kv.Key == s.screen);
                current = s.screen;
            }

            // 画面ごとの背景の暗さ（マーカーを映す画面ではカメラの映像を隠さない）
            float dim = s.screen switch
            {
                UiScreen.Title => 0.45f,
                UiScreen.Settings => 0.72f,
                UiScreen.MarkerCheck => 0.2f,
                UiScreen.Countdown => 0.25f,
                UiScreen.Result => 0.35f,
                _ => 0f,
            };
            var bc = backdrop.color;
            bc.a = Mathf.Lerp(bc.a, dim, 1f - Mathf.Exp(-Time.unscaledDeltaTime * 8f));
            backdrop.color = bc;

            switch (s.screen)
            {
                case UiScreen.Title: titleSummary.text = s.settingsSummary; break;
                case UiScreen.Settings: RenderSettings(s); break;
                case UiScreen.MarkerCheck: RenderMarkerCheck(s); break;
                case UiScreen.Placer: RenderPlacer(s); break;
                case UiScreen.Lobby: RenderLobby(s); break;
                case UiScreen.Positioning: RenderPositioning(s); break;
                case UiScreen.Countdown:
                    countChip.Set(s.role);
                    countText.text = s.countdown.ToString();
                    break;
                case UiScreen.Playing: RenderPlaying(s); break;
                case UiScreen.Result: RenderResult(s); break;
            }
            RenderEffects(s);

            toastGroup.alpha = string.IsNullOrEmpty(s.toast) ? 0f : s.toastAlpha;
            if (!string.IsNullOrEmpty(s.toast)) toastText.text = s.toast;
        }

        void RenderSettings(UiState s)
        {
            playersStepper.Set(s.playersValue, s.playersSub);
            sizeStepper.Set(s.sizeValue, s.sizeSub);
            cellsStepper.Set(s.cellsValue, s.cellsSub);
            timeStepper.Set(s.timeValue, null);
            hintIcon.sprite = UiSprites.Icon(s.hintWarn ? "warn" : "check");
            hintText.text = s.hint;
        }

        void RenderMarkerCheck(UiState s)
        {
            vuforiaLine.text = s.vuforiaLine;
            SyncRows(markerRows, markerRowsParent, s.markerRows);
            markerError.gameObject.SetActive(!string.IsNullOrEmpty(s.markerError));
            markerError.text = s.markerError;
            markerStepper.Set(s.markerSize, null);
        }

        void RenderPlacer(UiState s)
        {
            placerInfo.gameObject.SetActive(!string.IsNullOrEmpty(s.placerInfo));
            placerInfo.text = s.placerInfo;
            placerMaze.SetActive(s.placerArea != null);
            placerArea.text = s.placerArea;
            placerCells.text = s.placerCells;
            while (placerLines.Count < s.placerMarkers.Count)
                placerLines.Add(new MarkerLine(placerList));
            for (int i = 0; i < placerLines.Count; i++)
            {
                bool on = i < s.placerMarkers.Count;
                placerLines[i].go.SetActive(on);
                if (on) placerLines[i].Set(s.placerMarkers[i]);
            }
            placerEmpty.gameObject.SetActive(s.placerMarkers.Count == 0);
        }

        void RenderLobby(UiState s)
        {
            lobbyChip.Set(s.role);
            hostCard.SetActive(s.isHost);
            hostIp.text = s.localIp;
            hostOther.gameObject.SetActive(!string.IsNullOrEmpty(s.otherIps));
            hostOther.text = s.otherIps;
            ipCard.SetActive(s.needIp);
            peerCard.SetActive(!s.isHost && !s.needIp);
            peerText.text = s.peer;

            bool showRows = !s.needIp;
            for (int i = 0; i < lobbyRows.Count; i++) lobbyRows[i].Show(showRows && i < s.rows.Count, i < s.rows.Count ? s.rows[i] : default);
            lobbyRows[0].go.transform.parent.gameObject.SetActive(showRows);
            lobbyObstacle.gameObject.SetActive(s.showObstacleNote);
            diagCard.SetActive(!string.IsNullOrEmpty(s.diagnostics));
            diagText.text = s.diagnostics;

            lobbyWaiting.gameObject.SetActive(!string.IsNullOrEmpty(s.waiting));
            lobbyWaiting.text = s.waiting;
            connectButton.gameObject.SetActive(s.needIp);
            nextButton.gameObject.SetActive(s.isHost);
            UiKit.SetPrimary(nextButton, nextText, s.canProceed);
        }

        void RenderPositioning(UiState s)
        {
            posChip.Set(s.role);
            posBack.text = s.isHost ? "迷路の確認に戻る" : "役を選び直す";
            posInstruction.text = s.moveInstruction;
            for (int i = 0; i < posRows.Count; i++) posRows[i].Show(i < s.rows.Count, i < s.rows.Count ? s.rows[i] : default);
            posGuide.Set(s.showGuide, s.guideAngle, s.guideDist, s.role == UiRole.Oni ? UiTheme.Oni : UiTheme.Runner);
            posWaiting.gameObject.SetActive(!string.IsNullOrEmpty(s.waiting));
            posWaiting.text = s.waiting;
            startButton.gameObject.SetActive(s.isHost);
            UiKit.SetPrimary(startButton, startText, s.canProceed);
        }

        void RenderPlaying(UiState s)
        {
            playChip.Set(s.role);
            abortText.text = s.abortConfirm ? "もう一度押すと中断" : "中断";
            abortText.color = abortIcon.color = s.abortConfirm ? UiTheme.Danger : UiTheme.Text;
            timeText.gameObject.SetActive(!s.demo);
            timeText.text = s.time;
            timeText.color = s.timeLow ? UiTheme.Danger : UiTheme.Text;
            lostRow.SetActive(s.lostConnection);
            overviewPill.SetActive(!string.IsNullOrEmpty(s.overviewActive));
            overviewText.text = s.overviewActive;
            bool note = !string.IsNullOrEmpty(s.centerNote);
            demoCard.SetActive(s.demoNeedsMarker || note);
            demoText.text = note ? s.centerNote : "スタートマーカーを映すと\n迷路が出ます";

            bool aiming = s.aiming != 0;
            catcher.SetActive(aiming);
            aimGroup.SetActive(aiming);
            if (aiming)
            {
                reticle.color = s.aimValid ? UiTheme.Text : UiTheme.Faint;
                aimText.text = s.aimGuide;
                aimText.color = s.aimValid ? UiTheme.Text : UiTheme.SubText;
            }
            itemBar.SetActive(!aiming);
            overviewStatus.gameObject.SetActive(!aiming && !string.IsNullOrEmpty(s.overviewStatus));
            overviewStatus.text = s.overviewStatus;
            counters.gameObject.SetActive(!aiming);
            counters.text = s.counters;
            cancelButton.SetActive(aiming);
            for (int i = 0; i < items.Length; i++) items[i].Set(s.itemCounts[i], s.itemsUsable);
        }

        void RenderResult(UiState s)
        {
            resultChip.Set(s.role);
            resultTitle.text = s.oniWon ? "つかまえた" : "逃げ切り";
            resultTitle.color = s.oniWon ? UiTheme.Oni : UiTheme.Runner;
            resultWinner.text = s.oniWon ? "鬼の勝ち" : "逃げる役の勝ち";
            resultMine.text = s.iWon ? "あなたの勝ち" : "あなたの負け";
            for (int i = 0; i < resultRows.Count; i++) resultRows[i].Show(i < s.resultRows.Count, i < s.resultRows.Count ? s.resultRows[i] : default);
            resultWaiting.gameObject.SetActive(!s.isHost);
            againButton.gameObject.SetActive(s.isHost);
            UiKit.SetPrimary(againButton, againText, true);
        }

        void RenderEffects(UiState s)
        {
            wallFx.SetActive(s.insideWall);
            passFx.SetActive(s.passThrough);
            if (s.passThrough)
            {
                passText.text = s.passMessage;
                passGuide.Set(true, s.passAngle, s.passDist, UiTheme.Text);
            }
            bool trapped = s.trappedSeconds > 0f;
            trapFx.SetActive(trapped);
            if (trapped) trapText.text = $"罠にかかった\nあと {s.trappedSeconds:0.0} 秒";
            bool smoked = !trapped && s.smokeAlpha > 0f;
            smokeFx.SetActive(smoked);
            if (smoked)
            {
                smokeImage.color = new Color(0.92f, 0.93f, 0.95f, 0.96f * s.smokeAlpha);
                var tc = smokeText.color;
                tc.a = s.smokeAlpha;
                smokeText.color = tc;
            }
        }

        void SyncRows(List<RowView> views, Transform parent, List<UiRow> rows)
        {
            while (views.Count < rows.Count) views.Add(new RowView(parent));
            for (int i = 0; i < views.Count; i++) views[i].Show(i < rows.Count, i < rows.Count ? rows[i] : default);
        }

        // ================================================================
        // 部品

        /// <summary>自分の役の札（色の点＋名前）</summary>
        class RoleChip
        {
            readonly GameObject go;
            readonly Image dot;
            readonly Text text;

            public RoleChip(Transform parent)
            {
                var rt = UiKit.Node("RoleChip", parent);
                UiKit.Img(rt, UiSprites.Rounded, UiTheme.PanelStrong, 38f);
                UiKit.Horizontal(rt.gameObject, 14f, new RectOffset(28, 34, 0, 0), TextAnchor.MiddleCenter);
                UiKit.Size(rt, -1f, 76f);
                dot = UiKit.Icon(rt, "dot", UiTheme.Text, 26f);
                text = UiKit.Label(rt, "", UiTheme.Caption, UiTheme.Text, TextAnchor.MiddleLeft, true);
                go = rt.gameObject;
            }

            public void Set(UiRole r)
            {
                go.SetActive(r != UiRole.None);
                text.text = r == UiRole.Oni ? "鬼" : r == UiRole.Runner ? "逃げる役" : r == UiRole.Demo ? "デモ" : r == UiRole.Guest ? "参加者" : "配置係";
                dot.color = r == UiRole.Oni ? UiTheme.Oni : r == UiRole.Runner ? UiTheme.Runner : UiTheme.SubText;
            }
        }

        /// <summary>状態の一覧の1行：記号・項目名・状態</summary>
        class RowView
        {
            public readonly GameObject go;
            readonly Image icon;
            readonly Text label, value;

            public RowView(Transform parent)
            {
                var rt = UiKit.Node("Row", parent);
                UiKit.Horizontal(rt.gameObject, 22f, new RectOffset(0, 0, 8, 8), TextAnchor.MiddleLeft);
                UiKit.MinHeight(rt, 80f);
                icon = UiKit.Icon(rt, "check", UiTheme.Text, 40f);
                label = UiKit.Label(rt, "", UiTheme.Body, UiTheme.Text);
                UiKit.Size(label, -1f, -1f, 1f);
                value = UiKit.Label(rt, "", UiTheme.Body, UiTheme.Text, TextAnchor.MiddleRight);
                UiKit.Size(value, -1f, -1f, 1.3f);
                go = rt.gameObject;
            }

            public void Show(bool on, UiRow r)
            {
                go.SetActive(on);
                if (!on) return;
                label.text = r.label;
                value.text = r.value;
                icon.gameObject.SetActive(r.kind != RowKind.Plain);
                switch (r.kind)
                {
                    case RowKind.Ok:
                        icon.sprite = UiSprites.Icon("check");
                        icon.color = UiTheme.Text;
                        value.color = UiTheme.Text;
                        break;
                    case RowKind.Wait:
                        icon.sprite = UiSprites.Icon("wait");
                        icon.color = UiTheme.Faint;
                        value.color = UiTheme.SubText;
                        break;
                    case RowKind.Error:
                        icon.sprite = UiSprites.Icon("warn");
                        icon.color = UiTheme.Danger;
                        value.color = UiTheme.Danger;
                        break;
                    default:
                        value.color = UiTheme.Text;
                        break;
                }
            }
        }

        /// <summary>値を－／＋で変える行</summary>
        class Stepper
        {
            readonly Text value, sub;

            public Stepper(Transform parent, string label, Action minus, Action plus)
            {
                var rt = UiKit.Node("Stepper", parent);
                UiKit.Horizontal(rt.gameObject, 22f, new RectOffset(0, 0, 22, 22), TextAnchor.MiddleLeft);
                UiKit.MinHeight(rt, 190f);
                var left = UiKit.Node("Left", rt);
                UiKit.Vertical(left.gameObject, 10f, null, TextAnchor.MiddleLeft);
                UiKit.Size(left, -1f, -1f, 1f);
                UiKit.Label(left, label, UiTheme.Caption, UiTheme.SubText);
                value = UiKit.Label(left, "", UiTheme.Heading, UiTheme.Text, TextAnchor.MiddleLeft, true);
                sub = UiKit.Label(left, "", UiTheme.Caption, UiTheme.SubText);
                UiKit.RoundButton(rt, "minus").onClick.AddListener(() => minus());
                UiKit.RoundButton(rt, "plus").onClick.AddListener(() => plus());
            }

            public void Set(string v, string s)
            {
                value.text = v;
                sub.gameObject.SetActive(!string.IsNullOrEmpty(s));
                sub.text = s;
            }
        }

        /// <summary>アイテムのボタン：アイコン・名前・持っている数</summary>
        class ItemView
        {
            readonly Button button;
            readonly Text count;
            readonly CanvasGroup group;

            public ItemView(Transform parent, string icon, string name, Action click)
            {
                var rt = UiKit.Node("Item_" + icon, parent);
                var img = UiKit.Img(rt, UiSprites.Rounded, UiTheme.PanelStrong, 40f);
                img.raycastTarget = true;
                button = rt.gameObject.AddComponent<Button>();
                button.targetGraphic = img;
                button.transition = Selectable.Transition.None;
                rt.gameObject.AddComponent<PressScale>();
                group = rt.gameObject.AddComponent<CanvasGroup>();
                UiKit.Size(rt, -1f, 216f, 1f);

                var ic = UiKit.Icon(rt, icon, UiTheme.Text);
                UiKit.Place(ic.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(96f, 96f), new Vector2(0f, 20f));
                var label = UiKit.Label(rt, name, UiTheme.Caption, UiTheme.Text, TextAnchor.MiddleCenter);
                label.rectTransform.anchorMin = new Vector2(0f, 0f);
                label.rectTransform.anchorMax = new Vector2(1f, 0f);
                label.rectTransform.pivot = new Vector2(0.5f, 0f);
                label.rectTransform.sizeDelta = new Vector2(-12f, 56f);
                label.rectTransform.anchoredPosition = new Vector2(0f, 14f);
                label.resizeTextForBestFit = true;
                label.resizeTextMinSize = 22;
                label.resizeTextMaxSize = UiTheme.Caption;
                count = UiKit.Label(rt, "", UiTheme.Caption, UiTheme.Text, TextAnchor.UpperRight, true);
                count.rectTransform.anchorMin = count.rectTransform.anchorMax = new Vector2(1f, 1f);
                count.rectTransform.pivot = new Vector2(1f, 1f);
                count.rectTransform.sizeDelta = new Vector2(100f, 50f);
                count.rectTransform.anchoredPosition = new Vector2(-18f, -14f);
                button.onClick.AddListener(() => click());
            }

            public void Set(int n, bool usable)
            {
                count.text = $"×{n}";
                bool on = usable && n > 0;
                button.interactable = on;
                group.alpha = on ? 1f : 0.4f;
            }
        }

        /// <summary>行き先への矢印と、残りの距離（矢印が上を向いていれば、まっすぐ前）</summary>
        class Guide
        {
            readonly GameObject go;
            readonly Image arrow;
            readonly Text dist;

            public Guide(RectTransform parent, float y)
            {
                var rt = UiKit.Node("Guide", parent);
                UiKit.Place(rt, new Vector2(0.5f, y), new Vector2(460f, 460f));
                arrow = UiKit.Shadowed(UiKit.Icon(rt, "arrow", UiTheme.Text));
                UiKit.Place(arrow.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(280f, 280f), new Vector2(0f, 60f));
                dist = UiKit.Shadowed(UiKit.Label(rt, "", UiTheme.Heading, UiTheme.Text, TextAnchor.MiddleCenter, true));
                dist.rectTransform.anchorMin = new Vector2(0f, 0f);
                dist.rectTransform.anchorMax = new Vector2(1f, 0f);
                dist.rectTransform.pivot = new Vector2(0.5f, 0f);
                dist.rectTransform.sizeDelta = new Vector2(0f, 90f);
                dist.rectTransform.anchoredPosition = Vector2.zero;
                go = rt.gameObject;
            }

            public void Set(bool show, float angle, float d, Color color)
            {
                go.SetActive(show);
                if (!show) return;
                arrow.rectTransform.localEulerAngles = new Vector3(0f, 0f, -angle);
                arrow.color = color;
                dist.text = $"あと {d:0.0}m";
            }
        }
    }
}
