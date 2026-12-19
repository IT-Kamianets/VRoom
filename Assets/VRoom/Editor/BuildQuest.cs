using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.XR.Management;
using UnityEditor.SceneManagement;
using UnityEditor.XR.Management.Metadata;
using UnityEngine;

// Meta Quest 3 build: Builds/Quest/VRoom.apk (install with: adb install -r Builds/Quest/VRoom.apk).
// Menu: VRoom > Quest > Configure for Quest 3, then VRoom > Quest > Build APK.
// The scene list is in QuestScenes: it is filled in when the VR version of the app is defined.
namespace VRoom.EditorTools
{
    public static class BuildQuest
    {
        // The only scene of the simplified VR version: the apartment 3A to walk through (made by CreateScene).
        private const string VrScene = "Assets/Scenes/VR.unity";
        private static readonly string[] QuestScenes = { VrScene };
        private const string FirebaseFolder = "Assets/VRoom/Firebase/";
        private const string HandMaterialPath = "Assets/VRoom/Materials/GhostHand.mat";
        private const string FlatMaterialPath = "Assets/VRoom/Materials/Flat.mat";
        // OpenXR features of XR Hands the headset needs for the hands (by type name: some of them are internal)
        private static readonly string[] HandFeatures = { "HandTracking", "HandTrackingDataSourceFeature", "MetaHandTrackingAim" };

        [MenuItem("VRoom/Quest/Create VR scene")]
        public static void CreateScene()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var sun = new GameObject("Directional Light").AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
            // the account: the same Firebase project as the computer version
            var bootstrap = new GameObject("Firebase").AddComponent<VRoom.FirebaseBootstrap>();
            var bootstrapFields = new SerializedObject(bootstrap);
            bootstrapFields.FindProperty("googleServicesJson").objectReferenceValue = AssetDatabase.LoadAssetAtPath<TextAsset>(FirebaseFolder + "google-services.json");
            bootstrapFields.ApplyModifiedPropertiesWithoutUndo();

            var viewer = new GameObject("VRViewer").AddComponent<VRoom.VRViewer>();
            var viewerFields = new SerializedObject(viewer);
            viewerFields.FindProperty("font").objectReferenceValue = AssetDatabase.LoadAssetAtPath<TMPro.TMP_FontAsset>("Assets/VRoom/Fonts/BookFont SDF.asset");
            var tvClient = AssetDatabase.LoadAssetAtPath<TextAsset>(FirebaseFolder + "google-oauth-tv-client.json");
            if (tvClient == null) Debug.LogWarning("[VRoom] " + FirebaseFolder + "google-oauth-tv-client.json is missing: the headset cannot sign in, only the demo apartment works.");
            viewerFields.FindProperty("googleTvClientJson").objectReferenceValue = tvClient;
            viewerFields.FindProperty("handMaterial").objectReferenceValue = MaterialAsset(HandMaterialPath, "VRoom/GhostHand");
            viewerFields.FindProperty("flatMaterial").objectReferenceValue = MaterialAsset(FlatMaterialPath, "VRoom/Flat");
            viewerFields.ApplyModifiedPropertiesWithoutUndo();

            EditorSceneManager.SaveScene(scene, VrScene);
            AssetDatabase.Refresh();
        }

        // A material asset of a VRoom shader, made once (a material the scene references takes its shader into the build;
        // a shader found only by name at run time is left out and draws magenta on the headset).
        private static Material MaterialAsset(string path, string shaderName)
        {
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material != null) return material;
            var shader = Shader.Find(shaderName);
            if (shader == null)
            {
                Debug.LogWarning("[VRoom] Shader " + shaderName + " not found: " + path + " was not made.");
                return null;
            }

