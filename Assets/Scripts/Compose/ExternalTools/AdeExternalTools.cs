using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using Arcade.Compose.Command;
using Arcade.Compose.Editing;
using Arcade.Compose.ExternalTools.Api;
using Arcade.Compose.MarkingMenu;
using Arcade.Compose.Operation;
using Arcade.Gameplay;
using Arcade.Util.UniTaskHelper;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Arcade.Compose.ExternalTools
{
	// 外置工具: runs user scripts from <Arcade-plus>/Tools (Lua or JavaScript, Arcade-One compatible).
	// Opened with the "External Tools" hotkey (T by default) or from the marking menu.
	// The scene has no UI for it, so the dialog is built in code.
	public class AdeExternalTools : MonoBehaviour
	{
		public static AdeExternalTools Instance { get; private set; }

		public static string ToolsFolder
		{
			get => Path.Combine(Util.Platform.AppFolders.UserDataRoot, "Tools");
		}

		private static readonly Regex TimingParam = new Regex(@"(时间|時間)(?!组|組)|timing(?!\s*group)|\btime\b", RegexOptions.IgnoreCase);

		private List<ExternalTool> tools = new List<ExternalTool>();
		private readonly List<string> loadErrors = new List<string>();
		private ExternalTool current;

		private GameObject root;
		private Font font;
		private RectTransform listContent, paramContent;
		private Text toolTitle, toolInfo, resultText;
		private readonly List<InputField> fields = new List<InputField>();
		private readonly List<Button> toolButtons = new List<Button>();
		private bool picking;

		private static readonly Color PanelColor = new Color(0.97f, 0.97f, 0.98f, 0.98f);
		private static readonly Color HeaderColor = new Color(0.24f, 0.21f, 0.34f, 1f);
		private static readonly Color ButtonColor = new Color(0.88f, 0.88f, 0.9f, 1f);
		private static readonly Color SelectedColor = new Color(0.62f, 0.55f, 0.82f, 1f);
		private static readonly Color PrimaryColor = new Color(0.42f, 0.35f, 0.66f, 1f);
		private static readonly Color TextColor = new Color(0.15f, 0.15f, 0.18f, 1f);
		private static readonly Color ErrorColor = new Color(0.75f, 0.15f, 0.2f, 1f);

		public static void Attach(GameObject host)
		{
			if (Instance == null) host.AddComponent<AdeExternalTools>();
		}

		private void Awake()
		{
			Instance = this;
		}

		private void Start()
		{
			AddMarkingMenuEntry();
#if ARCADE_TEST
			// test builds only: ARCADE_TEST_PROJECT=<folder> opens that chart at startup
			string testProject = Environment.GetEnvironmentVariable("ARCADE_TEST_PROJECT");
			if (!string.IsNullOrEmpty(testProject))
			{
				var manager = AdeProjectManager.Instance;
				var method = typeof(AdeProjectManager).GetMethod("LoadProjectCoroutine", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
				var field = typeof(AdeProjectManager).GetField("loadingCoroutine", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
				field.SetValue(manager, manager.StartCoroutine((System.Collections.IEnumerator)method.Invoke(manager, new object[] { testProject })));
			}
#endif
		}

		private void Update()
		{
			if (AdeInputManager.Instance.CheckHotkeyActionPressed(AdeInputManager.Instance.Hotkeys.ExternalTools))
			{
				Toggle();
			}
			else if (IsOpen && !picking && !AdeOperationManager.Instance.HasOngoingOperation
				&& AdeInputManager.Instance.CheckHotkeyActionPressed(AdeInputManager.Instance.Inputs.Cancel))
			{
				Close();
			}
		}

		public bool IsOpen { get => root != null && root.activeSelf; }

		public void Toggle()
		{
			if (IsOpen) Close();
			else Open();
		}

		public void Open()
		{
			if (picking) return;
			if (root == null)
			{
				BuildUI();
				Reload();
			}
			root.SetActive(true);
		}

		public void Close()
		{
			if (root != null) root.SetActive(false);
			if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
		}

		// ---- tools

		public void Reload()
		{
			loadErrors.Clear();
			Directory.CreateDirectory(ToolsFolder);
			var previous = tools.ToDictionary(t => (t.File, t.Id), t => t);
			string currentKey = current == null ? null : current.File + "|" + current.Id;
			tools = ExternalToolScripts.LoadFolder(ToolsFolder, loadErrors);
			foreach (var tool in tools)
			{
				if (previous.TryGetValue((tool.File, tool.Id), out var old) && old.Values != null && old.Values.Length == tool.Params.Length)
				{
					tool.Values = old.Values;
				}
			}
			RebuildToolList();
			var select = tools.FirstOrDefault(t => t.File + "|" + t.Id == currentKey) ?? tools.FirstOrDefault();
			SelectTool(select);
			if (loadErrors.Count > 0)
			{
				SetResult("载入失败:\n" + string.Join("\n", loadErrors), true);
			}
			else
			{
				SetResult(tools.Count == 0 ? $"没有找到工具。请将 .lua 或 .js 脚本放入 {ToolsFolder}" : $"已载入 {tools.Count} 个工具", false);
			}
		}

		private void SelectTool(ExternalTool tool)
		{
			SaveFieldValues();
			current = tool;
			for (int i = 0; i < toolButtons.Count; i++)
			{
				toolButtons[i].image.color = tools[i] == current ? SelectedColor : ButtonColor;
			}
			RebuildParams();
		}

		private void SaveFieldValues()
		{
			if (current != null && fields.Count == current.Params.Length)
			{
				current.Values = fields.Select(f => f.text).ToArray();
			}
		}

		public void Execute()
		{
			if (current == null) return;
			if (!ArcGameplayManager.Instance.IsLoaded)
			{
				SetResult("请先加载谱面", true);
				return;
			}
			if (AdeOperationManager.Instance.HasOngoingOperation)
			{
				SetResult("有正在进行的操作，不能执行外置工具", true);
				return;
			}
			SaveFieldValues();
			var args = current.Values ?? current.Defaults;
			var context = new ToolContext();
			try
			{
				string message = ExternalToolScripts.Run(current, args, context);
				var command = context.BuildCommand($"外置工具: {current.Name}", out int added, out int removed, out int edited);
				string summary = "谱面没有变化";
				if (command != null)
				{
					AdeCommandManager.Instance.Add(command);
					ArcGameplayManager.Instance.ResetJudge();
					summary = $"添加 {added}，删除 {removed}，修改 {edited}（可撤销）";
				}
				SetResult(string.IsNullOrEmpty(message) ? $"执行完成。{summary}" : $"{message}\n{summary}", false);
				Debug.Log($"[外置工具] {current.Name}: {message} / {summary}");
			}
			catch (Exception ex)
			{
				// a warning, not LogException: Arcade-plus pops up a dialog for every logged exception
				Debug.LogWarning(ex);
				SetResult("执行失败: " + ExternalToolScripts.Describe(ex), true);
			}
		}

		private void PickTiming(InputField field)
		{
			if (!ArcGameplayManager.Instance.IsLoaded)
			{
				SetResult("请先加载谱面", true);
				return;
			}
			AdeOperationManager.Instance.TryExecuteOperation(() =>
			{
				var cancellation = new CancellationTokenSource();
				return new AdeOngoingOperation
				{
					task = PickTimingTask(field, cancellation.Token).WithExceptionLogger(),
					cancellation = cancellation,
				};
			});
		}

		private async UniTask PickTimingTask(InputField field, CancellationToken cancellationToken)
		{
			picking = true;
			string original = field.text;
			root.SetActive(false);
			AdeToast.Instance.Show("请在轨道上点击选择时间");
			try
			{
				int timing = await AdeCursorManager.Instance.SelectTiming(Progress.Create<int>(t => field.text = t.ToString()), cancellationToken);
				field.text = timing.ToString();
			}
			catch (OperationCanceledException)
			{
				field.text = original;
			}
			finally
			{
				picking = false;
				root.SetActive(true);
				SaveFieldValues();
			}
		}

		private void OpenToolsFolder()
		{
			Directory.CreateDirectory(ToolsFolder);
			Application.OpenURL("file:///" + ToolsFolder.Replace('\\', '/'));
		}

		private void AddMarkingMenuEntry()
		{
			var clickToCreate = AdeClickToCreate.Instance;
			if (clickToCreate == null || clickToCreate.Entry == null || clickToCreate.Entry.Length == 0) return;
			var template = clickToCreate.Entry[0];
			if (template == null) return;
			var clone = Instantiate(template, template.transform.parent);
			clone.name = "ExternalTools";
			clone.StartupText = "外置工具";
			clone.HasSubMenu = false;
			clone.OnConfirmed = new UnityEngine.Events.UnityEvent();
			clone.OnConfirmed.AddListener(Open);
			clone.gameObject.SetActive(template.gameObject.activeSelf);
			clickToCreate.Entry = clickToCreate.Entry.Concat(new[] { clone }).ToArray();
		}

		// ---- UI

		private void SetResult(string text, bool error)
		{
			if (resultText == null) return;
			resultText.text = text;
			resultText.color = error ? ErrorColor : TextColor;
		}

		private void BuildUI()
		{
			font = AdeToast.Instance?.Content?.font ?? Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

			root = new GameObject("ExternalToolsCanvas", typeof(RectTransform));
			root.transform.SetParent(transform, false);
			var canvas = root.AddComponent<Canvas>();
			canvas.renderMode = RenderMode.ScreenSpaceOverlay;
			canvas.sortingOrder = 500;
			var scaler = root.AddComponent<CanvasScaler>();
			scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
			scaler.referenceResolution = new Vector2(1280, 720);
			scaler.matchWidthOrHeight = 0.5f;
			root.AddComponent<GraphicRaycaster>();

			// dim the editor behind the dialog and swallow clicks
			var dim = Rect("Dim", root.transform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
			dim.gameObject.AddComponent<Image>().color = new Color(0, 0, 0, 0.35f);

			var panel = Rect("Panel", root.transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-440, -300), new Vector2(440, 300));
			panel.gameObject.AddComponent<Image>().color = PanelColor;
			panel.gameObject.AddComponent<Outline>().effectColor = new Color(0, 0, 0, 0.25f);

			var header = Rect("Header", panel, new Vector2(0, 1), new Vector2(1, 1), new Vector2(0, -44), Vector2.zero);
			header.gameObject.AddComponent<Image>().color = HeaderColor;
			var title = Label(header, "外置工具", 22, Color.white, TextAnchor.MiddleLeft);
			Stretch(title.rectTransform, new Vector2(16, 0), new Vector2(-16, 0));
			var folder = Label(header, "Tools/*.lua, *.js", 14, new Color(1, 1, 1, 0.7f), TextAnchor.MiddleRight);
			Stretch(folder.rectTransform, new Vector2(16, 0), new Vector2(-16, 0));

			// left: tool list
			var listArea = Rect("ToolList", panel, new Vector2(0, 0), new Vector2(0, 1), new Vector2(12, 116), new Vector2(252, -56));
			listArea.gameObject.AddComponent<Image>().color = new Color(0.92f, 0.92f, 0.94f, 1f);
			listContent = ScrollArea(listArea);

			// right: parameters
			var right = Rect("Params", panel, new Vector2(0, 0), new Vector2(1, 1), new Vector2(264, 116), new Vector2(-12, -56));
			toolTitle = Label(right, "", 22, TextColor, TextAnchor.UpperLeft);
			toolTitle.fontStyle = FontStyle.Bold;
			var titleRect = toolTitle.rectTransform;
			titleRect.anchorMin = new Vector2(0, 1);
			titleRect.anchorMax = new Vector2(1, 1);
			titleRect.offsetMin = new Vector2(0, -30);
			titleRect.offsetMax = Vector2.zero;
			toolInfo = Label(right, "", 13, new Color(0.4f, 0.4f, 0.45f, 1f), TextAnchor.UpperLeft);
			var infoRect = toolInfo.rectTransform;
			infoRect.anchorMin = new Vector2(0, 1);
			infoRect.anchorMax = new Vector2(1, 1);
			infoRect.offsetMin = new Vector2(0, -50);
			infoRect.offsetMax = new Vector2(0, -32);
			var paramArea = Rect("ParamScroll", right, Vector2.zero, Vector2.one, Vector2.zero, new Vector2(0, -56));
			paramContent = ScrollArea(paramArea);

			// bottom: result + buttons
			var resultArea = Rect("Result", panel, new Vector2(0, 0), new Vector2(1, 0), new Vector2(12, 56), new Vector2(-12, 108));
			resultArea.gameObject.AddComponent<Image>().color = new Color(0.92f, 0.92f, 0.94f, 1f);
			resultText = Label(resultArea, "", 14, TextColor, TextAnchor.MiddleLeft);
			resultText.horizontalOverflow = HorizontalWrapMode.Wrap;
			resultText.verticalOverflow = VerticalWrapMode.Truncate;
			resultText.resizeTextForBestFit = true;
			resultText.resizeTextMinSize = 10;
			resultText.resizeTextMaxSize = 14;
			Stretch(resultText.rectTransform, new Vector2(8, 2), new Vector2(-8, -2));
			var bottom = Rect("Bottom", panel, new Vector2(0, 0), new Vector2(1, 0), new Vector2(12, 8), new Vector2(-12, 52));
			var buttons = new (string, Color, Color, Action)[]
			{
				("打开文件夹", ButtonColor, TextColor, OpenToolsFolder),
				("重新载入", ButtonColor, TextColor, Reload),
				("关闭", ButtonColor, TextColor, Close),
				("执行", PrimaryColor, Color.white, Execute),
			};
			for (int i = 0; i < buttons.Length; i++)
			{
				var (label, color, textColor, action) = buttons[i];
				var button = NewButton(bottom, label, color, textColor, action);
				var rect = (RectTransform)button.transform;
				rect.anchorMin = new Vector2(1, 0);
				rect.anchorMax = new Vector2(1, 1);
				float right0 = -(buttons.Length - 1 - i) * 112;
				rect.offsetMin = new Vector2(right0 - 104, 4);
				rect.offsetMax = new Vector2(right0, -4);
			}
		}

		private void RebuildToolList()
		{
			foreach (Transform child in listContent) Destroy(child.gameObject);
			toolButtons.Clear();
			float y = 0;
			foreach (var tool in tools)
			{
				var t = tool;
				var button = NewButton(listContent, tool.Name, ButtonColor, TextColor, () => SelectTool(t));
				var text = button.GetComponentInChildren<Text>();
				text.alignment = TextAnchor.MiddleLeft;
				text.rectTransform.offsetMin = new Vector2(10, 0);
				var rect = (RectTransform)button.transform;
				rect.anchorMin = new Vector2(0, 1);
				rect.anchorMax = new Vector2(1, 1);
				rect.offsetMin = new Vector2(6, y - 40);
				rect.offsetMax = new Vector2(-6, y - 4);
				y -= 40;
				toolButtons.Add(button);
			}
			listContent.sizeDelta = new Vector2(0, -y + 4);
		}

		private void RebuildParams()
		{
			foreach (Transform child in paramContent) Destroy(child.gameObject);
			fields.Clear();
			if (current == null)
			{
				toolTitle.text = "";
				toolInfo.text = "";
				paramContent.sizeDelta = Vector2.zero;
				return;
			}
			toolTitle.text = current.Name;
			toolInfo.text = $"{Path.GetFileName(current.File)} · {current.Id} · {(current.Kind == ToolScriptKind.Lua ? "Lua" : "JavaScript")}";
			var values = current.Values ?? current.Defaults;
			float y = 0;
			for (int i = 0; i < current.Params.Length; i++)
			{
				string name = current.Params[i];
				var row = Rect($"Param{i}", paramContent, new Vector2(0, 1), new Vector2(1, 1), new Vector2(0, y - 40), new Vector2(0, y - 4));
				var label = Label(row, name, 16, TextColor, TextAnchor.MiddleLeft);
				label.rectTransform.anchorMin = new Vector2(0, 0);
				label.rectTransform.anchorMax = new Vector2(0.42f, 1);
				label.rectTransform.offsetMin = new Vector2(4, 0);
				label.rectTransform.offsetMax = Vector2.zero;
				bool timing = TimingParam.IsMatch(name);
				var field = NewInputField(row, i < values.Length ? values[i] : "");
				var fieldRect = (RectTransform)field.transform;
				fieldRect.anchorMin = new Vector2(0.42f, 0);
				fieldRect.anchorMax = new Vector2(1, 1);
				fieldRect.offsetMin = Vector2.zero;
				fieldRect.offsetMax = new Vector2(timing ? -76 : -8, 0);
				fields.Add(field);
				if (timing)
				{
					var pick = NewButton(row, "选取", ButtonColor, TextColor, () => PickTiming(field));
					var pickRect = (RectTransform)pick.transform;
					pickRect.anchorMin = new Vector2(1, 0);
					pickRect.anchorMax = new Vector2(1, 1);
					pickRect.offsetMin = new Vector2(-70, 0);
					pickRect.offsetMax = new Vector2(-8, 0);
				}
				y -= 40;
			}
			paramContent.sizeDelta = new Vector2(0, -y + 4);
		}

		private static RectTransform Rect(string name, Transform parent, Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax)
		{
			var go = new GameObject(name, typeof(RectTransform));
			var rect = (RectTransform)go.transform;
			rect.SetParent(parent, false);
			rect.anchorMin = anchorMin;
			rect.anchorMax = anchorMax;
			rect.offsetMin = offsetMin;
			rect.offsetMax = offsetMax;
			return rect;
		}

		private static void Stretch(RectTransform rect, Vector2 offsetMin, Vector2 offsetMax)
		{
			rect.anchorMin = Vector2.zero;
			rect.anchorMax = Vector2.one;
			rect.offsetMin = offsetMin;
			rect.offsetMax = offsetMax;
		}

		private Text Label(Transform parent, string content, int size, Color color, TextAnchor alignment)
		{
			var rect = Rect("Text", parent, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
			var text = rect.gameObject.AddComponent<Text>();
			text.font = font;
			text.fontSize = size;
			text.color = color;
			text.alignment = alignment;
			text.text = content;
			text.raycastTarget = false;
			text.horizontalOverflow = HorizontalWrapMode.Overflow;
			return text;
		}

		private Button NewButton(Transform parent, string label, Color color, Color textColor, Action onClick)
		{
			var rect = Rect("Button", parent, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
			var image = rect.gameObject.AddComponent<Image>();
			image.color = color;
			var button = rect.gameObject.AddComponent<Button>();
			button.targetGraphic = image;
			button.onClick.AddListener(() => onClick());
			var text = Label(rect, label, 16, textColor, TextAnchor.MiddleCenter);
			text.horizontalOverflow = HorizontalWrapMode.Wrap;
			return button;
		}

		private InputField NewInputField(Transform parent, string value)
		{
			var rect = Rect("Input", parent, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
			var image = rect.gameObject.AddComponent<Image>();
			image.color = Color.white;
			rect.gameObject.AddComponent<Outline>().effectColor = new Color(0, 0, 0, 0.2f);
			var text = Label(rect, "", 16, TextColor, TextAnchor.MiddleLeft);
			text.supportRichText = false;
			text.rectTransform.offsetMin = new Vector2(8, 0);
			text.rectTransform.offsetMax = new Vector2(-8, 0);
			var field = rect.gameObject.AddComponent<InputField>();
			field.targetGraphic = image;
			field.textComponent = text;
			field.lineType = InputField.LineType.SingleLine;
			field.text = value ?? "";
			return field;
		}

		private static RectTransform ScrollArea(RectTransform area)
		{
			var viewport = Rect("Viewport", area, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
			viewport.gameObject.AddComponent<RectMask2D>();
			viewport.gameObject.AddComponent<Image>().color = new Color(0, 0, 0, 0);
			var content = Rect("Content", viewport, new Vector2(0, 1), new Vector2(1, 1), Vector2.zero, Vector2.zero);
			content.pivot = new Vector2(0.5f, 1);
			var scroll = area.gameObject.AddComponent<ScrollRect>();
			scroll.viewport = viewport;
			scroll.content = content;
			scroll.horizontal = false;
			scroll.movementType = ScrollRect.MovementType.Clamped;
			scroll.scrollSensitivity = 30;
			return content;
		}
	}
}
