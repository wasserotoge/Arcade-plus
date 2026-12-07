using System.Collections.Generic;
using Arcade.Gameplay;
using Arcade.Util.Platform;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.EnhancedTouch;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.InputSystem.UI;
using ETouch = UnityEngine.InputSystem.EnhancedTouch.Touch;
using ETouchPhase = UnityEngine.InputSystem.TouchPhase;

namespace Arcade.Compose.Mobile
{
	// Touch support for iPad/Android. The editor (and its UI) is written for a mouse, so touches are turned
	// into events on the placeholder mouse from MobileInputFallback; every existing tool then works unchanged.
	//
	// One finger:
	//   tap                 -> left click
	//   move before 0.45 s  -> left button drag (selection box, sliders, dragging handles...)
	//   hold still 0.45 s   -> right button held at that point (marking menu: slide to an item, lift to pick)
	// Two fingers:
	//   drag up/down        -> mouse wheel (scrolls the chart time; finger down = forward)
	//   pinch               -> note speed (velocity)
	//   quick tap           -> undo
	// Three fingers, quick tap -> redo
	//
	// The UI module's own touch bindings are switched off so a tap is not handled twice (touch + emulated mouse).
	public class AdeTouchInput : MonoBehaviour
	{
		public static AdeTouchInput Instance { get; private set; }

		private const float LongPressSeconds = 0.45f;
		private const float MultiTapSeconds = 0.35f;

		private enum Mode { None, Pending, LeftDrag, RightHold, Multi }
		private enum MultiKind { Undecided, Scroll, Pinch }

		private Mode mode = Mode.None;
		private int primaryId;
		private Vector2 startPosition, lastPosition;
		private float startTime;
		private bool releaseLeftNextFrame;

		private bool leftDown, rightDown;
		private Vector2 mousePosition, lastSentPosition;

		private MultiKind multiKind;
		private int maxFingers;
		private float multiStartTime;
		private bool multiMoved;
		private Vector2 multiStartCentroid, lastCentroid;
		private float multiStartDistance;
		private int multiStartVelocity;
		private float scrollAccumulator;

		// a velocity change rebuilds every arc mesh, so while pinching only the slider follows the fingers;
		// the speed itself is applied a few times per second and once more when the fingers lift
		private const float PinchApplySeconds = 0.2f;
		private int pendingVelocity = -1;
		private float lastVelocityApply;

		private readonly List<ETouch> down = new List<ETouch>();

		public static void Attach(GameObject host)
		{
			if (!Application.isMobilePlatform || Instance != null) return;
			host.AddComponent<AdeTouchInput>();
			host.AddComponent<AdeTouchToolbar>();
		}

		private float Dpi => Screen.dpi > 0 ? Screen.dpi : 160;
		private float DragThreshold => Mathf.Max(10f, Dpi * 0.07f);
		private float ScrollStep => Mathf.Max(16f, Dpi * 0.12f);

		private void Awake()
		{
			Instance = this;
			EnhancedTouchSupport.Enable();
		}

		private void Start()
		{
			DisableUiTouchBindings();
		}

		private void OnDisable()
		{
			ReleaseButtons();
		}

		private static void DisableUiTouchBindings()
		{
			foreach (var module in FindObjectsByType<InputSystemUIInputModule>(FindObjectsSortMode.None))
			{
				var asset = module.actionsAsset;
				if (asset == null) continue;
				foreach (var action in asset)
				{
					var bindings = action.bindings;
					for (int i = 0; i < bindings.Count; i++)
					{
						var binding = bindings[i];
						if (binding.isComposite || string.IsNullOrEmpty(binding.path)) continue;
						string path = binding.path;
						if (path.Contains("<Touchscreen>") || path.Contains("<Pen>"))
						{
							// an empty override path disables the binding
							action.ApplyBindingOverride(i, "");
						}
						else if (path.StartsWith("<Pointer>"))
						{
							action.ApplyBindingOverride(i, "<Mouse>" + path.Substring("<Pointer>".Length));
						}
					}
				}
			}
		}

		private void Update()
		{
			down.Clear();
			foreach (var touch in ETouch.activeTouches)
			{
				if (touch.phase != ETouchPhase.Ended && touch.phase != ETouchPhase.Canceled) down.Add(touch);
			}

			if (releaseLeftNextFrame)
			{
				releaseLeftNextFrame = false;
				leftDown = false;
				Send(0);
				return;
			}

			if (mode == Mode.Multi)
			{
				UpdateMulti();
				return;
			}

			if (down.Count >= 2)
			{
				BeginMulti();
				return;
			}

			if (mode == Mode.None)
			{
				if (down.Count == 1)
				{
					primaryId = down[0].touchId;
					startPosition = lastPosition = down[0].screenPosition;
					startTime = Time.unscaledTime;
					mode = Mode.Pending;
					mousePosition = startPosition;
					Send(0); // hover, so the cursor and pointer-enter follow the finger
				}
				return;
			}

			bool ended = true;
			Vector2 position = lastPosition;
			foreach (var touch in down)
			{
				if (touch.touchId == primaryId)
				{
					ended = false;
					position = touch.screenPosition;
					break;
				}
			}

			switch (mode)
			{
				case Mode.Pending:
					if (ended)
					{
						// tap: press now, release next frame so the press and the release land in different frames
						mousePosition = startPosition;
						leftDown = true;
						Send(0);
						releaseLeftNextFrame = true;
						mode = Mode.None;
					}
					else if ((position - startPosition).magnitude > DragThreshold)
					{
						mousePosition = startPosition;
						leftDown = true;
						Send(0);
						mode = Mode.LeftDrag;
					}
					else if (Time.unscaledTime - startTime >= LongPressSeconds)
					{
						mousePosition = startPosition;
						rightDown = true;
						Send(0);
						mode = Mode.RightHold;
					}
					break;
				case Mode.LeftDrag:
				case Mode.RightHold:
					if (ended)
					{
						leftDown = false;
						rightDown = false;
						Send(0);
						mode = Mode.None;
					}
					else if (position != mousePosition)
					{
						mousePosition = position;
						Send(0);
					}
					break;
			}
			lastPosition = position;
		}

