using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Arcade.Aff;
using Arcade.Compose.ExternalTools;
using Arcade.Gameplay;
using Arcade.Gameplay.Chart;
using Jint;
using Jint.Native;
using MoonSharp.Interpreter;
using UnityEngine;
using UnityEngine.UI;

namespace Arcade.Compose.OneFeatures
{
	// ---- objects scripts can control. Coordinates are in a 1280x720 space, origin at the center.

	public class SceneObject
	{
		internal RectTransform rect;
		internal Graphic graphic;
		private float x, y, rotation, alpha = 1, r = 1, g = 1, b = 1;

		public float X { get => x; set { x = value; rect.anchoredPosition = new Vector2(x, y); } }
		public float Y { get => y; set { y = value; rect.anchoredPosition = new Vector2(x, y); } }
		public float Width { get => rect.sizeDelta.x; set => rect.sizeDelta = new Vector2(value, rect.sizeDelta.y); }
		public float Height { get => rect.sizeDelta.y; set => rect.sizeDelta = new Vector2(rect.sizeDelta.x, value); }
		public float ScaleX { get => rect.localScale.x; set => rect.localScale = new Vector3(value, rect.localScale.y, 1); }
		public float ScaleY { get => rect.localScale.y; set => rect.localScale = new Vector3(rect.localScale.x, value, 1); }
		public float Rotation { get => rotation; set { rotation = value; rect.localEulerAngles = new Vector3(0, 0, value); } }
		public float Alpha { get => alpha; set { alpha = value; ApplyColor(); } }
		public float R { get => r; set { r = value; ApplyColor(); } }
		public float G { get => g; set { g = value; ApplyColor(); } }
		public float B { get => b; set { b = value; ApplyColor(); } }
		public bool Visible { get => rect.gameObject.activeSelf; set => rect.gameObject.SetActive(value); }
		public int Order { get => rect.GetSiblingIndex(); set => rect.SetSiblingIndex(Mathf.Max(0, value)); }
		// text objects only
		public string Content { get => (graphic as Text)?.text; set { if (graphic is Text t) t.text = value ?? ""; } }
		public int Size { get => (graphic as Text)?.fontSize ?? 0; set { if (graphic is Text t) t.fontSize = value; } }

		private void ApplyColor()
		{
			graphic.color = new Color(r, g, b, Mathf.Clamp01(alpha));
		}
	}

	// Per-frame multipliers; reset to 1 every frame before scripts run.
	public class TrackControl
	{
		public float Alpha = 1, R = 1, G = 1, B = 1;
		internal void Reset() { Alpha = R = G = B = 1; }
	}

	public class AlphaControl
	{
		public float Alpha = 1;
	}

	// Read-only screen info, in the same 720-high, center-origin coordinates as the objects.
	public class SceneInfo
	{
		public float Width = 1280, Height = 720;          // visible area of the gameplay view
		public float JudgeLineY, JudgeLineLeft, JudgeLineRight; // the judgement line (track bottom edge)
	}

	public class SceneScriptEvent
	{
		public int Timing;
		public object[] Params;
		public int TimingGroup;
	}

	// ---- host

	// Custom scenecontrol types: for every scenecontrol(t, <type>, ...) that Arcade-plus doesn't know, a script
	// <type>.lua or <type>.js (project Scenecontrol folder first, then the one next to the executable) is run:
	//   OnLoad(events)       optional, once after the chart loads
	//   OnUpdate(t, events)  every frame, t = chart timing in ms
	public class SceneScriptHost : MonoBehaviour
	{
		public static SceneScriptHost Instance { get; private set; }
		// next to the executable on desktop; in Documents (visible in the Files app) on iOS/Android
		public static string GlobalFolder => Path.Combine(Util.Platform.AppFolders.UserDataRoot, "Scenecontrol");

		// Mobile: keeps GlobalFolder in step with the default scripts bundled in StreamingAssets/Scenecontrol.
		// A hidden manifest remembers the hash of every file as it was installed, so on each start:
		// - a bundled file that was never installed is copied;
		// - an installed file the user has not edited is updated when the bundled version changes;
		// - files the user edited or deleted are left alone.
		private const string BundledManifestName = ".bundled-manifest.json";

