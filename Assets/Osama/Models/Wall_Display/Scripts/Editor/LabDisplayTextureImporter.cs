using UnityEditor;

namespace AutoLab.EditorTools
{
    /// <summary>Import settings for the LabDisplay textures (sharp at VR viewing distance, no wrap seams).</summary>
    public class LabDisplayTextureImporter : AssetPostprocessor
    {
        void OnPreprocessTexture()
        {
            string p = assetPath.Replace('\\', '/');
            if (!p.Contains("/Resources/LabDisplay/")) return;
            var ti = (TextureImporter)assetImporter;
            ti.textureType = TextureImporterType.Default;
            ti.alphaIsTransparency = true;
            ti.mipmapEnabled = true;
            ti.wrapMode = UnityEngine.TextureWrapMode.Clamp;
            ti.filterMode = UnityEngine.FilterMode.Trilinear;
            ti.anisoLevel = 8;
            ti.npotScale = TextureImporterNPOTScale.None;      // no resampling blur on the 1774x887 background
            ti.maxTextureSize = 2048;
            ti.textureCompression = TextureImporterCompression.Uncompressed; // compression smears small text
        }
    }
}
