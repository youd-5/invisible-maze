using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text;
using UnityEngine;

namespace InvisibleMaze
{
    /// <summary>
    /// 2〜4人での通信とプレイヤーの管理。
    ///
    /// ・最初の鬼（部屋を作った人）のスマホが中心（ホスト）になり、参加者のスマホとそれぞれやり取りする
    /// ・参加者は自分の状態（位置・迷路を置いたか・壁の変更・罠・煙幕など）をホストに送る
    /// ・ホストは全員の状態をまとめて、参加者それぞれに送る（迷路の形・残り時間・勝敗もホストが決める）
    ///
    /// 役の分け方（ホストの「人数」の設定で決まる。参加した順に自動で割り当てる）
    ///   2人：鬼1（ホスト）＋逃げる役1
    ///   3人：鬼1（ホスト）＋逃げる役2
    ///   4人：鬼2（ホスト＋2番目の参加者）＋逃げる役2
    /// 勝敗：逃げる役を全員捕まえたら鬼の勝ち。時間切れで1人でも残っていれば逃げる役の勝ち。
    /// </summary>
    public partial class InvisibleMazeGame
    {
        /// <summary>自分以外のプレイヤー</summary>
        class NetPlayer
        {
            public int id;
            public bool oni;
            public bool connected;
            public bool anchored;
            public Vector2 pos, smooth;
            public float yaw;
            public bool caught;
            public int smokeSeq;
            public int catchReq = -1;               // （ホストが受け取る）2人目の鬼が捕まえた逃げる役
            public readonly List<Trap> traps = new List<Trap>();
            public readonly HashSet<string> triggered = new HashSet<string>();
            public IPEndPoint ep;                    // （ホストだけが使う）この人の宛先
            public float lastRecv = -999f;           // （ホストだけが使う）最後に受け取った時刻
            public Transform avatar, icon;           // ARのアバターと、俯瞰図の印
        }

        readonly List<NetPlayer> others = new List<NetPlayer>();
        int myId = -1;            // ホストは0。参加者はホストから番号をもらう（もらえるまで -1）
        bool amOni;               // 自分が鬼チームか
        bool meCaught;            // 自分（逃げる役）が捕まったか
        int playerCount = 2;      // 人数（2〜4）。ホストの設定が全員に使われる
        int myCatchReq = -1;      // 2人目の鬼が捕まえた逃げる役の番号（ホストに伝わるまで送り続ける）
        readonly List<(int id, float t)> caughtOrder = new List<(int, float)>();
        readonly Dictionary<int, int> lastSmokeSeen = new Dictionary<int, int>();
        bool roomFull;            // 参加しようとしたが満員だった

        const int MinPlayers = 2, MaxPlayers = 4;
        const string PlayersPrefKey = "PlayerCount";

        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static float ParseF(string s) => float.TryParse(s, NumberStyles.Float, Inv, out var v) ? v : 0f;
        static int ParseI(string s, int def = 0) => int.TryParse(s, NumberStyles.Integer, Inv, out var v) ? v : def;

        // ================================================================
        // 役・番号・スタート地点

        /// <summary>番号から、鬼チームかどうか（0番＝ホストは鬼。4人のときは2番も鬼）</summary>
        bool IsOniId(int id) => id == 0 || (playerCount >= 4 && id == 2);

        /// <summary>同じチームの中での順番（0から）</summary>
        int TeamIndex(int id)
        {
            bool oni = IsOniId(id);
            int idx = 0;
            for (int i = 0; i < id; i++) if (IsOniId(i) == oni) idx++;
            return idx;
        }

        int OniCount => playerCount >= 4 ? 2 : 1;
        int RunnerCount => playerCount - OniCount;

        /// <summary>画面に出す名前。鬼が1人なら「鬼」、2人なら「鬼1・鬼2」。逃げる役は「逃げる役A・B・C」</summary>
        string PlayerLabel(int id)
        {
            if (id < 0) return "参加者";
            if (IsOniId(id)) return OniCount > 1 ? $"鬼{TeamIndex(id) + 1}" : "鬼";
            return RunnerCount > 1 ? $"逃げる役{(char)('A' + TeamIndex(id))}" : "逃げる役";
        }

        /// <summary>
        /// スタート地点のマス。鬼は右手前の角（2人目はその左隣）、逃げる役は奥側（左奥・右奥・奥の真ん中の順）。
        /// </summary>
        Vector2Int StartCellFor(int id)
        {
            int n = layout.cells, k = TeamIndex(id);
            if (IsOniId(id)) return new Vector2Int(n - 1 - k, 0);
            return k == 0 ? new Vector2Int(0, n - 1) : k == 1 ? new Vector2Int(n - 1, n - 1) : new Vector2Int(n / 2, n - 1);
        }