		public static void InstallBundledScripts()
		{
			if (!Application.isMobilePlatform) return;
			try
			{
				string source = Path.Combine(Application.streamingAssetsPath, "Scenecontrol");
				if (!Directory.Exists(source)) return;
				Directory.CreateDirectory(GlobalFolder);
				string manifestPath = Path.Combine(GlobalFolder, BundledManifestName);
				var manifest = new Dictionary<string, string>();
				if (File.Exists(manifestPath))
				{
					manifest = Newtonsoft.Json.JsonConvert.DeserializeObject<Dictionary<string, string>>(System.IO.File.ReadAllText(manifestPath)) ?? manifest;
				}
				bool changed = false;
				foreach (var file in Directory.GetFiles(source))
				{
					if (file.EndsWith(".meta")) continue;
					string name = Path.GetFileName(file);
					string target = Path.Combine(GlobalFolder, name);
					string bundledHash = FileHash(file);
					manifest.TryGetValue(name, out string installedHash);
					bool install;
					if (!System.IO.File.Exists(target)) install = installedHash == null; // deleted by the user: keep it deleted
					else install = installedHash != null && installedHash != bundledHash && FileHash(target) == installedHash;
					if (install)
					{
						System.IO.File.Copy(file, target, true);
						manifest[name] = bundledHash;
						changed = true;
					}
					else if (installedHash == null && System.IO.File.Exists(target) && FileHash(target) == bundledHash)
					{
						manifest[name] = bundledHash; // installed by an older build without a manifest
						changed = true;
					}
				}
				if (changed) System.IO.File.WriteAllText(manifestPath, Newtonsoft.Json.JsonConvert.SerializeObject(manifest));
			}
			catch (Exception ex)
			{
				Debug.LogWarning("[scenecontrol] copying bundled scripts failed: " + ex.Message);
			}
		}

		private static string FileHash(string path)
		{
			using (var md5 = System.Security.Cryptography.MD5.Create())
			using (var stream = System.IO.File.OpenRead(path))
			{
				return Convert.ToBase64String(md5.ComputeHash(stream));
			}
		}
		public static string ProjectFolder => AdeProjectManager.Instance?.CurrentProjectFolder == null ? null : Path.Combine(AdeProjectManager.Instance.CurrentProjectFolder, "Scenecontrol");

		private abstract class TypeScript
		{
			public string Type, File;
			public bool Failed;
			public abstract void Load(List<SceneScriptEvent> events);
			public abstract void Update(int t, List<SceneScriptEvent> events);
		}

		private readonly Dictionary<string, TypeScript> scripts = new Dictionary<string, TypeScript>();
		private readonly Dictionary<string, List<SceneScriptEvent>> events = new Dictionary<string, List<SceneScriptEvent>>();
		private readonly List<SceneObject> objects = new List<SceneObject>();
		private readonly Dictionary<string, Sprite> sprites = new Dictionary<string, Sprite>();
		private readonly List<string> errors = new List<string>();
		private List<ArcSceneControl> loadedList;
		private int loadedCount = -1;

		public readonly TrackControl Track = new TrackControl();
		public readonly SceneInfo Scene = new SceneInfo();
		public readonly AlphaControl Background = new AlphaControl(), Score = new AlphaControl(), Combo = new AlphaControl();
		private CanvasGroup backgroundGroup, scoreGroup, comboGroup;
		private RectTransform backgroundLayer, overlayLayer, hudLayer;
		private bool touched;

		public IReadOnlyList<string> Errors => errors;
		public IEnumerable<string> LoadedTypes => scripts.Values.Where(s => !s.Failed).Select(s => $"{s.Type} ({Path.GetFileName(s.File)})");

		private void Awake()
		{
			Instance = this;
		}

		private void Start()
		{
			ArcGameplayManager.Instance.OnChartLoad.AddListener(Reload);
		}

