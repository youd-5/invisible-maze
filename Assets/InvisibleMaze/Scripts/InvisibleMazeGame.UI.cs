using System.Linq;
using System.Text;
using UnityEngine;
using Vuforia;

namespace InvisibleMaze
{
    /// <summary>
    /// 画面表示（MazeUI）とゲーム本体をつなぐ部分。
    /// ・毎フレーム、ゲームの状態を UiState に書き写して MazeUI に渡す
    /// ・画面のボタンが押されたら、ゲーム本体の処理を呼ぶ
    /// 画面の見た目は MazeUI / UiKit、ゲームのルールは InvisibleMazeGame.cs にある。
    /// </summary>
    public partial class InvisibleMazeGame
    {
        MazeUI ui;
        readonly UiState uiState = new UiState();
        bool showDiagnostics;

        void Start()
        {
            if (legacyGui) return;
            ui = MazeUI.Create();
            ui.IpText = ipInput;
            ui.Act += OnUiAct;
        }

        void LateUpdate()
        {
            if (ui == null) return;
            FillUiState(uiState);
            ui.Render(uiState);
        }

        // ================================================================
        // ボタンが押されたとき

        void OnUiAct(UiAct a, int arg)
        {
            switch (a)
            {
                case UiAct.RoleOni: ChooseRole(Role.Oni); break;
                case UiAct.RoleRunner: ChooseRole(Role.Runner); break;
                case UiAct.RoleDemo: ChooseRole(Role.Demo); break;
                case UiAct.RolePlacer: ChooseRole(Role.Placer); break;

                case UiAct.OpenSettings: mazeSettings = true; break;
                case UiAct.OpenMarkerCheck: markerCheck = true; break;
                case UiAct.CloseSub: mazeSettings = false; markerCheck = false; break;

                case UiAct.SizeMinus: mazeSize = Mathf.Max(MinMazeSize, mazeSize - 1f); SaveMazeSettings(); break;
                case UiAct.SizePlus: mazeSize = Mathf.Min(MaxMazeSize, mazeSize + 1f); SaveMazeSettings(); break;
                case UiAct.CellsMinus: cells = Mathf.Max(MinCells, cells - 1); SaveMazeSettings(); break;
                case UiAct.CellsPlus: cells = Mathf.Min(MaxCells, cells + 1); SaveMazeSettings(); break;
                case UiAct.TimeMinus: timeLimit = Mathf.Max(MinTimeLimit, timeLimit - 15f); SaveMazeSettings(); break;
                case UiAct.TimePlus: timeLimit = Mathf.Min(MaxTimeLimit, timeLimit + 15f); SaveMazeSettings(); break;
                case UiAct.MarkerMinus: ChangeMarkerWidth(-0.01f); break;
                case UiAct.MarkerPlus: ChangeMarkerWidth(+0.01f); break;

                case UiAct.Connect:
                    if (net == null) break;
                    ipInput = MazeNet.NormalizeIp(ui.IpText); // 全角数字や「。」を直す
                    ui.IpText = ipInput;
                    if (!net.SetPeer(ipInput)) ShowToast("IPアドレスの形が正しくありません（例：192.168.1.23）");
                    break;
                case UiAct.ReenterIp:
                    if (net?.PeerAddress == null) break;
                    ipInput = net.PeerAddress;
                    ui.IpText = ipInput;
                    net.ClearPeer();
                    remoteAnchored = false;
                    break;
                case UiAct.ToggleDiagnostics: showDiagnostics = !showDiagnostics; break;

                case UiAct.Next: HostGoPositioning(); break;
                case UiAct.StartGame: HostStart(); break;
                case UiAct.PositioningBack:
                    if (IsHost) HostBackToSetup(); else ReturnToTitle();
                    break;

                case UiAct.ToTitle: ReturnToTitle(); break;
                case UiAct.Abort: AbortPressed(); break;
                case UiAct.Item: StartAiming((Aim)arg); break;
                case UiAct.CancelAim: aiming = Aim.None; break;
                case UiAct.ConfirmAim: ConfirmAim(); break;
                case UiAct.Again: NewRound(); break;
            }
        }

        // ================================================================
        // 画面に出す内容

