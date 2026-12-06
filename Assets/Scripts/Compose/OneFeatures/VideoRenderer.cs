using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using Arcade.Gameplay;
using Arcade.Gameplay.Chart;
using Arcade.Compose.Dialog;
using Arcade.Util.Loader;
using UnityEngine;
using UnityEngine.UI;
using Debug = UnityEngine.Debug;

namespace Arcade.Compose.OneFeatures
{
	// 视频渲染: renders the chart frame by frame (fixed time step, so every frame is exact even if the
	// machine is slow) and pipes the frames to ffmpeg. The audio track is the song plus hit sounds,
	// mixed from the chart, then muxed in a second ffmpeg pass.
	//
	// The capture renders the editor camera into a texture. That camera composes the gameplay view and the
	// in-game HUD; screen-space overlay canvases (like the progress text) are not part of it.
	public class VideoRenderer : MonoBehaviour
	{
		public static VideoRenderer Instance { get; private set; }
		public bool IsRendering { get; private set; }

		public static readonly string[] Codecs = { "libx264", "libx265", "h264_nvenc" };
		public static readonly string[] X264Presets = { "ultrafast", "superfast", "veryfast", "faster", "fast", "medium", "slow", "slower", "veryslow" };

		private GameObject overlay;
		private Text overlayText;
		private bool cancelRequested;

		private void Awake()
		{
			Instance = this;
		}

		// iOS/Android cannot start child processes, so there is no ffmpeg and no rendering there
		public static bool Supported => !Application.isMobilePlatform;

