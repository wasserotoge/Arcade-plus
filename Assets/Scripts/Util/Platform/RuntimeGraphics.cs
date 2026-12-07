using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Arcade.Util.Platform
{
	public static class RuntimeGraphics
	{
		private static UniversalRenderPipelineAsset asset;

		// A runtime copy of the project's URP asset. Settings changed while running (MSAA, render scale)
		// go to this copy, so the asset in the project is never modified (in the editor such changes
		// would otherwise be saved into the asset).
		public static UniversalRenderPipelineAsset PipelineAsset
		{
			get
			{
				if (asset != null) return asset;
				var quality = QualitySettings.renderPipeline as UniversalRenderPipelineAsset;
				var source = quality != null ? quality : GraphicsSettings.defaultRenderPipeline as UniversalRenderPipelineAsset;
				if (source == null) return null;
				asset = Object.Instantiate(source);
				asset.name = source.name + " (runtime)";
				if (quality != null) QualitySettings.renderPipeline = asset;
				else GraphicsSettings.defaultRenderPipeline = asset;
				return asset;
			}
		}

		public static int DisplayRefreshRate
		{
			get
			{
				double rate = Screen.currentResolution.refreshRateRatio.value;
				return rate > 1 ? Mathf.RoundToInt((float)rate) : 60;
			}
		}

		// Application.targetFrameRate for a "no limit" (<= 0) setting. On iOS/Android -1 means 30 fps,
		// so use the display's refresh rate there (60, or 120 on ProMotion iPads).
		public static int FrameRateFor(int requested)
		{
			if (requested > 0) return requested;
			return Application.isMobilePlatform ? DisplayRefreshRate : -1;
		}

		// Mobile screens are rendered at their native size (forcing a 16:9 resolution stretches a 4:3 iPad).
		// To keep the GPU load reasonable, the 3D view is rendered at a lower height and scaled up;
		// overlay UI stays at full resolution. height <= 0 means native.
		public static void SetRenderHeight(int height)
		{
			var pipeline = PipelineAsset;
			if (pipeline == null) return;
			int native = Mathf.Min(Screen.width, Screen.height);
			float scale = height <= 0 || native <= 0 ? 1f : Mathf.Clamp((float)height / native, 0.25f, 1f);
			pipeline.renderScale = scale;
		}
	}
}