        void FillUiState(UiState s)
        {
            s.role = role == Role.Oni ? UiRole.Oni : role == Role.Runner ? UiRole.Runner
                   : role == Role.Demo ? UiRole.Demo : role == Role.Placer ? UiRole.Placer : UiRole.None;
            s.isHost = IsHost;

            bool showToast = Time.time < toastUntil && !string.IsNullOrEmpty(toast);
            s.toast = showToast ? toast : null;
            s.toastAlpha = showToast ? Mathf.Clamp01((toastUntil - Time.time) / 0.3f) : 0f;

            bool playing = phase == Phase.Playing && role != Role.None && !IsPlacer;
            s.insideWall = playing && insideWall;
            s.passThrough = playing && passThrough && layout != null && mazeRoot != null;
            s.trappedSeconds = playing ? Mathf.Max(0f, trappedUntil - Time.time) : 0f;
            s.smokeAlpha = playing && Time.time < smokedUntil ? Mathf.Clamp01((smokedUntil - Time.time) / 0.8f) : 0f;
            if (s.passThrough)
            {
                s.passMessage = returnCell == OutsideCell ? "壁をすり抜けました\n入口の外に戻ってください" : "壁をすり抜けました\n元のマスに戻ってください";
                GuideTo(ReturnPoint, out s.passAngle, out s.passDist);
            }

            if (markerCheck) { s.screen = UiScreen.MarkerCheck; FillMarkerCheck(s); return; }
            if (role == Role.None && mazeSettings) { s.screen = UiScreen.Settings; FillSettings(s); return; }
            if (role == Role.None)
            {
                s.screen = UiScreen.Title;
                s.settingsSummary = $"迷路 {mazeSize:0}m・{cells}×{cells}マス・{timeLimit:0}秒";
                return;
            }
            if (IsPlacer) { s.screen = UiScreen.Placer; FillPlacer(s); return; }

            switch (phase)
            {
                case Phase.Lobby: s.screen = UiScreen.Lobby; FillLobby(s); break;
                case Phase.Positioning: s.screen = UiScreen.Positioning; FillPositioning(s); break;
                case Phase.Countdown:
                    s.screen = UiScreen.Countdown;
                    s.countdown = Mathf.CeilToInt(Mathf.Max(timeLeft, 0.01f));
                    break;
                case Phase.Playing: s.screen = UiScreen.Playing; FillPlaying(s); break;
                default: s.screen = UiScreen.Result; FillResult(s); break;
            }
        }

        void FillSettings(UiState s)
        {
            s.sizeValue = $"{mazeSize:0}m 四方";
            s.sizeSub = $"必要な広さ {mazeSize + 0.5f:0.0}m四方・スタートはマーカーから{BaseStartDistance:0}m以上";
            s.cellsValue = $"{cells} × {cells}";
            s.cellsSub = $"通路の幅 約{mazeSize / cells * 100f:0}cm";
            s.timeValue = $"{timeLimit:0}秒";
            float corridor = mazeSize / cells;
            s.hintWarn = corridor < 0.7f || corridor > 1.3f;
            s.hint = corridor < 0.7f ? "通路が狭いので、壁にぶつかりやすくなります"
                   : corridor > 1.3f ? "通路が広いので、簡単になります"
                   : "おすすめの通路の幅です";
        }

        void FillMarkerCheck(UiState s)
        {
            s.vuforiaLine = $"Vuforia {(vuforiaStarted ? "起動済み" : "起動待ち")}・登録 {targetsCreated}/{targetsWanted}";
            s.markerRows.Clear();
            foreach (var (label, target) in allTargets)
            {
                if (target == null) { s.markerRows.Add(new UiRow(label, "登録できていません", RowKind.Error)); continue; }
                var st = target.TargetStatus.Status;
                if (st == Status.TRACKED)
                {
                    float d = Vector3.Distance(cam.transform.position, target.transform.position);
                    s.markerRows.Add(new UiRow(label, $"読み取り中 {d:0.00}m", RowKind.Ok));
                }
                else if (st == Status.EXTENDED_TRACKED || st == Status.LIMITED)
                    s.markerRows.Add(new UiRow(label, "見失い中（位置は記憶）", RowKind.Wait));
                else
                    s.markerRows.Add(new UiRow(label, "—", RowKind.Wait));
            }
            s.markerError = string.IsNullOrEmpty(diagError) ? null : "エラー：" + diagError;
            s.markerSize = pendingRecreate ? $"{markerWidth * 100f:0}cm（反映中）" : $"{markerWidth * 100f:0}cm";
        }

