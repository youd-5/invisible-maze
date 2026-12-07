using System.Collections.Generic;
using UnityEngine;

namespace InvisibleMaze
{
    /// <summary>
    /// 迷路の形（どこに壁があるか）を作るクラス。同じ seed なら必ず同じ迷路になる。
    /// 座標はすべて「スタートマーカーの位置 = 原点」のローカル座標（メートル）。
    ///   +Z : マーカー画像の上方向（迷路の奥）
    ///   +X : マーカー画像の右方向
    /// 入口はセル(0,0)の手前側だけ。鬼ごっこ用に、行き止まりだらけにならないよう回り道も作る。
    /// </summary>
    public class MazeLayout
    {
        public struct WallBox
        {
            public Vector2 center; // XZ平面上の中心
            public Vector2 size;   // X方向の長さ, Z方向の長さ
        }

        public readonly int cells;
        public readonly float cellSize;
        public readonly float wallThickness;
        public readonly Vector2 origin; // 迷路の左手前の角（XZ）
        public readonly List<WallBox> walls = new List<WallBox>();

        // hWall[x, z] : z番目の横線（Z = origin.y + z*cellSize）上の、x番目のセル幅の壁
        // vWall[x, z] : x番目の縦線（X = origin.x + x*cellSize）上の、z番目のセル幅の壁
        readonly bool[,] hWall;
        readonly bool[,] vWall;

        public float Width => cells * cellSize;

        public MazeLayout(int cells, float mazeSize, float wallThickness, float entranceGap, int seed, int extraOpenings)
        {
            this.cells = cells;
            cellSize = mazeSize / cells;
            this.wallThickness = wallThickness;
            // セル(0,0)の中心がマーカーの真正面（X=0）に来るように配置
            origin = new Vector2(-cellSize * 0.5f, entranceGap);

            hWall = new bool[cells, cells + 1];
            vWall = new bool[cells + 1, cells];
            for (int x = 0; x < cells; x++) for (int z = 0; z <= cells; z++) hWall[x, z] = true;
            for (int x = 0; x <= cells; x++) for (int z = 0; z < cells; z++) vWall[x, z] = true;

            var rng = new System.Random(seed);
            Carve(rng);
            OpenExtraWalls(rng, extraOpenings);
            hWall[0, 0] = false; // 入口

            BuildBoxes();
        }

        public Vector2 CellCenter(int x, int z)
        {
            return origin + new Vector2((x + 0.5f) * cellSize, (z + 0.5f) * cellSize);
        }

        public Vector2 CellCenter(Vector2Int c) => CellCenter(c.x, c.y);

        /// <summary>位置(XZ)が迷路の範囲の中か</summary>
        public bool Contains(Vector2 p)
        {
            return p.x >= origin.x && p.x < origin.x + Width && p.y >= origin.y && p.y < origin.y + Width;
        }

        /// <summary>位置(XZ)がどのセルにあるか（迷路の外なら一番近いセル）</summary>
        public Vector2Int CellOf(Vector2 p)
        {
            int x = Mathf.Clamp(Mathf.FloorToInt((p.x - origin.x) / cellSize), 0, cells - 1);
            int z = Mathf.Clamp(Mathf.FloorToInt((p.y - origin.y) / cellSize), 0, cells - 1);
            return new Vector2Int(x, z);
        }

        /// <summary>隣のセルへ壁を通らずに移動できるか</summary>
        public bool CanMove(Vector2Int c, Vector2Int dir)
        {
            var n = c + dir;
            if (n.x < 0 || n.y < 0 || n.x >= cells || n.y >= cells) return false;
            if (dir == Vector2Int.up) return !hWall[c.x, c.y + 1];
            if (dir == Vector2Int.down) return !hWall[c.x, c.y];
            if (dir == Vector2Int.right) return !vWall[c.x + 1, c.y];
            return !vWall[c.x, c.y];
        }

        static readonly Vector2Int[] Dirs = { Vector2Int.up, Vector2Int.down, Vector2Int.left, Vector2Int.right };