		public void Reload()
		{
			foreach (var o in objects) if (o.rect != null) Destroy(o.rect.gameObject);
			objects.Clear();
			scripts.Clear();
			events.Clear();
			errors.Clear();
			foreach (var s in sprites.Values) { if (s != null) { Destroy(s.texture); Destroy(s); } }
			sprites.Clear();
			loadedList = ArcSceneControlManager.Instance.SceneControls;
			loadedCount = loadedList?.Count ?? 0;
			if (!OnePreferences.Current.SceneControlScripts || loadedList == null) return;

			foreach (var group in loadedList.Where(sc => sc.Type == SceneControlType.Unknown && !string.IsNullOrEmpty(sc.RawType)).GroupBy(sc => sc.RawType))
			{
				events[group.Key] = group.OrderBy(sc => sc.Timing).Select(sc => new SceneScriptEvent
				{
					Timing = sc.Timing,
					TimingGroup = sc.TimingGroup?.Id ?? 0,
					Params = (sc.RawParams ?? new List<IRawAffValue>()).Select(p => p is RawAffInt i ? (object)(double)i.data : p is RawAffFloat f ? (double)f.data : (object)((p as RawAffWord)?.data ?? "")).ToArray(),
				}).ToList();
				string file = FindScript(group.Key);
				if (file == null) continue;
				TypeScript script = file.EndsWith(".lua", StringComparison.OrdinalIgnoreCase) ? (TypeScript)new LuaTypeScript(this) : new JsTypeScript(this);
				script.Type = group.Key;
				script.File = file;
				scripts[group.Key] = script;
				Guard(script, () => script.Load(events[group.Key]));
			}
			if (errors.Count > 0) AdeToast.Instance.Show("scenecontrol 脚本错误:\n" + string.Join("\n", errors.Take(3)));
		}

		private string FindScript(string type)
		{
			foreach (var folder in new[] { ProjectFolder, GlobalFolder })
			{
				if (folder == null) continue;
				foreach (var ext in new[] { ".lua", ".js" })
				{
					string path = Path.Combine(folder, type + ext);
					if (File.Exists(path)) return path;
				}
			}
			return null;
		}

		private void Guard(TypeScript script, Action action)
		{
			if (script.Failed) return;
			try
			{
				action();
			}
			catch (Exception ex)
			{
				script.Failed = true;
				string message = $"{Path.GetFileName(script.File)}: {ExternalToolScripts.Describe(ex)}";
				errors.Add(message);
				Debug.LogWarning("[scenecontrol] " + message);
			}
		}

		private void LateUpdate()
		{
			var gm = ArcGameplayManager.Instance;
			var list = ArcSceneControlManager.Instance.SceneControls;
			if (gm.IsLoaded && (list != loadedList || (list?.Count ?? 0) != loadedCount)) Reload();
			Track.Reset();
			Background.Alpha = Score.Alpha = Combo.Alpha = 1;
			if (gm.IsLoaded && scripts.Count > 0)
			{
				int t = gm.ChartTiming;
				UpdateSceneInfo();
				foreach (var script in scripts.Values)
				{
					if (script.Failed) continue;
					// runs every frame: call directly instead of through Guard, so no closure is allocated
					try
					{
						script.Update(t, events[script.Type]);
					}
					catch (Exception ex)
					{
						script.Failed = true;
						string message = $"{Path.GetFileName(script.File)}: {ExternalToolScripts.Describe(ex)}";
						errors.Add(message);
						Debug.LogWarning("[scenecontrol] " + message);
						AdeToast.Instance.Show("scenecontrol 脚本错误:\n" + message);
					}
				}
				UpdateLayerScale();
			}
			ApplyControls();
		}

