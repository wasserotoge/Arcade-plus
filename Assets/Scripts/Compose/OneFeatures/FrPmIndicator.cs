using Arcade.Gameplay;
using Arcade.Gameplay.Judge;
using UnityEngine;
using UnityEngine.UI;

namespace Arcade.Compose.OneFeatures
{
	// FR / PM 指示灯: shows whether the play is still a Pure Memory / Full Recall, from the ArcJudgement
	// counts. With auto play every note is PURE, so it stays PM; a playtest source with real judging can
	// break it. "Top" shows a label at the top of the gameplay HUD, "Combo" tints the combo number.
	public class FrPmIndicator : MonoBehaviour
	{
		public static readonly Color PmColor = new Color(0.62f, 0.86f, 1f, 1f);
		public static readonly Color FrColor = new Color(0.94f, 0.72f, 1f, 1f);

		private Text label;
		private Text combo;
		private Color comboOriginal;
		private Color comboLastSet;
		private bool comboTinted;

		private void LateUpdate()
		{
			var score = ArcScoreManager.Instance;
			if (score == null || score.ComboText == null) return;
			combo = score.ComboText;
			var mode = OnePreferences.Current.FrPmIndicator;
			// after a LOST there is nothing left to indicate
			bool active = ArcGameplayManager.Instance.IsLoaded && !string.IsNullOrEmpty(combo.text) && ArcJudgement.IsFullRecall;
			bool pm = ArcJudgement.IsPureMemory;

			// combo tint
			if (mode == FrPmIndicatorMode.Combo && active)
			{
				if (!comboTinted || combo.color != comboLastSet)
				{
					// first time, or the skin changed the combo color since: remember the skin color
					comboOriginal = comboTinted && combo.color == comboLastSet ? comboOriginal : combo.color;
				}
				var tint = pm ? PmColor : FrColor;
				tint.a = comboOriginal.a;
				combo.color = tint;
				comboLastSet = tint;
				comboTinted = true;
			}
			else if (comboTinted)
			{
				if (combo.color == comboLastSet) combo.color = comboOriginal;
				comboTinted = false;
			}

			// top label
			if (mode == FrPmIndicatorMode.Top && active)
			{
				EnsureLabel(score.ScoreText);
				label.gameObject.SetActive(true);
				label.text = pm ? "PURE MEMORY" : "FULL RECALL";
				label.color = pm ? PmColor : FrColor;
			}
			else if (label != null)
			{
				label.gameObject.SetActive(false);
			}
		}

		private void EnsureLabel(Text score)
		{
			if (label != null) return;
			var canvas = score.canvas.rootCanvas;
			var rect = OneUi.Rect("FrPmIndicator", canvas.transform, new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(-150, -34), new Vector2(150, -8));
			label = rect.gameObject.AddComponent<Text>();
			label.font = score.font;
			label.fontSize = 18;
			label.alignment = TextAnchor.MiddleCenter;
			label.raycastTarget = false;
			var outline = rect.gameObject.AddComponent<Outline>();
			outline.effectColor = new Color(0.1f, 0.05f, 0.2f, 0.6f);
		}
	}
}
