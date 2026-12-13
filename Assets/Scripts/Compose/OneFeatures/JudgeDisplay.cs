using System;
using System.Collections.Generic;
using System.IO;
using Arcade.Gameplay;
using Arcade.Gameplay.Judge;
using UnityEngine;
using UnityEngine.UI;

namespace Arcade.Compose.OneFeatures
{
	// Judgement text (PURE / FAR / LOST, and EARLY / LATE for FAR) over the notes in the gameplay view.
	// Shows whatever ArcJudgement reports: today that is auto play (every note PURE); a playtest source with
	// real input judging would feed FAR / LOST and offsets through the same path.
	//
	// Skin (optional), in Skin/Playfield/Judge/ — the same files as the ArcadeJudgeText add-on:
	//   Pure.png / Far.png / Lost.png   images (hit_pure.png etc. also accepted); a missing one is drawn as text
	//   judge.json                      tuning, see JudgeConfig
	public class JudgeDisplay : MonoBehaviour
	{
		public static JudgeDisplay Instance { get; private set; }

		// Defaults reproduce ArcadeZero YutMOD 2.5's "Pure Judge" particle
		[Serializable]
		public class JudgeConfig
		{
			public bool enabled = true;
			// 0.3 measured from a YutMOD 2.5 capture: the 114x108 hit_pure quad is ~0.3 of a lane's width at the
			// judge line (the old 0.4 was too big, and the particle's 0.075-of-view clamp came out ~1.6x too small here)
			public float width = 0.3f;    // > 0: label size as a fraction of a lane's width where it appears
			public float size = 0.11f;    // used when width <= 0: label size as a fraction of the view height
			public float life = 1.0f;     // seconds
			public float fadeEnd = 0.72f; // alpha 1 -> 0 over this fraction of the life
			public float speed = 2.0f;    // rise speed (world units per second at the start)
			public bool tap = true;
			public bool arctap = true;
			public bool hold = true;      // one label per hold tick
			public bool arc = true;       // one label per arc tick
			public int maxLabels = 96;
			public bool preview = false;  // cycle PURE / FAR / LOST on the lanes, for checking a skin
		}

		private static readonly string[] Names = { "Pure", "Far", "Lost" };
		private static readonly string[] Words = { "PURE", "FAR", "LOST" };
		private static readonly Color[] WordColors =
		{
			new Color(0.80f, 0.92f, 1f),
			new Color(1f, 0.80f, 0.38f),
			new Color(0.86f, 0.42f, 0.48f),
		};
		private static readonly Color EarlyColor = new Color(0.55f, 0.78f, 1f);
		private static readonly Color LateColor = new Color(1f, 0.55f, 0.55f);

		// YutMOD velocity over lifetime: world up, and toward the player, over the normalised life
		private static readonly AnimationCurve RiseCurve = new AnimationCurve(
			new Keyframe(0f, 1f, 0f, 0f),
			new Keyframe(0.30584803f, 0.36662585f, -1.4673377f, -1.4673377f),
			new Keyframe(1f, 0f, 0f, 0f));
		private static readonly AnimationCurve DriftCurve = new AnimationCurve(
			new Keyframe(0.0048065186f, 0.02702713f, 0f, 0f),
			new Keyframe(1f, 0f, 0f, 0f));

		private class Label
		{
			public RectTransform Rect;
			public Image Image;
			public Text Word;
			public Text Timing;
			public Vector3 World;
			public float Age;
			public bool Active;
			public bool UsesImage;
		}

		private JudgeConfig config = new JudgeConfig();
		private readonly Sprite[] sprites = new Sprite[3];
		private readonly List<UnityEngine.Object> owned = new List<UnityEngine.Object>();
		private readonly List<Label> labels = new List<Label>();
		private object loadedSkinData;
		private Canvas hostCanvas;
		private RectTransform layer;
		private Camera gameplayCamera;
		private Font font;
		private bool addOnPresent;
		private float previewTimer;