		private void BeginMulti()
		{
			ReleaseButtons();
			mode = Mode.Multi;
			multiKind = MultiKind.Undecided;
			maxFingers = down.Count;
			multiStartTime = Time.unscaledTime;
			multiMoved = false;
			multiStartCentroid = lastCentroid = Centroid();
			multiStartDistance = Spread();
			multiStartVelocity = ArcTimingManager.Instance != null ? ArcTimingManager.Instance.SettingVelocity : 30;
			scrollAccumulator = 0;
			mousePosition = multiStartCentroid;
			Send(0);
		}

		private void UpdateMulti()
		{
			if (down.Count == 0)
			{
				ApplyPendingVelocity();
				if (!multiMoved && Time.unscaledTime - multiStartTime <= MultiTapSeconds)
				{
					if (maxFingers == 2) AdeTouchToolbar.TriggerHotkey("Undo");
					else if (maxFingers == 3) AdeTouchToolbar.TriggerHotkey("Redo");
				}
				mode = Mode.None;
				return;
			}
			maxFingers = Mathf.Max(maxFingers, down.Count);
			if (down.Count < 2) return; // one finger lifted: wait until all are up

			Vector2 centroid = Centroid();
			float spread = Spread();
			if (multiKind == MultiKind.Undecided)
			{
				float moved = (centroid - multiStartCentroid).magnitude;
				float pinched = Mathf.Abs(spread - multiStartDistance);
				if (moved > DragThreshold || pinched > DragThreshold)
				{
					multiMoved = true;
					// pinch only with exactly two fingers; reset the start values so nothing jumps
					multiKind = (down.Count == 2 && pinched > moved) ? MultiKind.Pinch : MultiKind.Scroll;
					multiStartDistance = spread;
					lastCentroid = centroid;
				}
			}

			if (multiKind == MultiKind.Scroll)
			{
				scrollAccumulator += -(centroid.y - lastCentroid.y) / ScrollStep;
				int notches = (int)scrollAccumulator;
				mousePosition = centroid;
				if (notches != 0)
				{
					scrollAccumulator -= notches;
					// 120 per notch, like a Windows wheel; the editor scrolls one grid step per notch
					Send(notches * 120f);
				}
				else if (centroid != lastSentPosition)
				{
					Send(0);
				}
			}
			else if (multiKind == MultiKind.Pinch && multiStartDistance > 1f)
			{
				int velocity = Mathf.Clamp(Mathf.RoundToInt(multiStartVelocity * spread / multiStartDistance), 30, 195);
				var manager = ArcadeComposeManager.Instance;
				if (manager != null && manager.VelocitySlider != null && velocity != (pendingVelocity >= 0 ? pendingVelocity : ArcTimingManager.Instance.SettingVelocity))
				{
					manager.VelocitySlider.SetValueWithoutNotify(velocity / 30f);
					pendingVelocity = velocity;
				}
				if (pendingVelocity >= 0 && Time.unscaledTime - lastVelocityApply >= PinchApplySeconds) ApplyPendingVelocity();
			}
			lastCentroid = centroid;
		}

		private void ApplyPendingVelocity()
		{
			if (pendingVelocity < 0) return;
			int velocity = pendingVelocity;
			pendingVelocity = -1;
			lastVelocityApply = Time.unscaledTime;
			var manager = ArcadeComposeManager.Instance;
			if (manager != null && manager.VelocitySlider != null && ArcTimingManager.Instance.SettingVelocity != velocity)
			{
				manager.VelocitySlider.Value = velocity / 30f;
			}
		}

		private Vector2 Centroid()
		{
			Vector2 sum = Vector2.zero;
			foreach (var touch in down) sum += touch.screenPosition;
			return down.Count > 0 ? sum / down.Count : Vector2.zero;
		}

		private float Spread()
		{
			if (down.Count < 2) return 0;
			return (down[0].screenPosition - down[1].screenPosition).magnitude;
		}

		private void ReleaseButtons()
		{
			releaseLeftNextFrame = false;
			if (!leftDown && !rightDown) return;
			leftDown = false;
			rightDown = false;
			Send(0);
		}

		private void Send(float scroll)
		{
			var mouse = MobileInputFallback.PlaceholderMouse;
			if (Mouse.current != mouse) mouse.MakeCurrent();
			var state = new MouseState
			{
				position = mousePosition,
				delta = mousePosition - lastSentPosition,
				scroll = new Vector2(0, scroll),
			}
			.WithButton(MouseButton.Left, leftDown)
			.WithButton(MouseButton.Right, rightDown);
			InputSystem.QueueStateEvent(mouse, state);
			lastSentPosition = mousePosition;
		}
	}
}