        /// <summary>セルaからセルbまでの最短ルート（a, ..., b）。幅優先探索。</summary>
        public List<Vector2Int> FindPath(Vector2Int a, Vector2Int b)
        {
            var prev = new Dictionary<Vector2Int, Vector2Int>();
            var queue = new Queue<Vector2Int>();
            queue.Enqueue(a);
            prev[a] = a;
            while (queue.Count > 0)
            {
                var c = queue.Dequeue();
                if (c == b) break;
                foreach (var d in Dirs)
                {
                    var n = c + d;
                    if (!prev.ContainsKey(n) && CanMove(c, d)) { prev[n] = c; queue.Enqueue(n); }
                }
            }
            var path = new List<Vector2Int>();
            if (!prev.ContainsKey(b)) return path;
            for (var c = b; ; c = prev[c])
            {
                path.Add(c);
                if (c == a) break;
            }
            path.Reverse();
            return path;
        }

        // ------------------------------------------------------------
        // 壁の編集（アイテム用）

        /// <summary>壁1枚ぶんの位置。horizontal=true なら hWall[x,z]、false なら vWall[x,z]</summary>
        public struct Edge
        {
            public bool horizontal;
            public int x, z;
        }

        /// <summary>セルcと、dir方向の隣のセルの間にある壁</summary>
        public Edge EdgeBetween(Vector2Int c, Vector2Int dir)
        {
            if (dir == Vector2Int.up) return new Edge { horizontal = true, x = c.x, z = c.y + 1 };
            if (dir == Vector2Int.down) return new Edge { horizontal = true, x = c.x, z = c.y };
            if (dir == Vector2Int.right) return new Edge { horizontal = false, x = c.x + 1, z = c.y };
            return new Edge { horizontal = false, x = c.x, z = c.y };
        }

        /// <summary>外周の壁（入口を含む）か。外周はアイテムで変えられない</summary>
        public bool IsBoundary(Edge e)
        {
            return e.horizontal ? (e.z <= 0 || e.z >= cells) : (e.x <= 0 || e.x >= cells);
        }

        public bool IsValid(Edge e)
        {
            return e.horizontal
                ? e.x >= 0 && e.x < cells && e.z >= 0 && e.z <= cells
                : e.x >= 0 && e.x <= cells && e.z >= 0 && e.z < cells;
        }

        public bool HasWall(Edge e) => e.horizontal ? hWall[e.x, e.z] : vWall[e.x, e.z];

        /// <summary>壁を置く/消す。変更後は RebuildBoxes() を呼ぶこと</summary>
        public void SetWall(Edge e, bool present)
        {
            if (!IsValid(e) || IsBoundary(e)) return;
            if (e.horizontal) hWall[e.x, e.z] = present; else vWall[e.x, e.z] = present;
        }

        /// <summary>全部のマスが行き来できる状態か（壁を置いて閉じ込めてしまわないかの確認用）</summary>
        public bool AllConnected()
        {
            int reached = 0;
            var seen = new bool[cells, cells];
            var queue = new Queue<Vector2Int>();
            queue.Enqueue(Vector2Int.zero);
            seen[0, 0] = true;
            while (queue.Count > 0)
            {
                var c = queue.Dequeue();
                reached++;
                foreach (var d in Dirs)
                {
                    var n = c + d;
                    if (CanMove(c, d) && !seen[n.x, n.y]) { seen[n.x, n.y] = true; queue.Enqueue(n); }
                }
            }
            return reached == cells * cells;
        }

        /// <summary>壁の中心位置（XZ）と、壁に沿った向き</summary>
        public Vector2 EdgeCenter(Edge e, out bool alongX)
        {
            alongX = e.horizontal;
            return e.horizontal
                ? origin + new Vector2((e.x + 0.5f) * cellSize, e.z * cellSize)
                : origin + new Vector2(e.x * cellSize, (e.z + 0.5f) * cellSize);
        }

        // ------------------------------------------------------------

