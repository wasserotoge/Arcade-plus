using System.Linq;
using Arcade.Compose.Operation;
using Arcade.Compose.Editing;
using Arcade.Compose.MarkingMenu;
using UnityEngine;
using UnityEngine.UI;

namespace Arcade.Compose.OneFeatures
{
	// Entry point for the features ported from Arcade-One. Attached next to the external tools from ArcadeComposeManager.Start.
	public class AdeOneFeatures : MonoBehaviour
	{
		public static AdeOneFeatures Instance { get; private set; }

		public static void Attach(GameObject host)
		{
			if (Instance != null) return;
			OnePreferences.Load();
			host.AddComponent<AdeOneFeatures>();
			host.AddComponent<OneSettingsPanel>();
			host.AddComponent<RawDataEditor>();
			host.AddComponent<VideoRenderer>();
			host.AddComponent<FrPmIndicator>();
			host.AddComponent<Arcade.Gameplay.Judge.ArcAutoJudge>();
			host.AddComponent<JudgeDisplay>();
			host.AddComponent<SceneScriptHost>();
			host.AddComponent<Playtest>();
		}

		private void Awake()
		{
			Instance = this;
			ArcColors.Install();
		}

		private void Start()
		{
			ArcColors.Apply();
			OneGraphics.Apply();
			AddRightBarButton();
			AddMarkingMenuEntry();
			AddHotkeyDialogRows();
		}


		private void Update()
		{
			if (VideoRenderer.Instance != null && VideoRenderer.Instance.IsRendering) return;
			var input = AdeInputManager.Instance;
			if (input.CurrentRebindingButton != null) return;
			if (input.CheckHotkeyActionPressed(input.Hotkeys.OneFeatures))
			{
				OneSettingsPanel.Instance.Toggle();
				return;
			}
			if (OneSettingsPanel.Instance.IsOpen || RawDataEditor.Instance.IsOpen) return;
			if (input.CheckHotkeyActionPressed(input.Hotkeys.RawDataEdit))
			{
				RawDataEditor.Instance.Open();
				return;
			}
			OneEditing.Update();
		}

		// a copy of the "Hotkeys" button at the end of the right bar
		private void AddRightBarButton()
		{
			var template = FindObjectsByType<Button>(FindObjectsInactive.Include, FindObjectsSortMode.None)
				.FirstOrDefault(b => b.name == "Hotkeys" && b.transform.parent != null && b.transform.parent.Find("Check") != null);
			if (template == null)
			{
				Debug.LogWarning("[one] right bar button not found");
				return;
			}
			var parent = template.transform.parent;
			Transform last = null, secondLast = null;
			foreach (Transform child in parent)
			{
				if (!child.gameObject.activeSelf) continue;
				secondLast = last;
				last = child;
			}
			var clone = Instantiate(template.gameObject, parent);
			clone.name = "OneFeatures";
			var button = clone.GetComponent<Button>();
			button.onClick = new Button.ButtonClickedEvent();
			button.onClick.AddListener(() => OneSettingsPanel.Instance.Toggle());
			foreach (var behaviour in clone.GetComponents<MonoBehaviour>())
			{
				if (!(behaviour is Button) && !(behaviour is Graphic) && !(behaviour is LayoutElement)) Destroy(behaviour);
			}
			// without a layout group, place it one step below the last button
			if (parent.GetComponent<LayoutGroup>() == null && last != null && secondLast != null)
			{
				var lastRect = (RectTransform)last;
				var step = lastRect.anchoredPosition - ((RectTransform)secondLast).anchoredPosition;
				((RectTransform)clone.transform).anchoredPosition = lastRect.anchoredPosition + step;
			}
			clone.transform.SetAsLastSibling();
			// replace the icon with a label
			var icon = clone.transform.Find("Image")?.GetComponent<Image>();
			if (icon != null)
			{
				icon.enabled = false;
				var label = OneUi.Label(icon.transform, "One", 14, icon.color.a > 0 ? icon.color : Color.white, TextAnchor.MiddleCenter);
				label.fontStyle = FontStyle.Bold;
				label.rectTransform.offsetMin = new Vector2(-20, 0);
				label.rectTransform.offsetMax = new Vector2(20, 0);
			}
		}

