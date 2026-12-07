using UnityEditor;

namespace InvisibleMaze.EditorTools
{
    /// <summary>
    /// Markers フォルダの画像を、実行時に Vuforia のイメージターゲットへ変換できる設定
    /// （読み取り可能・非圧縮・ミップマップ無し・リサイズ無し）で取り込む。
    /// </summary>
    public class MarkerTextureImporter : AssetPostprocessor
    {
        void OnPreprocessTexture()
        {
            if (!assetPath.StartsWith("Assets/InvisibleMaze/Markers/")) return;
            var importer = (TextureImporter)assetImporter;
            importer.textureType = TextureImporterType.Default;
            importer.isReadable = true;
            importer.mipmapEnabled = false;
            importer.npotScale = TextureImporterNPOTScale.None;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.maxTextureSize = 2048;
            importer.sRGBTexture = true;
        }
    }
}
