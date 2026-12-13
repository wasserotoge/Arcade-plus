using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Arcade.Gameplay;
using Arcade.Util.Loader;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.UI;

namespace Arcade.Compose.OneFeatures
{
	// Ctrl+P: settings and tools ported from Arcade-One.
	public class OneSettingsPanel : MonoBehaviour
	{
		public static OneSettingsPanel Instance { get; private set; }

		private static readonly string[] Tabs = { "通用", "音轨颜色", "项目信息", "工具", "渲染", "快捷键" };
		private static readonly string[] OffOn = { "关闭", "开启" };

		private GameObject root;
		private RectTransform contentArea;
		private OneUi.Choice tabChoice;
		private int currentTab;
		private Text messageText;

		// BPM detection state (runs on a worker thread)
		private Task<List<BpmDetector.Candidate>> bpmTask;
		private float bpmProgress;
		private List<BpmDetector.Candidate> bpmResult;
		private string bpmError;
		private Text bpmStatus;
		private RectTransform bpmList;

		public bool IsOpen => root != null && root.activeSelf;

		private void Awake()
		{
			Instance = this;
		}

		public static void ShowMessage(string message)
		{
			if (Instance != null && Instance.IsOpen && Instance.messageText != null)
			{
				Instance.messageText.text = message;
			}
			AdeToast.Instance.Show(message.Length > 120 ? message.Substring(0, 120) + "…" : message);
		}

		public void Toggle()
		{
			if (IsOpen) Close(); else Open();
		}

		public void Open(int tab = -1)
		{
			if (root == null) Build();
			root.SetActive(true);
			if (tab >= 0) currentTab = tab;
			tabChoice.Set(currentTab, false);
			ShowTab(currentTab);
		}

		public void Close()
		{
			if (root == null) return;
			OneUi.ClearFocus();
			root.SetActive(false);
		}

		private void Update()
		{
			if (IsOpen && AdeInputManager.Instance.CurrentRebindingButton == null
				&& AdeInputManager.Instance.CheckHotkeyActionPressed(AdeInputManager.Instance.Inputs.Cancel))
			{
				Close();
			}
			if (bpmTask != null) UpdateBpmTask();
		}

		private void Build()
		{
			root = OneUi.Canvas("OneSettingsCanvas", transform, 510);
			var body = OneUi.Dialog(root, "Arcade-One 功能", new Vector2(900, 600), out _, out var header);

			var tabRow = OneUi.Rect("Tabs", body, new Vector2(0, 1), new Vector2(1, 1), new Vector2(12, -46), new Vector2(-12, -8));
			var layout = tabRow.gameObject.AddComponent<HorizontalLayoutGroup>();
			layout.spacing = 6; layout.childControlWidth = true; layout.childControlHeight = true; layout.childForceExpandWidth = false;
			tabChoice = new OneUi.Choice(tabRow, Tabs, currentTab, i => { currentTab = i; ShowTab(i); }, 120);

			var messageHolder = OneUi.Rect("Message", body, new Vector2(0, 0), new Vector2(1, 0), new Vector2(16, 6), new Vector2(-16, 34));
			messageText = OneUi.Label(messageHolder, "", 13, OneUi.MutedTextColor, TextAnchor.MiddleLeft);
			messageText.horizontalOverflow = HorizontalWrapMode.Wrap;

			contentArea = OneUi.Rect("Content", body, Vector2.zero, Vector2.one, new Vector2(4, 36), new Vector2(-4, -52));

			// last child of the panel, so nothing is drawn (or raycast) over it
			var close = OneUi.Button(header.parent, "关闭 (Esc)", Close);
			var closeRect = (RectTransform)close.transform;
			closeRect.anchorMin = new Vector2(1, 1); closeRect.anchorMax = new Vector2(1, 1);
			closeRect.offsetMin = new Vector2(-118, -38); closeRect.offsetMax = new Vector2(-8, -6);
		}

		private void ShowTab(int tab)
		{
			for (int i = contentArea.childCount - 1; i >= 0; i--) Destroy(contentArea.GetChild(i).gameObject);
			var scroll = contentArea.GetComponent<ScrollRect>();
			if (scroll != null) DestroyImmediate(scroll);
			bpmStatus = null; bpmList = null;
			messageText.text = "";
			var column = OneUi.ScrollColumn(contentArea);
			switch (tab)
			{
				case 0: BuildGeneral(column); break;
				case 1: BuildColors(column); break;
				case 2: BuildProject(column); break;
				case 3: BuildTools(column); break;
				case 4: BuildRender(column); break;
				case 5: BuildHotkeys(column); break;
			}
		}

