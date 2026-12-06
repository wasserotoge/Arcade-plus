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