		private void ApplyControls()
		{
			bool active = Track.Alpha != 1 || Track.R != 1 || Track.G != 1 || Track.B != 1 || Background.Alpha != 1 || Score.Alpha != 1 || Combo.Alpha != 1;
			if (!active && !touched) return;
			touched = active;
			var sc = ArcSceneControlManager.Instance;
			// ArcSceneControlManager sets these colors every frame, so multiplying here doesn't accumulate
			foreach (var set in new[] { sc.TrackMainRenderers, sc.TrackBorderRenderers, sc.ExtraLaneRenderers, sc.ExtraTrackBorderRenderers, sc.MainLaneDividerRenderers, sc.ExtraLaneDividerRenderers, sc.ExtraLaneCriticalLineRenderers })
			{
				if (set == null) continue;
				foreach (var renderer in set)
				{
					if (renderer == null) continue;
					var c = renderer.color;
					renderer.color = new Color(c.r * Track.R, c.g * Track.G, c.b * Track.B, c.a * Mathf.Clamp01(Track.Alpha));
				}
			}
			Group(ref backgroundGroup, ArcSkinManager.Instance.Background).alpha = Mathf.Clamp01(Background.Alpha);
			Group(ref scoreGroup, ArcScoreManager.Instance.ScoreText).alpha = Mathf.Clamp01(Score.Alpha);
			Group(ref comboGroup, ArcScoreManager.Instance.ComboText).alpha = Mathf.Clamp01(Combo.Alpha);
		}

		private static CanvasGroup Group(ref CanvasGroup group, Graphic graphic)
		{
			if (group == null)
			{
				group = graphic.GetComponent<CanvasGroup>();
				if (group == null) group = graphic.gameObject.AddComponent<CanvasGroup>();
			}
			return group;
		}

		// ---- API for scripts

		public SceneObject CreateSprite(string file, string layer)
		{
			var sprite = LoadSprite(file);
			var obj = NewObject(layer, "Sprite:" + file);
			var image = obj.rect.gameObject.AddComponent<Image>();
			image.raycastTarget = false;
			image.sprite = sprite;
			obj.graphic = image;
			obj.rect.sizeDelta = sprite != null ? new Vector2(sprite.texture.width, sprite.texture.height) : new Vector2(100, 100);
			obj.Alpha = 1;
			return obj;
		}

		public SceneObject CreateRect(string layer)
		{
			var obj = NewObject(layer, "Rect");
			var image = obj.rect.gameObject.AddComponent<Image>();
			image.raycastTarget = false;
			obj.graphic = image;
			obj.rect.sizeDelta = new Vector2(1280, 720);
			obj.Alpha = 1;
			return obj;
		}

		public SceneObject CreateText(string content, string layer)
		{
			var obj = NewObject(layer, "Text");
			var text = obj.rect.gameObject.AddComponent<Text>();
			text.font = ArcScoreManager.Instance.ComboText.font;
			text.fontSize = 36;
			text.alignment = TextAnchor.MiddleCenter;
			text.horizontalOverflow = HorizontalWrapMode.Overflow;
			text.verticalOverflow = VerticalWrapMode.Overflow;
			text.raycastTarget = false;
			text.text = content ?? "";
			obj.graphic = text;
			obj.rect.sizeDelta = new Vector2(1280, 100);
			obj.Alpha = 1;
			return obj;
		}

		public static float Progress(float t, float start, float duration)
		{
			if (duration <= 0) return t >= start ? 1 : 0;
			return Mathf.Clamp01((t - start) / duration);
		}

		private SceneObject NewObject(string layer, string name)
		{
			var parent = Layer(layer);
			var rect = OneUi.Rect(name, parent);
			rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
			rect.pivot = new Vector2(0.5f, 0.5f);
			var obj = new SceneObject { rect = rect };
			objects.Add(obj);
			return obj;
		}

