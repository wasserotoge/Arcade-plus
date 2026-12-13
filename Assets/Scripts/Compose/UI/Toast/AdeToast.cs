using UnityEngine;
using UnityEngine.UI;
using Arcade.Util.UnityExtension;
using DG.Tweening;

namespace Arcade.Compose
{
	public class AdeToast : MonoBehaviour
	{
		public const float Duration = 0.4f;
		public const float Stay = 1f;
		public static AdeToast Instance { get; private set; }
		public RectTransform ToastRect;
		public RectTransform ContentRect;
		public Text Content;

		private void Awake()
		{
			Instance = this;
		}
		private bool shown;
		public void Show(string text)
		{
			ToastRect.DOKill(true);
			float height = Content.CalculateHeight(text);
			Content.text = text;
			shown = true;
			ToastRect.DOPivotY(1, Duration).OnComplete(() =>
			{
				ToastRect.DOPivotY(0, Duration).SetDelay(Stay * height / 60).OnStart(() => shown = false);
			});
		}
		// One Esc press slides the current toast away (Esc still does its usual job as well).
		public void Dismiss()
		{
			if (!shown) return;
			shown = false;
			ToastRect.DOKill(false);
			ToastRect.DOPivotY(0, Duration * 0.5f);
		}
		private void Update()
		{
			if (shown && AdeInputManager.Instance != null && AdeInputManager.Instance.Inputs.Cancel.WasPressedThisFrame())
			{
				Dismiss();
			}
		}
	}
}
