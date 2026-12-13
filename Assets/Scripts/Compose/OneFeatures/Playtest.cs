using System.Collections.Generic;
using System.Globalization;
using Arcade.Compose.Mobile;
using Arcade.Gameplay;
using Arcade.Gameplay.Judge;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.EnhancedTouch;
using UnityEngine.UI;
using ETouch = UnityEngine.InputSystem.EnhancedTouch.Touch;
using ETouchPhase = UnityEngine.InputSystem.TouchPhase;

namespace Arcade.Compose.OneFeatures
{
	// Playtest mode: the chart is played for real (touch, mouse, lane keys) and judged like Arcaea,
	// next to the normal play view (auto play). The top-left play button asks which one to start.
	// Judging lives in Gameplay/Judge/ArcPlaytestJudge; this class runs the session: input, pause menu, results.
	public class Playtest : MonoBehaviour
	{
		public static Playtest Instance { get; private set; }
		public static bool Active => Instance != null && Instance.state != State.Off;

		private enum State { Off, Playing, Paused, Results }

		private const int LeadIn = 1500;       // ms of chart before the start point
		private const int EndAfterLastNote = 1200;
		private const int MouseId = 1_000_000;
		private const int KeyIdBase = 2_000_000;

		private State state = State.Off;
		private ArcPlaytestJudge judge;
		private int startTiming;
		private int returnAudioTiming;
		private bool savedAuto;
		private bool touchInputWasEnabled, operationsWereEnabled, oneFeaturesWereEnabled;
		private GameObject overlay;
		private readonly List<PlaytestPointer> pointers = new List<PlaytestPointer>();
		private readonly Key[] laneKeys = new Key[4];

		// touch feedback, as in Arcaea: the touched lane lights up and fades out; a finger in the air
		// draws a line across the track at its height (up to the sky line)
		private const float LaneFadeSeconds = 0.15f;
		private const float LaneFeedbackMaxY = 3.25f;  // world y: above this a finger no longer lights a lane
		private const float FloatLineMinY = 2.125f;    // world y: below this no height line
		private const float SkyLineY = 5.5f;
		private const float FloatLineAlpha = 0.55f;
		private SpriteRenderer[] laneHits;
		private float laneHitAlpha;
		private readonly float[] laneLevel = new float[6];
		private readonly bool[] laneTouched = new bool[6];
		private readonly List<SpriteRenderer> floatLines = new List<SpriteRenderer>();
		private readonly List<PlaytestFingerInfo> fingerInfo = new List<PlaytestFingerInfo>();

		private void Awake()
		{
			Instance = this;
#if ARCADE_TEST
			ArcJudgement.Judged += j => { if (Active) Debug.Log($"[playtest] {j.Kind} {j.Timing} {j.Result} {j.Offset:+0;-0;0} @ {ArcGameplayManager.Instance.ChartTiming} fingers={pointers.Count}"); };
#endif
		}

		// ArcadeComposeManager.OnPauseClicked: true when handled here
		public static bool HandlePlayButton()
		{
			if (Instance == null) return false;
			if (Active)
			{
				// the pause button itself is read from the touches (see CheckPauseButton)
				return true;
			}
			if (!ArcadeComposeManager.Instance.IsEditorMode) return false;
			Instance.ShowChooser();
			return true;
		}

		private static bool ChartReady()
		{
			return AdeProjectManager.Instance.CurrentProjectMetadata != null && ArcGameplayManager.Instance.IsLoaded;
		}

		// ---- the play button dialog ----

		private void ShowChooser()
		{
			if (!ChartReady())
			{
				AdeToast.Instance.Show("请先加载谱面");
				return;
			}
			var body = OpenOverlay("播放", new Vector2(460, 330));
			var column = OneUi.ScrollColumn(body, 10, new RectOffset(20, 20, 16, 16));
			ChooserButton(column, "预览播放（自动，原本的播放）", () => { CloseOverlay(); ArcGameplayManager.Instance.ResetJudge(); ArcadeComposeManager.Instance.Play(); }, false);
			ChooserButton(column, "试玩：从当前位置开始", () => { CloseOverlay(); Begin(false); }, true);
			ChooserButton(column, "试玩：从头开始", () => { CloseOverlay(); Begin(true); }, true);
			OneUi.Paragraph(column, $"试玩会实际判定：触控，或鼠标左键 + 键盘 {KeysLabel()} 对应四条轨道。Esc 或左上角按钮暂停。播放热键仍是预览播放。", 12, OneUi.MutedTextColor);
			ChooserButton(column, "取消", CloseOverlay, false);
		}

