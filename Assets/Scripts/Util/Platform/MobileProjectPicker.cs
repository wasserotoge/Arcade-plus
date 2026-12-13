using System;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace Arcade.Util.Platform
{
	// iOS/Android have no folder dialog. Browses the app's Documents folder (put there with the Files app):
	// chart folders for 打开 (any depth), skin folders/zips for 导入皮肤.
	public static class MobileProjectPicker
	{
		private static GameObject root;

		// folders the app itself keeps in Documents
		public static readonly string[] AppFolderNames = { "Skin", "Background", "Scenecontrol", "Tools", "Inbox" };

		public static bool IsAppFolder(string path)
		{
			string name = Path.GetFileName(path);
			return name.StartsWith(".") || AppFolderNames.Contains(name);
		}

		// Browses the Documents folder (put there with the Files app) to any depth: a folder holding a chart
		// (.aff files) opens on tap, any other folder opens to show its subfolders.
		public static void Show(Action<string> onPicked)
		{
			Browse(AppFolders.UserDataRoot, onPicked);
		}

		public static bool IsChartFolder(string path)
		{
			try { return Directory.EnumerateFiles(path, "*.aff").Any(); }
			catch (Exception) { return false; }
		}

		private static void Browse(string folder, Action<string> onPicked)
		{
			string documents = AppFolders.UserDataRoot;
			bool atRoot = SamePath(folder, documents) || !IsInside(folder, documents);
			if (atRoot) folder = documents;
			var subfolders = new System.Collections.Generic.List<string>();
			try
			{
				if (Directory.Exists(folder))
				{
					subfolders = Directory.GetDirectories(folder)
						.Where(d => !Path.GetFileName(d).StartsWith("."))
						.Where(d => !atRoot || (!IsAppFolder(d) && !SkinPackage.IsSkinFolder(d)))
						.OrderBy(d => Path.GetFileName(d), StringComparer.OrdinalIgnoreCase)
						.ToList();
				}
			}
			catch (Exception e)
			{
				Debug.Log($"[MobileProjectPicker] cannot list {folder}: {e.Message}");
			}

			var entries = new System.Collections.Generic.List<Entry>();
			if (!atRoot)
			{
				string parent = Path.GetDirectoryName(folder);
				entries.Add(new Entry("‹ 上一层", () => Browse(parent, onPicked), Muted));
			}
			if (!atRoot && IsChartFolder(folder))
			{
				string here = folder;
				entries.Add(new Entry("♪ 打开此文件夹", () => { Close(); onPicked(here); }, Highlight));
			}
			foreach (var sub in subfolders)
			{
				string target = sub;
				string name = Path.GetFileName(sub);
				if (IsChartFolder(sub)) entries.Add(new Entry("♪ " + name, () => { Close(); onPicked(target); }, Highlight));
				else entries.Add(new Entry(name + "  ›", () => Browse(target, onPicked), Normal));
			}

			string relative = atRoot ? "" : folder.Substring(documents.Length).Replace(Separator, '/').TrimStart('/');
			string title = atRoot ? "选择谱面文件夹" : "Arcade-plus/" + relative;
			string hint = atRoot
				? "在「文件」App 中打开「我的 iPad › Arcade-plus」，放入谱面文件夹（含 0/1/2.aff、base.ogg/mp3/wav、base.jpg），可以放在多层子文件夹里。♪ 是谱面，点一下打开；其他文件夹点一下进入。"
				: "♪ 是谱面，点一下打开；其他文件夹点一下进入。";
			Build(title, hint, entries, atRoot ? "（没有找到文件夹）" : "（这里没有子文件夹）", onPicked);
		}

		private static bool SamePath(string a, string b)
		{
			return string.Equals(Path.GetFullPath(a).TrimEnd('/', Separator), Path.GetFullPath(b).TrimEnd('/', Separator), StringComparison.Ordinal);
		}

		private const char Separator = (char)92; // backslash

		private static bool IsInside(string path, string root)
		{
			string full = Path.GetFullPath(path).TrimEnd('/', Separator);
			string top = Path.GetFullPath(root).TrimEnd('/', Separator);
			return full.StartsWith(top + "/", StringComparison.Ordinal) || full.StartsWith(top + Separator, StringComparison.Ordinal);
		}

		private static readonly Color Normal = new Color(0.45f, 0.36f, 0.55f, 1f);
		private static readonly Color Highlight = new Color(0.55f, 0.33f, 0.62f, 1f);
		private static readonly Color Muted = new Color(0.32f, 0.28f, 0.38f, 1f);

		private struct Entry
		{
			public string Label;
			public Action OnClick;
			public Color Color;
			public Entry(string label, Action onClick, Color color) { Label = label; OnClick = onClick; Color = color; }
		}

		// entries are shown by file name; onPicked gets the full path, or null when cancelled
		public static void ShowList(string titleText, string hintText, System.Collections.Generic.IList<string> folders, string emptyText, Action<string> onPicked)
		{
			var entries = folders.Select(f =>
			{
				string picked = f;
				return new Entry(Path.GetFileName(f), () => { Close(); onPicked(picked); }, Normal);
			}).ToList();
			Build(titleText, hintText, entries, emptyText, onPicked);
		}

		private static void Build(string titleText, string hintText, System.Collections.Generic.IList<Entry> entries, string emptyText, Action<string> onPicked)
		{
			Close();
			Font font = UnityEngine.Object.FindObjectsByType<Text>(FindObjectsInactive.Include, FindObjectsSortMode.None)
				.Select(t => t.font).FirstOrDefault(f => f != null)
				?? Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

			root = new GameObject("MobileProjectPicker");
			var canvas = root.AddComponent<Canvas>();
			canvas.renderMode = RenderMode.ScreenSpaceOverlay;
			canvas.sortingOrder = 30000;
			var scaler = root.AddComponent<CanvasScaler>();
			scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
			scaler.referenceResolution = new Vector2(1280, 720);
			scaler.matchWidthOrHeight = 0.5f;
			root.AddComponent<GraphicRaycaster>();

			var dim = Box(root.transform, new Color(0, 0, 0, 0.6f));
			Stretch(dim.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);

			var panel = Box(dim.transform, new Color(0.2f, 0.17f, 0.27f, 1f));
			Stretch(panel.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-330, -280), new Vector2(330, 280));

			var title = Label(panel.transform, font, titleText, 26, TextAnchor.MiddleCenter);
			Stretch(title.rectTransform, new Vector2(0, 1), new Vector2(1, 1), new Vector2(16, -56), new Vector2(-16, -12));

			var hint = Label(panel.transform, font, hintText, 16, TextAnchor.UpperLeft);
			hint.color = new Color(1, 1, 1, 0.75f);
			Stretch(hint.rectTransform, new Vector2(0, 1), new Vector2(1, 1), new Vector2(20, -110), new Vector2(-20, -60));

			// list
			var viewport = Box(panel.transform, new Color(0, 0, 0, 0.25f));
			Stretch(viewport.rectTransform, Vector2.zero, Vector2.one, new Vector2(20, 76), new Vector2(-20, -118));
			viewport.gameObject.AddComponent<RectMask2D>();
			var content = new GameObject("Content", typeof(RectTransform)).GetComponent<RectTransform>();
			content.SetParent(viewport.transform, false);
			content.anchorMin = new Vector2(0, 1);
			content.anchorMax = new Vector2(1, 1);
			content.pivot = new Vector2(0.5f, 1);
			var layout = content.gameObject.AddComponent<VerticalLayoutGroup>();
			layout.spacing = 6;
			layout.padding = new RectOffset(8, 8, 8, 8);
			layout.childControlHeight = true;
			layout.childControlWidth = true;
			layout.childForceExpandHeight = false;
			content.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
			var scroll = viewport.gameObject.AddComponent<ScrollRect>();
			scroll.content = content;
			scroll.horizontal = false;
			scroll.viewport = viewport.rectTransform;
			scroll.movementType = ScrollRect.MovementType.Clamped;

			if (entries.Count == 0)
			{
				var empty = Label(content, font, emptyText, 18, TextAnchor.MiddleCenter);
				empty.gameObject.AddComponent<LayoutElement>().preferredHeight = 60;
			}
			foreach (var entry in entries)
			{
				var button = Button(content, font, entry.Label, entry.OnClick);
				button.GetComponent<Image>().color = entry.Color;
				button.gameObject.AddComponent<LayoutElement>().preferredHeight = 52;
			}

			var cancel = Button(panel.transform, font, "取消", () => { Close(); onPicked(null); });
			Stretch((RectTransform)cancel.transform, new Vector2(0.5f, 0), new Vector2(0.5f, 0), new Vector2(-90, 16), new Vector2(90, 62));
		}

		public static void Close()
		{
			if (root != null) UnityEngine.Object.Destroy(root);
			root = null;
		}

		private static Image Box(Transform parent, Color color)
		{
			var go = new GameObject("Box", typeof(RectTransform), typeof(Image));
			go.transform.SetParent(parent, false);
			var image = go.GetComponent<Image>();
			image.color = color;
			return image;
		}

		private static Text Label(Transform parent, Font font, string text, int size, TextAnchor anchor)
		{
			var go = new GameObject("Text", typeof(RectTransform), typeof(Text));
			go.transform.SetParent(parent, false);
			var label = go.GetComponent<Text>();
			label.font = font;
			label.text = text;
			label.fontSize = size;
			label.alignment = anchor;
			label.color = Color.white;
			label.horizontalOverflow = HorizontalWrapMode.Wrap;
			label.verticalOverflow = VerticalWrapMode.Truncate;
			label.raycastTarget = false;
			return label;
		}

		private static Button Button(Transform parent, Font font, string text, Action onClick)
		{
			var image = Box(parent, new Color(0.45f, 0.36f, 0.55f, 1f));
			var button = image.gameObject.AddComponent<Button>();
			button.onClick.AddListener(() => onClick());
			var label = Label(image.transform, font, text, 20, TextAnchor.MiddleCenter);
			Stretch(label.rectTransform, Vector2.zero, Vector2.one, new Vector2(10, 0), new Vector2(-10, 0));
			return button;
		}

		private static void Stretch(RectTransform rect, Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax)
		{
			rect.anchorMin = anchorMin;
			rect.anchorMax = anchorMax;
			rect.offsetMin = offsetMin;
			rect.offsetMax = offsetMax;
		}
	}
}