		private void Awake()
		{
			Instance = this;
		}

		private void OnEnable()
		{
			ArcJudgement.Judged += OnJudged;
			ArcJudgement.Cleared += HideAll;
		}

		private void OnDisable()
		{
			ArcJudgement.Judged -= OnJudged;
			ArcJudgement.Cleared -= HideAll;
		}

		private void OnDestroy()
		{
			FreeOwned();
		}

		private bool Enabled => OnePreferences.Current.JudgeDisplay != JudgeDisplayMode.Off && config.enabled && !addOnPresent;

		private void LateUpdate()
		{
			var effects = ArcEffectManager.Instance;
			if (effects == null || effects.EffectPlane == null || effects.EffectPlane.ReferenceCamera == null) return;
			gameplayCamera = effects.EffectPlane.ReferenceCamera;
			ReloadIfSkinChanged();
			if (!EnsureLayer()) return;

			if (config.preview && Enabled)
			{
				previewTimer += Time.deltaTime;
				if (previewTimer >= config.life + 0.15f)
				{
					previewTimer = 0;
					float[] lanes = ArcTapNoteManager.Instance.Lanes;
					float y = ArcAlgorithm.ArcYToWorld(0.1f);
					Show(new Vector3(lanes[1], y, 0), JudgeResult.Pure, 0);
					Show(new Vector3(lanes[2], y, 0), JudgeResult.Far, -60);
					Show(new Vector3(lanes[3], y, 0), JudgeResult.Far, 70);
					Show(new Vector3(lanes[4], y, 0), JudgeResult.Lost, 0);
				}
			}
			Animate(Time.deltaTime);
		}

		private void OnJudged(JudgeEvent judgement)
		{
			if (!Enabled || gameplayCamera == null || layer == null) return;
			switch (judgement.Kind)
			{
				case JudgeNoteKind.Tap: if (!config.tap) return; break;
				case JudgeNoteKind.ArcTap: if (!config.arctap) return; break;
				case JudgeNoteKind.Hold: if (!config.hold) return; break;
				case JudgeNoteKind.Arc: if (!config.arc) return; break;
			}
			Show(judgement.WorldPosition, judgement.Result, judgement.Offset);
		}

		public void Show(Vector3 worldPosition, JudgeResult result, int offset)
		{
			if (layer == null || gameplayCamera == null) return;
			var label = GetLabel();
			int index = (int)result;
			var sprite = OnePreferences.Current.JudgeDisplay == JudgeDisplayMode.Skin ? sprites[index] : null;
			label.UsesImage = sprite != null;
			label.Image.sprite = sprite;
			label.World = worldPosition;
			label.Age = 0;
			label.Active = true;
			label.Rect.SetAsLastSibling();

			float side = LocalHeight(worldPosition);
			label.Word.gameObject.SetActive(!label.UsesImage);
			if (!label.UsesImage)
			{
				label.Word.text = Words[index];
				label.Word.color = WordColors[index];
				label.Word.fontSize = Mathf.Max(8, Mathf.RoundToInt(side * 0.3f));
			}
			bool timing = OnePreferences.Current.JudgeEarlyLate && result == JudgeResult.Far && offset != 0;
			label.Timing.gameObject.SetActive(timing);
			if (timing)
			{
				label.Timing.text = offset < 0 ? "EARLY" : "LATE";
				label.Timing.color = offset < 0 ? EarlyColor : LateColor;
				label.Timing.fontSize = Mathf.Max(7, Mathf.RoundToInt(side * 0.16f));
			}
			Place(label);
		}

		private void HideAll()
		{
			foreach (var label in labels)
			{
				label.Active = false;
				label.Rect.gameObject.SetActive(false);
			}
		}