		public static string FindFfmpeg()
		{
			if (!Supported) return null;
			var configured = OnePreferences.Current.Render.FfmpegPath;
			if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured)) return configured;
			string exeFolder = Path.GetDirectoryName(Application.dataPath);
			foreach (var candidate in new[]
			{
				Path.Combine(exeFolder, "ffmpeg", "ffmpeg.exe"),
				Path.Combine(exeFolder, "ffmpeg", "bin", "ffmpeg.exe"),
				Path.Combine(exeFolder, "ffmpeg.exe"),
			})
			{
				if (File.Exists(candidate)) return candidate;
			}
			var path = Environment.GetEnvironmentVariable("PATH") ?? "";
			foreach (var dir in path.Split(Path.PathSeparator))
			{
				try
				{
					var candidate = Path.Combine(dir.Trim('"'), "ffmpeg.exe");
					if (File.Exists(candidate)) return candidate;
				}
				catch (ArgumentException) { }
			}
			return null;
		}

		public bool Begin(int startTiming, int endTiming, out string error)
		{
			error = null;
			if (!Supported) { error = "此平台不支持视频渲染"; return false; }
			var gm = ArcGameplayManager.Instance;
			if (IsRendering) { error = "正在渲染"; return false; }
			if (!gm.IsLoaded || AdeProjectManager.Instance.CurrentProjectFolder == null) { error = "请先加载谱面"; return false; }
			if (AdeOperationManager.Instance.HasOngoingOperation) { error = "有正在进行的操作"; return false; }
			string ffmpeg = FindFfmpeg();
			if (ffmpeg == null) { error = "找不到 ffmpeg.exe。请在设置中指定路径，或将 ffmpeg 放到 Arcade-plus 目录下的 ffmpeg 文件夹，或加入 PATH"; return false; }
			startTiming = Mathf.Max(startTiming, gm.AllBeginChartTiming);
			endTiming = Mathf.Min(endTiming, gm.AllEndChartTiming - 1);
			if (endTiming <= startTiming) { error = "结束时间必须大于开始时间"; return false; }
			StartCoroutine(RenderCoroutine(ffmpeg, startTiming, endTiming));
			return true;
		}

		private IEnumerator RenderCoroutine(string ffmpeg, int startTiming, int endTiming)
		{
			IsRendering = true;
			cancelRequested = false;
			var settings = OnePreferences.Current.Render;
			int fps = Mathf.Clamp(settings.Fps, 1, 240);
			var gm = ArcGameplayManager.Instance;
			var compose = ArcadeComposeManager.Instance;
			int restoreTiming = gm.ChartTiming;
			bool restoreSync = gm.EnablePlaybackSync;

			string folder = Path.Combine(AdeProjectManager.Instance.ProjectArcadeFolder, "Render");
			Directory.CreateDirectory(folder);
			string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
			string output = Path.Combine(folder, $"{AdeProjectManager.Instance.CurrentDifficulty}_{stamp}.mp4");
			string videoTemp = Path.Combine(folder, $"~video_{stamp}.mkv");
			string audioTemp = Path.Combine(folder, $"~audio_{stamp}.wav");

			int width = Screen.width & ~1, height = Screen.height & ~1;
			var rt = new RenderTexture(Screen.width, Screen.height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
			var texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
			Process encoder = null;
			var log = new StringBuilder();
			int frames = 0;
			int firstFrameAudioMs = 0;
			int totalFrames = Mathf.CeilToInt((endTiming - startTiming) / 1000f * fps);
			string failure = null;

			ShowOverlay("正在准备渲染。");
			try
			{
				encoder = StartProcess(ffmpeg,
					$"-y -f rawvideo -pix_fmt rgba -s {width}x{height} -framerate {fps} -i - -vf vflip {VideoCodecArgs(settings)} -pix_fmt yuv420p \"{videoTemp}\"",
					true, log);
			}
			catch (Exception ex)
			{
				failure = "无法启动 ffmpeg: " + ex.Message;
			}

			if (failure == null)
			{
				// switch to the player view, silence the live audio, and step time by exactly one frame per frame
				compose.Play();
				gm.EnablePlaybackSync = false;
				AudioListener.pause = true;
				Time.captureFramerate = fps;
				// let the editor bars slide out
				for (int i = 0; i < Mathf.CeilToInt((ArcadeComposeManager.ModeSwitchDuration + 0.1f) * fps); i++) yield return null;
				gm.ChartTiming = startTiming;
				gm.ResetJudge();

				var camera = compose.EditorCamera;
				var stdin = encoder.StandardInput.BaseStream;
				var frameBytes = new byte[width * height * 4];
				while (true)
				{
					yield return new WaitForEndOfFrame();
					if (cancelRequested) { failure = "渲染已中断。"; break; }
					if (compose.IsEditorMode || !gm.IsPlaying) { failure = "渲染已中断（播放被停止）。"; break; }
					if (encoder.HasExited) { failure = "ffmpeg 意外退出"; break; }
					if (frames == 0) firstFrameAudioMs = gm.AudioTiming;

					var previousTarget = camera.targetTexture;
					camera.targetTexture = rt;
					camera.Render();
					camera.targetTexture = previousTarget;
					var previousActive = RenderTexture.active;
					RenderTexture.active = rt;
					texture.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
					RenderTexture.active = previousActive;
					try
					{
						texture.GetRawTextureData<byte>().CopyTo(frameBytes);
						stdin.Write(frameBytes, 0, frameBytes.Length);
					}
					catch (IOException ex)
					{
						failure = "写入 ffmpeg 失败: " + ex.Message;
						break;
					}
					frames++;
					overlayText.text = $"正在渲染 ({frames}/{totalFrames})。按 Esc 取消。\n{output}";
					if (gm.ChartTiming >= endTiming) break;
				}

				Time.captureFramerate = 0;
				AudioListener.pause = false;
				gm.EnablePlaybackSync = restoreSync;
				try { encoder.StandardInput.Close(); } catch (IOException) { }
			}

			if (encoder != null)
			{
				while (!encoder.HasExited) yield return null;
				if (failure == null && encoder.ExitCode != 0) failure = "视频编码失败:\n" + Tail(log);
			}

			// audio + mux
			if (failure == null && frames > 0)
			{
				ShowOverlay("正在合成音频。");
				yield return null;
				try
				{
					WriteAudio(audioTemp, firstFrameAudioMs, frames * 1000.0 / fps, settings.HitSounds);
				}
				catch (Exception ex)
				{
					Debug.LogWarning(ex);
					failure = "生成音频失败: " + ex.Message;
				}
				if (failure == null)
				{
					var muxLog = new StringBuilder();
					Process mux = null;
					try
					{
						mux = StartProcess(ffmpeg, $"-y -i \"{videoTemp}\" -i \"{audioTemp}\" -map 0:v -map 1:a -c:v copy -c:a aac -b:a 256k -shortest -movflags +faststart \"{output}\"", false, muxLog);
					}
					catch (Exception ex)
					{
						failure = "无法启动 ffmpeg: " + ex.Message;
					}
					if (mux != null)
					{
						while (!mux.HasExited) yield return null;
						if (mux.ExitCode != 0) failure = "音视频合成失败:\n" + Tail(muxLog);
					}
				}
			}

			// restore the editor
			HideOverlay();
			if (!compose.IsEditorMode) compose.Pause();
			for (int i = 0; i < Mathf.CeilToInt((ArcadeComposeManager.ModeSwitchDuration + 0.1f) * 60); i++) yield return null;
			gm.ChartTiming = restoreTiming;
			gm.ResetJudge();
			Destroy(rt);
			Destroy(texture);
			TryDelete(videoTemp);
			TryDelete(audioTemp);
			IsRendering = false;

			if (failure != null)
			{
				Debug.LogWarning("[视频渲染] " + failure + "\n" + log);
				TryDelete(output);
				OneSettingsPanel.ShowMessage(failure);
			}
			else
			{
				Debug.Log($"[视频渲染] {frames} frames -> {output}");
				OneSettingsPanel.ShowMessage($"渲染完成：{frames} 帧，{width}x{height} @ {fps} fps\n{output}");
				// show the file in its folder (opening the path itself would start a video player)
				try
				{
					if (Application.platform == RuntimePlatform.WindowsPlayer || Application.platform == RuntimePlatform.WindowsEditor)
						Process.Start("explorer.exe", $"/select,\"{output.Replace('/', '\\')}\"");
					else if (!Application.isMobilePlatform)
						Util.Shell.FileBrowser.OpenExplorer(Path.GetDirectoryName(output));
				}
				catch (Exception ex)
				{
					Debug.LogWarning("[render] " + ex.Message);
				}
			}
		}

		private void Update()
		{
			if (IsRendering && UnityEngine.InputSystem.Keyboard.current != null && UnityEngine.InputSystem.Keyboard.current.escapeKey.wasPressedThisFrame)
			{
				cancelRequested = true;
			}
		}

		public static string VideoCodecArgs(VideoRenderSettings s)
		{
			int quality = Mathf.Clamp(s.Quality, 0, 51);
			switch (s.Codec)
			{
				case "h264_nvenc":
					// ultrafast..veryslow -> p1..p7
					int index = Array.IndexOf(X264Presets, Preset(s));
					int p = Mathf.Clamp(Mathf.RoundToInt(1 + index * 6f / (X264Presets.Length - 1)), 1, 7);
					return $"-c:v h264_nvenc -preset p{p} -rc vbr -cq {quality} -b:v 0";
				case "libx265":
					return $"-c:v libx265 -preset {Preset(s)} -crf {quality} -tag:v hvc1";
				default:
					return $"-c:v libx264 -preset {Preset(s)} -crf {quality}";
			}
		}

		private static string Preset(VideoRenderSettings s)
		{
			return X264Presets.Contains(s.EncoderPreset) ? s.EncoderPreset : "medium";
		}

		private static Process StartProcess(string exe, string arguments, bool stdin, StringBuilder log)
		{
			var info = new ProcessStartInfo(exe, "-hide_banner -loglevel warning -stats " + arguments)
			{
				UseShellExecute = false,
				CreateNoWindow = true,
				RedirectStandardInput = stdin,
				RedirectStandardError = true,
				RedirectStandardOutput = true,
			};
			var process = new Process { StartInfo = info };
			process.ErrorDataReceived += (s, e) => { if (e.Data != null) lock (log) log.AppendLine(e.Data); };
			process.OutputDataReceived += (s, e) => { };
			process.Start();
			process.BeginErrorReadLine();
			process.BeginOutputReadLine();
			return process;
		}

		private static string Tail(StringBuilder log)
		{
			string text;
			lock (log) text = log.ToString();
			var lines = text.Split('\n').Where(l => !l.StartsWith("frame=") && !l.StartsWith("size=")).ToArray();
			return string.Join("\n", lines.Skip(Math.Max(0, lines.Length - 6)));
		}

		private static void TryDelete(string path)
		{
			try { if (File.Exists(path)) File.Delete(path); } catch (IOException) { }
		}

		// ---- audio

		private struct HitSound { public int AudioMs; public AudioClip Clip; }

		private static void WriteAudio(string path, int startAudioMs, double durationMs, bool hitSounds)
		{
			var clip = ArcAudioManager.Instance.Clip;
			if (!Loader.TryGetAudioData(clip, out float[] song, out int channels, out int rate))
			{
				throw new Exception("无法读取曲目音频数据");
			}
			float musicVolume = 1f, effectVolume = 1f;
			var sound = FindObjectOfType<AdeSoundDialogContent>(true);
			if (sound != null)
			{
				if (sound.ChartSource != null) musicVolume = sound.ChartSource.volume;
				if (sound.EffectSource != null) effectVolume = sound.EffectSource.volume;
			}
			long frameCount = (long)Math.Round(durationMs / 1000.0 * rate);
			var mix = new float[frameCount * 2];
			long songStart = (long)Math.Round(startAudioMs / 1000.0 * rate);
			for (long i = 0; i < frameCount; i++)
			{
				long s = songStart + i;
				if (s < 0 || s * channels >= song.Length) continue;
				float l = song[s * channels];
				float r = channels > 1 ? song[s * channels + 1] : l;
				mix[i * 2] = l * musicVolume;
				mix[i * 2 + 1] = r * musicVolume;
			}
			if (hitSounds)
			{
				var cache = new Dictionary<AudioClip, float[]>();
				foreach (var hit in CollectHitSounds())
				{
					if (hit.Clip == null) continue;
					if (!cache.TryGetValue(hit.Clip, out float[] samples))
					{
						samples = ToStereo(hit.Clip, rate);
						cache[hit.Clip] = samples;
					}
					if (samples == null) continue;
					long at = (long)Math.Round((hit.AudioMs - startAudioMs) / 1000.0 * rate);
					for (long i = 0; i < samples.Length / 2; i++)
					{
						long target = at + i;
						if (target < 0) continue;
						if (target >= frameCount) break;
						mix[target * 2] += samples[i * 2] * effectVolume;
						mix[target * 2 + 1] += samples[i * 2 + 1] * effectVolume;
					}
				}
			}
			WriteWav(path, mix, rate);
		}

		// When the editor plays hit sounds, from the gameplay managers' logic.
		private static IEnumerable<HitSound> CollectHitSounds()
		{
			var effects = ArcEffectManager.Instance;
			int offset = ArcGameplayManager.Instance.ChartAudioOffset;
			foreach (var tap in ArcTapNoteManager.Instance.Taps)
			{
				if (tap.NoInput()) continue;
				yield return new HitSound { AudioMs = tap.Timing + offset, Clip = effects.TapAudio };
			}
			foreach (var hold in ArcHoldNoteManager.Instance.Holds)
			{
				if (hold.NoInput()) continue;
				yield return new HitSound { AudioMs = hold.Timing + offset, Clip = effects.TapAudio };
			}
			foreach (var arc in ArcArcManager.Instance.Arcs)
			{
				if (arc.NoInput()) continue;
				AudioClip arcTapClip = effects.SpecialEffectAudios.TryGetValue(arc.Effect ?? "", out var special) ? special : effects.ArcAudio;
				foreach (var arctap in arc.ArcTaps)
				{
					yield return new HitSound { AudioMs = arctap.Timing + offset, Clip = arcTapClip };
				}
				if (arc.IsVariousSizedArctap)
				{
					yield return new HitSound { AudioMs = arc.Timing + offset, Clip = arcTapClip };
					continue;
				}
				// a solid arc sounds when its group starts, not where it continues another arc
				if (!arc.IsVoid && !arc.Designant && (arc.ArcGroup == null || arc.ArcGroup.Count == 0 || arc.ArcGroup[0] == arc))
				{
					yield return new HitSound { AudioMs = arc.Timing + offset, Clip = effects.ArcAudio };
				}
			}
		}

		private static float[] ToStereo(AudioClip clip, int targetRate)
		{
			if (!Loader.TryGetAudioData(clip, out float[] data, out int channels, out int rate) || channels == 0) return null;
			long frames = data.Length / channels;
			long outFrames = (long)(frames * (double)targetRate / rate);
			var result = new float[outFrames * 2];
			for (long i = 0; i < outFrames; i++)
			{
				double src = i * (double)rate / targetRate;
				long a = (long)src;
				double f = src - a;
				long b = Math.Min(a + 1, frames - 1);
				for (int c = 0; c < 2; c++)
				{
					int ch = Math.Min(c, channels - 1);
					result[i * 2 + c] = (float)(data[a * channels + ch] * (1 - f) + data[b * channels + ch] * f);
				}
			}
			return result;
		}

		private static void WriteWav(string path, float[] stereo, int rate)
		{
			using (var stream = new FileStream(path, FileMode.Create))
			using (var writer = new BinaryWriter(stream))
			{
				int dataBytes = stereo.Length * 2;
				writer.Write(Encoding.ASCII.GetBytes("RIFF"));
				writer.Write(36 + dataBytes);
				writer.Write(Encoding.ASCII.GetBytes("WAVE"));
				writer.Write(Encoding.ASCII.GetBytes("fmt "));
				writer.Write(16);
				writer.Write((short)1);
				writer.Write((short)2);
				writer.Write(rate);
				writer.Write(rate * 4);
				writer.Write((short)4);
				writer.Write((short)16);
				writer.Write(Encoding.ASCII.GetBytes("data"));
				writer.Write(dataBytes);
				var buffer = new byte[stereo.Length * 2];
				for (int i = 0; i < stereo.Length; i++)
				{
					short v = (short)Mathf.Clamp(Mathf.RoundToInt(stereo[i] * 32767f), short.MinValue, short.MaxValue);
					buffer[i * 2] = (byte)(v & 0xFF);
					buffer[i * 2 + 1] = (byte)((v >> 8) & 0xFF);
				}
				writer.Write(buffer);
			}
		}

		// ---- overlay (screen-space overlay: not part of the captured image)

		private void ShowOverlay(string text)
		{
			if (overlay == null)
			{
				overlay = OneUi.Canvas("RenderOverlay", transform, 600);
				overlay.GetComponent<GraphicRaycaster>().enabled = false;
				var bar = OneUi.Rect("Bar", overlay.transform, new Vector2(0, 1), new Vector2(1, 1), new Vector2(0, -64), Vector2.zero);
				bar.gameObject.AddComponent<Image>().color = new Color(0, 0, 0, 0.6f);
				overlayText = OneUi.Label(bar, "", 16, Color.white, TextAnchor.MiddleLeft);
				OneUi.Stretch(overlayText.rectTransform, new Vector2(16, 0), new Vector2(-16, 0));
			}
			overlay.SetActive(true);
			overlayText.text = text;
		}

		private void HideOverlay()
		{
			if (overlay != null) overlay.SetActive(false);
		}
	}
}