		private static void ChooserButton(RectTransform column, string label, System.Action onClick, bool primary)
		{
			var row = OneUi.Row(column, 40);
			var button = OneUi.Button(row, label, onClick, primary);
			OneUi.Size(button, 0, 40, 1);
		}

		private static string KeysLabel()
		{
			string keys = OnePreferences.Current.PlaytestKeys;
			if (string.IsNullOrEmpty(keys)) return "D F J K";
			return string.Join(" ", keys.ToUpperInvariant().ToCharArray());
		}

		private RectTransform OpenOverlay(string title, Vector2 size)
		{
			CloseOverlay();
			overlay = OneUi.Canvas("PlaytestOverlay", transform, 540);
			return OneUi.Dialog(overlay, title, size, out _, out _);
		}

		private void CloseOverlay()
		{
			if (overlay != null) Destroy(overlay);
			overlay = null;
		}

		// ---- session ----

		private void Begin(bool fromStart)
		{
			if (!ChartReady()) return;
			var gameplay = ArcGameplayManager.Instance;
			var compose = ArcadeComposeManager.Instance;
			if (state == State.Off)
			{
				returnAudioTiming = gameplay.AudioTiming;
				startTiming = fromStart ? 0 : gameplay.ChartTiming;
				savedAuto = gameplay.Auto;
				SuspendEditor();
			}
			LoadKeys();
			gameplay.Auto = false;
			MenuTouch(false);
			judge = new ArcPlaytestJudge();
			ArcJudgement.LiveSource = judge;
			gameplay.ChartTiming = startTiming - LeadIn;
			judge.Begin(compose.GameplayCamera, startTiming);
			if (compose.IsEditorMode) compose.Play();
			else gameplay.Play();
			state = State.Playing;
			Debug.Log($"[playtest] start at {startTiming} ms, {judge.TotalNotes} notes");
		}

		private void SuspendEditor()
		{
			AdeInputManager.SuppressHotkeys = true;
			var touch = AdeTouchInput.Instance;
			touchInputWasEnabled = touch != null && touch.enabled;
			if (touch != null) touch.enabled = false;
			var operations = AdeOperationManager.Instance;
			operationsWereEnabled = operations != null && operations.enabled;
			if (operations != null)
			{
				operations.CancelOngoingOperation();
				operations.enabled = false;
			}
			var one = AdeOneFeatures.Instance;
			oneFeaturesWereEnabled = one != null && one.enabled;
			if (one != null) one.enabled = false;
			if (OneSettingsPanel.Instance != null && OneSettingsPanel.Instance.IsOpen) OneSettingsPanel.Instance.Toggle();
		}

		private void ResumeEditor()
		{
			AdeInputManager.SuppressHotkeys = false;
			if (AdeTouchInput.Instance != null && touchInputWasEnabled) AdeTouchInput.Instance.enabled = true;
			if (AdeOperationManager.Instance != null && operationsWereEnabled) AdeOperationManager.Instance.enabled = true;
			if (AdeOneFeatures.Instance != null && oneFeaturesWereEnabled) AdeOneFeatures.Instance.enabled = true;
		}

		private void LoadKeys()
		{
			string keys = OnePreferences.Current.PlaytestKeys;
			if (string.IsNullOrEmpty(keys) || keys.Length < 4) keys = "DFJK";
			for (int i = 0; i < 4; i++)
			{
				laneKeys[i] = Key.None;
				char c = char.ToUpperInvariant(keys[i]);
				if (System.Enum.TryParse(c.ToString(), out Key key)) laneKeys[i] = key;
				else if (c >= '0' && c <= '9' && System.Enum.TryParse("Digit" + c, out Key digit)) laneKeys[i] = digit;
			}
		}