		private Label GetLabel()
		{
			Label oldest = null;
			foreach (var l in labels)
			{
				if (!l.Active) return l;
				if (oldest == null || l.Age > oldest.Age) oldest = l;
			}
			if (labels.Count >= Mathf.Max(1, config.maxLabels)) return oldest;

			var rect = OneUi.Rect("Judge", layer, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
			rect.gameObject.layer = layer.gameObject.layer;
			var image = rect.gameObject.AddComponent<Image>();
			image.raycastTarget = false;
			image.preserveAspect = false; // YutMOD's particle quads are square; the texture is stretched onto them
			var label = new Label { Rect = rect, Image = image };
			label.Word = MakeText(rect, Vector2.zero, Vector2.one);
			// EARLY / LATE just above the word, Arcaea style (the word sits in the middle band of the square)
			label.Timing = MakeText(rect, new Vector2(0, 0.62f), new Vector2(1, 0.82f));
			labels.Add(label);
			return label;
		}

		private Text MakeText(RectTransform parent, Vector2 anchorMin, Vector2 anchorMax)
		{
			var rect = OneUi.Rect("Text", parent, anchorMin, anchorMax, new Vector2(-200, 0), new Vector2(200, 0));
			rect.gameObject.layer = parent.gameObject.layer;
			var text = rect.gameObject.AddComponent<Text>();
			text.font = font != null ? font : OneUi.Font;
			text.fontStyle = FontStyle.Bold;
			text.alignment = TextAnchor.MiddleCenter;
			text.horizontalOverflow = HorizontalWrapMode.Overflow;
			text.verticalOverflow = VerticalWrapMode.Overflow;
			text.raycastTarget = false;
			var outline = rect.gameObject.AddComponent<Outline>();
			outline.effectColor = new Color(0.08f, 0.04f, 0.16f, 0.75f);
			return text;
		}

		private void Animate(float deltaTime)
		{
			foreach (var label in labels)
			{
				if (!label.Active) continue;
				label.Age += deltaTime;
				if (label.Age >= config.life)
				{
					label.Active = false;
					label.Rect.gameObject.SetActive(false);
					continue;
				}
				float n = label.Age / Mathf.Max(0.01f, config.life);
				label.World += new Vector3(0, RiseCurve.Evaluate(n) * config.speed, -DriftCurve.Evaluate(n)) * deltaTime;
				Place(label);
			}
		}

		private const float LaneWidth = 4.25f; // world units between lane centres

		// Position and side of a label for a point in the gameplay world, in the layer's units.
		// The side follows the projected lane width there, so the label keeps its size relative to the lanes
		// whatever the camera, screen or render resolution.
		private bool Measure(Vector3 world, out Vector2 local, out float side)
		{
			side = 0;
			local = Vector2.zero;
			Vector3 screen = gameplayCamera.WorldToScreenPoint(world);
			if (screen.z <= 0) return false;
			Camera uiCamera = hostCanvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : hostCanvas.worldCamera;
			if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(layer, screen, uiCamera, out local)) return false;
			Vector2 a, b;
			bool ok;
			if (config.width > 0)
			{
				Vector3 half = new Vector3(LaneWidth / 2, 0, 0);
				ok = RectTransformUtility.ScreenPointToLocalPointInRectangle(layer, gameplayCamera.WorldToScreenPoint(world - half), uiCamera, out a)
					& RectTransformUtility.ScreenPointToLocalPointInRectangle(layer, gameplayCamera.WorldToScreenPoint(world + half), uiCamera, out b);
				side = Mathf.Abs(b.x - a.x) * config.width;
			}
			else
			{
				a = local;
				ok = RectTransformUtility.ScreenPointToLocalPointInRectangle(layer, screen + new Vector3(0, config.size * gameplayCamera.pixelHeight, 0), uiCamera, out b);
				side = b.y - a.y;
			}
			return ok && side > 1;
		}

		private float LocalHeight(Vector3 world)
		{
			return Measure(world, out _, out float side) ? side : 40;
		}