		private static void Save() => OnePreferences.Save();

		// ---- skin import

		private static void ImportSkin()
		{
			string skinFolder = AdeSkinHost.Instance.SkinFolderPath;
			if (Application.isMobilePlatform)
			{
				string documents = Util.Platform.AppFolders.UserDataRoot;
				var candidates = Util.Platform.SkinPackage.FindCandidates(
					new[] { documents, Path.Combine(documents, "Inbox") },
					Util.Platform.MobileProjectPicker.IsAppFolder);
				Util.Platform.MobileProjectPicker.ShowList("导入皮肤",
					"列出「我的 iPad › Arcade-plus」里的皮肤文件夹和 .zip。选择后会替换当前皮肤。",
					candidates, "（没有找到皮肤：请先用「文件」App 放入皮肤文件夹或 .zip）",
					picked => { if (picked != null) DoImportSkin(picked, skinFolder); });
				return;
			}
			string folder = Util.Shell.FileBrowser.OpenFolderDialog("选择 Arcade-plus 皮肤文件夹（含 Arcade-editor-skin.json、Playfield、UI、Sound）");
			if (folder != null) DoImportSkin(folder, skinFolder);
		}

		private static void DoImportSkin(string source, string skinFolder)
		{
			if (Path.GetFullPath(source).TrimEnd('/', '\\') == Path.GetFullPath(skinFolder).TrimEnd('/', '\\'))
			{
				ShowMessage("这已经是当前使用的皮肤文件夹");
				return;
			}
			try
			{
				Util.Platform.SkinPackage.Import(source, skinFolder);
			}
			catch (Exception ex)
			{
				Debug.LogWarning("[skin] import failed: " + ex);
				ShowMessage("导入失败：" + ex.Message);
				return;
			}
			ReloadSkin();
			AdeToast.Instance.Show("已导入皮肤：" + Path.GetFileNameWithoutExtension(source));
		}

		private static void RemoveSkin()
		{
			try
			{
				Util.Platform.SkinPackage.RemoveSkin(AdeSkinHost.Instance.SkinFolderPath);
			}
			catch (Exception ex)
			{
				Debug.LogWarning("[skin] remove failed: " + ex);
				ShowMessage("操作失败：" + ex.Message);
				return;
			}
			ReloadSkin();
			AdeToast.Instance.Show("已恢复内置皮肤");
		}

		private static void ReloadSkin()
		{
			// the stock skin dialog also refreshes its theme/option lists
			if (Arcade.Compose.Dialog.AdeSkinDialogContent.Instance != null) Arcade.Compose.Dialog.AdeSkinDialogContent.Instance.ReloadSkinFolder();
			else AdeSkinHost.Instance.LoadSkinDatas();
		}

		// ---- 通用

