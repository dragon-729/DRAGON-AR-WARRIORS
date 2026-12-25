using System.Linq;
using UnityEditor;
using UnityEngine;

namespace DAW.EditorTools
{
    /// <summary>Applies the import settings automatically, so no manual Inspector steps are needed.</summary>
    public class ModelImport : AssetPostprocessor
    {
        static readonly string[] Loops = { "idle", "walk", "run", "hover", "flyF", "flyB", "flyL", "flyR", "flyUp", "flyDown", "charge", "block", "boost", "clash" };

        bool IsFighter => assetPath.StartsWith("Assets/Resources/Fighters/");
        bool IsAnimation => assetPath.StartsWith("Assets/Resources/Animations/");

        public override uint GetVersion() => 4;

        void OnPreprocessModel()
        {
            if (!IsFighter && !IsAnimation) return;
            var importer = (ModelImporter)assetImporter;
            importer.animationType = ModelImporterAnimationType.Human;
            importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
            importer.importAnimation = IsAnimation;
            importer.importBlendShapes = IsFighter;
            importer.importCameras = false;
            importer.importLights = false;
            importer.optimizeGameObjects = false;
        }

        void OnPreprocessAnimation()
        {
            if (!IsAnimation) return;
            var importer = (ModelImporter)assetImporter;
            var clips = importer.defaultClipAnimations;
            foreach (var clip in clips)
            {
                clip.name = clip.takeName.Split('|').Last();
                bool loop = Loops.Contains(clip.name);
                clip.loopTime = loop;
                clip.loopPose = loop;
                // The game moves the fighter; clips stay in place and keep their authored height.
                clip.lockRootRotation = true;
                clip.lockRootHeightY = true;
                clip.lockRootPositionXZ = true;
                clip.keepOriginalOrientation = true;
                clip.keepOriginalPositionY = true;
                clip.keepOriginalPositionXZ = true;
            }
            importer.clipAnimations = clips;
        }

        void OnPreprocessAudio()
        {
            if (!assetPath.StartsWith("Assets/Resources/Audio/")) return;
            var importer = (AudioImporter)assetImporter;
            var settings = importer.defaultSampleSettings;
            bool music = assetPath.Contains("music_");
            settings.loadType = music ? AudioClipLoadType.CompressedInMemory : AudioClipLoadType.DecompressOnLoad;
            settings.compressionFormat = music ? AudioCompressionFormat.Vorbis : AudioCompressionFormat.ADPCM;
            settings.quality = 0.6f;
            importer.defaultSampleSettings = settings;
            importer.forceToMono = true;
        }

        void OnPreprocessTexture()
        {
            var importer = (TextureImporter)assetImporter;
            if (assetPath.StartsWith("Assets/Resources/Icons/") || assetPath.StartsWith("Assets/Resources/Loc/"))
            {
                importer.npotScale = TextureImporterNPOTScale.None;   // keep the exact shape of the drawn words
                importer.mipmapEnabled = false;
                importer.alphaIsTransparency = true;
                importer.wrapMode = TextureWrapMode.Clamp;
                importer.textureCompression = TextureImporterCompression.Uncompressed;
                importer.maxTextureSize = 2048;
                return;
            }
            if (assetPath.StartsWith("Assets/Resources/Marker/"))
            {
                importer.isReadable = true;                           // ARCore reads the pixels at run time
                importer.npotScale = TextureImporterNPOTScale.None;
                importer.textureCompression = TextureImporterCompression.Uncompressed;
                return;
            }
            if (!IsFighter) return;
            bool normal = assetPath.Contains("_normal");
            if (normal) importer.textureType = TextureImporterType.NormalMap;
            importer.maxTextureSize = assetPath.Contains("portrait") ? 256 : 2048;
            importer.mipmapEnabled = !assetPath.Contains("portrait");
            importer.alphaIsTransparency = assetPath.Contains("opacity");
            var android = importer.GetPlatformTextureSettings("Android");
            android.overridden = true;
            android.maxTextureSize = importer.maxTextureSize;
            android.format = TextureImporterFormat.ASTC_6x6;
            importer.SetPlatformTextureSettings(android);
        }
    }
}