		private void StopAudio()
		{
			var gameplay = ArcGameplayManager.Instance;
			// not gameplay.Pause(): that resets every note's judged state
			ArcAudioManager.Instance.Pause();
			gameplay.IsPlaying = false;
		}

		private void Pause()
		{
			if (state != State.Playing) return;
			StopAudio();
			state = State.Paused;
			MenuTouch(true);
			ClearFeedback();
			var body = OpenOverlay("试玩已暂停", new Vector2(420, 300));
			var column = OneUi.ScrollColumn(body, 10, new RectOffset(20, 20, 16, 16));
			OneUi.Paragraph(column, $"分数 {judge.Score:D8}　PURE {ArcJudgement.Pure}　FAR {ArcJudgement.Far}　LOST {ArcJudgement.Lost}", 14);
			ChooserButton(column, "继续", Resume, true);
			ChooserButton(column, "重新开始", Restart, false);
			ChooserButton(column, "结束试玩", Exit, false);
		}

		private void Resume()
		{
			if (state != State.Paused) return;
			CloseOverlay();
			MenuTouch(false);
			state = State.Playing;
			ArcGameplayManager.Instance.Play();
		}

		private void Restart()
		{
			CloseOverlay();
			StopAudio();
			judge?.End();
			Begin(false);
		}

		private void Exit()
		{
			CloseOverlay();
			if (state == State.Off) return;
			StopAudio();
			judge?.End();
			judge = null;
			ArcJudgement.LiveSource = null;
			ArcJudgement.Clear();
			var gameplay = ArcGameplayManager.Instance;
			gameplay.Auto = savedAuto;
			state = State.Off;
			ClearFeedback();
			ResumeEditor();
			var compose = ArcadeComposeManager.Instance;
			if (!compose.IsEditorMode) compose.Pause();
			else gameplay.ResetJudge();
			gameplay.AudioTiming = returnAudioTiming;
			Debug.Log("[playtest] end");
		}

		private void ShowResults()
		{
			if (state != State.Playing) return;
			StopAudio();
			state = State.Results;
			MenuTouch(true);
			ClearFeedback();
			int score = judge.Score;
			var body = OpenOverlay("试玩结果", new Vector2(460, 400));
			var column = OneUi.ScrollColumn(body, 8, new RectOffset(24, 24, 16, 16));
			var scoreText = OneUi.Paragraph(column, score.ToString("D8", CultureInfo.InvariantCulture) + "　" + Grade(score), 30, OneUi.HeaderColor);
			scoreText.fontStyle = FontStyle.Bold;
			string clear = judge.TotalNotes == 0 ? "" : ArcJudgement.IsPureMemory ? "PURE MEMORY" : ArcJudgement.IsFullRecall ? "FULL RECALL" : "";
			if (clear.Length > 0) OneUi.Paragraph(column, clear, 18, OneUi.PrimaryColor).fontStyle = FontStyle.Bold;
			OneUi.Paragraph(column, $"PURE　{ArcJudgement.Pure}（+{ArcJudgement.MaxPure}）\nFAR　{ArcJudgement.Far}\nLOST　{ArcJudgement.Lost}", 16);
			OneUi.Paragraph(column, $"EARLY {ArcJudgement.Early}　LATE {ArcJudgement.Late}　最大连击 {judge.MaxCombo} / {judge.TotalNotes}", 13, OneUi.MutedTextColor);
			if (startTiming > 0) OneUi.Paragraph(column, $"从 {startTiming} ms 开始，只计算之后的物件。", 12, OneUi.MutedTextColor);
			ChooserButton(column, "重新试玩", Restart, true);
			ChooserButton(column, "返回编辑", Exit, false);
		}

		private static string Grade(int score)
		{
			if (score >= 9_900_000) return "EX+";
			if (score >= 9_800_000) return "EX";
			if (score >= 9_500_000) return "AA";
			if (score >= 9_200_000) return "A";
			if (score >= 8_900_000) return "B";
			if (score >= 8_600_000) return "C";
			return "D";
		}