		private void BuildGeneral(RectTransform column)
		{
			var p = OnePreferences.Current;
			OneUi.Heading(column, "编辑");
			var row = OneUi.Row(column);
			OneUi.RowLabel(row, "滚动灵敏度");
			OneUi.RowSlider(row, 0.25f, 4f, p.ScrollSensitivity, v => OneUi.F(v) + "×", v => { p.ScrollSensitivity = Mathf.Round(v * 4) / 4; Save(); });
			OneUi.Paragraph(column, "滚轮每一格移动的网格线数。小于 1 时需要滚多格才移动一次。");

			row = OneUi.Row(column);
			OneUi.RowLabel(row, "中键拖曳");
			new OneUi.Choice(row, new[] { "拖时间", "拖位置" }, p.MiddleDrag == MiddleDragMode.Position ? 1 : 0, v => { p.MiddleDrag = v == 1 ? MiddleDragMode.Position : MiddleDragMode.Timing; Save(); });
			OneUi.Paragraph(column, "按住鼠标中键拖曳，修改选中物件在画面上离光标最近的一端：拖时间改起点或终点时间（吸附网格）；拖位置改 arc 起点或终点坐标，tap/hold 改轨道。光标离开轨道也能继续拖。拖 hold/arc 终点时按 Q 播放不会中断，终点会跟着谱面延伸，松开中键确定。整体移动请用剪切粘贴。Alt+D 切换。");

			OneUi.Heading(column, "画面");
			row = OneUi.Row(column);
			if (Application.isMobilePlatform)
			{
				// iOS/Android always sync to the display; offer the 3D render height instead
				int[] heights = { 0, 1440, 1080, 900, 720 };
				int heightIndex = Math.Max(0, Array.IndexOf(heights, p.MobileRenderHeight));
				OneUi.RowLabel(row, "渲染分辨率");
				new OneUi.Choice(row, new[] { "原生", "1440p", "1080p", "900p", "720p" }, heightIndex, v => { p.MobileRenderHeight = heights[v]; Save(); OneGraphics.Apply(); }, 84);
				OneUi.Paragraph(column, "游戏画面以较低分辨率渲染再放大，界面文字保持原生分辨率。数值越低越流畅。");
			}
			else
			{
				OneUi.RowLabel(row, "垂直同步 (VSync)");
				new OneUi.Choice(row, OffOn, p.VSync ? 1 : 0, v => { p.VSync = v == 1; Save(); OneGraphics.Apply(); });
			}
			row = OneUi.Row(column);
			OneUi.RowLabel(row, "低延迟模式");
			new OneUi.Choice(row, OffOn, p.LowLatency ? 1 : 0, v => { p.LowLatency = v == 1; Save(); OneGraphics.Apply(); });
			row = OneUi.Row(column);
			OneUi.RowLabel(row, "抗锯齿");
			new OneUi.Choice(row, new[] { "关闭", "MSAA 2×", "MSAA 4×", "MSAA 8×", "FXAA", "SMAA" }, (int)p.AntiAliasing, v => { p.AntiAliasing = (AntiAliasingMode)v; Save(); OneGraphics.Apply(); }, 84);
			row = OneUi.Row(column);
			OneUi.RowLabel(row, "后处理 (Bloom)");
			new OneUi.Choice(row, OffOn, p.PostProcessing ? 1 : 0, v => { p.PostProcessing = v == 1; Save(); OneGraphics.Apply(); });
			OneUi.RowSlider(row, 0, 3, p.BloomIntensity, v => OneUi.F(v), v => { p.BloomIntensity = v; Save(); OneGraphics.Apply(); }, 180);

			OneUi.Heading(column, "皮肤");
			row = OneUi.Row(column);
			OneUi.RowButton(row, "导入皮肤…", ImportSkin, 130, true);
			OneUi.RowButton(row, "恢复内置皮肤", RemoveSkin, 130);
			OneUi.Paragraph(column, Application.isMobilePlatform
				? "把皮肤文件夹或 .zip（Arcade-plus 外部皮肤格式：Arcade-editor-skin.json、Playfield、UI、Sound）放进「文件」App 的「我的 iPad › Arcade-plus」，再点「导入皮肤」。会替换当前皮肤；被替换的皮肤保留为隐藏的 .Skin.previous，直到下次导入。"
				: "选择一个 Arcade-plus 外部皮肤文件夹（含 Arcade-editor-skin.json、Playfield、UI、Sound），复制到程序目录的 Skin。会替换当前皮肤；被替换的皮肤保留为 .Skin.previous，直到下次导入。");

			OneUi.Heading(column, "游玩界面");
			row = OneUi.Row(column);
			OneUi.RowLabel(row, "FR/PM 指示");
			new OneUi.Choice(row, new[] { "关闭", "界面顶端", "连击数量" }, (int)p.FrPmIndicator, v => { p.FrPmIndicator = (FrPmIndicatorMode)v; Save(); });
			OneUi.Paragraph(column, "自动播放时物件都按 Pure 计算，所以一直显示 PM。");
			row = OneUi.Row(column);
			OneUi.RowLabel(row, "判定显示");
			new OneUi.Choice(row, new[] { "关闭", "文字", "皮肤" }, (int)p.JudgeDisplay, v => { p.JudgeDisplay = (JudgeDisplayMode)v; Save(); });
			row = OneUi.Row(column);
			OneUi.RowLabel(row, "Far 显示 Early/Late");
			new OneUi.Choice(row, OffOn, p.JudgeEarlyLate ? 1 : 0, v => { p.JudgeEarlyLate = v == 1; Save(); });
			OneUi.Paragraph(column, "在打击线上方显示 PURE / FAR / LOST。「皮肤」使用皮肤 Playfield/Judge 里的 Pure.png、Far.png、Lost.png（可选 judge.json 调整大小、时长），缺图时用文字。目前只有自动播放，所以只会出现 PURE；以后加入真正的试玩判定时会显示 FAR / LOST 和 Early/Late。");
			row = OneUi.Row(column);
			OneUi.RowLabel(row, "自定义 scenecontrol");
			new OneUi.Choice(row, OffOn, p.SceneControlScripts ? 1 : 0, v => { p.SceneControlScripts = v == 1; Save(); SceneScriptHost.Instance?.Reload(); });
			OneUi.RowButton(row, "重新加载脚本", () =>
			{
				SceneScriptHost.Instance?.Reload();
				var host = SceneScriptHost.Instance;
				string loaded = host == null ? "" : string.Join("、", host.LoadedTypes);
				messageText.text = host != null && host.Errors.Count > 0 ? string.Join("\n", host.Errors) : (loaded.Length > 0 ? "已加载：" + loaded : "谱面中没有可用脚本的 scenecontrol");
			}, 130);
			if (!Application.isMobilePlatform)
			{
				OneUi.RowButton(row, "打开脚本目录", () =>
				{
					Directory.CreateDirectory(SceneScriptHost.GlobalFolder);
					Util.Shell.FileBrowser.OpenExplorer(SceneScriptHost.ProjectFolder != null && Directory.Exists(SceneScriptHost.ProjectFolder) ? SceneScriptHost.ProjectFolder : SceneScriptHost.GlobalFolder);
				}, 130);
			}
			OneUi.Paragraph(column, "scenecontrol(t, 类型, ...) 中 Arcade-plus 不认识的类型，会去项目的 Scenecontrol 文件夹或程序目录的 Scenecontrol 文件夹找同名 .lua/.js 脚本执行。说明见 SCENECONTROL.md。");
		}