        string StartPlaceName(int id)
        {
            if (IsOniId(id)) return TeamIndex(id) == 0 ? "右手前の角" : "右手前の角の左隣";
            int k = TeamIndex(id);
            return k == 0 ? "左奥の角" : k == 1 ? "右奥の角" : "奥の真ん中";
        }

        IEnumerable<int> AllIds => Enumerable.Range(0, playerCount);

        NetPlayer Other(int id) => others.FirstOrDefault(p => p.id == id);

        // ================================================================
        // 送る

        float nextNetSend;

        void UpdateNetwork()
        {
            if (net == null || IsDemo || IsPlacer) return;
            if (IsHost) HostReceive(); else JoinerReceive();

            // 3秒以上データが来ていない人は「通信が切れた」扱い
            if (IsHost)
                foreach (var p in others) p.connected = Time.realtimeSinceStartup - p.lastRecv < 3f;

            if (Time.time >= nextNetSend)
            {
                nextNetSend = Time.time + 0.1f;
                if (IsHost) HostSend(); else JoinerSend();
            }
        }

        static void AppendEdits(StringBuilder sb, List<WallEdit> list)
        {
            foreach (var e in list)
                sb.Append(e.id).Append(',').Append(e.edge.horizontal ? 1 : 0).Append(',')
                  .Append(e.edge.x).Append(',').Append(e.edge.z).Append(',')
                  .Append(e.present ? 1 : 0).Append(',').Append(e.t.ToString("F2", Inv)).Append(';');
        }

        static void AppendTraps(StringBuilder sb, IEnumerable<Trap> list)
        {
            foreach (var tr in list)
                sb.Append(tr.id).Append(',').Append(tr.pos.x.ToString("F2", Inv)).Append(',').Append(tr.pos.y.ToString("F2", Inv)).Append(';');
        }

        /// <summary>参加者 → ホスト：自分の状態</summary>
        void JoinerSend()
        {
            var p = mazeRoot != null ? PlayerLocalXZ() : Vector2.zero;
            float yaw = mazeRoot != null ? PlayerYaw() : 0f;
            var sb = new StringBuilder("IM3|J");
            sb.Append('|').Append(round)
              .Append('|').Append(anchored && mazeRoot != null ? 1 : 0)
              .Append('|').Append(p.x.ToString("F3", Inv))
              .Append('|').Append(p.y.ToString("F3", Inv))
              .Append('|').Append(yaw.ToString("F1", Inv))
              .Append('|').Append(smokeSeqSent)
              .Append('|').Append(myCatchReq)
              .Append('|');
            AppendEdits(sb, edits.Where(e => e.id.StartsWith(EditPrefix)).ToList());
            sb.Append('|');
            AppendTraps(sb, myTraps);
            sb.Append('|').Append(string.Join(";", trapsITriggered));
            net.Send(sb.ToString());
        }

        /// <summary>ホスト → 参加者それぞれ：全員の状態と、ゲームの進み具合</summary>
        void HostSend()
        {
            var me = mazeRoot != null ? PlayerLocalXZ() : Vector2.zero;
            float myYaw = mazeRoot != null ? PlayerYaw() : 0f;

            // 全員に共通の部分
            var common = new StringBuilder();
            common.Append('|').Append(mazeSeed)
                  .Append('|').Append(round)
                  .Append('|').Append((int)phase)
                  .Append('|').Append(timeLeft.ToString("F2", Inv))
                  .Append('|').Append(mazeSize.ToString("F1", Inv))
                  .Append('|').Append(cells)
                  .Append('|').Append(timeLimit.ToString("F0", Inv))
                  .Append('|').Append(playerCount)
                  .Append('|');
            // プレイヤー一覧（ホスト自身も含む）
            common.Append("0,1,1,").Append(anchored && mazeRoot != null ? 1 : 0).Append(',')
                  .Append(me.x.ToString("F3", Inv)).Append(',').Append(me.y.ToString("F3", Inv)).Append(',')
                  .Append(myYaw.ToString("F1", Inv)).Append(",0,").Append(smokeSeqSent).Append(';');
            foreach (var p in others)
                common.Append(p.id).Append(',').Append(p.oni ? 1 : 0).Append(',').Append(p.connected ? 1 : 0).Append(',')
                      .Append(p.anchored ? 1 : 0).Append(',')
                      .Append(p.pos.x.ToString("F3", Inv)).Append(',').Append(p.pos.y.ToString("F3", Inv)).Append(',')
                      .Append(p.yaw.ToString("F1", Inv)).Append(',').Append(p.caught ? 1 : 0).Append(',').Append(p.smokeSeq).Append(';');
            common.Append('|');
            AppendEdits(common, edits);
            common.Append('|');
            // 罠：全員が置いた罠
            AppendTraps(common, myTraps.Concat(others.SelectMany(o => o.traps)));
            common.Append('|');
            // 踏まれた罠：全員が踏んだ罠
            var trig = new HashSet<string>(trapsITriggered);
            foreach (var o in others) trig.UnionWith(o.triggered);
            common.Append(string.Join(";", trig));
            common.Append('|').Append(string.Join(";", caughtOrder.Select(c => $"{c.id}:{c.t.ToString("F1", Inv)}")));
            string tail = common.ToString();

            foreach (var p in others)
                if (p.ep != null) net.SendTo(p.ep, "IM3|H|" + p.id + tail);
        }