		private void Place(Label label)
		{
			if (!Measure(label.World, out Vector2 local, out float side))
			{
				label.Rect.gameObject.SetActive(false);
				return;
			}
			if (!label.Rect.gameObject.activeSelf) label.Rect.gameObject.SetActive(true);
			label.Rect.anchoredPosition = local;
			label.Rect.sizeDelta = new Vector2(side, side);
			label.Image.enabled = label.UsesImage;
			float n = label.Age / Mathf.Max(0.01f, config.life);
			float alpha = config.fadeEnd > 0 ? Mathf.Clamp01(1f - n / config.fadeEnd) : 1f;
			if (label.UsesImage) SetAlpha(label.Image, alpha);
			else SetAlpha(label.Word, alpha);
			if (label.Timing.gameObject.activeSelf) SetAlpha(label.Timing, alpha);
		}

		private static void SetAlpha(Graphic graphic, float alpha)
		{
			var color = graphic.color;
			if (Mathf.Approximately(color.a, alpha)) return;
			color.a = alpha;
			graphic.color = color;
		}

		// Labels live in the gameplay HUD canvas (the one holding the combo number), so the gameplay camera
		// renders them with the rest of the HUD.
		private bool EnsureLayer()
		{
			if (layer != null) return true;
			var score = ArcScoreManager.Instance;
			if (score == null || score.ComboText == null || score.ComboText.canvas == null) return false;
			hostCanvas = score.ComboText.canvas.rootCanvas;
			font = score.ComboText.font;
			layer = OneUi.Rect("JudgeLayer", hostCanvas.transform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
			layer.gameObject.layer = hostCanvas.gameObject.layer;
			layer.SetAsLastSibling();
			return true;
		}

		private void ReloadIfSkinChanged()
		{
			var host = AdeSkinHost.Instance;
			if (host == null || host.skinData == null || ReferenceEquals(host.skinData, loadedSkinData)) return;
			loadedSkinData = host.skinData;
			// the Windows add-on draws the same labels; never show both
			addOnPresent = GameObject.Find("ArcadeJudgeText") != null;
			FreeOwned();
			config = new JudgeConfig();
			string folder = Path.Combine(host.SkinFolderPath, "Playfield", "Judge");
			if (!Directory.Exists(folder)) return;
			try
			{
				string configPath = Path.Combine(folder, "judge.json");
				if (File.Exists(configPath)) JsonUtility.FromJsonOverwrite(File.ReadAllText(configPath), config);
			}
			catch (Exception ex)
			{
				Debug.LogWarning($"[judge] judge.json ignored: {ex.Message}");
			}
			for (int i = 0; i < sprites.Length; i++)
			{
				sprites[i] = LoadSprite(Path.Combine(folder, Names[i] + ".png")) ?? LoadSprite(Path.Combine(folder, "hit_" + Names[i].ToLowerInvariant() + ".png"));
			}
		}

		private Sprite LoadSprite(string path)
		{
			if (!File.Exists(path)) return null;
			try
			{
				var texture = new Texture2D(2, 2, TextureFormat.RGBA32, true);
				if (!ImageConversion.LoadImage(texture, File.ReadAllBytes(path)))
				{
					Destroy(texture);
					return null;
				}
				texture.wrapMode = TextureWrapMode.Clamp;
				texture.filterMode = FilterMode.Trilinear;
				var sprite = Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height), new Vector2(0.5f, 0.5f));
				owned.Add(texture);
				owned.Add(sprite);
				return sprite;
			}
			catch (Exception ex)
			{
				Debug.LogWarning($"[judge] cannot load {path}: {ex.Message}");
				return null;
			}
		}

		private void FreeOwned()
		{
			foreach (var label in labels)
			{
				label.Active = false;
				if (label.Image != null) label.Image.sprite = null;
				if (label.Rect != null) label.Rect.gameObject.SetActive(false);
			}
			foreach (var o in owned) if (o != null) Destroy(o);
			owned.Clear();
			for (int i = 0; i < sprites.Length; i++) sprites[i] = null;
		}
	}
}
