using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Arcade.Compose.OneFeatures;
using Arcade.Util.Platform;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UI;

namespace Arcade.Compose.Mobile
{
	// Tool buttons for iPad/Android, in the editor's right bar below its own buttons (same width, one column,
	// scrollable, collapsible). Each button presses the hotkey of an editor action on the placeholder keyboard
	// (using the current, possibly rebound, binding), so it behaves exactly like the keyboard shortcut.
	// 多选 / 范围 hold Ctrl / Shift down until tapped again.
	public class AdeTouchToolbar : MonoBehaviour
	{
		public static AdeTouchToolbar Instance { get; private set; }

		private const string OpenPref = "ArcadeTouchToolbar_Open";
		private const float ButtonHeight = 30, Gap = 4, HandleHeight = 30;

		private static readonly HashSet<Key> sticky = new HashSet<Key>();
		private int pressing;

		private GameObject root;
		private LayoutElement rootLayout;
		private RectTransform scrollArea;
		private Text handleText;
		private bool open;
		private readonly Dictionary<Key, Image> stickyImages = new Dictionary<Key, Image>();

		private struct Entry
		{
			public string Label;
			public Action OnClick;
			public Key StickyKey;
		}

		private static Entry Hotkey(string label, string action) => new Entry { Label = label, OnClick = () => TriggerHotkey(action) };
		private static Entry KeyEntry(string label, Key key) => new Entry { Label = label, OnClick = () => PressKeys(key) };
		private static Entry Sticky(string label, Key key) => new Entry { Label = label, StickyKey = key };

		private void Awake()
		{
			Instance = this;
			open = PlayerPrefs.GetInt(OpenPref, 1) == 1;
		}

		private IEnumerator Start()
		{
			// a frame later, so the "One" button (added in another Start) is already in the bar above us
			yield return null;
			Build();
		}

		private static Entry[] Entries() => new Entry[]
		{
			Hotkey("播放/暂停", "Play Or Pause"), Hotkey("保存", "Save"),
			Hotkey("撤销", "Undo"), Hotkey("重做", "Redo"),
			Hotkey("复制", "Copy"), Hotkey("剪切", "Cut"),
			Hotkey("删除", "Delete"), Hotkey("镜像", "Mirror"),
			Sticky("多选", UnityEngine.InputSystem.Key.LeftCtrl), Sticky("范围", UnityEngine.InputSystem.Key.LeftShift),
			Hotkey("点立得", "Toggle Click To Create"), KeyEntry("取消", UnityEngine.InputSystem.Key.Escape),
			Hotkey("空", "Click To Create Idle"), Hotkey("Tap", "Click To Create Tap"),
			Hotkey("Hold", "Click To Create Hold"), Hotkey("Arc", "Click To Create Arc"),
			Hotkey("ArcTap", "Click To Create Arctap"), Hotkey("单ArcTap", "Click To Create Single Arctap"),
			Hotkey("黑线", "Click To Create Arc Void"), Hotkey("颜色", "Click To Create Arc Color"),
			Hotkey("曲线", "Click To Create Arc Curve Type"), Hotkey("网格", "Toggle Grid"),
			Hotkey("上一拍", "Scroll To Previous Beat"), Hotkey("下一拍", "Scroll To Next Beat"),
			Hotkey("上一小节", "Scroll To Previous Measure"), Hotkey("下一小节", "Scroll To Next Measure"),
			Hotkey("原始数据", "Raw Data Edit"), Hotkey("外置工具", "External Tools"),
			Hotkey("跳到选中", "Jump To Selection"), new Entry { Label = "One 设置", OnClick = () => OneSettingsPanel.Instance?.Toggle() },
		};

		// The right bar's button column ("View", a VerticalLayoutGroup holding Timing/Skin/.../Hotkeys) and the
		// width of its buttons.
		private static Transform FindRightBarColumn(out float width)
		{
			width = 60;
			var template = FindObjectsByType<Button>(FindObjectsInactive.Include, FindObjectsSortMode.None)
				.FirstOrDefault(b => b.name == "Hotkeys" && b.transform.parent != null && b.transform.parent.Find("Check") != null);
			if (template == null) return null;
			var element = template.GetComponent<LayoutElement>();
			if (element != null && element.preferredWidth > 0) width = element.preferredWidth;
			else width = ((RectTransform)template.transform).rect.width;
			return template.transform.parent;
		}