        // ================================================================
        // 受け取る

        /// <summary>ホスト：参加者からのデータを受け取る。初めての相手には番号を割り当てる</summary>
        void HostReceive()
        {
            foreach (var (from, text) in net.ReceiveWithSender())
            {
                var f = text.Split('|');
                if (f.Length < 12 || f[1] != "J") continue;
                var p = others.FirstOrDefault(o => o.ep != null && o.ep.Equals(from));
                if (p == null)
                {
                    // 新しい参加者：空いている番号（1〜人数-1）を割り当てる。満員なら番号なしで返事をする
                    int id = Enumerable.Range(1, playerCount - 1).FirstOrDefault(i => others.All(o => o.id != i));
                    if (id == 0) { net.SendTo(from, "IM3|H|-1|0|0|0|0|0|0|0|" + playerCount + "||||||"); continue; }
                    p = new NetPlayer { id = id, oni = IsOniId(id), ep = from };
                    others.Add(p);
                    ShowToast($"{PlayerLabel(id)}が参加しました");
                }
                p.lastRecv = Time.realtimeSinceStartup;
                p.connected = true;
                int pktRound = ParseI(f[2]);
                p.anchored = pktRound == round && f[3] == "1";
                p.pos = new Vector2(ParseF(f[4]), ParseF(f[5]));
                p.yaw = ParseF(f[6]);
                if (pktRound != round) continue; // 前のラウンドのデータ（壁・罠など）は使わない

                p.smokeSeq = ParseI(f[7]);
                int req = ParseI(f[8], -1);
                if (req > 0 && phase == Phase.Playing && p.oni) MarkCaught(req);
                MergeEdits(f[9]);
                ParseTraps(f[10], p.traps);
                p.triggered.Clear();
                foreach (var id in f[11].Split(';')) if (!string.IsNullOrEmpty(id)) p.triggered.Add(id);
                CheckSmokeFrom(p.id, p.oni, p.smokeSeq);
            }
            ApplyTriggeredToMyTraps(others.SelectMany(o => o.triggered));
            // ホスト自身も、参加者が置いた罠を踏むか調べる
            remoteTraps.Clear();
            remoteTraps.AddRange(others.SelectMany(o => o.traps));
        }

