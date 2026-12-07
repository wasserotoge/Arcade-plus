using System;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

// Batch-mode entry point for exporting the Xcode project:
// Unity.exe -batchmode -quit -projectPath <proj> -buildTarget iOS -executeMethod IosBuild.Export [-iosOutput <dir>]
public static class IosBuild
{
	public static void Export()
	{
		var args = Environment.GetCommandLineArgs();
		int i = Array.IndexOf(args, "-iosOutput");
		string output = i >= 0 && i + 1 < args.Length ? args[i + 1] : "Build/iOS";

		// -bundleSkin <folder>: ship that Skin folder (Arcade-plus external skin layout) as the default skin.
		// It goes to StreamingAssets/Skin, which is not in git (third-party skin assets); BundledContent
		// installs it into Documents/Skin on the device. Without the argument the previous copy is kept.
		int skinArg = Array.IndexOf(args, "-bundleSkin");
		if (skinArg >= 0 && skinArg + 1 < args.Length)
		{
			const string skinTarget = "Assets/StreamingAssets/Skin";
			FileUtil.DeleteFileOrDirectory(skinTarget);
			FileUtil.DeleteFileOrDirectory(skinTarget + ".meta");
			FileUtil.CopyFileOrDirectory(args[skinArg + 1], skinTarget);
			AssetDatabase.Refresh();
			Debug.Log($"[IosBuild] bundled skin from {args[skinArg + 1]}");
		}

		var target = NamedBuildTarget.iOS;
		PlayerSettings.SetScriptingBackend(target, ScriptingImplementation.IL2CPP);
		PlayerSettings.SetApplicationIdentifier(target, "com.arcadeplus.arcadeplus");
		PlayerSettings.iOS.targetOSVersionString = "13.0";
		PlayerSettings.iOS.targetDevice = iOSTargetDevice.iPhoneAndiPad;
		PlayerSettings.iOS.sdkVersion = iOSSdkVersion.DeviceSDK;
		PlayerSettings.iOS.appleEnableAutomaticSigning = false;
		// the editor layout is landscape only
		PlayerSettings.defaultInterfaceOrientation = UIOrientation.AutoRotation;
		PlayerSettings.allowedAutorotateToPortrait = false;
		PlayerSettings.allowedAutorotateToPortraitUpsideDown = false;
		PlayerSettings.allowedAutorotateToLandscapeLeft = true;
		PlayerSettings.allowedAutorotateToLandscapeRight = true;
		PlayerSettings.iOS.requiresFullScreen = true;
		PlayerSettings.statusBarHidden = true;

		// performance
		// incremental GC spreads collections over several frames instead of one long stop (visible hitches)
		PlayerSettings.gcIncremental = true;
		PlayerSettings.SetIl2CppCompilerConfiguration(target, Il2CppCompilerConfiguration.Release);
		PlayerSettings.SetIl2CppCodeGeneration(target, UnityEditor.Build.Il2CppCodeGeneration.OptimizeSpeed);
		// a full stack trace is captured for every Debug.Log; on device that is the most expensive part of logging
		PlayerSettings.SetStackTraceLogType(LogType.Log, StackTraceLogType.None);
		PlayerSettings.SetStackTraceLogType(LogType.Warning, StackTraceLogType.None);
		PlayerSettings.SetStackTraceLogType(LogType.Assert, StackTraceLogType.ScriptOnly);
		PlayerSettings.SetStackTraceLogType(LogType.Error, StackTraceLogType.ScriptOnly);
		PlayerSettings.SetStackTraceLogType(LogType.Exception, StackTraceLogType.ScriptOnly);
		// the accelerometer is not used; by default it is polled 60 times a second
		PlayerSettings.accelerometerFrequency = 0;

		var scenes = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray();
		var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
		{
			scenes = scenes,
			locationPathName = output,
			target = BuildTarget.iOS,
			targetGroup = BuildTargetGroup.iOS,
			options = BuildOptions.None,
		});
		Debug.Log($"[IosBuild] {report.summary.result}, {report.summary.totalErrors} errors, output {output}");
		EditorApplication.Exit(report.summary.result == BuildResult.Succeeded ? 0 : 1);
	}

#if UNITY_IOS
	// Show the app's Documents folder (Skin/, Background/, charts) in the Files app.
	[UnityEditor.Callbacks.PostProcessBuild]
	public static void PostProcess(BuildTarget target, string path)
	{
		if (target != BuildTarget.iOS) return;
		var plistPath = System.IO.Path.Combine(path, "Info.plist");
		var plist = new UnityEditor.iOS.Xcode.PlistDocument();
		plist.ReadFromFile(plistPath);
		plist.root.SetBoolean("UIFileSharingEnabled", true);
		plist.root.SetBoolean("LSSupportsOpeningDocumentsInPlace", true);
		plist.WriteToFile(plistPath);
	}
#endif
}