		private void Build()
		{
			if (root != null) Destroy(root);
			stickyImages.Clear();

			var column = FindRightBarColumn(out float width);
			RectTransform rect;
			if (column != null && column.GetComponent<VerticalLayoutGroup>() != null)
			{
				rect = OneUi.Rect("TouchTools", column);
				rootLayout = rect.gameObject.AddComponent<LayoutElement>();
				rootLayout.preferredWidth = width;
				rootLayout.minHeight = HandleHeight;
				rect.SetAsLastSibling();
			}
			else
			{
				// fallback: a thin column at the right edge of the screen
				Debug.LogWarning("[touch] right bar not found, tool column placed at the screen edge");
				var canvas = OneUi.Canvas("TouchToolbarCanvas", transform, 505);
				rect = OneUi.Rect("TouchTools", canvas.transform, new Vector2(1, 0.1f), new Vector2(1, 0.9f), new Vector2(-width - 8, 0), new Vector2(-8, 0));
				rootLayout = null;
			}
			root = rect.gameObject;

			var handleRect = OneUi.Rect("Handle", rect, new Vector2(0, 1), new Vector2(1, 1), new Vector2(0, -HandleHeight), Vector2.zero);
			var handle = OneUi.Button(handleRect, "", ToggleOpen, true);
			handleText = handle.GetComponentInChildren<Text>();
			FitText(handleText);

			scrollArea = OneUi.Rect("Tools", rect, Vector2.zero, Vector2.one, Vector2.zero, new Vector2(0, -HandleHeight - Gap));
			var content = OneUi.ScrollColumn(scrollArea, Gap, new RectOffset(0, 0, 0, 0));
			var scroll = scrollArea.GetComponent<ScrollRect>();
			scroll.movementType = ScrollRect.MovementType.Elastic;

			foreach (var item in Entries())
			{
				var entry = item;
				var cell = OneUi.Rect("Cell", content);
				var element = cell.gameObject.AddComponent<LayoutElement>();
				element.minHeight = element.preferredHeight = ButtonHeight;
				var button = OneUi.Button(cell, entry.Label, () => { }, false);
				FitText(button.GetComponentInChildren<Text>());
				if (entry.StickyKey != UnityEngine.InputSystem.Key.None)
				{
					Key key = entry.StickyKey;
					stickyImages[key] = (Image)button.targetGraphic;
					button.onClick.AddListener(() => SetSticky(key, !sticky.Contains(key)));
				}
				else
				{
					button.onClick.AddListener(() => entry.OnClick());
				}
			}

			RefreshSticky();
			ApplyOpen();
		}

		// labels shrink to the narrow column instead of wrapping
		private static void FitText(Text text)
		{
			text.horizontalOverflow = HorizontalWrapMode.Wrap;
			text.verticalOverflow = VerticalWrapMode.Truncate;
			text.resizeTextForBestFit = true;
			text.resizeTextMinSize = 8;
			text.resizeTextMaxSize = 13;
			text.rectTransform.offsetMin = new Vector2(2, 0);
			text.rectTransform.offsetMax = new Vector2(-2, 0);
		}

		private void ToggleOpen()
		{
			open = !open;
			PlayerPrefs.SetInt(OpenPref, open ? 1 : 0);
			ApplyOpen();
		}

		private void ApplyOpen()
		{
			scrollArea.gameObject.SetActive(open);
			handleText.text = open ? "工具 ▲" : "工具 ▼";
			// open: take the rest of the bar's height; collapsed: just the handle
			if (rootLayout != null)
			{
				rootLayout.flexibleHeight = open ? 1 : 0;
				rootLayout.preferredHeight = HandleHeight;
			}
		}

		private void RefreshSticky()
		{
			foreach (var pair in stickyImages)
			{
				pair.Value.color = sticky.Contains(pair.Key) ? OneUi.SelectedColor : OneUi.ButtonColor;
			}
		}

