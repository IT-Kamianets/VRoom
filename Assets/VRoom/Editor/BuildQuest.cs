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

        [MenuItem("VRoom/Quest/Create VR scene")]
        public static void CreateScene()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var sun = new GameObject("Directional Light").AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
            new GameObject("VRViewer").AddComponent<VRoom.VRViewer>();
            EditorSceneManager.SaveScene(scene, VrScene);
            AssetDatabase.Refresh();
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

            Debug.Log("[VRoom] Quest APK: " + options.locationPathName);
        }
    }
}
