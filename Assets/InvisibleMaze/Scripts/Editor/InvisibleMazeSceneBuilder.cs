using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Vuforia;

namespace InvisibleMaze.EditorTools
{
    /// <summary>
    /// メニュー「Invisible Maze > シーンを作成」で、遊べる状態のシーンを自動で組み立てる。
    /// </summary>
    public static class InvisibleMazeSceneBuilder
    {
        const string Root = "Assets/InvisibleMaze";
        const string ScenePath = Root + "/InvisibleMaze.unity";
        const string MaterialPath = Root + "/Materials/MazeWall.mat";

        [MenuItem("Invisible Maze/シーンを作成")]
        public static void Build()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

            AssetDatabase.ImportAsset(Root + "/Markers", ImportAssetOptions.ImportRecursive | ImportAssetOptions.ForceUpdate);

            var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);

            // 既定の Main Camera を消して Vuforia の AR Camera を置く
            var defaultCam = GameObject.Find("Main Camera");
            if (defaultCam != null) Object.DestroyImmediate(defaultCam);

            var vb = CreateARCamera();
            vb.gameObject.tag = "MainCamera";
            var cam = vb.GetComponent<Camera>();
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 50f;

            // 歩き回るためのデバイストラッキング
            var dpb = vb.GetComponent<DevicePoseBehaviour>();
            if (dpb == null) dpb = vb.gameObject.AddComponent<DevicePoseBehaviour>();
            dpb.enabled = true;

            // ワールドの基準を「デバイス」にする（マーカーが見えなくなっても迷路が床に留まる）
            var so = new SerializedObject(vb);
            var wc = so.FindProperty("mWorldCenterMode");
            if (wc != null && wc.propertyType == SerializedPropertyType.Enum)
            {
                int idx = System.Array.IndexOf(wc.enumNames, "DEVICE");
                if (idx >= 0) { wc.enumValueIndex = idx; so.ApplyModifiedPropertiesWithoutUndo(); }
            }

            // ゲーム本体
            var game = new GameObject("InvisibleMazeGame").AddComponent<InvisibleMazeGame>();
            game.startMarker = LoadTex("StartMarker");
            game.runnerMarker = LoadTex("RunnerMarker");
            game.hammerMarker = LoadTex("ItemMarker_Hammer");
            game.wallItemMarker = LoadTex("ItemMarker_Wall");
            game.smokeItemMarker = LoadTex("ItemMarker_Smoke");
            game.trapItemMarker = LoadTex("ItemMarker_Trap");
            game.overviewMarkers = new[] { LoadTex("OverviewMarker_A"), LoadTex("OverviewMarker_B"), LoadTex("OverviewMarker_C") }
                .Where(t => t != null).ToArray();
            game.wallMaterial = GetOrCreateWallMaterial();
            AppIconSetup.Apply();

            // 2台の通信に必要な設定（Android: インターネット権限）
            PlayerSettings.Android.forceInternetPermission = true;
            // Vuforia を iOS でビルドするのに必要（Render Over Native UI）
            PlayerSettings.preserveFramebufferAlpha = true;

            EditorSceneManager.SaveScene(scene, ScenePath);

            // ビルド対象シーンの先頭に登録
            var list = EditorBuildSettings.scenes.Where(s => s.path != ScenePath).ToList();
            list.Insert(0, new EditorBuildSettingsScene(ScenePath, true));
            EditorBuildSettings.scenes = list.ToArray();

            Selection.activeGameObject = game.gameObject;
            Debug.Log("[InvisibleMaze] シーンを作成しました: " + ScenePath);
        }

        static VuforiaBehaviour CreateARCamera()
        {
            // Vuforia のメニューから AR Camera を作る（失敗したら手動で組み立てる）
            bool menuOk = EditorApplication.ExecuteMenuItem("GameObject/Vuforia Engine/AR Camera");
            var vb = Object.FindFirstObjectByType<VuforiaBehaviour>();
            Debug.Log($"[InvisibleMaze] AR Camera menu={menuOk} found={(vb != null)}");
            if (vb != null) return vb;
            Debug.LogWarning("[InvisibleMaze] AR Camera をメニューから作れなかったので、手動で組み立てます");

            var go = new GameObject("ARCamera");
            var cam = go.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Color.black;
            go.AddComponent<AudioListener>();
            vb = go.AddComponent<VuforiaBehaviour>();
            go.AddComponent<DefaultInitializationErrorHandler>();
            return vb;
        }

        static Texture2D LoadTex(string name)
        {
            var t = AssetDatabase.LoadAssetAtPath<Texture2D>($"{Root}/Markers/{name}.png");
            if (t == null) Debug.LogWarning("[InvisibleMaze] マーカー画像が見つかりません: " + name);
            return t;
        }

        static Material GetOrCreateWallMaterial()
        {
            var mat = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            if (mat != null) return mat;
            if (!AssetDatabase.IsValidFolder(Root + "/Materials")) AssetDatabase.CreateFolder(Root, "Materials");
            // 不透明な壁（3mの壁の向こうは見えない）
            mat = new Material(Shader.Find("Standard")) { color = new Color(0.55f, 0.75f, 0.95f, 1f) };
            AssetDatabase.CreateAsset(mat, MaterialPath);
            AssetDatabase.SaveAssets();
            return mat;
        }
    }
}