		// ---- 音轨颜色

		private void BuildColors(RectTransform column)
		{
			var s = OnePreferences.Current.ArcColors;
			var fields = new Dictionary<string, InputField>();
			OneUi.Heading(column, "Arc 颜色");
			var row = OneUi.Row(column);
			OneUi.RowLabel(row, "覆盖皮肤颜色");
			new OneUi.Choice(row, OffOn, s.Enabled ? 1 : 0, v => { s.Enabled = v == 1; Save(); ArcColors.Apply(); });

			OneUi.Heading(column, "预设");
			row = OneUi.Row(column);
			foreach (var preset in ArcColors.Presets)
			{
				var p = preset;
				OneUi.RowButton(row, p.Name, () =>
				{
					s.Preset = p.Name; s.Blue = p.Blue; s.Red = p.Red; s.Green = p.Green; s.Void = p.Void; s.Enabled = true;
					foreach (var pair in new[] { ("Blue", p.Blue), ("Red", p.Red), ("Green", p.Green), ("Void", p.Void) })
					{
						OneUi.TryParseHex(pair.Item2, out Color c);
						OneUi.SetColorField(fields[pair.Item1], c);
					}
					Save(); ArcColors.Apply();
					ShowTab(1);
				}, 126);
			}
			OneUi.Paragraph(column, "预设参考 Arcade-One 的列表，色值是近似值，可以再逐项修改。");

			OneUi.Heading(column, "自定义");
			foreach (var item in new[] { ("Blue", "蓝 (color 0)"), ("Red", "红 (color 1)"), ("Green", "绿 (color 2)"), ("Void", "黑线 (skyline)") })
			{
				string key = item.Item1;
				row = OneUi.Row(column);
				OneUi.RowLabel(row, item.Item2);
				string hex = key == "Blue" ? s.Blue : key == "Red" ? s.Red : key == "Green" ? s.Green : s.Void;
				OneUi.TryParseHex(hex, out Color color);
				fields[key] = OneUi.RowColor(row, color, c =>
				{
					string value = OneUi.ToHex(c);
					if (key == "Blue") s.Blue = value; else if (key == "Red") s.Red = value; else if (key == "Green") s.Green = value; else s.Void = value;
					s.Preset = "";
					s.Enabled = true;
					Save(); ArcColors.Apply();
				});
			}
			row = OneUi.Row(column);
			OneUi.RowButton(row, "恢复皮肤颜色", () => { s.Enabled = false; Save(); ArcColors.Apply(); ShowTab(1); }, 140);
			if (!string.IsNullOrEmpty(s.Preset)) OneUi.Paragraph(column, "当前预设：" + s.Preset);
		}