		private Sprite LoadSprite(string file)
		{
			if (string.IsNullOrEmpty(file)) return null;
			if (sprites.TryGetValue(file, out var cached)) return cached;
			Sprite sprite = null;
			foreach (var folder in new[] { ProjectFolder, GlobalFolder })
			{
				if (folder == null) continue;
				string path = Path.Combine(folder, file);
				if (!File.Exists(path)) continue;
				var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
				texture.LoadImage(File.ReadAllBytes(path));
				texture.wrapMode = TextureWrapMode.Clamp;
				sprite = Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height), new Vector2(0.5f, 0.5f));
				break;
			}
			if (sprite == null) throw new ScriptRuntimeException($"找不到图片 {file}");
			sprites[file] = sprite;
			return sprite;
		}

		private RectTransform Layer(string name)
		{
			switch ((name ?? "overlay").ToLowerInvariant())
			{
				case "background":
					if (backgroundLayer == null)
					{
						var background = ArcSkinManager.Instance.Background.rectTransform;
						backgroundLayer = Container("SceneScriptBackground", background.parent);
						backgroundLayer.SetSiblingIndex(background.GetSiblingIndex() + 1);
					}
					return backgroundLayer;
				case "hud":
					if (hudLayer == null)
					{
						hudLayer = Container("SceneScriptHud", ArcScoreManager.Instance.ComboText.canvas.rootCanvas.transform);
					}
					return hudLayer;
				default:
					if (overlayLayer == null)
					{
						var backgroundCanvas = ArcSkinManager.Instance.Background.canvas.rootCanvas;
						var camera = ArcadeComposeManager.Instance.GameplayCamera;
						var go = new GameObject("SceneScriptOverlayCanvas", typeof(RectTransform));
						go.layer = backgroundCanvas.gameObject.layer;
						go.transform.SetParent(transform, false);
						var canvas = go.AddComponent<Canvas>();
						canvas.renderMode = RenderMode.ScreenSpaceCamera;
						canvas.worldCamera = camera;
						canvas.planeDistance = camera.nearClipPlane + 0.05f;
						// in front of the track sprites, whatever sorting layer they use
						var layers = SortingLayer.layers;
						if (layers.Length > 0) canvas.sortingLayerID = layers[layers.Length - 1].id;
						canvas.sortingOrder = 32000;
						overlayLayer = Container("SceneScriptOverlay", go.transform);
					}
					return overlayLayer;
			}
		}

		private static RectTransform Container(string name, Transform parent)
		{
			var rect = OneUi.Rect(name, parent);
			rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
			rect.pivot = new Vector2(0.5f, 0.5f);
			rect.sizeDelta = new Vector2(1280, 720);
			rect.gameObject.layer = parent.gameObject.layer;
			return rect;
		}

		private void UpdateSceneInfo()
		{
			var camera = ArcadeComposeManager.Instance.GameplayCamera;
			float aspect = camera.pixelHeight > 0 ? (float)camera.pixelWidth / camera.pixelHeight : 16f / 9f;
			Scene.Height = 720;
			Scene.Width = 720 * aspect;
			Vector3 left = camera.WorldToViewportPoint(new Vector3(8.5f, 0, 0));
			Vector3 right = camera.WorldToViewportPoint(new Vector3(-8.5f, 0, 0));
			Scene.JudgeLineY = (left.y - 0.5f) * 720;
			Scene.JudgeLineLeft = (left.x - 0.5f) * Scene.Width;
			Scene.JudgeLineRight = (right.x - 0.5f) * Scene.Width;
			if (Scene.JudgeLineLeft > Scene.JudgeLineRight)
			{
				float swap = Scene.JudgeLineLeft; Scene.JudgeLineLeft = Scene.JudgeLineRight; Scene.JudgeLineRight = swap;
			}
		}

		// containers are 1280x720; scale them to the height of whatever they sit in
		private void UpdateLayerScale()
		{
			foreach (var layer in new[] { backgroundLayer, overlayLayer, hudLayer })
			{
				if (layer == null) continue;
				var parent = layer.parent as RectTransform;
				if (parent == null) continue;
				float scale = parent.rect.height / 720f;
				if (scale > 0) layer.localScale = new Vector3(scale, scale, 1);
			}
		}

		// ---- engines

		private class LuaTypeScript : TypeScript
		{
			private readonly SceneScriptHost host;
			private Script script;
			private Table eventTable;
			private DynValue update;
			public LuaTypeScript(SceneScriptHost host) { this.host = host; }

			public override void Load(List<SceneScriptEvent> events)
			{
				UserData.RegistrationPolicy = MoonSharp.Interpreter.Interop.InteropRegistrationPolicy.Automatic;
				script = new Script(CoreModules.Preset_Default);
				script.Options.DebugPrint = s => Debug.Log($"[scenecontrol {Type}] {s}");
				var g = script.Globals;
				g["CreateSprite"] = (Func<string, string, SceneObject>)host.CreateSprite;
				g["CreateText"] = (Func<string, string, SceneObject>)host.CreateText;
				g["CreateRect"] = (Func<string, SceneObject>)host.CreateRect;
				g["Progress"] = (Func<float, float, float, float>)Progress;
				g["Track"] = host.Track;
				g["Scene"] = host.Scene;
				g["Background"] = host.Background;
				g["Score"] = host.Score;
				g["Combo"] = host.Combo;
				g["Ease"] = UserData.CreateStatic(typeof(ExternalTools.Api.Ease));
				g["Flat"] = UserData.CreateStatic(typeof(ExternalTools.Api.Flat));
				script.DoString(System.IO.File.ReadAllText(File, Encoding.UTF8), null, Path.GetFileName(File));
				eventTable = new Table(script);
				int i = 1;
				foreach (var e in events)
				{
					var item = new Table(script);
					item["Timing"] = e.Timing;
					item["TimingGroup"] = e.TimingGroup;
					var parameters = new Table(script);
					int k = 1;
					foreach (var p in e.Params) parameters[k++] = p;
					item["Params"] = parameters;
					eventTable[i++] = item;
				}
				update = script.Globals.Get("OnUpdate");
				if (update.Type != DataType.Function) throw new ScriptRuntimeException("缺少 OnUpdate(t, events) 函数");
				var load = script.Globals.Get("OnLoad");
				if (load.Type == DataType.Function) script.Call(load, eventTable);
			}

			public override void Update(int t, List<SceneScriptEvent> events)
			{
				script.Call(update, t, eventTable);
			}
		}

		private class JsTypeScript : TypeScript
		{
			private readonly SceneScriptHost host;
			private Engine engine;
			private JsValue eventArray;
			public JsTypeScript(SceneScriptHost host) { this.host = host; }

			public override void Load(List<SceneScriptEvent> events)
			{
				engine = new Engine(options => options.TimeoutInterval(TimeSpan.FromSeconds(2)));
				engine.SetValue("CreateSprite", new Func<string, string, SceneObject>(host.CreateSprite));
				engine.SetValue("CreateText", new Func<string, string, SceneObject>(host.CreateText));
				engine.SetValue("CreateRect", new Func<string, SceneObject>(host.CreateRect));
				engine.SetValue("Progress", new Func<float, float, float, float>(Progress));
				engine.SetValue("Track", host.Track);
				engine.SetValue("Scene", host.Scene);
				engine.SetValue("Background", host.Background);
				engine.SetValue("Score", host.Score);
				engine.SetValue("Combo", host.Combo);
				engine.SetValue("Ease", Jint.Runtime.Interop.TypeReference.CreateTypeReference(engine, typeof(ExternalTools.Api.Ease)));
				engine.SetValue("Flat", Jint.Runtime.Interop.TypeReference.CreateTypeReference(engine, typeof(ExternalTools.Api.Flat)));
				engine.SetValue("print", new Action<object>(s => Debug.Log($"[scenecontrol {Type}] {s}")));
				engine.Execute(System.IO.File.ReadAllText(File, Encoding.UTF8), Path.GetFileName(File));
				eventArray = engine.Evaluate("[]");
				var array = (Jint.Native.JsArray)eventArray;
				foreach (var e in events)
				{
					var item = engine.Evaluate("({})").AsObject();
					item.Set("Timing", e.Timing);
					item.Set("TimingGroup", e.TimingGroup);
					item.Set("Params", new Jint.Native.JsArray(engine, e.Params.Select(p => p is double d ? (JsValue)d : (JsValue)(p?.ToString() ?? "")).ToArray()));
					array.Push(item);
				}
				if (!(engine.GetValue("OnUpdate") is Jint.Native.Function.Function)) throw new ScriptRuntimeException("缺少 OnUpdate(t, events) 函数");
				if (engine.GetValue("OnLoad") is Jint.Native.Function.Function) engine.Invoke("OnLoad", eventArray);
			}

			public override void Update(int t, List<SceneScriptEvent> events)
			{
				engine.Invoke("OnUpdate", t, eventArray);
			}
		}
	}
}