		// ---- per frame ----

		private void Update()
		{
			if (state == State.Off)
			{
				if (overlay != null && AdeInputManager.Instance.Inputs.Cancel.WasPressedThisFrame()) CloseOverlay();
				return;
			}
			bool escape = AdeInputManager.Instance.Inputs.Cancel.WasPressedThisFrame();
			switch (state)
			{
				case State.Paused:
					if (escape) Resume();
					return;
				case State.Results:
					if (escape) Exit();
					return;
			}

			var gameplay = ArcGameplayManager.Instance;
			if (escape)
			{
				Pause();
				return;
			}
			if (!gameplay.IsPlaying)
			{
				// the music ran out (ArcGameplayManager stops itself)
				ShowResults();
				return;
			}
			ReadPointers();
			if (CheckPauseButton())
			{
				Pause();
				return;
			}
			judge.Step(gameplay.ChartTiming, pointers);
			UpdateFeedback();
			if (judge.Finished && gameplay.ChartTiming > judge.LastNoteTiming + EndAfterLastNote) ShowResults();
		}

		private void ReadPointers()
		{
			pointers.Clear();
			if (EnhancedTouchSupport.enabled)
			{
				foreach (var touch in ETouch.activeTouches)
				{
					var phase = touch.phase;
					pointers.Add(new PlaytestPointer
					{
						Id = touch.touchId,
						Screen = touch.screenPosition,
						Began = phase == ETouchPhase.Began,
						Ended = phase == ETouchPhase.Ended || phase == ETouchPhase.Canceled,
						FixedTrack = -1,
					});
				}
			}
			if (!Application.isMobilePlatform)
			{
				var mouse = Mouse.current;
				if (mouse != null && (mouse.leftButton.isPressed || mouse.leftButton.wasReleasedThisFrame))
				{
					pointers.Add(new PlaytestPointer
					{
						Id = MouseId,
						Screen = mouse.position.ReadValue(),
						Began = mouse.leftButton.wasPressedThisFrame,
						Ended = mouse.leftButton.wasReleasedThisFrame,
						FixedTrack = -1,
					});
				}
			}
			var keyboard = Keyboard.current;
			if (keyboard != null)
			{
				for (int i = 0; i < 4; i++)
				{
					if (laneKeys[i] == Key.None) continue;
					var key = keyboard[laneKeys[i]];
					if (!key.isPressed && !key.wasReleasedThisFrame) continue;
					int track = i + 1;
					pointers.Add(new PlaytestPointer
					{
						Id = KeyIdBase + track,
						Screen = LaneScreenPoint(track),
						Began = key.wasPressedThisFrame,
						Ended = key.wasReleasedThisFrame,
						FixedTrack = track,
					});
				}
			}
		}

		private static Vector2 LaneScreenPoint(int track)
		{
			var camera = ArcadeComposeManager.Instance.GameplayCamera;
			Vector3 v = camera.WorldToViewportPoint(new Vector3(ArcTapNoteManager.Instance.Lanes[track], 0, 0));
			Rect r = camera.rect;
			return new Vector2((r.x + v.x * r.width) * Screen.width, (r.y + v.y * r.height) * Screen.height);
		}

		// a press on the top-left pause button pauses (and is not a note hit)
		private bool CheckPauseButton()
		{
			var button = ArcadeComposeManager.Instance.PauseButton;
			if (button == null) return false;
			var rect = (RectTransform)button.transform;
			var canvas = button.GetComponentInParent<Canvas>();
			Camera uiCamera = canvas == null || canvas.rootCanvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.rootCanvas.worldCamera;
			for (int i = pointers.Count - 1; i >= 0; i--)
			{
				var p = pointers[i];
				if (!p.Began || p.FixedTrack >= 0) continue;
				if (RectTransformUtility.RectangleContainsScreenPoint(rect, p.Screen, uiCamera)) return true;
			}
			return false;
		}