		private void SetSticky(Key key, bool on)
		{
			if (on) sticky.Add(key); else sticky.Remove(key);
			RefreshSticky();
			if (pressing == 0) QueueKeys(sticky);
		}

		// ---- key presses on the placeholder keyboard

		public static void PressKeys(params Key[] keys)
		{
			if (Instance == null) return;
			Instance.StartCoroutine(Instance.PressCoroutine(keys));
		}

		private IEnumerator PressCoroutine(Key[] keys)
		{
			pressing++;
			// the sticky modifiers are let go for the press, so hotkeys without modifiers still match exactly
			QueueKeys(keys);
			yield return null;
			yield return null;
			pressing--;
			QueueKeys(pressing == 0 ? (IEnumerable<Key>)sticky : Array.Empty<Key>());
		}

		private static void QueueKeys(IEnumerable<Key> keys)
		{
			var keyboard = MobileInputFallback.PlaceholderKeyboard;
			if (Keyboard.current != keyboard) keyboard.MakeCurrent();
			var state = new KeyboardState();
			foreach (var key in keys) state.Press(key);
			InputSystem.QueueStateEvent(keyboard, state);
		}

		// Presses the keys the hotkey action is currently bound to (key + the modifiers it requires).
		public static void TriggerHotkey(string actionName)
		{
			var manager = AdeInputManager.Instance;
			var action = manager?.Hotkeys.Get().FindAction(actionName);
			if (action == null)
			{
				Debug.LogWarning($"[touch] unknown hotkey {actionName}");
				return;
			}
			var keys = HotkeyKeys(action);
			if (keys == null)
			{
				Debug.LogWarning($"[touch] cannot read the binding of {actionName}");
				return;
			}
			PressKeys(keys.ToArray());
		}

		private static List<Key> HotkeyKeys(InputAction action)
		{
			var bindings = action.bindings;
			if (bindings.Count != 5 || !bindings[0].isComposite) return null;
			var need = new bool[3];
			string interaction = bindings[0].effectiveInteractions ?? "";
			int lp = interaction.IndexOf('('), rp = interaction.IndexOf(')');
			if (lp >= 0 && rp > lp)
			{
				foreach (var pair in interaction.Substring(lp + 1, rp - lp - 1).Split(','))
				{
					var kv = pair.Split('=');
					if (kv.Length != 2) continue;
					bool value = kv[1].Trim() == "true";
					switch (kv[0].Trim())
					{
						case "needModifier1": need[0] = value; break;
						case "needModifier2": need[1] = value; break;
						case "needModifier3": need[2] = value; break;
					}
				}
			}
			var keys = new List<Key>();
			for (int i = 1; i < 5; i++)
			{
				var binding = bindings[i];
				string path = binding.effectivePath ?? "";
				int index = binding.name == "modifier1" ? 0 : binding.name == "modifier2" ? 1 : binding.name == "modifier3" ? 2 : -1;
				if (binding.name == "key")
				{
					Key key = PathToKey(path);
					if (key == UnityEngine.InputSystem.Key.None) return null;
					keys.Add(key);
				}
				else if (index >= 0 && need[index])
				{
					Key key = PathToKey(path);
					if (key == UnityEngine.InputSystem.Key.None) return null;
					keys.Add(key);
				}
			}
			return keys;
		}

		private static Key PathToKey(string path)
		{
			const string prefix = "<Keyboard>/";
			if (!path.StartsWith(prefix)) return UnityEngine.InputSystem.Key.None;
			string name = path.Substring(prefix.Length);
			switch (name.ToLowerInvariant())
			{
				case "ctrl": return UnityEngine.InputSystem.Key.LeftCtrl;
				case "alt": return UnityEngine.InputSystem.Key.LeftAlt;
				case "shift": return UnityEngine.InputSystem.Key.LeftShift;
			}
			var control = MobileInputFallback.PlaceholderKeyboard.TryGetChildControl<KeyControl>(name);
			return control != null ? control.keyCode : UnityEngine.InputSystem.Key.None;
		}
	}
}
