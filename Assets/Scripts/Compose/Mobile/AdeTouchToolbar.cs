using System;
using System.Collections;
using System.Collections.Generic;
using Arcade.Compose.OneFeatures;
using Arcade.Util.Platform;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UI;

namespace Arcade.Compose.Mobile
{
	// Collapsible button strip for iPad/Android. Each button presses the hotkey of an editor action on the
	// placeholder keyboard (using the current, possibly rebound, binding), so it behaves exactly like the
	// keyboard shortcut. 多选 / 范围 hold Ctrl / Shift down until tapped again.
	public class AdeTouchToolbar : MonoBehaviour
	{
		public static AdeTouchToolbar Instance { get; private set; }

		private const string SidePref = "ArcadeTouchToolbar_Left";
		private const string OpenPref = "ArcadeTouchToolbar_Open";
		private const float ButtonWidth = 66, ButtonHeight = 31, Gap = 3;

		private static readonly HashSet<Key> sticky = new HashSet<Key>();
		private int pressing;

		private GameObject root;
		private RectTransform strip;
		private RectTransform panel;
		private Button handle;
		private bool onLeft;
		private bool open;
		private float fullHeight;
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
			onLeft = PlayerPrefs.GetInt(SidePref, 0) == 1;
			open = PlayerPrefs.GetInt(OpenPref, 1) == 1;
		}

		private void Start()
		{
			Build();
		}

		private void Build()
		{
			if (root != null) Destroy(root);
			stickyImages.Clear();
			// below the One panel (510) and the raw data editor (520) so their dialogs cover the strip
			root = OneUi.Canvas("TouchToolbarCanvas", transform, 505);

			var entries = new Entry[]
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

			int rows = (entries.Length + 1) / 2;
			float width = ButtonWidth * 2 + Gap * 3;
			float panelHeight = rows * (ButtonHeight + Gap) + Gap + ButtonHeight + Gap; // + the side switch row
			float handleHeight = 40;

			Vector2 anchor = onLeft ? new Vector2(0, 0.5f) : new Vector2(1, 0.5f);
			strip = OneUi.Rect("Strip", root.transform, anchor, anchor, Vector2.zero, Vector2.zero);
			strip.pivot = anchor;
			fullHeight = panelHeight + handleHeight;
			strip.sizeDelta = new Vector2(width, fullHeight);
			strip.anchoredPosition = Vector2.zero;

			// handle on top
			var handleRect = OneUi.Rect("Handle", strip, new Vector2(0, 1), new Vector2(1, 1), new Vector2(0, -handleHeight + 2), Vector2.zero);
			handle = OneUi.Button(handleRect, open ? "收起工具" : "工具", ToggleOpen, true);

			panel = OneUi.Rect("Panel", strip, Vector2.zero, new Vector2(1, 1), Vector2.zero, new Vector2(0, -handleHeight));
			var background = panel.gameObject.AddComponent<Image>();
			background.color = new Color(0.12f, 0.11f, 0.16f, 0.72f);

			for (int i = 0; i < entries.Length; i++)
			{
				var entry = entries[i];
				int row = i / 2, column = i % 2;
				var cell = Cell(row, column);
				var button = OneUi.Button(cell, entry.Label, () => { }, false);
				button.GetComponentInChildren<Text>().fontSize = 13;
				if (entry.StickyKey != UnityEngine.InputSystem.Key.None)
				{
					Key key = entry.StickyKey;
					var image = (Image)button.targetGraphic;
					stickyImages[key] = image;
					button.onClick.AddListener(() => SetSticky(key, !sticky.Contains(key)));
				}
				else
				{
					button.onClick.AddListener(() => entry.OnClick());
				}
			}
			var sideCell = Cell(rows, 0, true);
			OneUi.Button(sideCell, onLeft ? "移到右边 ▶" : "◀ 移到左边", () =>
			{
				onLeft = !onLeft;
				PlayerPrefs.SetInt(SidePref, onLeft ? 1 : 0);
				Build();
			}).GetComponentInChildren<Text>().fontSize = 13;

			RefreshSticky();
			ApplyOpen();
		}

		private RectTransform Cell(int row, int column, bool fullWidth = false)
		{
			float x = Gap + column * (ButtonWidth + Gap);
			float y = -(Gap + row * (ButtonHeight + Gap));
			float w = fullWidth ? ButtonWidth * 2 + Gap : ButtonWidth;
			var cell = OneUi.Rect("Cell", panel, new Vector2(0, 1), new Vector2(0, 1), Vector2.zero, Vector2.zero);
			cell.pivot = new Vector2(0, 1);
			cell.anchoredPosition = new Vector2(x, y);
			cell.sizeDelta = new Vector2(w, ButtonHeight);
			return cell;
		}

		private void ToggleOpen()
		{
			open = !open;
			PlayerPrefs.SetInt(OpenPref, open ? 1 : 0);
			ApplyOpen();
		}

		private void ApplyOpen()
		{
			panel.gameObject.SetActive(open);
			handle.GetComponentInChildren<Text>().text = open ? "收起工具" : "工具";
			// collapsed: only the handle, at the middle of the screen edge
			strip.sizeDelta = new Vector2(strip.sizeDelta.x, open ? fullHeight : 40);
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