        void FillPlacer(UiState s)
        {
            s.placerMarkers.Clear();
            s.placerArea = s.placerCells = null;
            if (mazeRoot == null || layout == null)
            {
                s.placerInfo = "スタートマーカーを映すと、迷路の範囲が床に出ます。\n通信はしないので、鬼や逃げる役とは別のスマホで使えます。";
                return;
            }
            s.placerInfo = null;
            s.placerArea = $"{layout.Width:0}m × {layout.Width:0}m";
            s.placerCells = $"{layout.cells}×{layout.cells}マス";
            foreach (var (label, target) in allTargets)
            {
                if (target == null || target == startTarget || target.TargetStatus.Status != Status.TRACKED) continue;
                var lp = mazeRoot.InverseTransformPoint(target.transform.position);
                var p = new Vector2(lp.x, lp.z);
                if (layout.Contains(p))
                {
                    var cell = layout.CellOf(p);
                    s.placerMarkers.Add(new UiRow { label = label, value = $"左から{cell.x + 1}列目・手前から{cell.y + 1}行目（高さ{lp.y:0.0}m）" });
                }
                else s.placerMarkers.Add(new UiRow { label = label, value = $"迷路の外（高さ{lp.y:0.0}m）" });
            }
        }

        void FillLobby(UiState s)
        {
            bool connected = net != null && net.Connected;
            s.localIp = localIp;
            s.otherIps = localIpCandidates.Count > 1 ? "つながらないときは " + string.Join("  ", localIpCandidates.Skip(1)) : null;
            s.needIp = !IsHost && net != null && net.PeerAddress == null;
            s.peer = net?.PeerAddress;

            s.rows.Clear();
            if (net != null && net.Error != null)
                s.rows.Add(new UiRow("相手との接続", net.Error, RowKind.Error));
            else
                s.rows.Add(new UiRow("相手との接続", connected ? "つながりました" : "待っています", connected ? RowKind.Ok : RowKind.Wait));
            s.rows.Add(new UiRow("自分の迷路",
                mazeRoot != null ? "表示中" : anchored ? "鬼とつながると出ます" : "スタートマーカーを映してください",
                mazeRoot != null ? RowKind.Ok : RowKind.Wait));
            bool remoteReady = remoteAnchored && connected;
            s.rows.Add(new UiRow("相手の迷路", remoteReady ? "表示中" : "待っています", remoteReady ? RowKind.Ok : RowKind.Wait));

            s.showObstacleNote = mazeRoot != null;
            s.canProceed = CanGoPositioning;
            s.waiting = !IsHost && connected ? "鬼が「次へ」を押すのを待っています" : null;
            s.diagnostics = showDiagnostics ? DiagnosticsText() : null;
        }

        void FillPositioning(UiState s)
        {
            bool meOni = IsHost;
            bool connected = net != null && net.Connected;
            bool meAt = mazeRoot != null && AtStartSpot(PlayerLocalXZ(), meOni);
            bool remoteAt = remoteAnchored && connected && AtStartSpot(remotePos, !meOni);
            s.moveInstruction = $"迷路は隠れています。床の{SpotColorWord(meOni)}丸（{StartCornerName(meOni)}）へ移動してください";

            s.rows.Clear();
            s.rows.Add(new UiRow("自分の位置", mazeRoot != null ? MySpotText(meOni) : "迷路がありません", meAt ? RowKind.Ok : RowKind.Wait));
            s.rows.Add(new UiRow("相手の位置",
                connected ? (remoteAt ? "着きました" : "移動中") : "通信が切れています",
                remoteAt ? RowKind.Ok : connected ? RowKind.Wait : RowKind.Error));

            s.showGuide = mazeRoot != null && !meAt;
            if (s.showGuide) GuideTo(layout.CellCenter(StartCellFor(meOni)), out s.guideAngle, out s.guideDist);
            s.canProceed = CanHostStart;
            s.waiting = !IsHost && connected ? "鬼がスタートするのを待っています" : null;
        }

