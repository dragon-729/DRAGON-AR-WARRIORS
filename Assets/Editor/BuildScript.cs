using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEditor.XR.ARCore;
using UnityEditor.XR.Management;
using UnityEditor.XR.Management.Metadata;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.Management;

namespace DAW.EditorTools
{
    /// <summary>
    /// Creates every project setting and generated asset from code, then builds the APK.
    /// Menu: Dragon AR > Set Up Project / Build APK.   CI: -executeMethod DAW.EditorTools.BuildScript.BuildAndroid
    /// </summary>
    public static class BuildScript
    {
        const string Settings = "Assets/Settings";
        const string Generated = "Assets/Resources/Generated";
        const string Scene = "Assets/Scenes/Main.unity";

        [MenuItem("Dragon AR/Set Up Project")]
        public static void Setup()
        {
            Folder("Assets/Settings");
            Folder("Assets/Resources/Generated");
            Folder("Assets/Scenes");
            Folder("Assets/XR");
            AssetDatabase.Refresh();

            PlayerSetup();
            Reimport();
            RenderPipeline();
            ARCore();
            Materials();
            Animator_();
            SceneSetup();
            AssetDatabase.SaveAssets();
            Debug.Log("Dragon AR Warriors: project set up.");
        }

        [MenuItem("Dragon AR/Build APK")]
        public static void BuildAndroid()
        {
            Setup();
            var args = Environment.GetCommandLineArgs();
            string path = Value(args, "-customBuildPath") ?? "Builds/DragonARWarriors.apk";
            bool bundle = path.EndsWith(".aab");
            EditorUserBuildSettings.buildAppBundle = bundle;
            Signing(args);
            Directory.CreateDirectory(Path.GetDirectoryName(path));

            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { Scene },
                locationPathName = path,
                target = BuildTarget.Android,
                targetGroup = BuildTargetGroup.Android,
                options = BuildOptions.None
            });
            var summary = report.summary;
            Debug.Log($"Build {summary.result}: {summary.totalErrors} errors, {summary.totalSize / 1048576} MB -> {path}");
            if (Application.isBatchMode) EditorApplication.Exit(summary.result == BuildResult.Succeeded ? 0 : 1);
        }

        /// <summary>
        /// Uses your own signing key when the CI passes one. Without it Unity signs with a temporary debug key,
        /// which installs on a phone but is not accepted by the Play Store.
        /// </summary>
        static void Signing(string[] args)
        {
            if (int.TryParse(Environment.GetEnvironmentVariable("GITHUB_RUN_NUMBER"), out int run))
                PlayerSettings.Android.bundleVersionCode = run;

            string keystore = Value(args, "-androidKeystoreName");
            string storePassword = Value(args, "-androidKeystorePass");
            string alias = Value(args, "-androidKeyaliasName");
            string aliasPassword = Value(args, "-androidKeyaliasPass");
            bool own = !string.IsNullOrEmpty(keystore) && File.Exists(keystore)
                       && !string.IsNullOrEmpty(storePassword) && !string.IsNullOrEmpty(alias);
            PlayerSettings.Android.useCustomKeystore = own;
            if (!own) return;
            PlayerSettings.Android.keystoreName = Path.GetFullPath(keystore);
            PlayerSettings.Android.keystorePass = storePassword;
            PlayerSettings.Android.keyaliasName = alias;
            PlayerSettings.Android.keyaliasPass = string.IsNullOrEmpty(aliasPassword) ? storePassword : aliasPassword;
        }

        static string Value(string[] args, string name)
        {
            int i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        }

        static void Folder(string path)
        {
            if (!Directory.Exists(path)) Directory.CreateDirectory(path);
        }

        static void PlayerSetup()
        {
            PlayerSettings.companyName = "DragonARWarriors";
            PlayerSettings.productName = "Dragon AR Warriors";
            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, "com.dragonar.warriors");
            PlayerSettings.bundleVersion = "0.1.0";
            PlayerSettings.Android.bundleVersionCode = 1;
            PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel26;
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, false);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, new[] { GraphicsDeviceType.OpenGLES3 });
            PlayerSettings.colorSpace = ColorSpace.Linear;
            PlayerSettings.defaultInterfaceOrientation = UIOrientation.LandscapeLeft;
            PlayerSettings.Android.forceInternetPermission = true;   // friend mode uses local UDP sockets
        }

        /// <summary>
        /// On a fresh clone the models can be imported before ModelImport is compiled, so import them again,
        /// then stop the build if a model did not become Humanoid (it would stand in a T-pose on the phone).
        /// </summary>
        static void Reimport()
        {
            foreach (var root in new[] { "Assets/Resources/Fighters", "Assets/Resources/Animations", "Assets/Resources/Icons",
                                         "Assets/Resources/Loc", "Assets/Resources/Marker", "Assets/Resources/Audio" })
                foreach (var file in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
                    if (file.EndsWith(".fbx") || file.EndsWith(".png") || file.EndsWith(".wav"))
                        AssetDatabase.ImportAsset(file.Replace('\\', '/'), ImportAssetOptions.ForceUpdate);

            foreach (var file in Directory.GetFiles("Assets/Resources", "*.fbx", SearchOption.AllDirectories))
            {
                var avatar = AssetDatabase.LoadAllAssetsAtPath(file.Replace('\\', '/')).OfType<Avatar>().FirstOrDefault();
                if (avatar == null || !avatar.isValid || !avatar.isHuman)
                    throw new BuildFailedException($"{file} did not import as a Humanoid model.");
            }
        }

        static void RenderPipeline()
        {
            string assetPath = Settings + "/DAW_URP.asset";
            var pipeline = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(assetPath);
            if (pipeline == null)
            {
                var data = ScriptableObject.CreateInstance<UniversalRendererData>();
                AssetDatabase.CreateAsset(data, Settings + "/DAW_Renderer.asset");

                // Without this feature URP draws a black screen instead of the camera image.
                var feature = ScriptableObject.CreateInstance<ARBackgroundRendererFeature>();
                feature.name = "AR Background";
                AssetDatabase.AddObjectToAsset(feature, data);
                AssetDatabase.TryGetGUIDAndLocalFileIdentifier(feature, out _, out long id);
                var serialized = new SerializedObject(data);
                var features = serialized.FindProperty("m_RendererFeatures");
                var map = serialized.FindProperty("m_RendererFeatureMap");
                features.arraySize++;
                features.GetArrayElementAtIndex(features.arraySize - 1).objectReferenceValue = feature;
                map.arraySize++;
                map.GetArrayElementAtIndex(map.arraySize - 1).longValue = id;
                serialized.ApplyModifiedPropertiesWithoutUndo();

                pipeline = UniversalRenderPipelineAsset.Create(data);
                pipeline.supportsHDR = false;
                pipeline.supportsCameraDepthTexture = false;
                pipeline.shadowDistance = 0;
                AssetDatabase.CreateAsset(pipeline, assetPath);
            }
            GraphicsSettings.defaultRenderPipeline = pipeline;
            QualitySettings.renderPipeline = pipeline;
        }

        static void ARCore()
        {
            EditorBuildSettings.TryGetConfigObject(XRGeneralSettings.k_SettingsKey, out XRGeneralSettingsPerBuildTarget perTarget);
            if (perTarget == null)
            {
                perTarget = ScriptableObject.CreateInstance<XRGeneralSettingsPerBuildTarget>();
                AssetDatabase.CreateAsset(perTarget, "Assets/XR/XRGeneralSettings.asset");
                EditorBuildSettings.AddConfigObject(XRGeneralSettings.k_SettingsKey, perTarget, true);
            }
            if (!perTarget.HasSettingsForBuildTarget(BuildTargetGroup.Android))
                perTarget.CreateDefaultSettingsForBuildTarget(BuildTargetGroup.Android);
            if (!perTarget.HasManagerSettingsForBuildTarget(BuildTargetGroup.Android))
                perTarget.CreateDefaultManagerSettingsForBuildTarget(BuildTargetGroup.Android);
            var manager = perTarget.ManagerSettingsForBuildTarget(BuildTargetGroup.Android);
            if (!XRPackageMetadataStore.AssignLoader(manager, "UnityEngine.XR.ARCore.ARCoreLoader", BuildTargetGroup.Android))
                throw new BuildFailedException("Could not enable the ARCore loader.");

            var arcore = AssetDatabase.LoadAssetAtPath<ARCoreSettings>("Assets/XR/ARCoreSettings.asset");
            if (arcore == null)
            {
                arcore = ScriptableObject.CreateInstance<ARCoreSettings>();
                AssetDatabase.CreateAsset(arcore, "Assets/XR/ARCoreSettings.asset");
            }
            // Optional: the app installs on any phone and explains itself if ARCore is missing.
            arcore.requirement = ARCoreSettings.Requirement.Optional;
            arcore.depth = ARCoreSettings.Requirement.Optional;
            ARCoreSettings.currentSettings = arcore;
            EditorUtility.SetDirty(arcore);
            EditorUtility.SetDirty(perTarget);
        }

        static void Materials()
        {
            var lit = Shader.Find("Universal Render Pipeline/Lit");
            foreach (var folder in Directory.GetDirectories("Assets/Resources/Fighters"))
            {
                string id = Path.GetFileName(folder);
                foreach (var part in new[] { "body", "head", "opacity" })
                {
                    var color = AssetDatabase.LoadAssetAtPath<Texture2D>($"Assets/Resources/Fighters/{id}/{part}_color.png");
                    if (color == null) continue;
                    var material = Material($"{Generated}/{id}_{part}.mat", lit);
                    material.SetTexture("_BaseMap", color);
                    material.SetFloat("_Smoothness", part == "head" ? 0.32f : 0.18f);
                    material.SetFloat("_Metallic", 0f);
                    var normal = AssetDatabase.LoadAssetAtPath<Texture2D>($"Assets/Resources/Fighters/{id}/{part}_normal.png");
                    if (normal != null)
                    {
                        material.SetTexture("_BumpMap", normal);
                        material.EnableKeyword("_NORMALMAP");
                    }
                    material.EnableKeyword("_EMISSION");   // used for the hit flash and aura tint
                    material.SetColor("_EmissionColor", Color.black);
                    material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
                    if (part == "opacity")   // hair and lashes
                    {
                        material.SetFloat("_AlphaClip", 1);
                        material.SetFloat("_Cutoff", 0.4f);
                        material.SetFloat("_Cull", 0);
                        material.EnableKeyword("_ALPHATEST_ON");
                        material.renderQueue = (int)RenderQueue.AlphaTest;
                    }
                }
            }

            var particles = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            var dot = Texture("dot", (x, y) =>
            {
                float d = Mathf.Sqrt(x * x + y * y);
                return Mathf.Clamp01(1 - d) * Mathf.Clamp01(1 - d * 0.4f);
            });
            var stripe = Texture("stripe", (x, y) => Mathf.Clamp01((1 - Mathf.Abs(y)) * 1.5f));
            var blob = Texture("blob", (x, y) => Mathf.Clamp01(1 - Mathf.Sqrt(x * x + y * y)) * 0.75f);

            Transparent(Material(Generated + "/fx_add.mat", particles), dot, Color.white, true);
            Transparent(Material(Generated + "/fx_line.mat", particles), stripe, Color.white, true);
            Transparent(Material(Generated + "/fx_alpha.mat", particles), blob, Color.black, false);
        }

        static Material Material(string path, Shader shader)
        {
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                material = new Material(shader);
                AssetDatabase.CreateAsset(material, path);
            }
            EditorUtility.SetDirty(material);
            return material;
        }

        static void Transparent(Material material, Texture2D texture, Color color, bool additive)
        {
            material.SetTexture("_BaseMap", texture);
            material.SetColor("_BaseColor", color);
            material.SetFloat("_Surface", 1);
            material.SetFloat("_Blend", additive ? 2 : 0);
            material.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            material.SetFloat("_DstBlend", (float)(additive ? BlendMode.One : BlendMode.OneMinusSrcAlpha));
            material.SetFloat("_ZWrite", 0);
            material.SetFloat("_Cull", 0);
            material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            material.renderQueue = (int)RenderQueue.Transparent;
        }

        static Texture2D Texture(string name, Func<float, float, float> alpha)
        {
            string path = $"{Generated}/{name}.png";
            const int size = 64;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                    texture.SetPixel(x, y, new Color(1, 1, 1, alpha((x - 31.5f) / 31.5f, (y - 31.5f) / 31.5f)));
            File.WriteAllBytes(path, texture.EncodeToPNG());
            AssetDatabase.ImportAsset(path);
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            importer.alphaIsTransparency = true;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        static void Animator_()
        {
            var clips = AssetDatabase.LoadAllAssetsAtPath("Assets/Resources/Animations/fighter_anims.fbx")
                .OfType<AnimationClip>().Where(c => !c.name.StartsWith("__preview__"))
                .ToDictionary(c => c.name);
            AnimationClip Clip(string name)
                => clips.TryGetValue(name, out var c) ? c
                    : throw new BuildFailedException($"Animation clip '{name}' is missing. Found: {string.Join(", ", clips.Keys)}");

            string path = Generated + "/Fighter.controller";
            AssetDatabase.DeleteAsset(path);
            var controller = AnimatorController.CreateAnimatorControllerAtPath(path);
            controller.AddParameter("MoveX", AnimatorControllerParameterType.Float);
            controller.AddParameter("MoveY", AnimatorControllerParameterType.Float);

            var layers = controller.layers;
            layers[0].iKPass = true;
            controller.layers = layers;
            var machine = controller.layers[0].stateMachine;

            // Ground locomotion: Y -0.5 backwards, 0 idle, 0.5 walk, 1 run.
            var ground = controller.CreateBlendTreeInController("Ground", out BlendTree tree, 0);
            tree.blendType = BlendTreeType.Simple1D;
            tree.blendParameter = "MoveY";
            tree.useAutomaticThresholds = false;
            tree.AddChild(Clip("walk"), -0.5f);
            tree.AddChild(Clip("idle"), 0f);
            tree.AddChild(Clip("walk"), 0.5f);
            tree.AddChild(Clip("run"), 1f);
            var children = tree.children;
            children[0].timeScale = -1f;   // walking backwards
            tree.children = children;
            machine.defaultState = ground;

            controller.CreateBlendTreeInController("Air", out BlendTree air, 0);
            air.blendType = BlendTreeType.SimpleDirectional2D;
            air.blendParameter = "MoveX";
            air.blendParameterY = "MoveY";
            air.AddChild(Clip("hover"), new Vector2(0, 0));
            air.AddChild(Clip("flyF"), new Vector2(0, 1));
            air.AddChild(Clip("flyB"), new Vector2(0, -1));
            air.AddChild(Clip("flyL"), new Vector2(-1, 0));
            air.AddChild(Clip("flyR"), new Vector2(1, 0));

            foreach (var name in new[]
            {
                "LightPunch", "LightPunch2", "HeavyPunch", "LeftKick", "RightKick", "HeavyKick", "ComboFinisher", "DashAttack",
                "beam", "hit", "dodge", "dash", "charge", "block", "knockdown", "getup", "victory", "defeat", "flyUp", "flyDown",
                "takeoff", "land", "boost", "brake", "stop", "counter", "energyball", "chargedblast", "wave", "shockwave",
                "ultimate", "aura", "clash", "hitheavy", "knockback"
            })
                machine.AddState(name).motion = Clip(name);
            EditorUtility.SetDirty(controller);
        }

        static void SceneSetup()
        {
            if (!File.Exists(Scene))
            {
                // Everything is created at run time by GameApp, so the scene itself stays empty.
                var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                EditorSceneManager.SaveScene(scene, Scene);
            }
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(Scene, true) };
        }
    }
}
