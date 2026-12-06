using UnityEngine;
using UnityEngine.InputSystem;

namespace Arcade.Util.Platform
{
	// The editor reads Mouse.current and Keyboard.current everywhere. On iPad/Android they are null until
	// a trackpad/mouse or hardware keyboard is connected, so register idle placeholder devices.
	// A real device becomes current as soon as it is connected or used; when it is removed, the placeholder
	// takes over again.
	public static class MobileInputFallback
	{
		private static Mouse placeholderMouse;
		private static Keyboard placeholderKeyboard;

		// The touch layer (Compose/Mobile) drives these: touches become mouse events, toolbar buttons become key presses.
		public static Mouse PlaceholderMouse
		{
			get
			{
				if (placeholderMouse == null || !placeholderMouse.added) placeholderMouse = InputSystem.AddDevice<Mouse>("PlaceholderMouse");
				return placeholderMouse;
			}
		}
		public static Keyboard PlaceholderKeyboard
		{
			get
			{
				if (placeholderKeyboard == null || !placeholderKeyboard.added) placeholderKeyboard = InputSystem.AddDevice<Keyboard>("PlaceholderKeyboard");
				return placeholderKeyboard;
			}
		}

		[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
		private static void Install()
		{
			if (!Application.isMobilePlatform) return;
			EnsureCurrent();
			InputSystem.onDeviceChange += (device, change) =>
			{
				if (change == InputDeviceChange.Removed || change == InputDeviceChange.Disconnected) EnsureCurrent();
			};
		}

		private static void EnsureCurrent()
		{
			if (Mouse.current == null || !Mouse.current.added)
			{
				if (placeholderMouse == null) placeholderMouse = InputSystem.AddDevice<Mouse>("PlaceholderMouse");
				placeholderMouse.MakeCurrent();
			}
			if (Keyboard.current == null || !Keyboard.current.added)
			{
				if (placeholderKeyboard == null) placeholderKeyboard = InputSystem.AddDevice<Keyboard>("PlaceholderKeyboard");
				placeholderKeyboard.MakeCurrent();
			}
		}
	}
}
