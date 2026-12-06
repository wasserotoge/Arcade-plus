using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Arcade.Compose.OneFeatures
{
	// The scene can't be edited outside Unity, so every Arcade-One feature builds its UI in code.
	// These helpers build layout-group based rows: a vertical column of rows, each row a horizontal strip.
	public static class OneUi
	{
		public static readonly Color PanelColor = new Color(0.97f, 0.97f, 0.98f, 0.98f);
		public static readonly Color HeaderColor = new Color(0.24f, 0.21f, 0.34f, 1f);
		public static readonly Color ButtonColor = new Color(0.88f, 0.88f, 0.9f, 1f);
		public static readonly Color SelectedColor = new Color(0.62f, 0.55f, 0.82f, 1f);
		public static readonly Color PrimaryColor = new Color(0.42f, 0.35f, 0.66f, 1f);
		public static readonly Color TextColor = new Color(0.15f, 0.15f, 0.18f, 1f);
		public static readonly Color MutedTextColor = new Color(0.42f, 0.42f, 0.47f, 1f);
		public static readonly Color ErrorColor = new Color(0.75f, 0.15f, 0.2f, 1f);
		public static readonly Color AreaColor = new Color(0.92f, 0.92f, 0.94f, 1f);

		private static Font font;
		public static Font Font
		{
			get
			{
				if (font == null)
				{
					font = AdeToast.Instance?.Content?.font;
					if (font == null) font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
				}
				return font;
			}
		}

		public static RectTransform Rect(string name, Transform parent)
		{
			var go = new GameObject(name, typeof(RectTransform));
			var rect = (RectTransform)go.transform;
			rect.SetParent(parent, false);
			return rect;
		}

		public static RectTransform Rect(string name, Transform parent, Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax)
		{
			var rect = Rect(name, parent);
			rect.anchorMin = anchorMin;
			rect.anchorMax = anchorMax;
			rect.offsetMin = offsetMin;
			rect.offsetMax = offsetMax;
			return rect;
		}

		public static void Stretch(RectTransform rect, Vector2 offsetMin, Vector2 offsetMax)
		{
			rect.anchorMin = Vector2.zero;
			rect.anchorMax = Vector2.one;
			rect.offsetMin = offsetMin;
			rect.offsetMax = offsetMax;
		}

		// A screen-space overlay canvas above the editor (sorting order picks which overlay wins).
		public static GameObject Canvas(string name, Transform parent, int sortingOrder)
		{
			var root = new GameObject(name, typeof(RectTransform));
			root.transform.SetParent(parent, false);
			var canvas = root.AddComponent<Canvas>();
			canvas.renderMode = RenderMode.ScreenSpaceOverlay;
			canvas.sortingOrder = sortingOrder;
			var scaler = root.AddComponent<CanvasScaler>();
			scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
			scaler.referenceResolution = new Vector2(1280, 720);
			scaler.matchWidthOrHeight = 0.5f;
			root.AddComponent<GraphicRaycaster>();
			return root;
		}

		// Dim layer + centered panel with a title bar. Returns the panel body (below the header).
		public static RectTransform Dialog(GameObject canvasRoot, string title, Vector2 size, out Text titleText, out RectTransform header)
		{
			var dim = Rect("Dim", canvasRoot.transform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
			dim.gameObject.AddComponent<Image>().color = new Color(0, 0, 0, 0.35f);
			var panel = Rect("Panel", canvasRoot.transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), -size / 2, size / 2);
			panel.gameObject.AddComponent<Image>().color = PanelColor;
			panel.gameObject.AddComponent<Outline>().effectColor = new Color(0, 0, 0, 0.25f);
			header = Rect("Header", panel, new Vector2(0, 1), new Vector2(1, 1), new Vector2(0, -44), Vector2.zero);
			header.gameObject.AddComponent<Image>().color = HeaderColor;
			titleText = Label(header, title, 22, Color.white, TextAnchor.MiddleLeft);
			Stretch(titleText.rectTransform, new Vector2(16, 0), new Vector2(-16, 0));
			return Rect("Body", panel, Vector2.zero, Vector2.one, Vector2.zero, new Vector2(0, -44));
		}

		public static Text Label(Transform parent, string content, int size, Color color, TextAnchor alignment)
		{
			var rect = Rect("Text", parent, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
			var text = rect.gameObject.AddComponent<Text>();
			text.font = Font;
			text.fontSize = size;
			text.color = color;
			text.alignment = alignment;
			text.text = content;
			text.raycastTarget = false;
			text.horizontalOverflow = HorizontalWrapMode.Overflow;
			return text;
		}

		public static Button Button(Transform parent, string label, Action onClick, bool primary = false)
		{
			var rect = Rect("Button", parent, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
			var image = rect.gameObject.AddComponent<Image>();
			image.color = primary ? PrimaryColor : ButtonColor;
			var button = rect.gameObject.AddComponent<Button>();
			button.targetGraphic = image;
			button.onClick.AddListener(() => onClick());
			var text = Label(rect, label, 15, primary ? Color.white : TextColor, TextAnchor.MiddleCenter);
			text.horizontalOverflow = HorizontalWrapMode.Wrap;
			Stretch(text.rectTransform, new Vector2(4, 0), new Vector2(-4, 0));
			return button;
		}

		public static InputField Input(Transform parent, string value, bool multiline = false, int fontSize = 15)
		{
			var rect = Rect("Input", parent, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
			var image = rect.gameObject.AddComponent<Image>();
			image.color = Color.white;
			rect.gameObject.AddComponent<Outline>().effectColor = new Color(0, 0, 0, 0.2f);
			var text = Label(rect, "", fontSize, TextColor, multiline ? TextAnchor.UpperLeft : TextAnchor.MiddleLeft);
			text.supportRichText = false;
			text.horizontalOverflow = multiline ? HorizontalWrapMode.Wrap : HorizontalWrapMode.Overflow;
			text.verticalOverflow = VerticalWrapMode.Truncate;
			Stretch(text.rectTransform, new Vector2(8, multiline ? 6 : 0), new Vector2(-8, multiline ? -6 : 0));
			var field = rect.gameObject.AddComponent<InputField>();
			field.targetGraphic = image;
			field.textComponent = text;
			field.lineType = multiline ? InputField.LineType.MultiLineNewline : InputField.LineType.SingleLine;
			field.text = value ?? "";
			return field;
		}

		// ---- layout helpers

		// A scrollable vertical column filling `area`. Children added to the returned content stack top to bottom.
		public static RectTransform ScrollColumn(RectTransform area, float spacing = 8, RectOffset padding = null)
		{
			var viewport = Rect("Viewport", area, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
			viewport.gameObject.AddComponent<RectMask2D>();
			viewport.gameObject.AddComponent<Image>().color = new Color(0, 0, 0, 0);
			var content = Rect("Content", viewport, new Vector2(0, 1), new Vector2(1, 1), Vector2.zero, Vector2.zero);
			content.pivot = new Vector2(0.5f, 1);
			var layout = content.gameObject.AddComponent<VerticalLayoutGroup>();
			layout.spacing = spacing;
			layout.padding = padding ?? new RectOffset(12, 12, 10, 10);
			layout.childControlWidth = true;
			layout.childControlHeight = true;
			layout.childForceExpandWidth = true;
			layout.childForceExpandHeight = false;
			content.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
			var scroll = area.gameObject.AddComponent<ScrollRect>();
			scroll.viewport = viewport;
			scroll.content = content;
			scroll.horizontal = false;
			scroll.movementType = ScrollRect.MovementType.Clamped;
			scroll.scrollSensitivity = 30;
			return content;
		}

		public static RectTransform Row(Transform column, float height = 34, float spacing = 8)
		{
			var row = Rect("Row", column);
			var layout = row.gameObject.AddComponent<HorizontalLayoutGroup>();
			layout.spacing = spacing;
			layout.childControlWidth = true;
			layout.childControlHeight = true;
			layout.childForceExpandWidth = false;
			layout.childForceExpandHeight = true;
			layout.childAlignment = TextAnchor.MiddleLeft;
			Size(row, -1, height);
			return row;
		}

		public static T Size<T>(T component, float width, float height, float flexibleWidth = -1) where T : Component
		{
			var element = component.GetComponent<LayoutElement>();
			if (element == null) element = component.gameObject.AddComponent<LayoutElement>();
			if (width >= 0) element.preferredWidth = width;
			if (height >= 0) { element.preferredHeight = height; element.minHeight = height; }
			if (flexibleWidth >= 0) element.flexibleWidth = flexibleWidth;
			return component;
		}

		public static Text Heading(Transform column, string text)
		{
			var holder = Rect("Heading", column);
			Size(holder, -1, 30);
			var label = Label(holder, text, 18, HeaderColor, TextAnchor.LowerLeft);
			label.fontStyle = FontStyle.Bold;
			return label;
		}

		// Wrapped paragraph; height grows with the text.
		public static Text Paragraph(Transform column, string text, int size = 13, Color? color = null)
		{
			var holder = Rect("Paragraph", column);
			var label = holder.gameObject.AddComponent<Text>();
			label.font = Font;
			label.fontSize = size;
			label.color = color ?? MutedTextColor;
			label.alignment = TextAnchor.UpperLeft;
			label.horizontalOverflow = HorizontalWrapMode.Wrap;
			label.verticalOverflow = VerticalWrapMode.Overflow;
			label.raycastTarget = false;
			label.text = text;
			return label;
		}

		public static Text RowLabel(Transform row, string text, float width = 150)
		{
			var holder = Rect("Label", row);
			Size(holder, width, -1);
			return Label(holder, text, 15, TextColor, TextAnchor.MiddleLeft);
		}

		public static Button RowButton(Transform row, string text, Action onClick, float width = 110, bool primary = false)
		{
			var button = Button(row, text, onClick, primary);
			Size(button, width, -1);
			return button;
		}

		public static InputField RowInput(Transform row, string value, Action<string> onEndEdit, float width = -1)
		{
			var field = Input(row, value);
			if (width >= 0) Size(field, width, -1);
			else Size(field, 80, -1, 1);
			if (onEndEdit != null) field.onEndEdit.AddListener(v => onEndEdit(v));
			return field;
		}

		// A segmented choice: one button per option, the selected one highlighted.
		public class Choice
		{
			public readonly List<Button> Buttons = new List<Button>();
			public int Value { get; private set; }
			private readonly Action<int> onChange;

			public Choice(Transform row, string[] options, int value, Action<int> onChange, float buttonWidth = 90)
			{
				this.onChange = onChange;
				for (int i = 0; i < options.Length; i++)
				{
					int index = i;
					Buttons.Add(RowButton(row, options[i], () => Set(index, true), buttonWidth));
				}
				Set(value, false);
			}

			public void Set(int value, bool notify)
			{
				Value = value;
				for (int i = 0; i < Buttons.Count; i++)
				{
					Buttons[i].image.color = i == value ? SelectedColor : ButtonColor;
				}
				if (notify) onChange?.Invoke(value);
			}
		}

		// Horizontal slider with a value readout.
		public static Slider RowSlider(Transform row, float min, float max, float value, Func<float, string> format, Action<float> onChange, float width = 260)
		{
			var holder = Rect("Slider", row);
			Size(holder, width, -1);
			var background = Rect("Background", holder, new Vector2(0, 0.5f), new Vector2(1, 0.5f), new Vector2(0, -3), new Vector2(0, 3));
			background.gameObject.AddComponent<Image>().color = new Color(0.78f, 0.78f, 0.82f, 1f);
			var fillArea = Rect("Fill Area", holder, new Vector2(0, 0.5f), new Vector2(1, 0.5f), new Vector2(0, -3), new Vector2(0, 3));
			var fill = Rect("Fill", fillArea, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
			fill.gameObject.AddComponent<Image>().color = PrimaryColor;
			var handleArea = Rect("Handle Slide Area", holder, Vector2.zero, Vector2.one, new Vector2(8, 0), new Vector2(-8, 0));
			var handle = Rect("Handle", handleArea, Vector2.zero, new Vector2(0, 1), new Vector2(-8, 4), new Vector2(8, -4));
			var handleImage = handle.gameObject.AddComponent<Image>();
			handleImage.color = HeaderColor;
			var slider = holder.gameObject.AddComponent<Slider>();
			slider.fillRect = fill;
			slider.handleRect = handle;
			slider.targetGraphic = handleImage;
			slider.minValue = min;
			slider.maxValue = max;
			slider.SetValueWithoutNotify(value);
			var readoutHolder = Rect("Value", row);
			Size(readoutHolder, 70, -1);
			var readout = Label(readoutHolder, format(value), 15, TextColor, TextAnchor.MiddleLeft);
			slider.onValueChanged.AddListener(v =>
			{
				readout.text = format(v);
				onChange(v);
			});
			return slider;
		}

		// Color swatch + hex field (#RRGGBB or #RRGGBBAA).
		public static InputField RowColor(Transform row, Color value, Action<Color> onChange)
		{
			var swatchHolder = Rect("Swatch", row);
			Size(swatchHolder, 34, -1);
			var swatch = swatchHolder.gameObject.AddComponent<Image>();
			swatch.color = value;
			swatchHolder.gameObject.AddComponent<Outline>().effectColor = new Color(0, 0, 0, 0.3f);
			InputField field = null;
			field = RowInput(row, ToHex(value), text =>
			{
				if (TryParseHex(text, out Color color))
				{
					swatch.color = color;
					field.SetTextWithoutNotify(ToHex(color));
					onChange(color);
				}
				else
				{
					field.SetTextWithoutNotify(ToHex(swatch.color));
					AdeToast.Instance.Show("颜色格式应为 #RRGGBB");
				}
			}, 110);
			field.gameObject.AddComponent<SwatchLink>().Swatch = swatch;
			return field;
		}

		// lets callers update a color row in place (presets)
		public class SwatchLink : MonoBehaviour { public Image Swatch; }

		public static void SetColorField(InputField field, Color color)
		{
			field.SetTextWithoutNotify(ToHex(color));
			var link = field.GetComponent<SwatchLink>();
			if (link != null) link.Swatch.color = color;
		}

		public static string ToHex(Color color)
		{
			Color32 c = color;
			return c.a == 255 ? $"#{c.r:X2}{c.g:X2}{c.b:X2}" : $"#{c.r:X2}{c.g:X2}{c.b:X2}{c.a:X2}";
		}

		public static bool TryParseHex(string text, out Color color)
		{
			color = Color.white;
			if (text == null) return false;
			text = text.Trim();
			if (!text.StartsWith("#")) text = "#" + text;
			return ColorUtility.TryParseHtmlString(text, out color);
		}

		public static string F(float value, string format = "0.##")
		{
			return value.ToString(format, CultureInfo.InvariantCulture);
		}

		public static void ClearFocus()
		{
			if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
		}
	}
}