		// ---- 项目信息

		private void BuildProject(RectTransform column)
		{
			var pm = AdeProjectManager.Instance;
			var meta = pm.CurrentProjectMetadata;
			if (meta == null)
			{
				OneUi.Paragraph(column, "请先打开项目。", 15);
				return;
			}
			OneUi.Heading(column, "曲目");
			var row = OneUi.Row(column);
			OneUi.RowLabel(row, "曲名");
			OneUi.RowInput(row, meta.Title, v => { meta.Title = v; pm.Name.SetTextWithoutNotify(v); pm.SaveMetadata(); });
			row = OneUi.Row(column);
			OneUi.RowLabel(row, "曲师");
			OneUi.RowInput(row, meta.Artist, v => { meta.Artist = v; pm.Composer.SetTextWithoutNotify(v); pm.SaveMetadata(); });
			row = OneUi.Row(column);
			OneUi.RowLabel(row, "绘师");
			OneUi.RowInput(row, meta.Illustrator, v => { meta.Illustrator = v; pm.SaveMetadata(); });

			string[] diffNames = { "Past", "Present", "Future", "Beyond", "Eternal" };
			OneUi.Heading(column, $"当前难度：{(pm.CurrentDifficulty >= 0 && pm.CurrentDifficulty < diffNames.Length ? diffNames[pm.CurrentDifficulty] : pm.CurrentDifficulty.ToString())}");
			var diff = pm.CurrentDifficultyMetadata(false);
			row = OneUi.Row(column);
			OneUi.RowLabel(row, "谱师");
			OneUi.RowInput(row, diff?.ChartDesigner, v => { pm.CurrentDifficultyMetadata(true).ChartDesigner = v; pm.SaveMetadata(); });
			row = OneUi.Row(column);
			OneUi.RowLabel(row, "定级");
			OneUi.RowInput(row, diff?.Rating, v => { pm.CurrentDifficultyMetadata(true).Rating = v; pm.Diff.SetTextWithoutNotify(v); pm.SaveMetadata(); });
			OneUi.Paragraph(column, "保存在 Arcade/Project.arcade。谱师按难度分别记录，切换难度后重新打开本页即可编辑其他难度。");

			OneUi.Heading(column, "导出");
			row = OneUi.Row(column);
			OneUi.RowButton(row, "导出 songlist 条目", ExportSonglist, 170);
			OneUi.Paragraph(column, "写出 Arcade/songlist.json：Arcaea 格式的单曲条目（曲名、曲师、绘师、BPM、各难度谱师与定级），可以直接贴进 songlist。");
		}