        void FillPlaying(UiState s)
        {
            s.demo = IsDemo;
            s.demoNeedsMarker = IsDemo && mazeRoot == null;
            s.time = FormatTime(timeLeft);
            s.timeLow = timeLeft < 10f;
            s.lostConnection = !IsDemo && (net == null || !net.Connected);
            s.overviewActive = OverviewActive ? $"俯瞰中  あと {overviewUntil - Time.time:0.0}秒" : null;
            s.abortConfirm = Time.time < abortConfirmUntil;

            for (int i = 0; i < 4; i++) s.itemCounts[i] = ItemCount((Aim)(i + 1));
            s.itemsUsable = mazeRoot != null && !passThrough;
            s.aiming = (int)aiming;
            if (aiming != Aim.None)
            {
                s.aimValid = GetAimTarget(aiming, out _, out var reason);
                s.aimGuide = !s.aimValid ? reason
                           : aiming == Aim.Hammer ? "タップして壁を壊す"
                           : aiming == Aim.Wall ? "タップしてここに壁を作る"
                           : "タップしてここに罠を置く";
            }

            var sb = new StringBuilder();
            foreach (var label in overviewTargets.Values)
            {
                readyTime.TryGetValue("overview_" + label, out var ready);
                if (sb.Length > 0) sb.Append("・");
                sb.Append(Time.time >= ready ? $"{label} 使える" : $"{label} あと{Mathf.CeilToInt(ready - Time.time)}秒");
            }
            s.overviewStatus = sb.Length > 0 ? "俯瞰マーカー  " + sb : null;
            s.counters = $"壁に入った {wallHitCount}回・すり抜け {passThroughCount}回";
        }

        void FillResult(UiState s)
        {
            s.oniWon = phase == Phase.OniWin;
            s.iWon = s.oniWon == IsHost;
            s.resultRows.Clear();
            s.resultRows.Add(new UiRow("壁に入った回数", $"{wallHitCount}回", RowKind.Plain));
            s.resultRows.Add(new UiRow("すり抜けた回数", $"{passThroughCount}回", RowKind.Plain));
        }

        // ================================================================

        static string SpotColorWord(bool oni) => oni ? "朱色の" : "緑の";

        string MySpotText(bool oni)
        {
            var p = PlayerLocalXZ();
            if (AtStartSpot(p, oni)) return "着きました";
            if (InStartCell(p, oni)) return $"マーカーから{RequiredStartDistance(oni):0.0}m以上離れる";
            return "移動中";
        }

        /// <summary>迷路の中の地点へ向かう向き（右回りが正、度）と距離（m）</summary>
        void GuideTo(Vector2 target, out float angle, out float dist)
        {
            var to = target - PlayerLocalXZ();
            dist = to.magnitude;
            var f = mazeRoot.InverseTransformDirection(cam.transform.forward);
            angle = Mathf.DeltaAngle(Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg, Mathf.Atan2(to.x, to.y) * Mathf.Rad2Deg);
        }

        string DiagnosticsText()
        {
            string start = startTarget != null ? startTarget.TargetStatus.Status.ToString() : "なし";
            var sb = new StringBuilder();
            sb.Append($"Vuforia初期化 {vuforiaInitResult}・起動 {(vuforiaStarted ? "済" : "未")}・マーカー登録 {targetsCreated}/{targetsWanted}\n");
            sb.Append($"スタートマーカー {start}・迷路の種 {(mazeSeed != 0 ? "あり" : "なし")}・迷路 {(mazeRoot != null ? "表示中" : "なし")}");
            if (net != null)
            {
                sb.Append($"\n送信 {net.SentCount}（失敗 {net.SendFailCount}）・受信 {net.ReceivedCount}・自分のIP {localIp}");
                if (!string.IsNullOrEmpty(net.LastSendError)) sb.Append($"\n送信エラー {net.LastSendError}");
            }
            if (!string.IsNullOrEmpty(diagError)) sb.Append($"\nエラー {diagError}");
            return sb.ToString();
        }
    }
}