            material = new Material(shader) { name = System.IO.Path.GetFileNameWithoutExtension(path) };
            AssetDatabase.CreateAsset(material, path);
            return material;
        }

        [MenuItem("VRoom/Quest/Configure for Quest 3")]
        public static void Configure()
        {
            // Android, 64-bit ARM, IL2CPP: what the Quest 3 runs
            EditorUserBuildSettings.SwitchActiveBuildTarget(NamedBuildTarget.Android.ToBuildTargetGroup(), BuildTarget.Android);
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
            PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel32;
            PlayerSettings.Android.targetSdkVersion = AndroidSdkVersions.AndroidApiLevel34;
            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, "com.itkamianets.vroom");
            PlayerSettings.defaultInterfaceOrientation = UIOrientation.LandscapeLeft;
            EditorUserBuildSettings.buildAppBundle = false;

            // OpenXR is the loader of the Quest build
            var settings = XRGeneralSettingsPerBuildTarget.XRGeneralSettingsForBuildTarget(BuildTargetGroup.Android);
            if (settings != null)
            {
                settings.InitManagerOnStart = true;
                var assigned = XRPackageMetadataStore.AssignLoader(settings.AssignedSettings, "UnityEngine.XR.OpenXR.OpenXRLoader", BuildTargetGroup.Android);
                if (!assigned) Debug.LogWarning("[VRoom] OpenXR loader was not assigned for Android: check Project Settings > XR Plug-in Management.");
                EditorUtility.SetDirty(settings);
            }

            // the hands: XR Hands joints from the cameras and, with controllers in hand, from the controllers (data source)
            var openXr = UnityEngine.XR.OpenXR.OpenXRSettings.GetSettingsForBuildTargetGroup(BuildTargetGroup.Android);
            if (openXr != null)
            {
                foreach (var feature in openXr.GetFeatures())
                {
                    if (feature == null || System.Array.IndexOf(HandFeatures, feature.GetType().Name) < 0 || feature.enabled) continue;
                    feature.enabled = true;
                    EditorUtility.SetDirty(feature);
                    Debug.Log("[VRoom] OpenXR (Android): turned on " + feature.GetType().Name);
                }
            }

            AssetDatabase.SaveAssets();
            Debug.Log("[VRoom] Configured for Meta Quest 3 (Android, ARM64, IL2CPP, OpenXR). Check Project Settings > XR Plug-in Management > OpenXR > Android: enable 'Meta Quest Support' and the 'Oculus Touch Controller Profile'.");
        }

        [MenuItem("VRoom/Quest/Back to Windows and Login")]
        public static void RestoreDesktop()
        {
            EditorUserBuildSettings.SwitchActiveBuildTarget(BuildTargetGroup.Standalone, BuildTarget.StandaloneWindows64);
            EditorSceneManager.OpenScene("Assets/Scenes/Login.unity", OpenSceneMode.Single);
        }

        [MenuItem("VRoom/Quest/Build APK")]
        public static void Run()
        {
            Configure();
            CreateScene();
            var folder = Path.GetFullPath("Builds/Quest");
            Directory.CreateDirectory(folder);
            var options = new BuildPlayerOptions
            {
                scenes = QuestScenes,
                locationPathName = Path.Combine(folder, "VRoom.apk"),
                target = BuildTarget.Android,
                options = BuildOptions.None,
            };

            var report = BuildPipeline.BuildPlayer(options);
            if (report.summary.result != BuildResult.Succeeded)
            {
                throw new BuildFailedException("Quest build failed: " + report.summary.result);
            }

            Debug.Log("[VRoom] Quest APK: " + options.locationPathName + " (version " + PlayerSettings.bundleVersion + ", code " + PlayerSettings.Android.bundleVersionCode + ")");
        }

        // Used by tools/quest/upload-quest.ps1: Unity -batchmode -executeMethod VRoom.EditorTools.BuildQuest.RunFromCommandLine
        //   -versionCode <n>     the Android versionCode; the store accepts only a code higher than the last upload
        //   -versionName <text>  optional, the version shown to people (PlayerSettings.bundleVersion)
        public static void RunFromCommandLine()
        {
            var args = System.Environment.GetCommandLineArgs();
            for (var i = 0; i < args.Length - 1; i++)
            {
                if (args[i] == "-versionCode" && int.TryParse(args[i + 1], out var code))
                {
                    PlayerSettings.Android.bundleVersionCode = code;
                }
                else if (args[i] == "-versionName" && !string.IsNullOrWhiteSpace(args[i + 1]))
                {
                    PlayerSettings.bundleVersion = args[i + 1];
                }
            }

            AssetDatabase.SaveAssets();
            Run();
        }
    }
}