		// on iOS the UI only sees touches through AdeTouchInput's simulated mouse: on for menus, off while playing
		private void MenuTouch(bool on)
		{
			var touch = AdeTouchInput.Instance;
			if (touch == null || !touchInputWasEnabled) return;
			touch.enabled = on;
		}

		private void UpdateFeedback()
		{
			if (laneHits == null)
			{
				var objects = ArcEffectManager.Instance.LaneHits;
				laneHits = new SpriteRenderer[objects.Length];
				for (int i = 0; i < objects.Length; i++)
				{
					laneHits[i] = objects[i] == null ? null : objects[i].GetComponent<SpriteRenderer>();
					if (laneHits[i] != null && laneHitAlpha <= 0) laneHitAlpha = laneHits[i].color.a;
				}
				if (laneHitAlpha <= 0) laneHitAlpha = 0.235f;
			}
			judge.GetFingers(fingerInfo);
			System.Array.Clear(laneTouched, 0, laneTouched.Length);
			int lines = 0;
			foreach (var f in fingerInfo)
			{
				if (!f.Held) continue;
				if (f.Track >= 0 && f.Track < laneTouched.Length && (f.Keyboard || f.Vertical.y <= LaneFeedbackMaxY)) laneTouched[f.Track] = true;
				if (f.Keyboard || float.IsNaN(f.Vertical.y) || f.Vertical.y >= float.MaxValue || f.Vertical.y < FloatLineMinY) continue;
				var line = FloatLine(lines++);
				if (line == null) continue;
				var sky = ArcSkinManager.Instance.SkyInputLine;
				var t = line.transform;
				t.position = new Vector3(sky.transform.position.x, Mathf.Min(f.Vertical.y, SkyLineY), sky.transform.position.z);
				line.sprite = sky.sprite;
				line.gameObject.SetActive(true);
			}
			for (int i = lines; i < floatLines.Count; i++) floatLines[i].gameObject.SetActive(false);
			float fade = Time.deltaTime / LaneFadeSeconds;
			for (int i = 0; i < laneLevel.Length && i < laneHits.Length; i++)
			{
				laneLevel[i] = laneTouched[i] ? 1 : Mathf.Max(0, laneLevel[i] - fade);
				SetLane(i, laneLevel[i]);
			}
		}

		private void SetLane(int track, float level)
		{
			var hit = laneHits == null || track >= laneHits.Length ? null : laneHits[track];
			if (hit == null) return;
			var c = hit.color;
			c.a = laneHitAlpha * level;
			hit.color = c;
			if (hit.gameObject.activeSelf != level > 0) hit.gameObject.SetActive(level > 0);
		}

		private SpriteRenderer FloatLine(int index)
		{
			while (floatLines.Count <= index)
			{
				var sky = ArcSkinManager.Instance == null ? null : ArcSkinManager.Instance.SkyInputLine;
				if (sky == null) return null;
				var parent = sky.transform.parent != null && sky.transform.parent.parent != null ? sky.transform.parent.parent : sky.transform.parent;
				var copy = Instantiate(sky.gameObject, parent);
				copy.name = "PlaytestHeightLine";
				for (int i = copy.transform.childCount - 1; i >= 0; i--) Destroy(copy.transform.GetChild(i).gameObject);
				foreach (var extra in copy.GetComponents<MonoBehaviour>()) Destroy(extra);
				var renderer = copy.GetComponent<SpriteRenderer>();
				var c = renderer.color;
				c.a *= FloatLineAlpha;
				renderer.color = c;
				copy.SetActive(false);
				floatLines.Add(renderer);
			}
			return floatLines[index];
		}

		private void ClearFeedback()
		{
			System.Array.Clear(laneLevel, 0, laneLevel.Length);
			if (laneHits != null) for (int i = 0; i < laneHits.Length; i++) SetLane(i, 0);
			foreach (var line in floatLines) if (line != null) line.gameObject.SetActive(false);
		}

		private void OnDestroy()
		{
			if (state != State.Off)
			{
				ArcJudgement.LiveSource = null;
				AdeInputManager.SuppressHotkeys = false;
			}
		}
	}
}