		private void ExportSonglist()
		{
			var pm = AdeProjectManager.Instance;
			var meta = pm.CurrentProjectMetadata;
			if (meta == null) return;
			string id = new string(Path.GetFileName(pm.CurrentProjectFolder.TrimEnd('/', '\\')).ToLowerInvariant().Where(c => char.IsLetterOrDigit(c) || c == '_').ToArray());
			var difficulties = new List<object>();
			for (int i = 0; i < AdeProjectManager.DIFFICULTY_COUNT; i++)
			{
				var d = meta.Difficulties != null && i < meta.Difficulties.Length ? meta.Difficulties[i] : null;
				if (!File.Exists(Path.Combine(pm.CurrentProjectFolder, $"{i}.aff"))) continue;
				string ratingText = d?.Rating ?? "";
				bool plus = ratingText.EndsWith("+");
				int.TryParse(ratingText.TrimEnd('+'), NumberStyles.Integer, CultureInfo.InvariantCulture, out int rating);
				var entry = new Dictionary<string, object>
				{
					["ratingClass"] = i,
					["chartDesigner"] = d?.ChartDesigner ?? "",
					["jacketDesigner"] = meta.Illustrator ?? "",
					["rating"] = rating,
				};
				if (plus) entry["ratingPlus"] = true;
				difficulties.Add(entry);
			}
			// bpm_base: the chart's first timing; bpm: the display text, "min-max" when the tempo changes
			var tempos = ArcTimingManager.Instance.Timings?.Where(t => t.Bpm > 0).OrderBy(t => t.Timing).Select(t => t.Bpm).ToList() ?? new List<float>();
			float bpm = tempos.Count > 0 ? tempos[0] : meta.BaseBpm > 0 ? meta.BaseBpm : ArcTimingManager.Instance.BaseBpm;
			string bpmText = tempos.Count > 1 && tempos.Min() != tempos.Max() ? $"{OneUi.F(tempos.Min(), "0")}-{OneUi.F(tempos.Max(), "0")}" : OneUi.F(bpm);
			var song = new Dictionary<string, object>
			{
				["idx"] = 0,
				["id"] = string.IsNullOrEmpty(id) ? "custom" : id,
				["title_localized"] = new Dictionary<string, string> { ["en"] = meta.Title ?? "" },
				["artist"] = meta.Artist ?? "",
				["bpm"] = bpmText,
				["bpm_base"] = bpm,
				["set"] = "single",
				["purchase"] = "",
				["audioPreview"] = 0,
				["audioPreviewEnd"] = 15000,
				["side"] = 0,
				["bg"] = "",
				["date"] = DateTimeOffset.Now.ToUnixTimeSeconds(),
				["version"] = "1.0",
				["difficulties"] = difficulties,
			};
			string path = Path.Combine(pm.ProjectArcadeFolder, "songlist.json");
			File.WriteAllText(path, JsonConvert.SerializeObject(new Dictionary<string, object> { ["songs"] = new[] { song } }, Formatting.Indented));
			ShowMessage("已导出 " + path);
		}

		// ---- 工具

		private void BuildTools(RectTransform column)
		{
			OneUi.Heading(column, "BPM 自动测定");
			var row = OneUi.Row(column);
			OneUi.RowButton(row, bpmTask == null ? "分析音频" : "分析中…", StartBpmDetection, 130, true);
			var statusHolder = OneUi.Rect("Status", row);
			OneUi.Size(statusHolder, 100, -1, 1);
			bpmStatus = OneUi.Label(statusHolder, "", 14, OneUi.MutedTextColor, TextAnchor.MiddleLeft);
			bpmList = OneUi.Rect("Candidates", column);
			var listLayout = bpmList.gameObject.AddComponent<VerticalLayoutGroup>();
			listLayout.spacing = 6; listLayout.childControlHeight = true; listLayout.childControlWidth = true; listLayout.childForceExpandHeight = false;
			OneUi.Paragraph(column, "分析整首曲子的节拍（60–300 BPM），列出最可能的几个结果。半速/倍速也会列出，请按听感选择。");
			ShowBpmResult();

			OneUi.Heading(column, "编辑");
			row = OneUi.Row(column);
			OneUi.RowButton(row, "段落选择 (Ctrl+R)", () => { Close(); OneEditing.RangeSelect(); }, 180);
			OneUi.RowButton(row, "跳到选中物件 (Ctrl+J)", () => { OneEditing.JumpToSelection(); }, 200);
			OneUi.RowButton(row, "原始数据编辑 (Ctrl+E)", () => { Close(); RawDataEditor.Instance.Open(); }, 200);
			OneUi.Paragraph(column, "选中 arc 后：Alt+Q 切换黑线，Alt+W 切换颜色，Alt+E 形状互换（S↔B、si↔so 等），Alt+R 依序轮换形状。");
		}

		private void StartBpmDetection()
		{
			if (bpmTask != null) return;
			var clip = ArcAudioManager.Instance.Clip;
			if (clip == null) { bpmError = "请先加载谱面"; ShowBpmResult(); return; }
			if (!Loader.TryGetAudioData(clip, out float[] data, out int channels, out int sampleRate))
			{
				bpmError = "无法读取音频数据";
				ShowBpmResult();
				return;
			}
			bpmError = null;
			bpmResult = null;
			bpmProgress = 0;
			bpmTask = Task.Run(() => BpmDetector.Detect(data, channels, sampleRate, p => bpmProgress = p));
			ShowBpmResult();
		}