        /// <summary>参加者：ホストからのデータを受け取る</summary>
        void JoinerReceive()
        {
            foreach (var (_, text) in net.ReceiveWithSender())
            {
                var f = text.Split('|');
                if (f.Length < 16 || f[1] != "H") continue;
                int yourId = ParseI(f[2], -1);
                if (yourId < 0) { roomFull = true; continue; }
                roomFull = false;
                myId = yourId;
                playerCount = Mathf.Clamp(ParseI(f[10], 2), MinPlayers, MaxPlayers);
                amOni = IsOniId(myId);

                int pktRound = ParseI(f[4]);
                if (pktRound != round) { round = pktRound; ResetRoundLocal(); }
                mazeSeed = ParseI(f[3]);
                mazeSize = Mathf.Clamp(ParseF(f[7]), MinMazeSize, MaxMazeSize);
                cells = Mathf.Clamp(ParseI(f[8], cells), MinCells, MaxCells);
                timeLimit = Mathf.Clamp(ParseF(f[9]), MinTimeLimit, MaxTimeLimit);
                var newPhase = (Phase)ParseI(f[5]);
                if (newPhase != phase && (newPhase == Phase.OniWin || newPhase == Phase.RunnerWin)) EndRoundLocal();
                phase = newPhase;
                timeLeft = ParseF(f[6]);

                // プレイヤー一覧
                var seen = new HashSet<int>();
                foreach (var item in f[11].Split(';'))
                {
                    var q = item.Split(',');
                    if (q.Length < 9) continue;
                    int id = ParseI(q[0], -1);
                    if (id < 0) continue;
                    if (id == myId) { meCaught = q[7] == "1"; continue; }
                    seen.Add(id);
                    var p = Other(id);
                    if (p == null) { p = new NetPlayer { id = id }; others.Add(p); }
                    p.oni = q[1] == "1";
                    p.connected = q[2] == "1";
                    p.anchored = q[3] == "1";
                    p.pos = new Vector2(ParseF(q[4]), ParseF(q[5]));
                    p.yaw = ParseF(q[6]);
                    p.caught = q[7] == "1";
                    p.smokeSeq = ParseI(q[8]);
                    CheckSmokeFrom(id, p.oni, p.smokeSeq);
                }
                foreach (var gone in others.Where(o => !seen.Contains(o.id)).ToList()) RemoveOther(gone);

                MergeEdits(f[12]);
                // 罠：自分以外が置いた罠だけを「踏むか調べる」対象にする
                remoteTraps.Clear();
                ParseTraps(f[13], remoteTraps);
                remoteTraps.RemoveAll(t => t.id.StartsWith(TrapPrefix));
                var trig = f[14].Split(';').Where(s => !string.IsNullOrEmpty(s));
                ApplyTriggeredToMyTraps(trig);

                caughtOrder.Clear();
                foreach (var c in f[15].Split(';'))
                {
                    var q = c.Split(':');
                    if (q.Length == 2) caughtOrder.Add((ParseI(q[0]), ParseF(q[1])));
                }
                // 自分が送った「捕まえた」がホストに届いたら、送るのをやめる
                if (myCatchReq > 0 && (Other(myCatchReq)?.caught ?? true)) myCatchReq = -1;
            }
        }

        static void ParseTraps(string s, List<Trap> into)
        {
            into.Clear();
            if (string.IsNullOrEmpty(s)) return;
            foreach (var item in s.Split(';'))
            {
                var q = item.Split(',');
                if (q.Length < 3) continue;
                into.Add(new Trap { id = q[0], pos = new Vector2(ParseF(q[1]), ParseF(q[2])) });
            }
        }

        /// <summary>誰かが踏んだ罠のうち、自分の罠は消す</summary>
        void ApplyTriggeredToMyTraps(IEnumerable<string> triggered)
        {
            foreach (var id in triggered)
                if (trapObjects.ContainsKey(id)) { RemoveMyTrap(id); ShowToast("あなたの罠に誰かがかかった！"); }
        }

        /// <summary>相手チームの人の煙幕の番号が増えたら、自分の画面に煙を出す</summary>
        void CheckSmokeFrom(int id, bool oni, int seq)
        {
            if (!lastSmokeSeen.TryGetValue(id, out var last)) { lastSmokeSeen[id] = seq; return; } // 初めて見た番号では出さない
            if (seq <= last) return;
            lastSmokeSeen[id] = seq;
            if (oni != amOni && phase == Phase.Playing) { smokedUntil = Time.time + smokeDuration; ShowToast("煙幕を投げられた！"); }
        }

        void RemoveOther(NetPlayer p)
        {
            if (p.avatar != null) Destroy(p.avatar.gameObject);
            if (p.icon != null) Destroy(p.icon.gameObject);
            others.Remove(p);
        }

        void ClearOthers()
        {
            foreach (var p in others.ToList()) RemoveOther(p);
            others.Clear();
            caughtOrder.Clear();
            lastSmokeSeen.Clear();
            myCatchReq = -1;
            meCaught = false;
        }

        // ================================================================
        // 捕まえる

        /// <summary>ホスト：逃げる役を捕まえたことにする。全員捕まえたら鬼の勝ち</summary>
        void MarkCaught(int id)
        {
            var p = Other(id);
            if (p == null || p.oni || p.caught) return;
            p.caught = true;
            caughtOrder.Add((id, PlayElapsed));
            ShowToast($"{PlayerLabel(id)}をつかまえた！");
            if (others.Where(o => !o.oni).All(o => o.caught))
            {
                phase = Phase.OniWin;
                EndRoundLocal();
            }
        }

