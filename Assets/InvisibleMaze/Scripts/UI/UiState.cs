using System.Collections.Generic;

namespace InvisibleMaze
{
    /// <summary>どの画面を出すか</summary>
    public enum UiScreen { Title, Settings, MarkerCheck, Placer, Lobby, Positioning, Countdown, Playing, Result }

    /// <summary>画面に出す役（色と名前を決める）</summary>
    public enum UiRole { None, Oni, Runner, Demo, Placer, Guest }

    /// <summary>画面の操作。ゲーム本体（InvisibleMazeGame.UI.cs）が受け取って処理する</summary>
    public enum UiAct
    {
        RoleOni, RoleRunner, RoleDemo, RolePlacer,
        OpenSettings, OpenMarkerCheck, CloseSub,
        SizeMinus, SizePlus, CellsMinus, CellsPlus, TimeMinus, TimePlus, PlayersMinus, PlayersPlus,
        MarkerMinus, MarkerPlus,
        Connect, ReenterIp, ToggleDiagnostics,
        Next, StartGame, PositioningBack,
        ToTitle, Abort, Item, CancelAim, ConfirmAim, Again,
    }

    /// <summary>状態の一覧の1行。OK＝白いチェック、待ち＝灰色の輪、エラー＝赤、Plain＝記号なし</summary>
    public enum RowKind { Ok, Wait, Error, Plain }

    public struct UiRow
    {
        public string label, value;
        public RowKind kind;
        public UiRow(string label, string value, RowKind kind) { this.label = label; this.value = value; this.kind = kind; }
    }

    /// <summary>
    /// 画面に出す内容をまとめたもの。ゲーム本体が毎フレーム埋めて、MazeUI が表示する。
    /// 画面（MazeUI）はゲームの中身を知らず、ここに書かれたものだけを出す。
    /// </summary>
    public class UiState
    {
        public UiScreen screen;
        public UiRole role;
        public string toast;
        public float toastAlpha;

        // タイトル
        public string settingsSummary;

        // 迷路の設定
        public string sizeValue, sizeSub, cellsValue, cellsSub, timeValue, hint, playersValue, playersSub;
        public bool hintWarn;

        // マーカー確認
        public string vuforiaLine, markerSize, markerError;
        public readonly List<UiRow> markerRows = new List<UiRow>();

        // 配置係
        public string placerInfo;            // 迷路が出ていないときの案内
        public string placerArea, placerCells; // 迷路の範囲（出ていなければ null）
        public readonly List<UiRow> placerMarkers = new List<UiRow>(); // label＝マーカー名、value＝どこにあるか

        // 画面1：迷路の確認と接続 / 画面2：スタート地点へ移動
        public bool isHost;
        public string localIp, otherIps, peer;
        public bool needIp;
        public readonly List<UiRow> rows = new List<UiRow>();
        public bool showObstacleNote, canProceed;
        public string waiting, diagnostics, moveInstruction;
        public bool showGuide;
        public float guideAngle, guideDist;

        // カウントダウン
        public int countdown;

        // プレイ中
        public bool demo, demoNeedsMarker, timeLow, lostConnection, itemsUsable, aimValid, abortConfirm;
        public string time, overviewActive, aimGuide, overviewStatus, counters;
        public string centerNote; // 画面の真ん中の案内（捕まって観戦中など）
        public readonly int[] itemCounts = new int[4]; // ハンマー・壁・煙幕・トラップ
        public int aiming; // 0＝なし、1＝ハンマー、2＝壁、3＝煙幕、4＝トラップ

        // 画面全体にかかる効果
        public bool insideWall, passThrough;
        public string passMessage;
        public float passAngle, passDist, trappedSeconds, smokeAlpha;

        // 結果
        public bool oniWon, iWon;
        public readonly List<UiRow> resultRows = new List<UiRow>();
    }
}
