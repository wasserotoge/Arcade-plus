using Arcade.Gameplay;
using UnityEngine;

namespace Arcade.Compose.OneFeatures
{
	// 音轨颜色设置: overrides the skin's arc colors (blue / red / green / void).
	// The presets follow Arcade-One's list; their values are approximations, every color can be edited.
	public static class ArcColors
	{
		public struct Preset
		{
			public string Name, Blue, Red, Green, Void;
		}

		public static readonly Preset[] Presets =
		{
			new Preset { Name = "光侧", Blue = "#0CD4D4", Red = "#FF96DC", Green = "#00FF79", Void = "#8877AA" },
			new Preset { Name = "对立侧", Blue = "#33ACE6", Red = "#F06EBE", Green = "#22E880", Void = "#6E6290" },
			new Preset { Name = "Mirai 光侧", Blue = "#6CC8FF", Red = "#FF8CB4", Green = "#5CF0A8", Void = "#9A90C0" },
			new Preset { Name = "Mirai 对立侧", Blue = "#4A82F0", Red = "#D85A9A", Green = "#38C888", Void = "#6A5E96" },
			new Preset { Name = "Binary Enfold", Blue = "#8CDCFF", Red = "#FF6B6B", Green = "#7CFFB0", Void = "#A098C8" },
		};

		public static void Install()
		{
			ArcArcManager.ArcColorFilter = Filter;
		}

		public static void Apply()
		{
			ArcArcManager.Instance?.ReapplyArcColors();
		}

		private static Color[] Filter(Color[] colors)
		{
			var s = OnePreferences.Current.ArcColors;
			if (!s.Enabled) return colors;
			// order: redLow, blueLow, greenLow, unknownLow, redHigh, blueHigh, greenHigh, unknownHigh, void, designant, arctapDesignant
			if (OneUi.TryParseHex(s.Red, out Color red)) { colors[0] = red; colors[4] = red; }
			if (OneUi.TryParseHex(s.Blue, out Color blue)) { colors[1] = blue; colors[5] = blue; }
			if (OneUi.TryParseHex(s.Green, out Color green)) { colors[2] = green; colors[6] = green; }
			if (OneUi.TryParseHex(s.Void, out Color @void)) colors[8] = @void;
			return colors;
		}
	}
}
