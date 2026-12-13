using System;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Arcade.Compose.OneFeatures
{
	// 1/2 kept from when 0 was "Off", so saved preferences still read back the same mode
	public enum MiddleDragMode { Timing = 1, Position = 2 }
	public enum FrPmIndicatorMode { Off, Top, Combo }
	public enum JudgeDisplayMode { Off, Text, Skin }
	public enum AntiAliasingMode { Off, Msaa2, Msaa4, Msaa8, Fxaa, Smaa }

	[Serializable]
	public class ArcColorSettings
	{
		public bool Enabled = false;
		public string Preset = "";
		public string Blue = "#0CD4D4";
		public string Red = "#FF96DC";
		public string Green = "#00FF79";
		public string Void = "#8877AA";
	}

	[Serializable]
	public class VideoRenderSettings
	{
		public int Fps = 60;
		public int Quality = 20;               // x264/x265 CRF: lower is better
		public string EncoderPreset = "medium"; // x264 -preset
		public string Codec = "libx264";
		public bool HitSounds = true;
		public string FfmpegPath = "";
	}

	// Settings for the Arcade-One features, stored separately from ArcadePreference
	// so the stock preference file stays readable by an unmodified Arcade-plus.
	[Serializable]
	public class OnePreferences
	{
		public float ScrollSensitivity = 1f;
		public MiddleDragMode MiddleDrag = MiddleDragMode.Timing;
		public bool VSync = false;
		public bool LowLatency = false;
		// MSAA 4x at a phone/tablet's native resolution costs too much; 2x there
		public AntiAliasingMode AntiAliasing = Application.isMobilePlatform ? AntiAliasingMode.Msaa2 : AntiAliasingMode.Msaa4;
		// iOS/Android: height the 3D view is rendered at (0 = native); see RuntimeGraphics.SetRenderHeight
		public int MobileRenderHeight = 1080;
		public bool PostProcessing = false;
		public float BloomIntensity = 0.6f;
		public FrPmIndicatorMode FrPmIndicator = FrPmIndicatorMode.Off;
		// Skin: the skin's Playfield/Judge images, text where the skin has none
		public JudgeDisplayMode JudgeDisplay = JudgeDisplayMode.Skin;
		public bool JudgeEarlyLate = true;
		public string PlaytestKeys = "DFJK"; // lane keys for tracks 1-4 in playtest
		public ArcColorSettings ArcColors = new ArcColorSettings();
		public VideoRenderSettings Render = new VideoRenderSettings();
		public bool SceneControlScripts = true;

		private const string Key = "ArcadeOneFeatures";
		private static OnePreferences current;

		public static OnePreferences Current
		{
			get
			{
				if (current == null) Load();
				return current;
			}
		}

		public static void Load()
		{
			try
			{
				current = JsonConvert.DeserializeObject<OnePreferences>(PlayerPrefs.GetString(Key, ""));
			}
			catch (Exception ex)
			{
				Debug.LogWarning(ex);
			}
			if (current == null) current = new OnePreferences();
			if (current.ArcColors == null) current.ArcColors = new ArcColorSettings();
			if (current.Render == null) current.Render = new VideoRenderSettings();
			current.ScrollSensitivity = Mathf.Clamp(current.ScrollSensitivity, 0.1f, 10f);
			if (current.MiddleDrag != MiddleDragMode.Position) current.MiddleDrag = MiddleDragMode.Timing; // old "Off"
		}

		public static void Save()
		{
			PlayerPrefs.SetString(Key, JsonConvert.SerializeObject(Current));
			PlayerPrefs.Save();
		}
	}

	// VSync / low latency / anti-aliasing / post processing.
	public static class OneGraphics
	{
		private static Volume volume;
		private static VolumeProfile profile;
		private static Bloom bloom;

		public static void Apply()
		{
			var p = OnePreferences.Current;
			// mobile platforms always sync to the display; the frame cap is Application.targetFrameRate
			if (!Application.isMobilePlatform) QualitySettings.vSyncCount = p.VSync ? 1 : 0;
			// one queued frame instead of the default two: input reaches the screen a frame earlier
			QualitySettings.maxQueuedFrames = p.LowLatency ? 1 : 2;

			int msaa = p.AntiAliasing == AntiAliasingMode.Msaa2 ? 2 : p.AntiAliasing == AntiAliasingMode.Msaa4 ? 4 : p.AntiAliasing == AntiAliasingMode.Msaa8 ? 8 : 1;
			var asset = Arcade.Util.Platform.RuntimeGraphics.PipelineAsset;
			if (asset != null) asset.msaaSampleCount = msaa;
			if (Application.isMobilePlatform) Arcade.Util.Platform.RuntimeGraphics.SetRenderHeight(p.MobileRenderHeight);

			var postAa = p.AntiAliasing == AntiAliasingMode.Fxaa ? UnityEngine.Rendering.Universal.AntialiasingMode.FastApproximateAntialiasing
				: p.AntiAliasing == AntiAliasingMode.Smaa ? UnityEngine.Rendering.Universal.AntialiasingMode.SubpixelMorphologicalAntiAliasing
				: UnityEngine.Rendering.Universal.AntialiasingMode.None;
			foreach (var camera in Camera.allCameras)
			{
				var data = camera.GetUniversalAdditionalCameraData();
				if (data == null) continue;
				bool gameplay = ArcadeComposeManager.Instance != null && camera == ArcadeComposeManager.Instance.GameplayCamera;
				data.antialiasing = gameplay ? postAa : UnityEngine.Rendering.Universal.AntialiasingMode.None;
				data.antialiasingQuality = AntialiasingQuality.High;
				// FXAA/SMAA run in the post-processing pass, so they need it on even without bloom
				data.renderPostProcessing = gameplay && (p.PostProcessing || postAa != UnityEngine.Rendering.Universal.AntialiasingMode.None);
			}

			EnsureVolume();
			volume.enabled = p.PostProcessing;
			bloom.intensity.Override(p.BloomIntensity);
		}

		private static void EnsureVolume()
		{
			if (volume != null) return;
			var go = new GameObject("OnePostProcessing");
			UnityEngine.Object.DontDestroyOnLoad(go);
			volume = go.AddComponent<Volume>();
			volume.isGlobal = true;
			volume.priority = 10;
			profile = ScriptableObject.CreateInstance<VolumeProfile>();
			bloom = profile.Add<Bloom>(true);
			bloom.threshold.Override(0.9f);
			bloom.scatter.Override(0.65f);
			volume.sharedProfile = profile;
		}
	}
}