        /// <summary>穴掘り法（深さ優先）で全セルがつながる迷路を作る</summary>
        void Carve(System.Random rng)
        {
            var visited = new bool[cells, cells];
            var stack = new Stack<Vector2Int>();
            visited[0, 0] = true;
            stack.Push(Vector2Int.zero);

            while (stack.Count > 0)
            {
                var cur = stack.Peek();
                var options = new List<Vector2Int>();
                foreach (var d in Dirs)
                {
                    var n = cur + d;
                    if (n.x >= 0 && n.y >= 0 && n.x < cells && n.y < cells && !visited[n.x, n.y])
                        options.Add(d);
                }
                if (options.Count == 0) { stack.Pop(); continue; }

                var dir = options[rng.Next(options.Count)];
                RemoveWall(cur, dir);
                var next = cur + dir;
                visited[next.x, next.y] = true;
                stack.Push(next);
            }
        }

        void RemoveWall(Vector2Int c, Vector2Int dir)
        {
            if (dir == Vector2Int.up) hWall[c.x, c.y + 1] = false;
            else if (dir == Vector2Int.down) hWall[c.x, c.y] = false;
            else if (dir == Vector2Int.right) vWall[c.x + 1, c.y] = false;
            else vWall[c.x, c.y] = false;
        }

        /// <summary>内側の壁をいくつか取り除いて、ぐるぐる回れる道を作る</summary>
        void OpenExtraWalls(System.Random rng, int count)
        {
            var candidates = new List<(Vector2Int, Vector2Int)>();
            for (int x = 0; x < cells; x++)
                for (int z = 0; z < cells; z++)
                {
                    var c = new Vector2Int(x, z);
                    if (z + 1 < cells && hWall[x, z + 1]) candidates.Add((c, Vector2Int.up));
                    if (x + 1 < cells && vWall[x + 1, z]) candidates.Add((c, Vector2Int.right));
                }
            for (int i = 0; i < count && candidates.Count > 0; i++)
            {
                int k = rng.Next(candidates.Count);
                RemoveWall(candidates[k].Item1, candidates[k].Item2);
                candidates.RemoveAt(k);
            }
        }

        /// <summary>壁の有無から、連続する壁を1本の箱にまとめる</summary>
        public void RebuildBoxes() => BuildBoxes();

        void BuildBoxes()
        {
            walls.Clear();
            float t = wallThickness;

            for (int z = 0; z <= cells; z++)
            {
                int x = 0;
                while (x < cells)
                {
                    if (!hWall[x, z]) { x++; continue; }
                    int start = x;
                    while (x < cells && hWall[x, z]) x++;
                    float x0 = origin.x + start * cellSize - t * 0.5f;
                    float x1 = origin.x + x * cellSize + t * 0.5f;
                    walls.Add(new WallBox { center = new Vector2((x0 + x1) * 0.5f, origin.y + z * cellSize), size = new Vector2(x1 - x0, t) });
                }
            }

            for (int x = 0; x <= cells; x++)
            {
                int z = 0;
                while (z < cells)
                {
                    if (!vWall[x, z]) { z++; continue; }
                    int start = z;
                    while (z < cells && vWall[x, z]) z++;
                    float z0 = origin.y + start * cellSize - t * 0.5f;
                    float z1 = origin.y + z * cellSize + t * 0.5f;
                    walls.Add(new WallBox { center = new Vector2(origin.x + x * cellSize, (z0 + z1) * 0.5f), size = new Vector2(t, z1 - z0) });
                }
            }
        }

