using UnityEditor;
using UnityEngine;

namespace PROCEDURAL_GAME.EditorTools
{
    /// <summary>
    /// Importa as texturas de personagens (Assets/Project/Characters/**) com as opções certas para o celular: cor em sRGB e mapas
    /// de normal (nome terminado em "_Normal") como Normal Map; mipmaps e filtro trilinear; no Android e no iOS reduz para
    /// 1024 px e comprime em ASTC 6x6 (as originais do Fuse têm 2048 px). O arquivo original não é alterado.
    /// Só vale para texturas novas ou reimportadas (clique direito na pasta > Reimport).
    /// </summary>
    // Inimigos (Characters/Enemies): os atlas foram RECORTADOS para a parte usada pelas malhas (2048 x 1024; o material compensa com
    // tiling/offset), então no celular ficam em 2048 de largura: o dobro de detalhe do corpo pelo mesmo custo por texel usado.
    // Alfa: guardado quando a imagem tem (cílios com recorte); antes era sempre descartado.
    public class CharacterTexturePostprocessor : AssetPostprocessor
    {
        private const string Folder = "Assets/Project/Characters/";
        private const string FullWidthFolder = "Assets/Project/Characters/Enemies/";
        private const string NormalSuffix = "_Normal";
        private const int MobileMaxSize = 1024;
        private const int MobileMaxSizeCropped = 2048;
        private static readonly string[] MobilePlatforms = { "Android", "iOS" };

        private void OnPreprocessTexture()
        {
            if (!assetPath.StartsWith(Folder, System.StringComparison.Ordinal)) return;

            TextureImporter importer = (TextureImporter)assetImporter;

            string fileName = System.IO.Path.GetFileNameWithoutExtension(assetPath);
            bool isNormalMap = fileName.EndsWith(NormalSuffix, System.StringComparison.OrdinalIgnoreCase);

            importer.textureType = isNormalMap ? TextureImporterType.NormalMap : TextureImporterType.Default;
            importer.textureShape = TextureImporterShape.Texture2D;
            importer.sRGBTexture = !isNormalMap;
            importer.alphaSource = !isNormalMap && importer.DoesSourceTextureHaveAlpha()
                ? TextureImporterAlphaSource.FromInput
                : TextureImporterAlphaSource.None;
            importer.wrapMode = TextureWrapMode.Repeat;
            importer.filterMode = FilterMode.Trilinear;
            importer.anisoLevel = 2;
            importer.mipmapEnabled = true;
            importer.isReadable = false;

            foreach (string platform in MobilePlatforms)
            {
                TextureImporterPlatformSettings settings = importer.GetPlatformTextureSettings(platform);
                settings.overridden = true;
                settings.maxTextureSize = assetPath.StartsWith(FullWidthFolder, System.StringComparison.Ordinal) ? MobileMaxSizeCropped : MobileMaxSize;
                settings.format = TextureImporterFormat.ASTC_6x6;
                settings.compressionQuality = 50;
                importer.SetPlatformTextureSettings(settings);
            }
        }
    }
}