		// action name in ArcadeInput.inputactions -> label in Plus's own hotkey dialog
		public static readonly (string action, string label)[] HotkeyRows =
		{
			("External Tools", "外置工具"),
			("One Features", "One 功能面板"),
			("Range Select Guided", "引导段落选择"),
			("Jump To Selection", "跳到选中物件"),
			("Raw Data Edit", "原始数据编辑"),
			("Selected Arc Void", "选中Arc 切换虚实"),
			("Selected Arc Color", "选中Arc 切换颜色"),
			("Selected Arc Type Swap", "选中Arc 形状互换"),
			("Selected Arc Type Cycle", "选中Arc 形状轮换"),
			("Middle Drag Mode", "切换中键拖曳模式"),
		};

		// The hotkey dialog is part of the scene: clone one of its section headers and key rows for the new actions.
		private void AddHotkeyDialogRows()
		{
			var dialog = AdeInputManager.Instance.Dialog;
			if (dialog == null || dialog.RebindingButtons == null || dialog.RebindingButtons.Length == 0) return;
			var keyTemplate = dialog.RebindingButtons[0];
			var keyRow = keyTemplate.transform.parent?.parent; // Wraper/<Row>/Key/<button>
			var list = keyRow?.parent;
			if (list == null) return;
			// a header row: one Text child, no rebinding button
			Transform headerRow = null;
			foreach (Transform row in list)
			{
				if (row.childCount == 1 && row.GetComponentInChildren<AdeHotkeyRebindingButton>(true) == null && row.GetComponentInChildren<Text>(true) != null) headerRow = row;
			}
			int insertAt = list.Find("Other")?.GetSiblingIndex() ?? list.childCount;
			var added = new System.Collections.Generic.List<AdeHotkeyRebindingButton>();
			int rows = 0;
			if (headerRow != null)
			{
				var header = Instantiate(headerRow.gameObject, list);
				header.name = "OneFeatures";
				header.GetComponentInChildren<Text>(true).text = "Arcade-One 功能";
				header.transform.SetSiblingIndex(insertAt++);
				rows++;
			}
			foreach (var (action, label) in HotkeyRows)
			{
				if (AdeInputManager.Instance.Hotkeys.Get().FindAction(action) == null) continue;
				var row = Instantiate(keyRow.gameObject, list);
				row.name = "One_" + action.Replace(" ", "");
				row.transform.SetSiblingIndex(insertAt++);
				var button = row.GetComponentInChildren<AdeHotkeyRebindingButton>(true);
				button.HotkeyName = action;
				var uiButton = button.GetComponent<Button>();
				if (uiButton != null)
				{
					uiButton.onClick = new Button.ButtonClickedEvent();
					uiButton.onClick.AddListener(button.StartRebinding);
				}
				foreach (var text in row.GetComponentsInChildren<Text>(true))
				{
					if (text != button.Text) text.text = label;
				}
				added.Add(button);
				AdeInputManager.Instance.UpdateTextForHotkeyButton(button);
				rows++;
			}
			dialog.RebindingButtons = dialog.RebindingButtons.Concat(added).ToArray();
			// the list's height is fixed in the scene
			var element = list.GetComponent<LayoutElement>();
			var spacing = list.GetComponent<VerticalLayoutGroup>()?.spacing ?? 0;
			float step = ((RectTransform)keyRow).rect.height + spacing;
			if (element != null && element.preferredHeight > 0) element.preferredHeight += rows * step;
			if (element != null && element.minHeight > 0) element.minHeight += rows * step;
			var listRect = (RectTransform)list;
			listRect.sizeDelta += new Vector2(0, rows * step);
			LayoutRebuilder.MarkLayoutForRebuild(listRect);
		}

		private void AddMarkingMenuEntry()
		{
			var clickToCreate = AdeClickToCreate.Instance;
			if (clickToCreate == null || clickToCreate.Entry == null || clickToCreate.Entry.Length == 0) return;
			var template = clickToCreate.Entry[0];
			if (template == null) return;
			var clone = Instantiate(template, template.transform.parent);
			clone.name = "OneFeatures";
			clone.StartupText = "One 功能";
			clone.HasSubMenu = false;
			clone.OnConfirmed = new UnityEngine.Events.UnityEvent();
			clone.OnConfirmed.AddListener(() => OneSettingsPanel.Instance.Open());
			clone.gameObject.SetActive(template.gameObject.activeSelf);
			clickToCreate.Entry = clickToCreate.Entry.Concat(new[] { clone }).ToArray();
		}
	}
}