        /// <summary>
        /// RUNNERマーカーの位置から、誰を捕まえたかを決める。
        /// 逃げる役が1人しか残っていなければその人。複数いれば、マーカーにいちばん近い人（1.5m以内）。
        /// </summary>
        int FindCaughtRunner(Vector2 markerLocal)
        {
            var alive = others.Where(o => !o.oni && !o.caught && o.connected).ToList();
            if (alive.Count == 0) return -1;
            if (alive.Count == 1) return alive[0].id;
            var best = alive.OrderBy(o => Vector2.Distance(o.pos, markerLocal)).First();
            return Vector2.Distance(best.pos, markerLocal) <= 1.5f ? best.id : -1;
        }

        // ================================================================
        // 準備の確認（ホストが「次へ」「スタート」を押せるか）

        /// <summary>画面1 → 画面2：全員そろって、全員が迷路を置いていれば「次へ」を押せる</summary>
        bool CanGoPositioning => anchored && mazeRoot != null &&
                                 (allowSoloStart || (others.Count == playerCount - 1 && others.All(o => o.connected && o.anchored)));

        /// <summary>画面2 → スタート：全員が自分のスタート地点に着いていれば「スタート」を押せる</summary>
        bool CanHostStart => CanGoPositioning &&
                             (allowSoloStart || (AtStartSpot(PlayerLocalXZ(), myId) && others.All(o => AtStartSpot(o.pos, o.id))));

        // ================================================================
        // アバターと俯瞰図の印（人数分）

        void EnsureOtherVisuals()
        {
            if (mazeRoot == null) return;
            foreach (var p in others)
            {
                if (p.avatar == null)
                {
                    var mat = p.oni ? oniMat : runnerMat;
                    p.avatar = new GameObject("Avatar_" + p.id).transform;
                    p.avatar.SetParent(mazeRoot, false);
                    AddBlock(p.avatar, "Body", PrimitiveType.Capsule, mazeLayer, mat, new Vector3(0, 0.75f, 0), new Vector3(0.38f, 0.65f, 0.38f));
                    AddBlock(p.avatar, "Head", PrimitiveType.Sphere, mazeLayer, mat, new Vector3(0, 1.58f, 0), Vector3.one * 0.28f);
                    AddBlock(p.avatar, "Nose", PrimitiveType.Cube, mazeLayer, mat, new Vector3(0, 1.58f, 0.16f), new Vector3(0.08f, 0.08f, 0.1f));
                    p.icon = CreateIcon("Icon_" + p.id, mat);
                }
            }
        }

        /// <summary>アバターの位置を更新する（捕まった人・通信が切れた人は出さない）</summary>
        void UpdateOtherVisuals(bool overviewShown)
        {
            EnsureOtherVisuals();
            float k = 1f - Mathf.Exp(-Time.deltaTime * 10f);
            float iconY = wallHeight + 0.3f;
            foreach (var p in others)
            {
                p.smooth = Vector2.Lerp(p.smooth, p.pos, k);
                bool visible = !IsDemo && p.connected && p.anchored && !p.caught;
                if (p.avatar != null)
                {
                    p.avatar.gameObject.SetActive(visible);
                    p.avatar.localPosition = new Vector3(p.smooth.x, 0f, p.smooth.y);
                    p.avatar.localRotation = Quaternion.Euler(0f, p.yaw, 0f);
                }
                if (p.icon != null)
                {
                    p.icon.gameObject.SetActive(visible && overviewShown);
                    p.icon.localPosition = new Vector3(p.smooth.x, iconY, p.smooth.y);
                    p.icon.localRotation = Quaternion.Euler(0f, p.yaw, 0f);
                }
            }
        }

        /// <summary>迷路を作り直したら、アバターなどは新しい迷路の下に作り直す</summary>
        void ForgetOtherVisuals()
        {
            foreach (var p in others) { p.avatar = null; p.icon = null; }
        }

        // ================================================================
        // 人数の設定

        void LoadPlayerCount() => playerCount = Mathf.Clamp(PlayerPrefs.GetInt(PlayersPrefKey, 2), MinPlayers, MaxPlayers);

        void ChangePlayerCount(int delta)
        {
            playerCount = Mathf.Clamp(playerCount + delta, MinPlayers, MaxPlayers);
            PlayerPrefs.SetInt(PlayersPrefKey, playerCount);
            PlayerPrefs.Save();
        }

        static string TeamsText(int n) => n >= 4 ? "鬼2人・逃げる役2人" : n == 3 ? "鬼1人・逃げる役2人" : "鬼1人・逃げる役1人";

        // 壁の変更・罠の番号に付ける、自分の印（番号ごとに別にして、全員のものが混ざらないようにする）
        string EditPrefix => $"P{Mathf.Max(0, myId)}E";
        string TrapPrefix => $"P{Mathf.Max(0, myId)}T";
    }
}