		private void UpdateBpmTask()
		{
			if (!bpmTask.IsCompleted)
			{
				if (bpmStatus != null) bpmStatus.text = $"分析中… {bpmProgress * 100:0}%";
				return;
			}
			if (bpmTask.IsFaulted)
			{
				bpmError = bpmTask.Exception?.GetBaseException().Message;
				Debug.LogWarning("[bpm] " + bpmTask.Exception);
			}
			else
			{
				bpmResult = bpmTask.Result;
			}
			bpmTask = null;
			if (IsOpen && currentTab == 3) ShowTab(3);
		}

		private void ShowBpmResult()
		{
			if (bpmStatus == null) return;
			if (bpmTask != null) { bpmStatus.text = "分析中…"; return; }
			if (bpmError != null) { bpmStatus.text = bpmError; bpmStatus.color = OneUi.ErrorColor; return; }
			if (bpmResult == null) { bpmStatus.text = "当前基准 BPM：" + OneUi.F(ArcTimingManager.Instance.BaseBpm); return; }
			if (bpmResult.Count == 0) { bpmStatus.text = "没有找到明显的节拍"; return; }
			bpmStatus.text = "结果（分数越高越可信）：";
			var gm = ArcGameplayManager.Instance;
			foreach (var candidate in bpmResult.Take(5))
			{
				var c = candidate;
				var row = OneUi.Row(bpmList);
				string bpmText = c.Bpm.ToString(Math.Abs(c.Bpm - Math.Round(c.Bpm)) < 0.005 ? "0" : "0.00", CultureInfo.InvariantCulture);
				int firstBeatChart = Mathf.RoundToInt((float)c.FirstBeatMs) - gm.ChartAudioOffset;
				OneUi.RowLabel(row, $"{bpmText} BPM", 120).fontStyle = FontStyle.Bold;
				OneUi.RowLabel(row, $"分数 {c.Score:0.00}   第一拍 {firstBeatChart} ms", 240);
				OneUi.RowButton(row, "设为基准 BPM", () =>
				{
					var pm = AdeProjectManager.Instance;
					pm.BaseBpm.text = bpmText;
					pm.OnBaseBpmEdited();
					bpmStatus.text = "基准 BPM 已设为 " + bpmText;
				}, 130);
				OneUi.RowButton(row, "跳到第一拍", () =>
				{
					if (!gm.IsLoaded) return;
					gm.ChartTiming = Mathf.Clamp(firstBeatChart, gm.AllBeginChartTiming, gm.AllEndChartTiming);
					gm.ResetJudge();
				}, 110);
			}
		}

		// ---- 渲染