        /// <summary>
        /// 3Dの視線（迷路ローカル座標）が最初に当たる壁を求め、その壁1枚ぶんの位置(Edge)を返す（ハンマーの照準用）。
        /// </summary>
        public bool RaycastWall(Vector3 o, Vector3 d, float height, float maxT, out float hitT, out Edge edge)
        {
            hitT = float.MaxValue;
            edge = default;
            WallBox best = default;
            Vector3 bestHit = default;
            foreach (var w in walls)
            {
                var min = new Vector3(w.center.x - w.size.x * 0.5f, 0f, w.center.y - w.size.y * 0.5f);
                var max = new Vector3(w.center.x + w.size.x * 0.5f, height, w.center.y + w.size.y * 0.5f);
                float t0 = 0f, t1 = maxT;
                if (!Slab(o.x, d.x, min.x, max.x, ref t0, ref t1)) continue;
                if (!Slab(o.y, d.y, min.y, max.y, ref t0, ref t1)) continue;
                if (!Slab(o.z, d.z, min.z, max.z, ref t0, ref t1)) continue;
                if (t0 <= 0f) continue; // 自分が壁の中にいるときは、その壁は狙わない
                if (t0 < hitT) { hitT = t0; best = w; bestHit = o + d * t0; }
            }
            if (hitT == float.MaxValue) return false;

            // 当たった点から、壁1枚ぶん（セルの1辺）の位置を求める
            if (best.size.x >= best.size.y)
            {
                int z = Mathf.RoundToInt((best.center.y - origin.y) / cellSize);
                int x = Mathf.Clamp(Mathf.FloorToInt((bestHit.x - origin.x) / cellSize), 0, cells - 1);
                edge = new Edge { horizontal = true, x = x, z = z };
            }
            else
            {
                int x = Mathf.RoundToInt((best.center.x - origin.x) / cellSize);
                int z = Mathf.Clamp(Mathf.FloorToInt((bestHit.z - origin.y) / cellSize), 0, cells - 1);
                edge = new Edge { horizontal = false, x = x, z = z };
            }
            return IsValid(edge);
        }

        /// <summary>床の上の点(XZ)に一番近い、マスの境目（壁を置ける位置）を返す（壁アイテムの照準用）。迷路の外なら false</summary>
        public bool NearestEdgeToPoint(Vector2 p, out Edge edge)
        {
            edge = default;
            float fx = (p.x - origin.x) / cellSize, fz = (p.y - origin.y) / cellSize;
            if (fx < 0f || fz < 0f || fx >= cells || fz >= cells) return false;
            int cx = Mathf.FloorToInt(fx), cz = Mathf.FloorToInt(fz);
            float lx = fx - cx, lz = fz - cz;
            float dLeft = lx, dRight = 1f - lx, dDown = lz, dUp = 1f - lz;
            float m = Mathf.Min(Mathf.Min(dLeft, dRight), Mathf.Min(dDown, dUp));
            var c = new Vector2Int(cx, cz);
            if (m == dLeft) edge = EdgeBetween(c, Vector2Int.left);
            else if (m == dRight) edge = EdgeBetween(c, Vector2Int.right);
            else if (m == dDown) edge = EdgeBetween(c, Vector2Int.down);
            else edge = EdgeBetween(c, Vector2Int.up);
            return IsValid(edge);
        }

        /// <summary>
        /// 点aから点bへの線分(XZ)が、どれかの壁を横切るか（見通しの判定用）。
        /// スラブ法で、線分と各壁の長方形が交わるかを調べる。
        /// </summary>
        public bool SegmentHitsWall(Vector2 a, Vector2 b)
        {
            var d = b - a;
            foreach (var w in walls)
            {
                Vector2 min = w.center - w.size * 0.5f;
                Vector2 max = w.center + w.size * 0.5f;
                float tMin = 0f, tMax = 1f;
                if (!Slab(a.x, d.x, min.x, max.x, ref tMin, ref tMax)) continue;
                if (!Slab(a.y, d.y, min.y, max.y, ref tMin, ref tMax)) continue;
                return true;
            }
            return false;
        }

        static bool Slab(float p, float d, float min, float max, ref float tMin, ref float tMax)
        {
            if (Mathf.Abs(d) < 1e-6f) return p >= min && p <= max;
            float t1 = (min - p) / d, t2 = (max - p) / d;
            if (t1 > t2) { var tmp = t1; t1 = t2; t2 = tmp; }
            tMin = Mathf.Max(tMin, t1);
            tMax = Mathf.Min(tMax, t2);
            return tMin <= tMax;
        }

        /// <summary>点(XZ)が、半径radiusぶん膨らませた壁のどれかに入っているか</summary>
        public bool IsInsideWall(Vector2 p, float radius)
        {
            foreach (var w in walls)
            {
                if (Mathf.Abs(p.x - w.center.x) <= w.size.x * 0.5f + radius &&
                    Mathf.Abs(p.y - w.center.y) <= w.size.y * 0.5f + radius)
                    return true;
            }
            return false;
        }
    }
}
