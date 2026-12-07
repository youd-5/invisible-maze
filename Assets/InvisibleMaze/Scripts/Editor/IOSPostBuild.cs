#if UNITY_IOS
using System.IO;
using UnityEditor;
using UnityEditor.Callbacks;
using UnityEditor.iOS.Xcode;

namespace InvisibleMaze.EditorTools
{
    /// <summary>
    /// iPhone用：2台で通信するときに出る「ローカルネットワーク」許可ダイアログの説明文を Info.plist に追加する。
    /// </summary>
    public static class IOSPostBuild
    {
        [PostProcessBuild]
        public static void OnPostProcessBuild(BuildTarget target, string path)
        {
            if (target != BuildTarget.iOS) return;
            var plistPath = Path.Combine(path, "Info.plist");
            var plist = new PlistDocument();
            plist.ReadFromFile(plistPath);
            plist.root.SetString("NSLocalNetworkUsageDescription", "同じWi-Fiにいる相手のスマホと位置をやり取りするために使います");
            plist.WriteToFile(plistPath);
        }
    }
}
#endif
