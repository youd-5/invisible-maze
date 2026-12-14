using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using UnityEngine;
using Vuforia;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace InvisibleMaze
{
    /// <summary>
    /// AR迷路 鬼ごっこ（2人用）。
    /// ・最初に役（鬼 / 逃げる役）を選び、同じWi-Fiで2台をつなぐ（逃げる役が鬼のIPを入力）
    /// ・スタートマーカーを読む → その場所に迷路が出る（以降ずっと見える）。迷路の形は鬼のスマホが決める
    /// ・2人とも迷路を置けたら、鬼が「スタート」→ 3秒後に開始。制限時間1分
    /// ・俯瞰マーカー → 迷路を真上から見た図に、自分・相手の位置を数秒表示
    /// ・アイテムマーカー → ハンマー（目の前の壁を壊す）/ 壁（目の前に壁を作る）が手に入る
    /// ・スマホが壁の中に入る → ブザー＋振動
    /// ・鬼が逃げる役の背中のマーカーを読む → 鬼の勝ち。時間切れ → 逃げる役の勝ち
    /// </summary>
    public partial class InvisibleMazeGame : MonoBehaviour
    {
        enum Role { None, Oni, Runner, Demo, Placer }
        // Lobby＝画面1（迷路の確認と接続） → Positioning＝画面2（スタート地点へ移動。迷路は隠す） → Countdown → Playing
        enum Phase { Lobby = 0, Countdown = 1, Playing = 2, OniWin = 3, RunnerWin = 4, Positioning = 5 }

        struct WallEdit
        {
            public string id;
            public MazeLayout.Edge edge;
            public bool present;
            public float t;
        }

        [Header("マーカー画像（印刷したものと同じ画像）")]
        public Texture2D startMarker;
        [Tooltip("逃げる役が背中に付けるマーカー")] public Texture2D runnerMarker;
        [Tooltip("道中に置く俯瞰マーカー")] public Texture2D[] overviewMarkers;
        public Texture2D hammerMarker;
        public Texture2D wallItemMarker;
        public Texture2D smokeItemMarker;
        public Texture2D trapItemMarker;
        [Tooltip("印刷したマーカーの横幅（メートル）。実物を測って合わせること")]
        public float markerWidth = 0.20f;

        [Header("迷路サイズ")]
        [Tooltip("迷路の一辺（メートル）")] public float mazeSize = 5f;
        [Tooltip("壁の高さ（メートル）")] public float wallHeight = 3f;
        [Tooltip("一辺のマス数。5m÷5 = 通路幅1m")] public int cells = 5;
        [Tooltip("壁の厚み（メートル）")] public float wallThickness = 0.06f;
        [Tooltip("スタートマーカーの中心から迷路の入口までの距離（メートル）")] public float entranceGap = 0.15f;

        [Tooltip("0なら毎回ランダムな迷路。それ以外は固定の迷路（鬼側の設定が使われる）")] public int seed = 0;

        [Header("ルール")]
        public float timeLimit = 60f;
        public float countdown = 3f;
        [Tooltip("俯瞰図を表示する秒数")] public float overviewDuration = 5f;
        [Tooltip("同じ俯瞰マーカーを再使用できるまでの秒数")] public float overviewCooldown = 20f;
        [Tooltip("同じアイテムマーカーから再びアイテムを取れるまでの秒数")] public float itemCooldown = 20f;
        [Tooltip("アイテムを同時に持てる数（種類ごと）")] public int maxItems = 3;
        [Tooltip("煙幕で相手の画面が見えなくなる秒数")] public float smokeDuration = 3f;
        [Tooltip("罠を踏んだとき画面が真っ暗になる秒数")] public float trapDuration = 3f;
        [Tooltip("罠を踏んだとみなす半径（m）")] public float trapRadius = 0.4f;
        [Tooltip("スマホを点ではなくこの半径の円として当たり判定する（メートル）")] public float playerRadius = 0.08f;

        [Header("見た目")]
        [Tooltip("壁のマテリアル（不透明）")] public Material wallMaterial;
        public Color wallColor = new Color(0.55f, 0.75f, 0.95f, 1f);
        public Color overviewBackground = new Color(0.08f, 0.1f, 0.15f, 1f);
        [Tooltip("迷路を描くレイヤー（ARカメラと俯瞰カメラの両方に映る）")] public int mazeLayer = 29;
        [Tooltip("俯瞰図にだけ映すもの（床・位置）のレイヤー")] public int overviewOnlyLayer = 30;

        [Header("デバッグ")]
        [Tooltip("相手がいなくても鬼がスタートできる（エディタでの確認用）")] public bool allowSoloStart = false;
        [Tooltip("古い画面表示（OnGUI）に戻す。新しい画面は InvisibleMazeGame.UI.cs と Scripts/UI にある")] public bool legacyGui = false;

        // --- 役割と通信 ---
        Role role = Role.None;
        MazeNet net;
        string ipInput = "192.168.";
        string localIp = "";
        List<string> localIpCandidates = new List<string>();
        float nextPokeTime;
        float nextSendTime;

        // --- 共有される状態（鬼が決める） ---
        Phase phase = Phase.Lobby;
        int mazeSeed;
        int round;
        float phaseEnd;   // 鬼側：今のフェーズが終わる時刻
        float timeLeft;   // 今のフェーズの残り秒数（逃げる役は鬼から受け取る）

        // --- 相手 ---
        bool remoteAnchored;
        Vector2 remotePos, remotePosSmooth;
        float remoteYaw;

        // --- 迷路 ---
        bool anchored;
        Vector3 anchorPos, anchorFwd;
        MazeLayout layout;
        int builtSeed, builtCells;
        float builtSize;

        // ---- 迷路の設定（タイトルの「迷路の設定」で変える。鬼の設定が逃げる役にも使われる） ----
        const float MinMazeSize = 5f, MaxMazeSize = 10f;
        const int MinCells = 5, MaxCells = 10;
        const float MinTimeLimit = 30f, MaxTimeLimit = 180f;
        const string MazeSizePrefKey = "MazeSizeMeters", CellsPrefKey = "MazeCells", TimeLimitPrefKey = "TimeLimitSeconds";
        bool mazeSettings;

        void LoadMazeSettings()
        {
            mazeSize = Mathf.Clamp(PlayerPrefs.GetFloat(MazeSizePrefKey, mazeSize), MinMazeSize, MaxMazeSize);
            cells = Mathf.Clamp(PlayerPrefs.GetInt(CellsPrefKey, cells), MinCells, MaxCells);
            timeLimit = Mathf.Clamp(PlayerPrefs.GetFloat(TimeLimitPrefKey, timeLimit), MinTimeLimit, MaxTimeLimit);
        }

        void SaveMazeSettings()
        {
            PlayerPrefs.SetFloat(MazeSizePrefKey, mazeSize);
            PlayerPrefs.SetInt(CellsPrefKey, cells);
            PlayerPrefs.SetFloat(TimeLimitPrefKey, timeLimit);
            PlayerPrefs.Save();
        }
        int builtEditCount = -1;
        Transform mazeRoot, wallsRoot;
        readonly List<WallEdit> edits = new List<WallEdit>();
        int editCounter;

        // --- 俯瞰図・目印 ---
        Transform myIcon, remoteIcon, previewBar;
        Renderer startSpotOni, startSpotRunner;
        Renderer previewRenderer;
        Material wallMat, floorMat, meMat, oniMat, runnerMat, hammerPreviewMat, wallPreviewMat;
        Camera cam, overviewCam;
        float overviewUntil;

        // --- マーカー ---
        ImageTargetBehaviour startTarget, runnerTarget, hammerTarget, wallItemTarget, smokeTarget, trapTarget;
        readonly Dictionary<ImageTargetBehaviour, string> overviewTargets = new Dictionary<ImageTargetBehaviour, string>();
        readonly Dictionary<string, float> readyTime = new Dictionary<string, float>();
        readonly Dictionary<ObserverBehaviour, Status> lastStatus = new Dictionary<ObserverBehaviour, Status>();

        // --- プレイヤー ---
        int hammers, wallItems, smokes, traps;
        int smokeSeqSent, lastSmokeSeqRecv;
        float smokedUntil, trappedUntil;
        Material trapMat;
        bool insideWall;
        int wallHitCount;
        float nextVibrateTime;
        string toast;
        float toastUntil;
        AudioSource buzzer;

        // デモ（1人・通信なし）は、迷路を自分で決めるので鬼と同じ「ホスト」として扱う
        // 配置係（マーカーを置く人）も、迷路の範囲を出すために自分で迷路を作るので「ホスト」扱い（通信はしない）
        bool IsHost => role == Role.Oni || role == Role.Demo || role == Role.Placer;
        bool IsDemo => role == Role.Demo;
        bool IsPlacer => role == Role.Placer;

        // マーカー確認モード（タイトルから入る。全マーカーの読み取り状態を一覧表示）
        bool markerCheck;
        readonly List<(string label, ImageTargetBehaviour target)> allTargets = new List<(string, ImageTargetBehaviour)>();
        bool Ended => phase == Phase.OniWin || phase == Phase.RunnerWin;
        bool OverviewActive => phase == Phase.Playing && Time.time < overviewUntil;
        float PlayElapsed => phase == Phase.Playing ? timeLimit - timeLeft : 0f;

        // ================================================================
        void Awake()
        {
            cam = Camera.main;
            // マーカー確認画面で変えた大きさを覚えておく（iPadに表示する場合など）
            markerWidth = Mathf.Clamp(PlayerPrefs.GetFloat(MarkerWidthPrefKey, markerWidth), 0.03f, 0.6f);
            LoadMazeSettings();
            buzzer = gameObject.AddComponent<AudioSource>();
            buzzer.clip = CreateBuzzerClip();
            buzzer.loop = true;
            buzzer.playOnAwake = false;

            var baseMat = wallMaterial != null ? wallMaterial : new Material(Shader.Find("Standard"));
            Material Make(Color c) => new Material(baseMat) { color = c };
            wallMat = Make(wallColor);
            floorMat = Make(new Color(0.25f, 0.28f, 0.3f));
            meMat = Make(new Color(1f, 0.85f, 0.1f));
            oniMat = Make(UiTheme.Oni); // 朱：画面の文字・床の丸・アバターで同じ色
            runnerMat = Make(new Color(0.2f, 0.9f, 0.5f));
            hammerPreviewMat = Make(new Color(0.95f, 0.95f, 0.95f)); // 照準の目印は白（朱・緑は役の色なので使わない）
            trapMat = Make(new Color(0.45f, 0.1f, 0.1f));
            wallPreviewMat = Make(new Color(0.95f, 0.95f, 0.95f));

            cam.cullingMask &= ~(1 << overviewOnlyLayer); // ARカメラには俯瞰専用のものを映さない
            CreateOverviewCamera();

            VuforiaApplication.Instance.OnVuforiaInitialized += err => vuforiaInitResult = err.ToString();
            VuforiaApplication.Instance.OnVuforiaStarted += OnVuforiaStarted;
        }

        // --- 診断用（待機画面に表示して、動かないときの原因を探す） ---
        string vuforiaInitResult = "待機中";
        bool vuforiaStarted;
        int targetsCreated, targetsWanted;
        string diagError;

        void RefreshLocalIp()
        {
            localIpCandidates = MazeNet.LocalIPv4Candidates();
            localIp = localIpCandidates.Count > 0 ? localIpCandidates[0] : "（取得できません）";
        }

        /// <summary>アプリが裏から戻ったら、通信をつなぎ直す（iPhoneは裏に回ると通信が止まるため）</summary>
        void OnApplicationPause(bool paused)
        {
            if (paused || net == null) return;
            net.Reopen();
            RefreshLocalIp();
            nextPokeTime = 0f;
        }

        void OnDestroy()
        {
            if (VuforiaApplication.Instance != null)
                VuforiaApplication.Instance.OnVuforiaStarted -= OnVuforiaStarted;
            net?.Dispose();
        }

        void CreateOverviewCamera()
        {
            overviewCam = new GameObject("OverviewCamera").AddComponent<Camera>();
            overviewCam.orthographic = true;
            overviewCam.clearFlags = CameraClearFlags.SolidColor;
            overviewCam.backgroundColor = overviewBackground;
            overviewCam.cullingMask = (1 << mazeLayer) | (1 << overviewOnlyLayer);
            overviewCam.depth = cam.depth + 10; // ARカメラの映像より手前に描く
            overviewCam.nearClipPlane = 0.1f;
            overviewCam.farClipPlane = 30f;
            overviewCam.enabled = false;
        }

        void OnVuforiaStarted()
        {
            vuforiaStarted = true;
            // 歩き回ってもマーカーの位置を覚えておくためにデバイストラッキングを有効化
            try
            {
                var dpb = VuforiaBehaviour.Instance.DevicePoseBehaviour;
                if (dpb == null) diagError = "DevicePoseBehaviour がありません";
                else if (!dpb.enabled) dpb.enabled = true;
            }
            catch (System.Exception e) { diagError = "DevicePose: " + e.Message; }

            CreateAllTargets();
        }

        /// <summary>
        /// 全マーカーを、今の大きさ（markerWidth）でVuforiaに登録し直す。
        /// マーカー確認画面で大きさを変えたときにも呼ぶ。
        /// </summary>
        void CreateAllTargets()
        {
            // すでに登録してあるものは消す
            foreach (var t in new[] { startTarget, runnerTarget, hammerTarget, wallItemTarget, smokeTarget, trapTarget })
                if (t != null) Destroy(t.gameObject);
            foreach (var t in overviewTargets.Keys)
                if (t != null) Destroy(t.gameObject);
            overviewTargets.Clear();
            lastStatus.Clear();
            targetsCreated = targetsWanted = 0;
            diagError = null;

            var factory = VuforiaBehaviour.Instance.ObserverFactory;
            startTarget = CreateTarget(factory, startMarker, "Start");
            runnerTarget = CreateTarget(factory, runnerMarker, "Runner");
            hammerTarget = CreateTarget(factory, hammerMarker, "Item_Hammer");
            wallItemTarget = CreateTarget(factory, wallItemMarker, "Item_Wall");
            smokeTarget = CreateTarget(factory, smokeItemMarker, "Item_Smoke");
            trapTarget = CreateTarget(factory, trapItemMarker, "Item_Trap");
            if (overviewMarkers != null)
            {
                for (int i = 0; i < overviewMarkers.Length; i++)
                {
                    string label = ((char)('A' + i)).ToString();
                    var t = CreateTarget(factory, overviewMarkers[i], "Overview_" + label);
                    if (t != null) overviewTargets[t] = label;
                }
            }

            // マーカー確認モードで一覧表示する順番
            allTargets.Clear();
            allTargets.Add(("スタート", startTarget));
            allTargets.Add(("RUNNER", runnerTarget));
            foreach (var kv in overviewTargets) allTargets.Add(("俯瞰 " + kv.Value, kv.Key));
            allTargets.Add(("ハンマー", hammerTarget));
            allTargets.Add(("壁", wallItemTarget));
            allTargets.Add(("煙幕", smokeTarget));
            allTargets.Add(("トラップ", trapTarget));
        }

        ImageTargetBehaviour CreateTarget(ObserverFactory factory, Texture2D tex, string targetName)
        {
            targetsWanted++;
            if (tex == null) { diagError = $"{targetName} の画像が未設定"; return null; }
            try
            {
                var target = factory.CreateImageTarget(ToRGB24(tex), markerWidth, targetName);
                target.OnTargetStatusChanged += OnTargetStatusChanged;
                targetsCreated++;
                return target;
            }
            catch (System.Exception e)
            {
                diagError = $"{targetName}: {e.Message}";
                Debug.LogException(e);
                return null;
            }
        }

        /// <summary>Vuforiaに渡せる形式（RGB24・読み取り可能）にコピーする</summary>
        static Texture2D ToRGB24(Texture2D src)
        {
            var dst = new Texture2D(src.width, src.height, TextureFormat.RGB24, false);
            dst.SetPixels32(src.GetPixels32());
            dst.Apply();
            return dst;
        }

        // ================================================================
        // 役割の選択
        void ChooseRole(Role r)
        {
            LoadMazeSettings(); // 前に逃げる役で鬼の設定に合わせていても、自分の設定に戻す
            role = r;
            net = new MazeNet(r == Role.Oni);
            RefreshLocalIp();
            if (IsHost)
            {
                // 役を選び直したときに、相手が持っている古いラウンドの情報と混ざらないよう、番号は乱数から始める
                round = Random.Range(1, 1000000);
                NewRound(); // 鬼が最初の迷路を決める
            }
            if (IsDemo)
            {
                // デモは待機・カウントダウンなしで、すぐ遊べる状態にする（制限時間なし）
                phase = Phase.Playing;
                timeLeft = 0f;
            }
        }

        /// <summary>
        /// 役の選択画面に戻る。通信を切り、迷路の形・アイテムなどを消す。
        /// 迷路を置いた位置も忘れるので、次はスタートマーカーを読み直して迷路を置き直す。
        /// </summary>
        void ReturnToTitle()
        {
            StopBuzzer();
            anchored = false;
            net?.Dispose();
            net = null;
            role = Role.None;
            phase = Phase.Lobby;
            mazeSeed = 0;
            round = 0;
            timeLeft = 0f;
            remoteAnchored = false;
            ResetRoundLocal();
            if (mazeRoot != null) Destroy(mazeRoot.gameObject);
            mazeRoot = null;
            layout = null;
            builtSeed = 0;
            overviewCam.enabled = false;
            abortConfirmUntil = 0f;
        }

        float abortConfirmUntil;

        /// <summary>プレイ中の「中断」。押し間違い防止のため、2秒以内に2回押したら中断する</summary>
        void AbortPressed()
        {
            if (Time.time < abortConfirmUntil) { ReturnToTitle(); return; }
            abortConfirmUntil = Time.time + 2f;
            ShowToast("もう一度押すと中断して、役の選択に戻ります", 2f);
        }

        /// <summary>鬼：新しいラウンドを始める（迷路を作り直してロビーへ）</summary>
        void NewRound()
        {
            round++;
            mazeSeed = seed != 0 ? seed : Random.Range(1, int.MaxValue);
            phase = Phase.Lobby;
            ResetRoundLocal();
        }

        /// <summary>ラウンドごとにリセットするもの（両方の役で使う）</summary>
        void ResetRoundLocal()
        {
            edits.Clear();
            editCounter = 0;
            hammers = wallItems = 0;
            ResetItemEffects();
            wallHitCount = 0;
            overviewUntil = 0f;
            readyTime.Clear();
            builtEditCount = -1;
            passThrough = false;
            passThroughCount = 0;
            aiming = Aim.None;
            StopBuzzer();
        }

        // ================================================================
        // マーカーイベント
        void OnTargetStatusChanged(ObserverBehaviour behaviour, TargetStatus status)
        {
            lastStatus.TryGetValue(behaviour, out var prev);
            lastStatus[behaviour] = status.Status;

            // 「カメラに映って新しく認識された瞬間」だけをイベントとして扱う
            bool justRecognized = status.Status == Status.TRACKED && prev != Status.TRACKED;
            if (!justRecognized || role == Role.None) return;

            if (behaviour == startTarget) SetAnchor(startTarget.transform.position, startTarget.transform.forward);
            else if (behaviour == runnerTarget) { /* 見通しの判定が要るので Update() で毎フレーム調べる */ }
            else if (behaviour == hammerTarget) OnItemMarker("hammer");
            else if (behaviour == wallItemTarget) OnItemMarker("wall");
            else if (behaviour == smokeTarget) OnItemMarker("smoke");
            else if (behaviour == trapTarget) OnItemMarker("trap");
            else if (behaviour is ImageTargetBehaviour it && overviewTargets.TryGetValue(it, out var label)) OnOverviewMarker(label);
        }

        void SetAnchor(Vector3 pos, Vector3 fwd)
        {
            if (!anchored)
                ShowToast(mazeSeed != 0 ? "迷路を置きました" : "位置を記録しました。鬼とつながると迷路が出ます");
            anchored = true;
            anchorPos = pos;
            anchorFwd = fwd;
        }

        float nextBlockedToastTime;

        /// <summary>
        /// 鬼がRUNNERマーカーを捉えているときに呼ぶ。鬼のスマホとマーカーの間に迷路の壁があれば捕まえられない。
        /// マーカーを映し続けている間は毎フレーム呼ばれるので、回り込んで見通しが通った瞬間に捕まえられる。
        /// </summary>
        void TryCatchRunner(bool ignoreWalls = false)
        {
            if (!IsHost || phase != Phase.Playing) return;
            if (passThrough) return; // すり抜けて元のマスに戻るまでは捕まえられない
            if (!ignoreWalls && mazeRoot != null && layout != null && runnerTarget != null)
            {
                var marker = mazeRoot.InverseTransformPoint(runnerTarget.transform.position);
                if (layout.SegmentHitsWall(PlayerLocalXZ(), new Vector2(marker.x, marker.z)))
                {
                    if (Time.time >= nextBlockedToastTime)
                    {
                        ShowToast(IsDemo ? "RUNNERマーカー：壁越しなので無効" : "壁の向こうにいるので捕まえられません", 1.5f);
                        nextBlockedToastTime = Time.time + 2f;
                    }
                    return;
                }
            }
            if (IsDemo)
            {
                // デモでは勝敗にせず、読み取れたことだけ知らせる
                if (Time.time >= nextBlockedToastTime)
                {
                    ShowToast("RUNNERマーカー：読み取りOK（鬼ならここで勝ち）", 1.5f);
                    nextBlockedToastTime = Time.time + 2f;
                }
                return;
            }
            phase = Phase.OniWin; // 次の送信で逃げる役にも伝わる
            EndRoundLocal();
        }

        bool UseCooldown(string key, float cooldown, string name)
        {
            readyTime.TryGetValue(key, out var ready);
            if (Time.time < ready)
            {
                ShowToast($"{name} はあと {Mathf.CeilToInt(ready - Time.time)} 秒使えません");
                return false;
            }
            readyTime[key] = Time.time + cooldown;
            return true;
        }

        void OnOverviewMarker(string label)
        {
            if (phase != Phase.Playing) return;
            if (!UseCooldown("overview_" + label, overviewCooldown, $"俯瞰マーカー {label}")) return;
            overviewUntil = Time.time + overviewDuration;
        }

        void OnItemMarker(string kind)
        {
            if (phase != Phase.Playing) return;
            var item = kind == "hammer" ? Aim.Hammer : kind == "wall" ? Aim.Wall : kind == "smoke" ? Aim.Smoke : Aim.Trap;
            if (ItemCount(item) >= maxItems) { ShowToast("これ以上持てません"); return; }
            // デモでは試しやすいよう、同じアイテムマーカーからすぐ何度でも取れる（待ち時間なし）
            if (!IsDemo && !UseCooldown("item_" + kind, itemCooldown, ItemName(item))) return;
            AddItem(item, +1);
            ShowToast($"{ItemName(item)}を手に入れた！");
        }

        // ================================================================
        // アイテムを使う
        //   ハンマー・壁・トラップ：①ボタンをタップ → 画面中央に照準 → ②狙って画面をタップで実行
        //   煙幕：ボタンをタップするとすぐ使う（相手の画面が数秒、煙で見えなくなる）

        enum Aim { None, Hammer, Wall, Smoke, Trap }
        Aim aiming = Aim.None;
        const float AimRange = 3.5f; // 照準が届く距離（m）

        static string ItemName(Aim a) => a == Aim.Hammer ? "ハンマー" : a == Aim.Wall ? "壁" : a == Aim.Smoke ? "煙幕" : "トラップ";

        int ItemCount(Aim a) => a == Aim.Hammer ? hammers : a == Aim.Wall ? wallItems : a == Aim.Smoke ? smokes : a == Aim.Trap ? traps : 0;

        void AddItem(Aim a, int delta)
        {
            if (a == Aim.Hammer) hammers += delta;
            else if (a == Aim.Wall) wallItems += delta;
            else if (a == Aim.Smoke) smokes += delta;
            else if (a == Aim.Trap) traps += delta;
        }

        /// <summary>
        /// 照準（画面の中央＝カメラの正面）の先にある、アイテムを使う場所を求める。
        /// ハンマー：視線が最初に当たる壁。　壁：視線が当たる床の点に一番近いマスの境目。
        /// トラップ：視線が当たる床の点（floorPoint に返す）。
        /// 使えないときは false と、その理由を返す。
        /// </summary>
        bool GetAimTarget(Aim kind, out MazeLayout.Edge edge, out string reason) => GetAimTarget(kind, out edge, out _, out reason);

        bool GetAimTarget(Aim kind, out MazeLayout.Edge edge, out Vector2 floorPoint, out string reason)
        {
            edge = default;
            floorPoint = default;
            reason = "";
            if (layout == null || mazeRoot == null) { reason = "迷路がありません"; return false; }
            var o = mazeRoot.InverseTransformPoint(cam.transform.position);
            var d = mazeRoot.InverseTransformDirection(cam.transform.forward).normalized;
            bool hitWall = layout.RaycastWall(o, d, wallHeight, AimRange, out float tWall, out var wallEdge);

            if (kind == Aim.Hammer)
            {
                if (!hitWall) { reason = "壊したい壁に照準を合わせてください"; return false; }
                edge = wallEdge;
                if (layout.IsBoundary(edge)) { reason = "外側の壁は壊せません"; return false; }
                if (!layout.HasWall(edge)) { reason = "壊したい壁に照準を合わせてください"; return false; }
                return true;
            }

            // 壁・トラップ：床に照準を当てる
            string what = kind == Aim.Trap ? "罠を置きたい" : "壁を作りたい";
            if (d.y > -0.05f) { reason = $"{what}床に照準を向けてください"; return false; }
            float tFloor = -o.y / d.y;
            if (tFloor > AimRange) { reason = "遠すぎます（3.5m以内）"; return false; }
            if (hitWall && tWall < tFloor) { reason = "その場所は壁の向こう側です"; return false; }
            var p3 = o + d * tFloor;
            var p = new Vector2(p3.x, p3.z);
            floorPoint = p;

            if (kind == Aim.Trap)
            {
                if (!layout.Contains(p)) { reason = "迷路の外です"; return false; }
                if (layout.IsInsideWall(p, 0.1f)) { reason = "壁の上には置けません"; return false; }
                return true;
            }

            if (!layout.NearestEdgeToPoint(p, out edge)) { reason = "迷路の外です"; return false; }
            if (layout.IsBoundary(edge)) { reason = "外周には作れません"; return false; }
            if (layout.HasWall(edge)) { reason = "もう壁があります"; return false; }
            // 置いたせいで行けないマスができるなら置かない
            layout.SetWall(edge, true);
            bool ok = layout.AllConnected();
            layout.SetWall(edge, false);
            if (!ok) { reason = "ここに作ると迷路が分断されます"; return false; }
            return true;
        }

        /// <summary>1回目のタップ：照準を出す（煙幕はすぐ使う）</summary>
        void StartAiming(Aim kind)
        {
            if (phase != Phase.Playing || mazeRoot == null || passThrough) return;
            if (ItemCount(kind) <= 0) return;
            if (kind == Aim.Smoke) { UseSmoke(); return; }
            aiming = kind;
        }

        /// <summary>2回目のタップ：狙った場所に対して実行する</summary>
        void ConfirmAim()
        {
            if (aiming == Aim.None) return;
            if (!GetAimTarget(aiming, out var e, out var floorPoint, out var reason)) { ShowToast(reason, 1.5f); return; }
            if (aiming == Aim.Hammer)
            {
                AddEdit(e, false);
                ShowToast("壁を壊した！");
            }
            else if (aiming == Aim.Wall)
            {
                AddEdit(e, true);
                ShowToast("壁を作った！");
            }
            else if (aiming == Aim.Trap)
            {
                PlaceTrap(floorPoint);
                ShowToast("罠を置いた！（相手には見えません）");
            }
            AddItem(aiming, -1);
            aiming = Aim.None;
        }

        // ---- 煙幕：使うと相手の画面が数秒、白い煙で見えなくなる ----
        void UseSmoke()
        {
            AddItem(Aim.Smoke, -1);
            smokeSeqSent++; // 次の送信で相手に伝わる（相手は番号が増えたら煙を出す）
            if (IsDemo) smokedUntil = Time.time + smokeDuration; // デモでは自分の画面で試す
            ShowToast(IsDemo ? "煙幕！（デモなので自分の画面に出ます）" : "煙幕を投げた！");
        }

        // ---- トラップ：床に見えない罠を置く。相手が踏むと数秒、画面が真っ暗になる ----
        struct Trap
        {
            public string id;
            public Vector2 pos;
            public float placedTime;
        }
        readonly List<Trap> myTraps = new List<Trap>();          // 自分が置いた罠（相手に送る）
        readonly List<Trap> remoteTraps = new List<Trap>();      // 相手が置いた罠（自分が踏むか調べる）
        readonly HashSet<string> trapsITriggered = new HashSet<string>(); // 自分が踏んだ相手の罠（相手に送る）
        readonly Dictionary<string, GameObject> trapObjects = new Dictionary<string, GameObject>();
        int trapCounter;

        void PlaceTrap(Vector2 p)
        {
            var trap = new Trap { id = (IsHost ? "O" : "R") + "T" + (++trapCounter), pos = p, placedTime = Time.time };
            myTraps.Add(trap);
            // 置いた本人にだけ見える小さな印
            var go = AddBlock(mazeRoot, "MyTrap", PrimitiveType.Cylinder, mazeLayer, trapMat,
                new Vector3(p.x, 0.01f, p.y), new Vector3(trapRadius * 1.2f, 0.01f, trapRadius * 1.2f));
            trapObjects[trap.id] = go;
        }

        void RemoveMyTrap(string id)
        {
            myTraps.RemoveAll(t => t.id == id);
            if (trapObjects.TryGetValue(id, out var go)) { if (go != null) Destroy(go); trapObjects.Remove(id); }
        }

        /// <summary>自分が罠を踏んだか調べる（プレイ中、毎フレーム）</summary>
        void UpdateTraps()
        {
            if (phase != Phase.Playing || mazeRoot == null) return;
            var me = PlayerLocalXZ();
            foreach (var t in remoteTraps)
            {
                if (trapsITriggered.Contains(t.id)) continue;
                if (Vector2.Distance(me, t.pos) <= trapRadius)
                {
                    trapsITriggered.Add(t.id);
                    trappedUntil = Time.time + trapDuration;
                }
            }
            // 自分の罠も踏むと発動する（置いた直後に足元で発動しないよう、置いてから2秒たってから）。
            // 踏んだ罠は消え、次の送信で相手の画面からも消える
            foreach (var t in myTraps.ToArray())
            {
                if (Time.time - t.placedTime < 2f) continue;
                if (Vector2.Distance(me, t.pos) <= trapRadius)
                {
                    RemoveMyTrap(t.id);
                    trappedUntil = Time.time + trapDuration;
                    ShowToast("自分の罠にかかった！");
                }
            }
        }

        void ResetItemEffects()
        {
            smokes = traps = 0;
            smokeSeqSent = 0;
            lastSmokeSeqRecv = 0;
            smokedUntil = trappedUntil = 0f;
            foreach (var id in trapObjects.Keys.ToArray()) RemoveMyTrap(id);
            myTraps.Clear();
            remoteTraps.Clear();
            trapsITriggered.Clear();
            trapCounter = 0;
        }

        void AddEdit(MazeLayout.Edge e, bool present)
        {
            string id = (IsHost ? "O" : "R") + (++editCounter);
            edits.Add(new WallEdit { id = id, edge = e, present = present, t = PlayElapsed });
        }

        // ================================================================
        void Update()
        {
            HandleDebugKeys();

            // マーカーの大きさを変えたら、少し待ってから全マーカーを登録し直す（マーカー確認画面＝役を選ぶ前でも動かす）
            if (pendingRecreate && vuforiaStarted && Time.time >= pendingRecreateTime)
            {
                pendingRecreate = false;
                CreateAllTargets();
            }

            if (role == Role.None) return;

            ReceivePackets();
            if (IsHost) UpdateHostPhase();

            // スタートマーカーが近くでしっかり見えている間は、迷路の位置を補正し続ける
            if (startTarget != null && startTarget.TargetStatus.Status == Status.TRACKED &&
                Vector3.Distance(cam.transform.position, startTarget.transform.position) < 1.5f)
            {
                SetAnchor(startTarget.transform.position, startTarget.transform.forward);
            }

            EnsureMaze();
            if (mazeRoot != null) PlaceMaze();

            if (phase == Phase.Playing && mazeRoot != null) UpdateWallCheck();
            else if (insideWall) StopBuzzer();

            // 鬼：RUNNERマーカーを捉えている間、壁越しでなければ捕まえる
            if (IsHost && phase == Phase.Playing && runnerTarget != null &&
                runnerTarget.TargetStatus.Status == Status.TRACKED)
                TryCatchRunner();

            remotePosSmooth = Vector2.Lerp(remotePosSmooth, remotePos, 1f - Mathf.Exp(-Time.deltaTime * 10f));

            // スタート地点の丸は、画面2（移動中）とカウントダウン中だけ見せる（デモでは出さない）
            bool showSpots = IsPlacer || (!IsDemo && (phase == Phase.Positioning || phase == Phase.Countdown));
            if (startSpotOni != null) startSpotOni.enabled = showSpots;
            if (startSpotRunner != null) startSpotRunner.enabled = showSpots;
            // 画面2（スタート地点へ移動）の間は迷路の壁を隠す。「スタート」を押すと出てくる
            // 配置係には壁を見せない（壁は本番で毎回ランダムに変わるので、範囲とマスの線だけ見せる）
            if (wallsRoot != null) wallsRoot.gameObject.SetActive(phase != Phase.Positioning && !IsPlacer);

            UpdateRemoteAvatar();

            // すり抜けの判定（プレイ開始の瞬間に、今いるマスを覚える）
            if (phase == Phase.Playing && prevPhase != Phase.Playing) InitCellTracking();
            prevPhase = phase;
            if (phase == Phase.Playing && mazeRoot != null) UpdatePassThrough();
            else passThrough = false;
            UpdateTraps();

            UpdatePreview();
            UpdateOverview();

            if (Time.time >= nextSendTime)
            {
                nextSendTime = Time.time + 0.1f;
                SendState();
            }

            // つながるまでは2秒ごとにネットワークへ小さなデータを送る。
            // iPhoneの「ローカルネットワーク」許可画面は、アプリが自分から送らないと出ないため（待つだけの鬼にも必要）
            if (net != null && !net.Connected && Time.time >= nextPokeTime)
            {
                nextPokeTime = Time.time + 2f;
                net.PokeLocalNetwork(localIp);
            }
        }

        void UpdateHostPhase()
        {
            if (IsDemo || IsPlacer) return; // デモ・配置係には制限時間がない
            switch (phase)
            {
                case Phase.Countdown:
                    timeLeft = phaseEnd - Time.time;
                    if (timeLeft <= 0f) { phase = Phase.Playing; phaseEnd = Time.time + timeLimit; timeLeft = timeLimit; }
                    break;
                case Phase.Playing:
                    timeLeft = Mathf.Max(0f, phaseEnd - Time.time);
                    if (timeLeft <= 0f) { phase = Phase.RunnerWin; EndRoundLocal(); }
                    break;
            }
        }

        void EndRoundLocal()
        {
            overviewUntil = 0f;
            StopBuzzer();
        }

        /// <summary>画面1 → 画面2：2人とも迷路を置き、つながっていれば「次へ」を押せる</summary>
        bool CanGoPositioning => anchored && mazeRoot != null && (allowSoloStart || (remoteAnchored && net.Connected));

        /// <summary>画面2 → スタート：2人とも自分のスタート地点に着いていれば「スタート」を押せる</summary>
        bool CanHostStart => CanGoPositioning &&
                             (allowSoloStart || (AtStartSpot(PlayerLocalXZ(), oni: true) && AtStartSpot(remotePos, oni: false)));

        void HostGoPositioning()
        {
            if (!CanGoPositioning || phase != Phase.Lobby) return;
            phase = Phase.Positioning; // 次の送信で逃げる役も画面2へ
        }

        void HostBackToSetup()
        {
            if (phase == Phase.Positioning) phase = Phase.Lobby;
        }

        // ---- スタート位置：鬼と逃げる役は、迷路の対角の角からスタートする ----
        // 鬼＝右手前の角（スタートマーカーから見て右・手前）、逃げる役＝左奥の角

        Vector2Int StartCellFor(bool oni) =>
            oni ? new Vector2Int(layout.cells - 1, 0) : new Vector2Int(0, layout.cells - 1);

        static string StartCornerName(bool oni) => oni ? "右手前の角" : "左奥の角";
        static string StartColorName(bool oni) => oni ? "赤" : "緑";

        bool InStartCell(Vector2 p, bool oni)
        {
            if (layout == null) return false;
            var c = layout.CellCenter(StartCellFor(oni));
            float half = layout.cellSize * 0.5f;
            return Mathf.Abs(p.x - c.x) <= half && Mathf.Abs(p.y - c.y) <= half;
        }

        /// <summary>スタート地点（自分の角のマス）にいて、かつスタートマーカー（迷路の原点）から規定の距離以上離れているか</summary>
        bool AtStartSpot(Vector2 p, bool oni) => InStartCell(p, oni) && p.magnitude >= RequiredStartDistance(oni);

        /// <summary>
        /// スタートに必要な、スタートマーカーからの距離＝迷路の一辺の半分（m、小数点以下は切り上げ）。
        /// 例：5m → 3m、6m → 3m、7m → 4m。
        /// ただし小さい迷路で角のマスがそれより近いときは、角のマスで条件を満たせるよう短くする。
        /// </summary>
        float BaseStartDistance => Mathf.Ceil(mazeSize * 0.5f);

        float RequiredStartDistance(bool oni)
        {
            if (layout == null) return BaseStartDistance;
            float corner = layout.CellCenter(StartCellFor(oni)).magnitude - layout.cellSize * 0.3f;
            return Mathf.Max(0f, Mathf.Min(BaseStartDistance, corner));
        }

        string StartSpotText(Vector2 p, bool oni)
        {
            if (AtStartSpot(p, oni)) return "OK";
            if (InStartCell(p, oni)) return $"マーカーから{RequiredStartDistance(oni):0.0}m以上離れて";
            return $"{StartColorName(oni)}の丸へ（{StartCornerName(oni)}）";
        }

        void HostStart()
        {
            if (!CanHostStart || phase != Phase.Positioning) return;
            phase = Phase.Countdown;
            phaseEnd = Time.time + countdown;
        }

        // ================================================================
        // 通信
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        void SendState()
        {
            if (net == null) return;
            var p = mazeRoot != null ? PlayerLocalXZ() : Vector2.zero;
            float yaw = mazeRoot != null ? PlayerYaw() : 0f;
            var sb = new StringBuilder();
            sb.Append("IM2|").Append(IsHost ? "O" : "R")
              .Append('|').Append(anchored && mazeRoot != null ? 1 : 0)
              .Append('|').Append(p.x.ToString("F3", Inv))
              .Append('|').Append(p.y.ToString("F3", Inv))
              .Append('|').Append(yaw.ToString("F1", Inv))
              .Append('|').Append(IsHost ? mazeSeed : 0)
              .Append('|').Append(round)
              .Append('|').Append((int)phase)
              .Append('|').Append(timeLeft.ToString("F2", Inv))
              .Append('|');
            foreach (var e in edits)
            {
                sb.Append(e.id).Append(',').Append(e.edge.horizontal ? 1 : 0).Append(',')
                  .Append(e.edge.x).Append(',').Append(e.edge.z).Append(',')
                  .Append(e.present ? 1 : 0).Append(',').Append(e.t.ToString("F2", Inv)).Append(';');
            }
            // 迷路の設定（鬼が決めて、逃げる役が合わせる）
            sb.Append('|').Append(mazeSize.ToString("F1", Inv))
              .Append('|').Append(cells)
              .Append('|').Append(timeLimit.ToString("F0", Inv));
            // アイテム：煙幕の番号／自分が置いた罠／自分が踏んだ相手の罠
            sb.Append('|').Append(smokeSeqSent).Append('|');
            foreach (var tr in myTraps)
                sb.Append(tr.id).Append(',').Append(tr.pos.x.ToString("F2", Inv)).Append(',').Append(tr.pos.y.ToString("F2", Inv)).Append(';');
            sb.Append('|').Append(string.Join(";", trapsITriggered));
            net.Send(sb.ToString());
        }

        void ReceivePackets()
        {
            if (net == null) return;
            foreach (var msg in net.Receive())
            {
                var f = msg.Split('|');
                if (f.Length < 11 || f[0] != "IM2") continue;
                bool fromHost = f[1] == "O";
                if (fromHost == IsHost) continue; // 同じ役どうしはつながない

                remoteAnchored = f[2] == "1";
                remotePos = new Vector2(ParseF(f[3]), ParseF(f[4]));
                remoteYaw = ParseF(f[5]);
                int pktRound = int.Parse(f[7], Inv);

                if (!IsHost)
                {
                    // 逃げる役：迷路・ラウンド・フェーズ・残り時間は鬼に合わせる
                    if (pktRound != round)
                    {
                        round = pktRound;
                        ResetRoundLocal();
                    }
                    mazeSeed = int.Parse(f[6], Inv);
                    if (f.Length >= 14)
                    {
                        // 迷路の大きさ・マス数・制限時間も鬼の設定に合わせる（自分の保存済みの設定は変えない）
                        mazeSize = Mathf.Clamp(ParseF(f[11]), MinMazeSize, MaxMazeSize);
                        cells = Mathf.Clamp(int.TryParse(f[12], NumberStyles.Integer, Inv, out var c) ? c : cells, MinCells, MaxCells);
                        timeLimit = Mathf.Clamp(ParseF(f[13]), MinTimeLimit, MaxTimeLimit);
                    }
                    var newPhase = (Phase)int.Parse(f[8], Inv);
                    if (newPhase != phase && (newPhase == Phase.OniWin || newPhase == Phase.RunnerWin)) EndRoundLocal();
                    phase = newPhase;
                    timeLeft = ParseF(f[9]);
                }

                if (pktRound == round)
                {
                    MergeEdits(f[10]);
                    if (f.Length >= 17) ReceiveItemEffects(f[14], f[15], f[16]);
                }
            }
        }

        void ReceiveItemEffects(string smokeSeq, string trapList, string triggered)
        {
            // 煙幕：相手の番号が増えたら、自分の画面に煙を出す
            if (int.TryParse(smokeSeq, NumberStyles.Integer, Inv, out var seq) && seq > lastSmokeSeqRecv)
            {
                lastSmokeSeqRecv = seq;
                if (phase == Phase.Playing) { smokedUntil = Time.time + smokeDuration; ShowToast("煙幕を投げられた！"); }
            }
            // 相手が置いた罠（自分には見えない）
            remoteTraps.Clear();
            if (!string.IsNullOrEmpty(trapList))
                foreach (var item in trapList.Split(';'))
                {
                    var q = item.Split(',');
                    if (q.Length < 3) continue;
                    remoteTraps.Add(new Trap { id = q[0], pos = new Vector2(ParseF(q[1]), ParseF(q[2])) });
                }
            // 相手が踏んだ、自分の罠
            if (!string.IsNullOrEmpty(triggered))
                foreach (var id in triggered.Split(';'))
                    if (trapObjects.ContainsKey(id)) { RemoveMyTrap(id); ShowToast("相手が罠にかかった！"); }
        }

        void MergeEdits(string s)
        {
            if (string.IsNullOrEmpty(s)) return;
            foreach (var item in s.Split(';'))
            {
                var p = item.Split(',');
                if (p.Length < 6 || edits.Any(e => e.id == p[0])) continue;
                edits.Add(new WallEdit
                {
                    id = p[0],
                    edge = new MazeLayout.Edge { horizontal = p[1] == "1", x = int.Parse(p[2], Inv), z = int.Parse(p[3], Inv) },
                    present = p[4] == "1",
                    t = ParseF(p[5]),
                });
            }
        }

        static float ParseF(string s) => float.TryParse(s, NumberStyles.Float, Inv, out var v) ? v : 0f;

        // ================================================================
        // 迷路の生成・配置

        /// <summary>迷路の形（seed＋壁の編集）が変わっていたら作り直す</summary>
        void EnsureMaze()
        {
            if (!anchored || mazeSeed == 0) return;
            bool sameShape = builtSeed == mazeSeed && builtCells == cells && Mathf.Approximately(builtSize, mazeSize);
            if (layout != null && sameShape && builtEditCount == edits.Count) return;

            // 両方のスマホで同じ結果になるよう、元の迷路に編集を「時刻→ID」の順で当てはめる
            // 回り道の数はマス数に合わせて決める（5×5なら4枚）
            layout = new MazeLayout(Mathf.Max(2, cells), mazeSize, wallThickness, entranceGap, mazeSeed, Mathf.Max(1, cells - 1));
            foreach (var e in edits.OrderBy(e => e.t).ThenBy(e => e.id, System.StringComparer.Ordinal))
                layout.SetWall(e.edge, e.present);
            layout.RebuildBoxes();

            bool firstBuild = mazeRoot == null || !sameShape;
            builtSeed = mazeSeed;
            builtCells = cells;
            builtSize = mazeSize;
            builtEditCount = edits.Count;
            if (firstBuild) BuildMazeObjects(); else BuildWalls();
        }

        void PlaceMaze()
        {
            var fwd = Vector3.ProjectOnPlane(anchorFwd, Vector3.up);
            if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.ProjectOnPlane(cam.transform.forward, Vector3.up);
            mazeRoot.SetPositionAndRotation(anchorPos, Quaternion.LookRotation(fwd.normalized, Vector3.up));
        }

        void BuildMazeObjects()
        {
            if (mazeRoot != null) Destroy(mazeRoot.gameObject);
            mazeRoot = new GameObject("MazeRoot").transform;
            wallsRoot = new GameObject("Walls").transform;
            wallsRoot.SetParent(mazeRoot, false);
            BuildWalls();

            // 俯瞰図だけに映す床（ARでは本物の床を隠さないように）
            float W = layout.Width;
            AddBlock(mazeRoot, "OverviewFloor", PrimitiveType.Cube, overviewOnlyLayer, floorMat,
                new Vector3(layout.origin.x + W * 0.5f, -0.02f, layout.origin.y + W * 0.5f - 0.25f),
                new Vector3(W + 1f, 0.02f, W + 1.5f));

            myIcon = CreateIcon("Me", meMat);
            remoteIcon = CreateIcon("Remote", IsHost ? runnerMat : oniMat);

            CreateRemoteAvatar();
            if (IsPlacer) CreatePlacerGrid();

            // スタート地点の目印（待機中だけARで見える床の丸）：鬼＝赤、逃げる役＝緑
            float spot = layout.cellSize * 0.7f;
            var co = layout.CellCenter(StartCellFor(true));
            var cr = layout.CellCenter(StartCellFor(false));
            startSpotOni = AddBlock(mazeRoot, "StartSpot_Oni", PrimitiveType.Cylinder, mazeLayer, oniMat,
                new Vector3(co.x, 0.01f, co.y), new Vector3(spot, 0.01f, spot)).GetComponent<Renderer>();
            startSpotRunner = AddBlock(mazeRoot, "StartSpot_Runner", PrimitiveType.Cylinder, mazeLayer, runnerMat,
                new Vector3(cr.x, 0.01f, cr.y), new Vector3(spot, 0.01f, spot)).GetComponent<Renderer>();

            // アイテムを使う場所の目印（ARで見える）
            var bar = AddBlock(mazeRoot, "ItemPreview", PrimitiveType.Cube, mazeLayer, hammerPreviewMat, Vector3.zero, Vector3.one);
            previewBar = bar.transform;
            previewRenderer = bar.GetComponent<Renderer>();
            previewRenderer.enabled = false;
        }

        void BuildWalls()
        {
            for (int i = wallsRoot.childCount - 1; i >= 0; i--) Destroy(wallsRoot.GetChild(i).gameObject);
            foreach (var w in layout.walls)
            {
                AddBlock(wallsRoot, "Wall", PrimitiveType.Cube, mazeLayer, wallMat,
                    new Vector3(w.center.x, wallHeight * 0.5f, w.center.y),
                    new Vector3(w.size.x, wallHeight, w.size.y));
            }
        }

        Transform CreateIcon(string name, Material mat)
        {
            var icon = new GameObject(name).transform;
            icon.SetParent(mazeRoot, false);
            var body = AddBlock(icon, "Body", PrimitiveType.Sphere, overviewOnlyLayer, mat, Vector3.zero, Vector3.one * 0.28f);
            AddBlock(icon, "Nose", PrimitiveType.Cube, overviewOnlyLayer, mat, new Vector3(0, 0, 0.2f), new Vector3(0.08f, 0.08f, 0.25f));
            icon.gameObject.SetActive(false);
            return icon;
        }

        GameObject AddBlock(Transform parent, string name, PrimitiveType type, int layer, Material mat, Vector3 localPos, Vector3 localScale)
        {
            var go = GameObject.CreatePrimitive(type);
            Destroy(go.GetComponent<Collider>());
            go.name = name;
            go.layer = layer;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = localScale;
            var r = go.GetComponent<Renderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return go;
        }

        // ================================================================
        // ================================================================
        // すり抜けの判定
        // 「壁に入る前にいたマス」と「壁から出たあとのマス」を比べ、壁を越えて別の側に出ていたら
        // すり抜けとみなす。元のマスに戻るまで、画面を暗くし、アイテムや捕まえる操作を止める。
        // 迷路の外は「外」という1つの場所として扱い、入口（手前左のマス）とだけ行き来できる。

        static readonly Vector2Int OutsideCell = new Vector2Int(-1, -1);
        Vector2Int lastCell;
        bool passThrough;
        Vector2Int returnCell;
        int passThroughCount;
        Phase prevPhase = Phase.Lobby;

        Vector2Int RegionOf(Vector2 p) => layout.Contains(p) ? layout.CellOf(p) : OutsideCell;

        void InitCellTracking()
        {
            if (layout == null || mazeRoot == null) return;
            lastCell = RegionOf(PlayerLocalXZ());
            passThrough = false;
        }

        /// <summary>壁を通らずに a から b へ行けるか（遠回りせずに＝最短の歩数で行けるか）</summary>
        bool IsLegalMove(Vector2Int a, Vector2Int b)
        {
            if (a == b) return true;
            if (a == OutsideCell) return b == Vector2Int.zero || IsLegalMove(Vector2Int.zero, b) && Manhattan(Vector2Int.zero, b) <= 1;
            if (b == OutsideCell) return a == Vector2Int.zero;
            var path = layout.FindPath(a, b);
            return path.Count > 0 && path.Count - 1 == Manhattan(a, b);
        }

        static int Manhattan(Vector2Int a, Vector2Int b) => Mathf.Abs(a.x - b.x) + Mathf.Abs(a.y - b.y);

        void UpdatePassThrough()
        {
            var p = PlayerLocalXZ();
            var region = RegionOf(p);

            if (passThrough)
            {
                if (region == returnCell && !insideWall)
                {
                    passThrough = false;
                    ShowToast("元のマスに戻りました");
                }
                return;
            }

            if (insideWall || region == lastCell) return;
            if (IsLegalMove(lastCell, region))
            {
                lastCell = region;
                return;
            }
            // 壁を越えて反対側に出た
            passThrough = true;
            returnCell = lastCell;
            passThroughCount++;
            aiming = Aim.None;
        }

        /// <summary>すり抜けたときに戻る場所（迷路の外なら入口の前）</summary>
        Vector2 ReturnPoint =>
            returnCell == OutsideCell
                ? layout.CellCenter(Vector2Int.zero) - new Vector2(0f, layout.cellSize)
                : layout.CellCenter(returnCell);

        // ================================================================
        // 相手のアバター（ARで見える人型。迷路の壁の向こうにいると壁に隠れて見えない）
        Transform remoteAvatar;

        void CreateRemoteAvatar()
        {
            remoteAvatar = new GameObject("RemoteAvatar").transform;
            remoteAvatar.SetParent(mazeRoot, false);
            var mat = IsHost ? runnerMat : oniMat;
            AddBlock(remoteAvatar, "Body", PrimitiveType.Capsule, mazeLayer, mat, new Vector3(0, 0.75f, 0), new Vector3(0.38f, 0.65f, 0.38f));
            AddBlock(remoteAvatar, "Head", PrimitiveType.Sphere, mazeLayer, mat, new Vector3(0, 1.58f, 0), Vector3.one * 0.28f);
            AddBlock(remoteAvatar, "Nose", PrimitiveType.Cube, mazeLayer, mat, new Vector3(0, 1.58f, 0.16f), new Vector3(0.08f, 0.08f, 0.1f));
            remoteAvatar.gameObject.SetActive(false);
        }

        void UpdateRemoteAvatar()
        {
            if (remoteAvatar == null) return;
            bool show = !IsDemo && net != null && net.Connected && remoteAnchored;
            remoteAvatar.gameObject.SetActive(show);
            if (!show) return;
            remoteAvatar.localPosition = new Vector3(remotePosSmooth.x, 0f, remotePosSmooth.y);
            remoteAvatar.localRotation = Quaternion.Euler(0f, remoteYaw, 0f);
        }

        void UpdateWallCheck()
        {
            bool nowInside = layout.IsInsideWall(PlayerLocalXZ(), playerRadius);
            if (nowInside && !insideWall)
            {
                wallHitCount++;
                buzzer.Play();
                nextVibrateTime = 0f;
            }
            else if (!nowInside && insideWall)
            {
                StopBuzzer();
            }
            insideWall = nowInside;

            if (insideWall && Time.time >= nextVibrateTime)
            {
#if UNITY_ANDROID || UNITY_IOS
                Handheld.Vibrate();
#endif
                nextVibrateTime = Time.time + 0.4f;
            }
        }

        void StopBuzzer()
        {
            insideWall = false;
            if (buzzer != null && buzzer.isPlaying) buzzer.Stop();
        }

        /// <summary>照準を出している間、狙っている場所に白いバーを出す（壊す壁 / 壁を作る場所）</summary>
        void UpdatePreview()
        {
            // プレイ中でなくなった・アイテムがなくなったら照準をやめる
            if (aiming != Aim.None &&
                (phase != Phase.Playing || mazeRoot == null || passThrough || ItemCount(aiming) <= 0))
                aiming = Aim.None;

            if (previewRenderer == null) return;
            bool show = false;
            if (aiming != Aim.None && GetAimTarget(aiming, out var e, out var fp, out _))
            {
                show = true;
                if (aiming == Aim.Trap)
                {
                    // 罠：床に、踏んだとみなす範囲の大きさの印を出す
                    previewRenderer.sharedMaterial = trapMat;
                    previewBar.localPosition = new Vector3(fp.x, 0.02f, fp.y);
                    previewBar.localScale = new Vector3(trapRadius * 2f, 0.02f, trapRadius * 2f);
                }
                else
                {
                    previewRenderer.sharedMaterial = aiming == Aim.Hammer ? hammerPreviewMat : wallPreviewMat;
                    PlacePreview(e);
                }
            }
            previewRenderer.enabled = show;
        }

        void PlacePreview(MazeLayout.Edge e)
        {
            var c = layout.EdgeCenter(e, out bool alongX);
            float len = layout.cellSize * 0.9f;
            previewBar.localPosition = new Vector3(c.x, 1.2f, c.y);
            previewBar.localScale = alongX ? new Vector3(len, 0.06f, 0.12f) : new Vector3(0.12f, 0.06f, len);
        }

        /// <summary>俯瞰カメラを迷路の真上に置き、自分と相手の位置を描く</summary>
        void UpdateOverview()
        {
            bool show = mazeRoot != null && (OverviewActive || Ended);
            overviewCam.enabled = show;
            if (myIcon != null) myIcon.gameObject.SetActive(show);
            if (remoteIcon != null) remoteIcon.gameObject.SetActive(show && net.Connected);
            if (!show) return;

            // 自分と相手の位置だけを描く（どの道が近いかはプレイヤー自身が考える）
            float iconY = wallHeight + 0.3f;
            var me = PlayerLocalXZ();
            myIcon.localPosition = new Vector3(me.x, iconY, me.y);
            myIcon.localRotation = Quaternion.Euler(0, PlayerYaw(), 0);
            remoteIcon.localPosition = new Vector3(remotePosSmooth.x, iconY, remotePosSmooth.y);
            remoteIcon.localRotation = Quaternion.Euler(0, remoteYaw, 0);

            // 迷路の中心の真上から、迷路の奥が画面の上になるように見下ろす
            float W = layout.Width;
            var centerLocal = new Vector3(layout.origin.x + W * 0.5f, wallHeight + 10f, layout.origin.y + W * 0.5f);
            overviewCam.transform.SetPositionAndRotation(
                mazeRoot.TransformPoint(centerLocal),
                mazeRoot.rotation * Quaternion.Euler(90f, 0f, 0f));
            float half = (W + 1f) * 0.5f;
            float aspect = Mathf.Max(0.1f, (float)Screen.width / Screen.height);
            overviewCam.orthographicSize = Mathf.Max(half, half / aspect);
        }


        Vector2 PlayerLocalXZ()
        {
            var p = mazeRoot.InverseTransformPoint(cam.transform.position);
            return new Vector2(p.x, p.z);
        }

        float PlayerYaw()
        {
            var f = mazeRoot.InverseTransformDirection(cam.transform.forward);
            return Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg;
        }

        void ShowToast(string text, float seconds = 2.5f)
        {
            toast = text;
            toastUntil = Time.time + seconds;
        }

        // ================================================================
        // デバッグ用（エディタでマーカー無しで動作確認）
        //   S: 迷路を置く（カメラの足元）  O: 俯瞰  H: ハンマー入手  W: 壁入手  C: 鬼の勝ちにする
        void HandleDebugKeys()
        {
#if ENABLE_INPUT_SYSTEM
            var kb = Keyboard.current;
            if (kb == null || role == Role.None) return;
            if (kb.sKey.wasPressedThisFrame) SetAnchor(cam.transform.position - Vector3.up * 1.4f, cam.transform.forward);
            if (kb.oKey.wasPressedThisFrame) OnOverviewMarker("DEBUG");
            if (kb.hKey.wasPressedThisFrame) OnItemMarker("hammer");
            if (kb.wKey.wasPressedThisFrame) OnItemMarker("wall");
            if (kb.cKey.wasPressedThisFrame) TryCatchRunner(ignoreWalls: true);
#endif
        }

        // ================================================================
        // 画面表示
        GUIStyle big, mid, small, button, smallButton, statusStyle, diagStyle;

        void OnGUI()
        {
            if (!legacyGui) return; // ふだんは新しい画面（MazeUI）を使う
            float u = Screen.height / 100f; // 画面の高さの1%
            if (big == null)
            {
                big = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold, wordWrap = true };
                mid = new GUIStyle(big);
                small = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.UpperLeft };
                button = new GUIStyle(GUI.skin.button);
                smallButton = new GUIStyle(GUI.skin.button);
                statusStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleLeft, wordWrap = false, fontStyle = FontStyle.Bold };
                diagStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.UpperLeft, wordWrap = true };
            }
            big.fontSize = (int)(u * 7);
            mid.fontSize = (int)(u * 3f);
            small.fontSize = (int)(u * 2.3f);
            button.fontSize = (int)(u * 3f);
            smallButton.fontSize = (int)(u * 2.3f);
            statusStyle.fontSize = (int)(u * 2.8f);
            diagStyle.fontSize = (int)(u * 1.9f);
            GUI.skin.textField.fontSize = (int)(u * 3.5f);
            float w = Screen.width;
            float h = Screen.height;

            if (markerCheck) { DrawMarkerCheck(u, w, h); return; }
            if (mazeSettings) { DrawMazeSettings(u, w, h); return; }

            if (role == Role.None)
            {
                Shadowed(new Rect(0, u * 10, w, u * 10), "INVISIBLE MAZE\n鬼ごっこ", big, Color.white);
                Shadowed(new Rect(0, u * 24, w, u * 5), "役を選んでください", mid, Color.white);
                if (Btn(new Rect(w * 0.15f, u * 31, w * 0.7f, u * 9), "鬼", button)) ChooseRole(Role.Oni);
                if (Btn(new Rect(w * 0.15f, u * 43, w * 0.7f, u * 9), "逃げる役", button)) ChooseRole(Role.Runner);
                if (Btn(new Rect(w * 0.15f, u * 56, w * 0.7f, u * 6.5f), "デモ（1人で迷路を試す）", button)) ChooseRole(Role.Demo);
                if (Btn(new Rect(w * 0.15f, u * 64, w * 0.7f, u * 6.5f), "配置係（マーカーを置く人）", button)) ChooseRole(Role.Placer);
                if (Btn(new Rect(w * 0.15f, u * 72, w * 0.7f, u * 6.5f), "マーカー確認", button)) markerCheck = true;
                if (Btn(new Rect(w * 0.15f, u * 80, w * 0.7f, u * 6.5f), "迷路の設定", button)) mazeSettings = true;
                Shadowed(new Rect(0, u * 88, w, u * 4),
                    $"迷路 {mazeSize:0}m・{cells}×{cells}マス・{timeLimit:0}秒（鬼の設定が使われます）", small, new Color(0.8f, 0.9f, 1f));
                return;
            }

            if (net.Error != null && !IsPlacer) Shadowed(new Rect(0, h - u * 5, w, u * 4), net.Error, small, Color.red);
            if (IsPlacer) { DrawPlacer(u, w, h); return; }

            // 壁の中にいるときは画面を赤く
            if (insideWall)
            {
                GUI.color = new Color(1f, 0f, 0f, 0.35f);
                GUI.DrawTexture(new Rect(0, 0, w, h), Texture2D.whiteTexture);
                GUI.color = Color.white;
                Shadowed(new Rect(0, u * 40, w, u * 10), "壁の中！", big, Color.red);
            }

            string roleName = IsDemo ? "デモ" : IsHost ? "鬼" : "逃げる役";
            Color roleColor = IsDemo ? new Color(0.6f, 0.85f, 1f) : IsHost ? new Color(1f, 0.4f, 0.4f) : new Color(0.4f, 1f, 0.6f);

            switch (phase)
            {
                case Phase.Lobby: DrawLobby(u, w, roleName, roleColor); break;
                case Phase.Positioning: DrawPositioning(u, w, h, roleName, roleColor); break;

                case Phase.Countdown:
                    Shadowed(new Rect(0, u * 30, w, u * 20), Mathf.CeilToInt(Mathf.Max(timeLeft, 0.01f)).ToString(), big, Color.white);
                    Shadowed(new Rect(0, u * 50, w, u * 6), $"あなたは {roleName}", mid, roleColor);
                    break;

                case Phase.Playing: DrawPlaying(u, w, h, roleName, roleColor); break;

                default:
                {
                    bool iWon = (phase == Phase.OniWin) == IsHost;
                    string result = phase == Phase.OniWin ? "つかまえた！\n鬼の勝ち" : "逃げ切り！\n逃げる役の勝ち";
                    Shadowed(new Rect(0, u * 3, w, u * 15), result, big, iWon ? Color.yellow : new Color(0.6f, 0.8f, 1f));
                    Shadowed(new Rect(0, u * 18, w, u * 5), iWon ? "あなたの勝ち" : "あなたの負け", mid, Color.white);
                    Shadowed(new Rect(0, u * 82, w, u * 4), $"壁に入った回数: {wallHitCount}", mid, Color.white);
                    if (IsHost)
                    {
                        if (Btn(new Rect(w * 0.05f, u * 88, w * 0.43f, u * 8), "もう一度", button)) NewRound();
                        if (Btn(new Rect(w * 0.52f, u * 88, w * 0.43f, u * 8), "タイトルへ", button)) ReturnToTitle();
                    }
                    else
                    {
                        Shadowed(new Rect(0, u * 76, w, u * 5), "鬼が「もう一度」を押すのを待っています", mid, Color.white);
                        if (Btn(new Rect(w * 0.3f, u * 88, w * 0.4f, u * 8), "タイトルへ", button)) ReturnToTitle();
                    }
                    break;
                }
            }

            // アイテムの効果（プレイ中だけ）：罠＝真っ暗、煙幕＝白い煙。ボタンより上に重ねて、画面を隠す
            if (phase == Phase.Playing)
            {
                if (Time.time < trappedUntil)
                {
                    GUI.color = new Color(0f, 0f, 0f, 0.97f);
                    GUI.DrawTexture(new Rect(0, 0, w, h), Texture2D.whiteTexture);
                    GUI.color = Color.white;
                    Shadowed(new Rect(w * 0.05f, u * 40, w * 0.9f, u * 14),
                        $"罠にかかった！\nあと {trappedUntil - Time.time:0.0} 秒", big, new Color(1f, 0.4f, 0.3f));
                }
                else if (Time.time < smokedUntil)
                {
                    // 煙は、残り時間が少なくなるほど薄くなる
                    float a = Mathf.Clamp01((smokedUntil - Time.time) / 0.8f);
                    GUI.color = new Color(0.92f, 0.93f, 0.95f, 0.96f * a);
                    GUI.DrawTexture(new Rect(0, 0, w, h), Texture2D.whiteTexture);
                    GUI.color = Color.white;
                    Shadowed(new Rect(w * 0.05f, u * 40, w * 0.9f, u * 10), "煙幕！", big, new Color(0.4f, 0.45f, 0.55f, a));
                }
            }

            if (Time.time < toastUntil && !string.IsNullOrEmpty(toast))
                Shadowed(new Rect(w * 0.05f, u * 56, w * 0.9f, u * 10), toast, mid, Color.white);
        }

        void DrawLobby(float u, float w, string roleName, Color roleColor)
        {
            if (Btn(new Rect(w * 0.04f, u * 92, w * 0.44f, u * 6), "◀ 役を選び直す", smallButton)) { ReturnToTitle(); return; }
            DrawDiagnostics(u, w);
            if (!IsHost && net.PeerAddress != null &&
                Btn(new Rect(w * 0.52f, u * 92, w * 0.44f, u * 6), "IPを入力し直す", smallButton))
            {
                ipInput = net.PeerAddress;
                net.ClearPeer();
                remoteAnchored = false;
                return;
            }

            Shadowed(new Rect(0, u * 4, w, u * 6), $"あなたは {roleName}", mid, roleColor);
            float y = u * 12;

            if (IsHost)
            {
                Shadowed(new Rect(0, y, w, u * 5), $"このスマホのIP:  {localIp}", mid, Color.cyan);
                Shadowed(new Rect(0, y + u * 5, w, u * 4), "逃げる役にこの番号を入力してもらう", small, Color.white);
                if (localIpCandidates.Count > 1)
                    Shadowed(new Rect(w * 0.05f, y + u * 8.5f, w * 0.9f, u * 4),
                        "つながらないときは: " + string.Join("  ", localIpCandidates.Skip(1)), diagStyle, new Color(0.7f, 0.9f, 1f));
                y += u * 13;
            }
            else if (net.PeerAddress == null)
            {
                Shadowed(new Rect(0, y, w, u * 5), "鬼のスマホに出ているIPを入力", mid, Color.white);
                ipInput = GUI.TextField(new Rect(w * 0.1f, y + u * 6, w * 0.8f, u * 7), ipInput);
                if (Btn(new Rect(w * 0.3f, y + u * 15, w * 0.4f, u * 7), "接続", button))
                {
                    ipInput = MazeNet.NormalizeIp(ipInput); // 全角数字や「。」を直す
                    if (!net.SetPeer(ipInput)) ShowToast("IPアドレスの形がおかしいです（例: 192.168.1.23）");
                }
                return;
            }
            else
            {
                Shadowed(new Rect(0, y, w, u * 5), $"接続先: {net.PeerAddress}", mid, Color.cyan);
                y += u * 7;
            }

            // ---- 画面1：迷路の確認と接続（迷路は見えている。障害物がないか確かめる） ----
            bool connected = net.Connected;
            string myMaze = mazeRoot != null ? "OK"
                          : anchored ? "位置OK・鬼とつながると表示"
                          : "スタートマーカーを映して";
            bool remoteReady = remoteAnchored && connected;
            Shadowed(new Rect(0, y, w, u * 5), "1. 迷路の確認と接続", mid, Color.white);
            y += u * 6;
            DrawStatusRows(u, w, ref y, new (string, string, bool)[]
            {
                ("相手との接続", connected ? "OK" : "待っています", connected),
                ("自分の迷路",   myMaze, mazeRoot != null),
                ("相手の迷路",   remoteReady ? "OK" : "待っています", remoteReady),
            });
            if (mazeRoot != null)
                Shadowed(new Rect(w * 0.05f, y + u * 1, w * 0.9f, u * 8),
                    "迷路が出る範囲に、机や柱などの障害物がないか確かめてください", diagStyle, new Color(0.8f, 0.9f, 1f));

            if (IsHost)
            {
                GUI.enabled = CanGoPositioning;
                if (Btn(new Rect(w * 0.15f, u * 81, w * 0.7f, u * 9), "次へ（スタート地点へ）", button)) HostGoPositioning();
                GUI.enabled = true;
            }
            else if (connected) Shadowed(new Rect(0, u * 81, w, u * 9), "鬼が「次へ」を押すのを\n待っています", mid, Color.white);
        }

        // ================================================================
        // 配置係：通信はせず、迷路の範囲（外周・マスの線・入口・スタート地点）だけを床に出す。
        // 俯瞰マーカーやアイテムマーカーを映すと、それが迷路のどのマスにあるかを表示する。

        void CreatePlacerGrid()
        {
            var grid = new GameObject("PlacerGrid").transform;
            grid.SetParent(mazeRoot, false);
            float W = layout.Width, c = layout.cellSize, ox = layout.origin.x, oz = layout.origin.y;
            const float line = 0.03f, edge = 0.07f;
            for (int i = 0; i <= layout.cells; i++)
            {
                bool outer = i == 0 || i == layout.cells;
                // 縦の線（奥へ伸びる）
                AddBlock(grid, "GridZ", PrimitiveType.Cube, mazeLayer, outer ? wallMat : wallPreviewMat,
                    new Vector3(ox + i * c, 0.005f, oz + W * 0.5f), new Vector3(outer ? edge : line, 0.01f, W));
                // 横の線（左右へ伸びる）。手前の外周は入口（手前左のマス）をあけておく
                if (i == 0)
                    AddBlock(grid, "GridX", PrimitiveType.Cube, mazeLayer, wallMat,
                        new Vector3(ox + c + (W - c) * 0.5f, 0.005f, oz), new Vector3(W - c, 0.01f, edge));
                else
                    AddBlock(grid, "GridX", PrimitiveType.Cube, mazeLayer, outer ? wallMat : wallPreviewMat,
                        new Vector3(ox + W * 0.5f, 0.005f, oz + i * c), new Vector3(W, 0.01f, outer ? edge : line));
            }
        }

        void DrawPlacer(float u, float w, float h)
        {
            Shadowed(new Rect(0, u * 4, w, u * 6), "配置係（マーカーを置く人）", mid, new Color(1f, 0.9f, 0.5f));
            if (mazeRoot == null)
            {
                Shadowed(new Rect(w * 0.05f, u * 14, w * 0.9f, u * 12),
                    "スタートマーカーを映すと、迷路の範囲が床に出ます。\n（通信はしないので、鬼や逃げる役のスマホとは別に使えます）",
                    diagStyle, Color.white);
            }
            else
            {
                Shadowed(new Rect(w * 0.05f, u * 11, w * 0.9f, u * 12),
                    $"迷路の範囲：{layout.Width:0}m × {layout.Width:0}m（{layout.cells}×{layout.cells}マス、青い線が外周）\n" +
                    "赤い丸＝鬼のスタート、緑の丸＝逃げる役のスタート、手前左のすき間＝入口\n" +
                    "壁は本番で毎回変わるので、ここには出ません",
                    diagStyle, Color.white);

                // 今カメラに映っているマーカーが、迷路のどこにあるか
                var sb = new StringBuilder();
                foreach (var (label, target) in allTargets)
                {
                    if (target == null || target == startTarget || target.TargetStatus.Status != Status.TRACKED) continue;
                    var lp = mazeRoot.InverseTransformPoint(target.transform.position);
                    var p = new Vector2(lp.x, lp.z);
                    if (layout.Contains(p))
                    {
                        var cell = layout.CellOf(p);
                        sb.Append($"{label}：迷路の中（左から{cell.x + 1}列目・手前から{cell.y + 1}行目、高さ{lp.y:0.0}m）\n");
                    }
                    else sb.Append($"{label}：迷路の外（高さ{lp.y:0.0}m）\n");
                }
                Shadowed(new Rect(w * 0.05f, u * 30, w * 0.9f, u * 6), "カメラに映っているマーカー", statusStyle, Color.white);
                Shadowed(new Rect(w * 0.05f, u * 37, w * 0.9f, u * 30),
                    sb.Length > 0 ? sb.ToString() : "置いたマーカーをカメラに映すと、迷路のどこにあるか表示します",
                    diagStyle, sb.Length > 0 ? new Color(0.5f, 1f, 0.6f) : new Color(0.8f, 0.8f, 0.8f));
            }
            if (Btn(new Rect(w * 0.25f, u * 88, w * 0.5f, u * 8), "◀ タイトルへ", button)) ReturnToTitle();
        }

        /// <summary>状態の一覧（項目名と状態を左右に並べ、OKは緑・待ちはオレンジ）</summary>
        void DrawStatusRows(float u, float w, ref float y, (string label, string value, bool ok)[] rows)
        {
            float x0 = w * 0.06f, rowH = u * 6.5f;
            GUI.color = new Color(0f, 0f, 0f, 0.45f);
            GUI.DrawTexture(new Rect(w * 0.03f, y - u * 1, w * 0.94f, rowH * rows.Length + u * 2), Texture2D.whiteTexture);
            GUI.color = Color.white;
            for (int i = 0; i < rows.Length; i++)
            {
                float ry = y + rowH * i;
                Shadowed(new Rect(x0, ry, w * 0.4f, rowH), rows[i].label, statusStyle, Color.white);
                Shadowed(new Rect(x0 + w * 0.36f, ry, w * 0.58f, rowH), rows[i].value, statusStyle,
                    rows[i].ok ? new Color(0.4f, 1f, 0.5f) : new Color(1f, 0.75f, 0.3f));
            }
            y += rowH * rows.Length + u * 2;
        }

        /// <summary>
        /// 画面2：スタート地点へ移動（迷路は隠し、床の丸と矢印で案内する）。
        /// 鬼＝右手前の角（赤い丸）、逃げる役＝左奥の角（緑の丸）。2人とも着いたら鬼が「スタート」→ 迷路が出る。
        /// </summary>
        void DrawPositioning(float u, float w, float h, string roleName, Color roleColor)
        {
            bool meOni = IsHost;
            bool connected = net.Connected;
            Shadowed(new Rect(0, u * 4, w, u * 6), $"あなたは {roleName}", mid, roleColor);
            Shadowed(new Rect(0, u * 11, w, u * 5), "2. スタート地点へ移動", mid, Color.white);
            Shadowed(new Rect(w * 0.05f, u * 16, w * 0.9f, u * 8),
                $"迷路は隠しています。床の{StartColorName(meOni)}い丸（{StartCornerName(meOni)}）へ移動してください",
                diagStyle, new Color(0.8f, 0.9f, 1f));

            float y = u * 25;
            bool meAt = mazeRoot != null && AtStartSpot(PlayerLocalXZ(), meOni);
            bool remoteAt = remoteAnchored && connected && AtStartSpot(remotePos, !meOni);
            DrawStatusRows(u, w, ref y, new (string, string, bool)[]
            {
                ("自分の位置", mazeRoot != null ? StartSpotText(PlayerLocalXZ(), meOni) : "迷路がありません", meAt),
                ("相手の位置", connected ? (remoteAt ? "OK" : "移動中") : "通信が切れています", remoteAt),
            });

            // 自分のスタート地点への矢印（着いたら出さない）
            if (mazeRoot != null && !meAt)
            {
                var target = layout.CellCenter(StartCellFor(meOni));
                DrawGuideArrow(u, w, h, target, meOni ? new Color(1f, 0.4f, 0.4f) : new Color(0.4f, 1f, 0.6f));
            }

            if (IsHost)
            {
                GUI.enabled = CanHostStart;
                if (Btn(new Rect(w * 0.15f, u * 81, w * 0.7f, u * 9), "スタート（迷路が出ます）", button)) HostStart();
                GUI.enabled = true;
                if (Btn(new Rect(w * 0.04f, u * 92, w * 0.44f, u * 6), "◀ 迷路の確認に戻る", smallButton)) HostBackToSetup();
            }
            else
            {
                if (connected) Shadowed(new Rect(0, u * 81, w, u * 9), "鬼がスタートするのを\n待っています", mid, Color.white);
                if (Btn(new Rect(w * 0.04f, u * 92, w * 0.44f, u * 6), "◀ 役を選び直す", smallButton)) ReturnToTitle();
            }
        }

        /// <summary>
        /// 迷路の中の地点（XZ）へ向かう矢印を、画面の中央付近に出す。
        /// 矢印が上を向いていれば「まっすぐ前」。距離も表示する。
        /// </summary>
        void DrawGuideArrow(float u, float w, float h, Vector2 targetLocal, Color color)
        {
            var me = PlayerLocalXZ();
            var toTarget = targetLocal - me;
            float dist = toTarget.magnitude;
            var f = mazeRoot.InverseTransformDirection(cam.transform.forward);
            float facing = Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg;
            float toward = Mathf.Atan2(toTarget.x, toTarget.y) * Mathf.Rad2Deg;
            float angle = Mathf.DeltaAngle(facing, toward); // 右回りが正

            var pivot = new Vector2(w * 0.5f, h * 0.58f);
            float size = u * 12f;
            var prevMatrix = GUI.matrix;
            GUIUtility.RotateAroundPivot(angle, pivot);
            var arrowStyle = new GUIStyle(big) { fontSize = (int)size };
            Shadowed(new Rect(pivot.x - size, pivot.y - size, size * 2, size * 2), "▲", arrowStyle, color);
            GUI.matrix = prevMatrix;
            Shadowed(new Rect(0, pivot.y + size * 0.9f, w, u * 6), $"あと {dist:0.0}m", mid, Color.white);
        }

        /// <summary>
        /// マーカー確認モード：全マーカーの読み取り状態と、カメラからの距離を一覧表示する。
        /// 距離が実際の距離と大きく違うときは、印刷サイズと Marker Width が合っていない。
        /// </summary>
        void DrawMarkerCheck(float u, float w, float h)
        {
            GUI.color = new Color(0f, 0f, 0f, 0.5f);
            GUI.DrawTexture(new Rect(0, 0, w, u * 72), Texture2D.whiteTexture);
            GUI.color = Color.white;

            Shadowed(new Rect(0, u * 3, w, u * 6), "マーカー確認", mid, Color.white);
            Shadowed(new Rect(w * 0.05f, u * 9, w * 0.9f, u * 4),
                $"Vuforia: {(vuforiaStarted ? "起動済み" : "起動待ち")}   登録 {targetsCreated}/{targetsWanted}",
                small, new Color(1f, 1f, 0.6f));

            float y = u * 15, rowH = u * 6.5f, x0 = w * 0.06f;
            foreach (var (label, target) in allTargets)
            {
                string state; Color col;
                if (target == null) { state = "登録できていません"; col = Color.red; }
                else
                {
                    var s = target.TargetStatus.Status;
                    if (s == Status.TRACKED)
                    {
                        float d = Vector3.Distance(cam.transform.position, target.transform.position);
                        state = $"読み取り中  {d:0.00}m";
                        col = new Color(0.4f, 1f, 0.5f);
                    }
                    else if (s == Status.EXTENDED_TRACKED || s == Status.LIMITED) { state = "見失い中（位置は記憶）"; col = new Color(1f, 0.85f, 0.4f); }
                    else { state = "—"; col = new Color(0.75f, 0.75f, 0.75f); }
                }
                Shadowed(new Rect(x0, y, w * 0.35f, rowH), label, statusStyle, Color.white);
                Shadowed(new Rect(x0 + w * 0.3f, y, w * 0.64f, rowH), state, statusStyle, col);
                y += rowH;
            }
            if (!string.IsNullOrEmpty(diagError))
                Shadowed(new Rect(x0, y, w * 0.9f, u * 6), "エラー: " + diagError, diagStyle, Color.red);

            // マーカーの大きさ（印刷した紙やiPadの画面に表示したマーカーの一辺を測って合わせる）
            GUI.color = new Color(0f, 0f, 0f, 0.5f);
            GUI.DrawTexture(new Rect(0, u * 73, w, u * 14), Texture2D.whiteTexture);
            GUI.color = Color.white;
            string sizeText = pendingRecreate ? $"マーカーの大きさ: {markerWidth * 100f:0}cm（反映中…）" : $"マーカーの大きさ: {markerWidth * 100f:0}cm";
            Shadowed(new Rect(x0, u * 74, w * 0.6f, u * 6), sizeText, statusStyle, Color.cyan);
            if (Btn(new Rect(w * 0.64f, u * 74, w * 0.15f, u * 6), "－", button)) ChangeMarkerWidth(-0.01f);
            if (Btn(new Rect(w * 0.81f, u * 74, w * 0.15f, u * 6), "＋", button)) ChangeMarkerWidth(+0.01f);
            Shadowed(new Rect(x0, u * 80.5f, w * 0.9f, u * 6.5f),
                "マーカーの一辺を定規で測って合わせてください（iPadに表示する場合は特に）。距離が実際と大きく違うときは、大きさが合っていません。",
                diagStyle, Color.white);

            if (Btn(new Rect(w * 0.25f, u * 88, w * 0.5f, u * 8), "◀ 戻る", button)) markerCheck = false;
        }

        /// <summary>迷路の設定画面：大きさ・マス数・制限時間を変える（保存され、鬼になったときに使われる）</summary>
        void DrawMazeSettings(float u, float w, float h)
        {
            GUI.color = new Color(0f, 0f, 0f, 0.55f);
            GUI.DrawTexture(new Rect(0, 0, w, h), Texture2D.whiteTexture);
            GUI.color = Color.white;
            Shadowed(new Rect(0, u * 4, w, u * 6), "迷路の設定", mid, Color.white);

            float x0 = w * 0.06f, y = u * 14, rowH = u * 11;
            bool changed = false;

            void Row(string label, string value, string sub, System.Action minus, System.Action plus)
            {
                Shadowed(new Rect(x0, y, w * 0.6f, u * 5), label, statusStyle, Color.white);
                Shadowed(new Rect(x0, y + u * 4.5f, w * 0.6f, u * 5), value, mid, Color.cyan);
                if (!string.IsNullOrEmpty(sub)) Shadowed(new Rect(x0, y + u * 8.5f, w * 0.6f, u * 3), sub, diagStyle, new Color(0.8f, 0.9f, 1f));
                if (Btn(new Rect(w * 0.62f, y + u * 2, w * 0.15f, u * 7), "－", button)) { minus(); changed = true; }
                if (Btn(new Rect(w * 0.80f, y + u * 2, w * 0.15f, u * 7), "＋", button)) { plus(); changed = true; }
                y += rowH;
            }

            Row("迷路の大きさ", $"{mazeSize:0}m 四方", $"場所は{mazeSize + 0.5f:0.0}m四方・スタートは{BaseStartDistance:0}m以上離れる",
                () => mazeSize = Mathf.Max(MinMazeSize, mazeSize - 1f), () => mazeSize = Mathf.Min(MaxMazeSize, mazeSize + 1f));
            Row("マス数", $"{cells} × {cells}", $"通路の幅 約{mazeSize / cells * 100f:0}cm",
                () => cells = Mathf.Max(MinCells, cells - 1), () => cells = Mathf.Min(MaxCells, cells + 1));
            Row("制限時間", $"{timeLimit:0}秒", "",
                () => timeLimit = Mathf.Max(MinTimeLimit, timeLimit - 15f), () => timeLimit = Mathf.Min(MaxTimeLimit, timeLimit + 15f));
            if (changed) SaveMazeSettings();

            float corridor = mazeSize / cells;
            string hint = corridor < 0.7f ? "通路が狭いので、壁にぶつかりやすくなります" :
                          corridor > 1.3f ? "通路が広いので、簡単になります" : "おすすめの通路の幅です";
            Shadowed(new Rect(w * 0.05f, u * 50, w * 0.9f, u * 5), hint, small, corridor < 0.7f || corridor > 1.3f ? new Color(1f, 0.8f, 0.4f) : new Color(0.5f, 1f, 0.6f));
            Shadowed(new Rect(w * 0.05f, u * 57, w * 0.9f, u * 14),
                "おすすめ：5m・5×5（通路1m）。簡単すぎたら、広さはそのままでマス数を6に。広い場所なら 6m・6×6。\n迷路を大きくしたら、制限時間も少し延ばすとバランスが取りやすいです。\n鬼ごっこでは、鬼のスマホの設定が逃げる役にも使われます。",
                diagStyle, Color.white);

            if (Btn(new Rect(w * 0.25f, u * 86, w * 0.5f, u * 8), "◀ 戻る", button)) mazeSettings = false;
        }

        const string MarkerWidthPrefKey = "MarkerWidthMeters";
        bool pendingRecreate;
        float pendingRecreateTime;

        /// <summary>マーカーの大きさを変える。連打に備えて、押し終わってから少し待ってまとめて登録し直す</summary>
        void ChangeMarkerWidth(float delta)
        {
            markerWidth = Mathf.Clamp(Mathf.Round((markerWidth + delta) * 100f) / 100f, 0.03f, 0.6f);
            PlayerPrefs.SetFloat(MarkerWidthPrefKey, markerWidth);
            PlayerPrefs.Save();
            pendingRecreate = true;
            pendingRecreateTime = Time.time + 0.7f;
        }

        /// <summary>動かないときの原因を探すための情報（待機画面の下に小さく出す）</summary>
        void DrawDiagnostics(float u, float w)
        {
            string start = startTarget != null ? startTarget.TargetStatus.Status.ToString() : "なし";
            var sb = new StringBuilder();
            sb.Append($"[診断] Vuforia初期化: {vuforiaInitResult} / 起動: {(vuforiaStarted ? "済" : "未")} / マーカー登録: {targetsCreated}/{targetsWanted}\n");
            sb.Append($"スタートマーカー: {start} / 迷路の種: {(mazeSeed != 0 ? "あり" : "なし")} / 迷路: {(mazeRoot != null ? "表示中" : "なし")}");
            if (net != null)
            {
                sb.Append($"\n通信: 送信 {net.SentCount}（失敗 {net.SendFailCount}） / 受信 {net.ReceivedCount} / 自分のIP {localIp}");
                if (!string.IsNullOrEmpty(net.LastSendError)) sb.Append($"\n送信エラー: {net.LastSendError}");
            }
            if (!string.IsNullOrEmpty(diagError)) sb.Append($"\nエラー: {diagError}");
            Shadowed(new Rect(u * 1.5f, u * 67, w - u * 3f, u * 13), sb.ToString(), diagStyle, new Color(1f, 1f, 0.6f));
        }

        void DrawPlaying(float u, float w, float h, string roleName, Color roleColor)
        {
            if (IsDemo)
            {
                if (mazeRoot == null)
                    Shadowed(new Rect(w * 0.05f, u * 9, w * 0.9f, u * 10), "スタートマーカーを映すと\n迷路が出ます", mid, Color.white);
            }
            else Shadowed(new Rect(0, u * 1, w, u * 8), FormatTime(timeLeft), big, timeLeft < 10f ? Color.red : Color.white);
            Shadowed(new Rect(u * 2, u * 1, w, u * 4), roleName, small, roleColor);
            bool confirming = Time.time < abortConfirmUntil;
            if (Btn(new Rect(w * 0.76f, u * 1.5f, w * 0.2f, u * 5), confirming ? "本当に？" : "中断", smallButton))
            {
                AbortPressed();
                if (role == Role.None) return; // タイトルに戻ったので、この先は描かない
            }
            if (!IsDemo && !net.Connected) Shadowed(new Rect(0, u * 9, w, u * 4), "相手との通信が切れています", small, Color.red);
            if (OverviewActive)
                Shadowed(new Rect(0, u * 10, w, u * 5), $"俯瞰中  あと {overviewUntil - Time.time:0.0} 秒", mid, Color.cyan);

            // アイテム：①ボタンで照準を出す → ②狙って画面をタップで実行
            // アイテムのボタンは2行×2列（上：ハンマー・壁、下：煙幕・トラップ）
            float bw = w * 0.42f, bh = u * 7, by = h - u * 30, by2 = h - u * 22;
            if (aiming == Aim.None)
            {
                void ItemButton(float x, float y, Aim a, string action)
                {
                    GUI.enabled = ItemCount(a) > 0 && mazeRoot != null && !passThrough;
                    if (Btn(new Rect(x, y, bw, bh), $"{ItemName(a)} ×{ItemCount(a)}\n{action}", button)) StartAiming(a);
                }
                ItemButton(w * 0.05f, by, Aim.Hammer, "狙って壁を壊す");
                ItemButton(w * 0.53f, by, Aim.Wall, "狙って壁を作る");
                ItemButton(w * 0.05f, by2, Aim.Smoke, "相手の画面を隠す");
                ItemButton(w * 0.53f, by2, Aim.Trap, "狙って罠を置く");
                GUI.enabled = true;
            }
            else
            {
                bool valid = GetAimTarget(aiming, out _, out var reason);
                DrawReticle(w, h, u, valid ? new Color(0.3f, 1f, 0.4f) : new Color(1f, 0.35f, 0.3f));
                string guide = !valid ? reason
                             : aiming == Aim.Hammer ? "画面をタップして壁を壊す"
                             : aiming == Aim.Wall ? "画面をタップしてここに壁を作る"
                             : "画面をタップしてここに罠を置く";
                Shadowed(new Rect(w * 0.05f, h * 0.5f + u * 9, w * 0.9f, u * 8), guide, mid, valid ? Color.white : new Color(1f, 0.75f, 0.6f));

                if (Btn(new Rect(w * 0.3f, by, w * 0.4f, bh), "キャンセル", button)) aiming = Aim.None;
                // ボタン以外の場所をタップしたら実行（ボタンが押されたときは、そのイベントは使用済みになっている）
                var ev = Event.current;
                if (aiming != Aim.None && ev.type == EventType.MouseUp)
                {
                    ConfirmAim();
                    ev.Use();
                }
            }

            // 俯瞰マーカーの状態
            var sb = new StringBuilder("俯瞰  ");
            foreach (var label in overviewTargets.Values)
            {
                readyTime.TryGetValue("overview_" + label, out var ready);
                sb.Append(Time.time >= ready ? $"[{label}] OK  " : $"[{label}] {Mathf.CeilToInt(ready - Time.time)}s  ");
            }
            Shadowed(new Rect(u * 2, h - u * 12, w, u * 4), sb.ToString(), small, Color.white);
            Shadowed(new Rect(u * 2, h - u * 8, w, u * 4), $"壁に入った回数: {wallHitCount}   すり抜け: {passThroughCount}", small, Color.white);

            // すり抜けたら、元のマスに戻るまで画面を暗くして案内する（アイテム・捕まえる操作は止める）
            if (passThrough && layout != null)
            {
                GUI.color = new Color(0f, 0f, 0f, 0.8f);
                GUI.DrawTexture(new Rect(0, 0, w, h), Texture2D.whiteTexture);
                GUI.color = Color.white;
                Shadowed(new Rect(w * 0.05f, u * 22, w * 0.9f, u * 14),
                    returnCell == OutsideCell ? "壁をすり抜けました\n入口の外に戻ってください" : "壁をすり抜けました\n元のマスに戻ってください",
                    mid, new Color(1f, 0.6f, 0.5f));
                DrawGuideArrow(u, w, h, ReturnPoint, new Color(1f, 0.9f, 0.3f));
            }
        }

        Texture2D reticleTex;

        /// <summary>画面中央の照準（丸と十字）。色で「使える／使えない」を表す</summary>
        void DrawReticle(float w, float h, float u, Color color)
        {
            if (reticleTex == null) reticleTex = CreateReticleTexture(128);
            float size = u * 14f;
            var prev = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, 0.6f);
            GUI.DrawTexture(new Rect((w - size) * 0.5f + 2, (h - size) * 0.5f + 2, size, size), reticleTex); // 影
            GUI.color = color;
            GUI.DrawTexture(new Rect((w - size) * 0.5f, (h - size) * 0.5f, size, size), reticleTex);
            GUI.color = prev;
        }

        static Texture2D CreateReticleTexture(int n)
        {
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[n * n];
            float c = (n - 1) * 0.5f, rOut = n * 0.46f, rIn = n * 0.38f;
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float dx = x - c, dy = y - c, r = Mathf.Sqrt(dx * dx + dy * dy);
                    float a = 0f;
                    if (r <= rOut && r >= rIn) a = 1f;                                    // 外側の輪
                    if (r <= n * 0.07f) a = 1f;                                           // 中心の点
                    if ((Mathf.Abs(dx) <= n * 0.02f || Mathf.Abs(dy) <= n * 0.02f) &&
                        r >= n * 0.16f && r <= n * 0.3f) a = 1f;                          // 十字
                    px[y * n + x] = new Color32(255, 255, 255, (byte)(a * 255));
                }
            tex.SetPixels32(px);
            tex.Apply();
            return tex;
        }

        /// <summary>
        /// 影つきの文字。文字が枠に入りきらず切れないよう、自動で調整する：
        /// ・折り返す文字：少し小さくしても入らなければ、枠の高さを中身に合わせて広げる
        /// ・1行の文字：幅に収まるまで文字を小さくする（最小で元の55%）。それでも入らなければ折り返す
        /// ・枠からはみ出しても切らずに表示する
        /// </summary>
        static void Shadowed(Rect r, string text, GUIStyle style, Color color)
        {
            int origSize = style.fontSize;
            bool origWrap = style.wordWrap;
            var origClip = style.clipping;
            style.clipping = TextClipping.Overflow;
            r = FitText(r, text, style);

            style.normal.textColor = new Color(0f, 0f, 0f, color.a);
            GUI.Label(new Rect(r.x + 2, r.y + 2, r.width, r.height), text, style);
            style.normal.textColor = color;
            GUI.Label(r, text, style);

            style.fontSize = origSize;
            style.wordWrap = origWrap;
            style.clipping = origClip;
        }

        static Rect FitText(Rect r, string text, GUIStyle style)
        {
            if (string.IsNullOrEmpty(text) || style.fontSize <= 0) return r;
            var c = new GUIContent(text);
            int orig = style.fontSize;
            if (style.wordWrap)
            {
                int min = Mathf.Max(8, (int)(orig * 0.75f));
                while (style.fontSize > min && style.CalcHeight(c, r.width) > r.height) style.fontSize--;
                float need = style.CalcHeight(c, r.width);
                if (need > r.height) r.height = need;
            }
            else
            {
                int min = Mathf.Max(8, (int)(orig * 0.55f));
                var size = style.CalcSize(c);
                while (style.fontSize > min && (size.x > r.width || size.y > r.height * 1.1f))
                {
                    style.fontSize--;
                    size = style.CalcSize(c);
                }
                if (size.x > r.width)
                {
                    style.wordWrap = true;
                    r.height = Mathf.Max(r.height, style.CalcHeight(c, r.width));
                }
            }
            return r;
        }

        /// <summary>ボタン。文字がボタンに入りきらないときは、入るまで文字を小さくする</summary>
        static bool Btn(Rect r, string text, GUIStyle style)
        {
            int orig = style.fontSize;
            if (orig > 0)
            {
                var c = new GUIContent(text);
                int min = Mathf.Max(8, (int)(orig * 0.55f));
                var size = style.CalcSize(c);
                float maxW = r.width - 6f, maxH = r.height - 2f;
                while (style.fontSize > min && (size.x > maxW || size.y > maxH))
                {
                    style.fontSize--;
                    size = style.CalcSize(c);
                }
            }
            bool pressed = GUI.Button(r, text, style);
            style.fontSize = orig;
            return pressed;
        }

        static string FormatTime(float t)
        {
            t = Mathf.Max(0f, t);
            int m = (int)(t / 60f);
            float s = t - m * 60;
            return $"{m}:{s:00.0}";
        }

        static AudioClip CreateBuzzerClip()
        {
            const int rate = 44100;
            const float freq = 440f;
            int len = rate / 2; // 0.5秒（ループ再生）
            var data = new float[len];
            for (int i = 0; i < len; i++)
            {
                float t = (float)i / rate;
                float square = Mathf.Sin(2 * Mathf.PI * freq * t) >= 0 ? 1f : -1f;
                float gate = (t % 0.25f) < 0.18f ? 1f : 0f; // ビッ、ビッ、と断続音
                data[i] = square * gate * 0.25f;
            }
            var clip = AudioClip.Create("Buzzer", len, 1, rate, false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}
