using System;
using System.IO;
using System.Xml;
using UnityEditor;
using UnityEditor.Android;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

using UnityEditor.Callbacks;
using UnityEditor.iOS.Xcode;

namespace BoardGame.Client.Editor
{
    public static class BoardGameBuild
    {
        private const string ScenePath = "Assets/Scenes/SampleScene.unity";

        [MenuItem("Board Game/Configure Project")]
        public static void ConfigureProject()
        {
            PlayerSettings.companyName = "Friends Table";
            PlayerSettings.productName = "好友牌局";
            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Standalone, "local.friendstable.boardgame");
            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, "local.friendstable.boardgame");
            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.iOS, "local.friendstable.boardgame");
            PlayerSettings.defaultScreenWidth = 1280;
            PlayerSettings.defaultScreenHeight = 720;
            PlayerSettings.resizableWindow = true;
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.insecureHttpOption = InsecureHttpOption.AlwaysAllowed;

            PlayerSettings.defaultInterfaceOrientation = UIOrientation.AutoRotation;
            PlayerSettings.allowedAutorotateToPortrait = true;
            PlayerSettings.allowedAutorotateToPortraitUpsideDown = false;
            PlayerSettings.allowedAutorotateToLandscapeLeft = true;
            PlayerSettings.allowedAutorotateToLandscapeRight = true;

            PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel25;
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARMv7 | AndroidArchitecture.ARM64;
            PlayerSettings.Android.forceInternetPermission = true;
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.iOS, ScriptingImplementation.IL2CPP);
            PlayerSettings.iOS.targetOSVersionString = "13.0";

            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            AssetDatabase.SaveAssets();
            Debug.Log("Board Game project settings configured.");
        }

        [MenuItem("Board Game/Build/Windows")]
        public static void BuildWindows()
        {
            ConfigureProject();
            Build(
                BuildTarget.StandaloneWindows64,
                OutputPath("unity-windows", "BoardGame.exe"));
        }

        [MenuItem("Board Game/Build/Android APK")]
        public static void BuildAndroid()
        {
            ConfigureProject();
            EditorUserBuildSettings.buildAppBundle = false;
            EditorUserBuildSettings.SwitchActiveBuildTarget(BuildTargetGroup.Android, BuildTarget.Android);
            Build(BuildTarget.Android, OutputPath("android", "BoardGame.apk"));
        }

        [MenuItem("Board Game/Build/iOS Xcode Project")]
        public static void BuildIos()
        {
            ConfigureProject();
            EditorUserBuildSettings.SwitchActiveBuildTarget(BuildTargetGroup.iOS, BuildTarget.iOS);
            Build(BuildTarget.iOS, OutputPath("ios-xcode", string.Empty));
        }

        private static void Build(BuildTarget target, string outputPath)
        {
            var directory = string.IsNullOrEmpty(Path.GetExtension(outputPath))
                ? outputPath
                : Path.GetDirectoryName(outputPath);
            Directory.CreateDirectory(directory ?? outputPath);
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = outputPath,
                target = target,
                options = BuildOptions.None
            });
            if (report.summary.result != BuildResult.Succeeded)
            {
                throw new InvalidOperationException($"{target} build failed: {report.summary.result}");
            }

            Debug.Log($"{target} build complete: {outputPath}");
        }

        private static string OutputPath(string folder, string fileName)
        {
            var root = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "deploy", "output", folder));
            return string.IsNullOrEmpty(fileName) ? root : Path.Combine(root, fileName);
        }
    }

    public sealed class AndroidManifestPostprocessor : IPostGenerateGradleAndroidProject
    {
        public int callbackOrder => 0;

        public void OnPostGenerateGradleAndroidProject(string path)
        {
            var manifestPath = Path.Combine(path, "src", "main", "AndroidManifest.xml");
            var document = new XmlDocument();
            document.Load(manifestPath);
            var application = document.SelectSingleNode("/manifest/application") as XmlElement;
            if (application == null)
            {
                throw new InvalidDataException("Android application node was not found.");
            }

            application.SetAttribute(
                "usesCleartextTraffic",
                "http://schemas.android.com/apk/res/android",
                "true");
            document.Save(manifestPath);
        }
    }

    public static class IosNetworkPostprocessor
    {
        [PostProcessBuild(100)]
        public static void ConfigureLocalNetwork(BuildTarget target, string path)
        {
            if (target != BuildTarget.iOS)
            {
                return;
            }

            var plistPath = Path.Combine(path, "Info.plist");
            var plist = new PlistDocument();
            plist.ReadFromFile(plistPath);
            var root = plist.root;
            root.SetString("NSLocalNetworkUsageDescription", "用于连接同一局域网内的好友牌局服务器。");
            var transportSecurity = root.CreateDict("NSAppTransportSecurity");
            transportSecurity.SetBoolean("NSAllowsLocalNetworking", true);
            transportSecurity.SetBoolean("NSAllowsArbitraryLoads", true);
            plist.WriteToFile(plistPath);
        }
    }
}
