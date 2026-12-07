using System;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace Arcade.Util.Platform
{
	// iOS/Android have no folder dialog. Lists entries of the app's Documents folder (put there with the
	// Files app) and lets the user pick one: chart folders for 打开, skin folders/zips for 导入皮肤.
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

		public static void Show(Action<string> onPicked)
		{
			string documents = AppFolders.UserDataRoot;
			var folders = Directory.Exists(documents)
				? Directory.GetDirectories(documents)
					.Where(d => !IsAppFolder(d) && !SkinPackage.IsSkinFolder(d))
					.OrderBy(d => Path.GetFileName(d), StringComparer.OrdinalIgnoreCase)
					.ToList()
				: new System.Collections.Generic.List<string>();
			ShowList("选择谱面文件夹",
				"在「文件」App 中打开「我的 iPad › Arcade-plus」，把谱面文件夹（含 0/1/2.aff、base.ogg/mp3/wav、base.jpg）放进去。",
				folders, "（没有找到文件夹）", onPicked);
		}

		// entries are shown by file name; onPicked gets the full path, or null when cancelled
		public static void ShowList(string titleText, string hintText, System.Collections.Generic.IList<string> folders, string emptyText, Action<string> onPicked)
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

			if (folders.Count == 0)
			{
				var empty = Label(content, font, emptyText, 18, TextAnchor.MiddleCenter);
				empty.gameObject.AddComponent<LayoutElement>().preferredHeight = 60;
			}
			foreach (var folder in folders)
			{
				string picked = folder;
				var button = Button(content, font, Path.GetFileName(folder), () => { Close(); onPicked(picked); });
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