		private void BuildRender(RectTransform column)
		{
			if (!VideoRenderer.Supported)
			{
				OneUi.Heading(column, "视频渲染");
				OneUi.Paragraph(column, "iPad / 手机版不支持视频渲染（无法启动 ffmpeg）。请在电脑版 Arcade-plus 中渲染。", 13, OneUi.MutedTextColor);
				return;
			}
			var s = OnePreferences.Current.Render;
			var gm = ArcGameplayManager.Instance;
			OneUi.Heading(column, "视频渲染 (ffmpeg)");
			string ffmpeg = VideoRenderer.FindFfmpeg();
			OneUi.Paragraph(column, ffmpeg != null ? "ffmpeg：" + ffmpeg : "找不到 ffmpeg。请填写路径，或把 ffmpeg.exe 放到程序目录下的 ffmpeg 文件夹，或加入 PATH。", 13, ffmpeg != null ? OneUi.MutedTextColor : OneUi.ErrorColor);
			var row = OneUi.Row(column);
			OneUi.RowLabel(row, "ffmpeg 路径");
			OneUi.RowInput(row, s.FfmpegPath, v => { s.FfmpegPath = v.Trim().Trim('"'); Save(); ShowTab(4); });

			row = OneUi.Row(column);
			OneUi.RowLabel(row, "帧率");
			int[] fpsOptions = { 30, 60, 120, 144, 240 };
			int fpsIndex = Array.IndexOf(fpsOptions, s.Fps);
			new OneUi.Choice(row, fpsOptions.Select(f => f.ToString()).ToArray(), fpsIndex, v => { s.Fps = fpsOptions[v]; Save(); }, 70);

			row = OneUi.Row(column);
			OneUi.RowLabel(row, "编码器");
			new OneUi.Choice(row, VideoRenderer.Codecs, Math.Max(0, Array.IndexOf(VideoRenderer.Codecs, s.Codec)), v => { s.Codec = VideoRenderer.Codecs[v]; Save(); }, 120);

			row = OneUi.Row(column);
			OneUi.RowLabel(row, "品质 (CRF/CQ)");
			OneUi.RowSlider(row, 0, 51, s.Quality, v => $"{Mathf.RoundToInt(v)}", v => { s.Quality = Mathf.RoundToInt(v); Save(); });
			OneUi.Paragraph(column, "数值越小画质越好、文件越大。18–23 是常用范围。");

			row = OneUi.Row(column, 64);
			OneUi.RowLabel(row, "编码预设");
			var presetHolder = OneUi.Rect("Presets", row);
			OneUi.Size(presetHolder, 640, 64);
			var grid = presetHolder.gameObject.AddComponent<GridLayoutGroup>();
			grid.cellSize = new Vector2(100, 28); grid.spacing = new Vector2(6, 6);
			new OneUi.Choice(presetHolder, VideoRenderer.X264Presets, Math.Max(0, Array.IndexOf(VideoRenderer.X264Presets, s.EncoderPreset)), v => { s.EncoderPreset = VideoRenderer.X264Presets[v]; Save(); });
			OneUi.Paragraph(column, "越慢压缩率越高。h264_nvenc 会把预设换成对应的 p1–p7。");

			row = OneUi.Row(column);
			OneUi.RowLabel(row, "打击音");
			new OneUi.Choice(row, new[] { "不混入", "混入" }, s.HitSounds ? 1 : 0, v => { s.HitSounds = v == 1; Save(); });

			OneUi.Heading(column, "范围");
			int start = gm.IsLoaded ? gm.AllBeginChartTiming : 0, end = gm.IsLoaded ? gm.AllEndChartTiming : 0;
			row = OneUi.Row(column);
			OneUi.RowLabel(row, "开始 (ms)");
			var startField = OneUi.RowInput(row, start.ToString(), null, 120);
			OneUi.RowButton(row, "当前时间", () => startField.text = gm.ChartTiming.ToString(), 100);
			OneUi.RowLabel(row, "结束 (ms)", 80);
			var endField = OneUi.RowInput(row, end.ToString(), null, 120);
			OneUi.RowButton(row, "当前时间", () => endField.text = gm.ChartTiming.ToString(), 100);

			row = OneUi.Row(column, 40);
			OneUi.RowButton(row, "开始渲染", () =>
			{
				if (!int.TryParse(startField.text, out int a) || !int.TryParse(endField.text, out int b)) { ShowMessage("时间格式错误"); return; }
				if (VideoRenderer.Instance.Begin(a, b, out string error)) Close();
				else ShowMessage(error);
			}, 160, true);
			OneUi.Paragraph(column, "渲染使用当前窗口分辨率，按固定帧率逐帧输出，不受电脑性能影响。输出到项目的 Arcade/Render 文件夹。渲染中按 Esc 取消。");
		}

		// ---- 快捷键: the bindings live in Plus's own hotkey dialog (rows added by AdeOneFeatures)

		private void BuildHotkeys(RectTransform column)
		{
			OneUi.Heading(column, "Arcade-One 功能快捷键");
			OneUi.Paragraph(column, "这些快捷键和 Arcade-plus 原有的快捷键放在同一个设置里（「Arcade-One 功能」一节），可以在那里重新设定或重置。", 14);
			foreach (var (action, label) in AdeOneFeatures.HotkeyRows)
			{
				var act = AdeInputManager.Instance.Hotkeys.Get().FindAction(action);
				if (act == null) continue;
				var row = OneUi.Row(column, 28);
				OneUi.RowLabel(row, label, 220);
				OneUi.RowLabel(row, UnityEngine.InputSystem.InputActionRebindingExtensions.GetBindingDisplayString(act), 200).color = OneUi.MutedTextColor;
			}
			var buttons = OneUi.Row(column, 40);
			OneUi.RowButton(buttons, "打开快捷键设置", () =>
			{
				var dialog = AdeInputManager.Instance.Dialog;
				if (dialog == null) return;
				Close();
				dialog.OpenDialog();
			}, 180, true);
		}

	}
}
