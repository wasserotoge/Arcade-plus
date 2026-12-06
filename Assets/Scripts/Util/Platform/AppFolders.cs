using System.IO;
using UnityEngine;

namespace Arcade.Util.Platform
{
	public static class AppFolders
	{
		// Folder that holds user content next to the program (Skin/, Background/...).
		// On desktop this is the folder of the executable. On iOS/Android the app bundle is read-only,
		// so use the app's Documents folder, which the Files app can see on iOS.
		public static string UserDataRoot
		{
			get
			{
				if (Application.isMobilePlatform) return Application.persistentDataPath;
				return new DirectoryInfo(Application.dataPath).Parent.FullName;
			}
		}

		// Folder for Arcade's own preferences. Desktop: %AppData%/Arcade.
		// Mobile: a hidden folder in Documents, so it is backed up but not shown in the Files app.
		public static string PreferencesRoot
		{
			get
			{
				if (Application.isMobilePlatform) return Path.Combine(Application.persistentDataPath, ".Arcade");
				return System.Environment.GetFolderPath(System.Environment.SpecialFolder.ApplicationData) + "/Arcade";
			}
		}
	}
}
