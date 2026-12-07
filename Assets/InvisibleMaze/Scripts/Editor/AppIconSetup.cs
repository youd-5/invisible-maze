using UnityEditor;
using UnityEditor.Build;
using UnityEngine;

namespace InvisibleMaze.EditorTools
{
    /// <summary>
    /// アプリのアイコン（Assets/InvisibleMaze/Icon/AppIcon.png）を、
    /// 既定のアイコンと iOS / Android の全サイズ・全種類に設定する。
    /// （元のプロジェクトに入っていた Vuforia サンプルのアイコンを置き換える）
    /// </summary>
    public static class AppIconSetup
    {
        const string IconPath = "Assets/InvisibleMaze/Icon/AppIcon.png";

        [MenuItem("Invisible Maze/アプリのアイコンを設定")]
        public static void Apply()
        {
            AssetDatabase.ImportAsset(IconPath, ImportAssetOptions.ForceUpdate);
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(IconPath);
            if (tex == null)
            {
                Debug.LogWarning("[InvisibleMaze] アイコン画像が見つかりません: " + IconPath);
                return;
            }

            PlayerSettings.SetIcons(NamedBuildTarget.Unknown, new[] { tex }, IconKind.Any);

            foreach (var target in new[] { NamedBuildTarget.iOS, NamedBuildTarget.Android })
            {
                foreach (var kind in PlayerSettings.GetSupportedIconKinds(target))
                {
                    var icons = PlayerSettings.GetPlatformIcons(target, kind);
                    foreach (var icon in icons)
                        for (int layer = 0; layer < icon.maxLayerCount; layer++)
                            icon.SetTexture(tex, layer);
                    PlayerSettings.SetPlatformIcons(target, kind, icons);
                }
            }
            Debug.Log("[InvisibleMaze] アプリのアイコンを設定しました");
        }
    }
}
