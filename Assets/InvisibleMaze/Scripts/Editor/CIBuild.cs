using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace InvisibleMaze.EditorTools
{
    /// <summary>
    /// GitHub Actions（GameCI unity-builder）から呼ばれるビルド処理。
    /// シーンが無ければ作ってから、iOS用の Xcode プロジェクトを書き出す。
    /// </summary>
    public static class CIBuild
    {
        const string ScenePath = "Assets/InvisibleMaze/InvisibleMaze.unity";

        public static void BuildIOS()
        {
            if (!File.Exists(ScenePath)) InvisibleMazeSceneBuilder.Build();
            AppIconSetup.Apply();

            PlayerSettings.productName = "Invisible Maze";
            PlayerSettings.companyName = "IPExperiment";
            // Sideloadly で無料Apple ID署名するときにも上書きできるので仮のIDでよい
            PlayerSettings.SetApplicationIdentifier(UnityEditor.Build.NamedBuildTarget.iOS, "com.ipexperiment.invisiblemaze");
            PlayerSettings.iOS.targetOSVersionString = "15.0";
            PlayerSettings.iOS.cameraUsageDescription = "マーカーを読み取るためにカメラを使います";
            PlayerSettings.iOS.appleEnableAutomaticSigning = false;
            PlayerSettings.defaultInterfaceOrientation = UIOrientation.Portrait;
            // Vuforia は iOS で「Render Over Native UI」が必須（カメラ映像の上にUnityの描画を重ねるため）
            PlayerSettings.preserveFramebufferAlpha = true;
            // ビルド時間を短くする：IL2CPP の C++ を「ビルドの速さ優先」で書き出す（実行速度はほぼ変わらない）
            PlayerSettings.SetIl2CppCodeGeneration(UnityEditor.Build.NamedBuildTarget.iOS, UnityEditor.Build.Il2CppCodeGeneration.OptimizeSize);

            string outPath = GetArg("-customBuildPath") ?? "build/iOS";
            Directory.CreateDirectory(outPath);

            var options = new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = outPath,
                target = BuildTarget.iOS,
                options = BuildOptions.None,
            };
            var report = BuildPipeline.BuildPlayer(options);
            Debug.Log($"[CIBuild] result={report.summary.result} errors={report.summary.totalErrors} path={outPath}");
            if (Application.isBatchMode)
                EditorApplication.Exit(report.summary.result == BuildResult.Succeeded ? 0 : 1);
        }

        static string GetArg(string name)
        {
            var args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
                if (args[i] == name) return args[i + 1];
            return null;
        }
    }
}
