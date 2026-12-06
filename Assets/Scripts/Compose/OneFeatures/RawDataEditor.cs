using System.Collections.Generic;
using System.Linq;
using Arcade.Aff;
using Arcade.Compose.Command;
using Arcade.Compose.Editing;
using Arcade.Gameplay;
using Arcade.Gameplay.Chart;
using UnityEngine;
using UnityEngine.UI;

namespace Arcade.Compose.OneFeatures
{
	// 原始数据编辑: edit the selected notes as .aff text. Applying replaces the selection with whatever
	// the text describes (one undoable command); the notes stay in their timing group.
	public class RawDataEditor : MonoBehaviour
	{
		public static RawDataEditor Instance { get; private set; }

		private GameObject root;
		private InputField field;
		private Text status, titleText;
		private List<ArcEvent> originals = new List<ArcEvent>();
		private ArcTimingGroup timingGroup;

		private void Awake()
		{
			Instance = this;
		}

		public bool IsOpen => root != null && root.activeSelf;

		private void Update()
		{
			if (IsOpen && AdeInputManager.Instance.Inputs.Cancel.WasPressedThisFrame()) Close();
		}

		public void Open()
		{
			if (!ArcGameplayManager.Instance.IsLoaded) { AdeToast.Instance.Show("请先加载谱面"); return; }
			if (AdeOperationManager.Instance.HasOngoingOperation) { AdeToast.Instance.Show("有正在进行的操作，不能执行其他操作"); return; }
			var selected = AdeSelectionManager.Instance.SelectedNotes;
			if (selected.Count == 0) { AdeToast.Instance.Show("请先选中物件"); return; }

			// arctaps are written inside their arc, so editing one means editing the arc
			var events = new List<ArcEvent>();
			foreach (var note in selected)
			{
				ArcEvent e = note is ArcArcTap arctap ? arctap.Arc : note;
				if (e != null && !events.Contains(e)) events.Add(e);
			}
			var groups = events.Select(e => (e as IHasTimingGroup)?.TimingGroup).Distinct().ToList();
			if (groups.Count > 1)
			{
				AdeToast.Instance.Show("选中的物件属于不同的时间组，无法一起编辑");
				return;
			}
			timingGroup = groups[0];
			originals = events.OrderBy(e => e.Timing).ToList();

			if (root == null) BuildUI();
			root.SetActive(true);
			titleText.text = $"原始数据编辑（{originals.Count} 个物件{(timingGroup == null ? "" : $"，时间组 {timingGroup.Id}")}）";
			field.text = string.Join("\n", originals.OfType<IIntoRawItem>().Select(e => ArcaeaFileFormat.ItemToString(e.IntoRawItem()).TrimEnd()));
			SetStatus("每行一个物件，可修改、删除或添加 tap / hold / arc。应用后可用 Ctrl+Z 撤销。", false);
			field.ActivateInputField();
		}

		public void Close()
		{
			if (root != null) root.SetActive(false);
			OneUi.ClearFocus();
		}

		private void Apply()
		{
			if (AdeOperationManager.Instance.HasOngoingOperation) { SetStatus("有正在进行的操作", true); return; }
			// the editor still holds the notes it was opened with; they may have been deleted meanwhile
			if (originals.OfType<ArcNote>().Any(n => !IsInChart(n)))
			{
				SetStatus("打开编辑器后谱面已变化，请关闭后重新打开", true);
				return;
			}
			var raw = ArcaeaFileFormat.ParseFromText("AudioOffset:0\n-\n" + field.text);
			if (raw.error.Count > 0)
			{
				SetStatus("格式错误：\n" + string.Join("\n", raw.error.Take(4).Select(FixLineNumber)), true);
				return;
			}
			var added = new List<ArcNote>();
			foreach (var item in raw.items)
			{
				switch (item)
				{
					case RawAffTap tap: added.Add(new ArcTap(tap, timingGroup)); break;
					case RawAffHold hold: added.Add(new ArcHold(hold, timingGroup)); break;
					case RawAffArc arc: added.Add(new ArcArc(arc, timingGroup)); break;
					default:
						SetStatus("只支持 tap、hold、arc（timing、camera、scenecontrol、timinggroup 请在其他地方编辑）", true);
						return;
				}
			}
			var commands = new List<ICommand>();
			foreach (var e in originals) commands.Add(new RemoveArcEventCommand(e));
			foreach (var n in added) commands.Add(new AddArcEventCommand(n));
			AdeSelectionManager.Instance.DeselectAllNotes();
			AdeCommandManager.Instance.Add(new BatchCommand(commands.ToArray(), "原始数据编辑"));
			ArcGameplayManager.Instance.ResetJudge();
			foreach (var n in added) AdeSelectionManager.Instance.SelectNote(n);
			string warnings = raw.warning.Count > 0 ? $"\n警告：{string.Join("；", raw.warning.Take(3).Select(FixLineNumber))}" : "";
			AdeToast.Instance.Show($"原始数据编辑：删除 {originals.Count}，添加 {added.Count}{warnings}");
			Close();
		}

		// the parser counts the two header lines we prepend
		private static string FixLineNumber(string message)
		{
			var match = System.Text.RegularExpressions.Regex.Match(message, @"第 (\d+) 行");
			if (!match.Success) return message;
			int line = int.Parse(match.Groups[1].Value) - 2;
			return message.Substring(0, match.Index) + $"第 {line} 行" + message.Substring(match.Index + match.Length);
		}

		private static bool IsInChart(ArcNote note)
		{
			switch (note)
			{
				case ArcTap tap: return ArcTapNoteManager.Instance.Taps.Contains(tap);
				case ArcHold hold: return ArcHoldNoteManager.Instance.Holds.Contains(hold);
				case ArcArc arc: return ArcArcManager.Instance.Arcs.Contains(arc);
			}
			return true;
		}

		private void SetStatus(string text, bool error)
		{
			status.text = text;
			status.color = error ? OneUi.ErrorColor : OneUi.MutedTextColor;
		}

		private void BuildUI()
		{
			root = OneUi.Canvas("RawDataEditorCanvas", transform, 520);
			var body = OneUi.Dialog(root, "原始数据编辑", new Vector2(900, 600), out titleText, out _);
			var editorArea = OneUi.Rect("Editor", body, Vector2.zero, Vector2.one, new Vector2(12, 112), new Vector2(-12, -12));
			field = OneUi.Input(editorArea, "", true, 15);
			OneUi.Stretch((RectTransform)field.transform, Vector2.zero, Vector2.zero);
			field.textComponent.font = OneUi.Font;
			var statusArea = OneUi.Rect("Status", body, Vector2.zero, new Vector2(1, 0), new Vector2(12, 56), new Vector2(-12, 106));
			status = OneUi.Label(statusArea, "", 14, OneUi.MutedTextColor, TextAnchor.MiddleLeft);
			status.horizontalOverflow = HorizontalWrapMode.Wrap;
			status.resizeTextForBestFit = true;
			status.resizeTextMinSize = 10;
			status.resizeTextMaxSize = 14;
			var buttons = OneUi.Rect("Buttons", body, Vector2.zero, new Vector2(1, 0), new Vector2(12, 10), new Vector2(-12, 50));
			var layout = buttons.gameObject.AddComponent<HorizontalLayoutGroup>();
			layout.childAlignment = TextAnchor.MiddleRight;
			layout.spacing = 8;
			layout.childControlWidth = true;
			layout.childControlHeight = true;
			layout.childForceExpandWidth = false;
			OneUi.RowButton(buttons, "取消", Close, 110);
			OneUi.RowButton(buttons, "应用", Apply, 110, true);
		}
	}
}
