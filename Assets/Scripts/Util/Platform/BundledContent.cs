using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using UnityEngine;

namespace Arcade.Util.Platform
{
	// iOS/Android: user folders (Scenecontrol/) live in Documents, but the app ships default content in
	// StreamingAssets/<folder>. This keeps the Documents copy in step with the bundled one:
	// - a bundled file that was never installed is copied;
	// - an installed file the user has not changed is updated when the bundled file changes;
	// - files the user edited or deleted are left alone.
	// A hidden manifest per folder records the hash of each file as installed, plus the build it came from,
	// so an unchanged build skips the work entirely.
	public static class BundledContent
	{
		// skins are not bundled (third-party assets); users import them from the One panel (SkinPackage)
		public static readonly string[] Folders = { "Scenecontrol" };
		private const string ManifestName = ".bundled-manifest.json";

		private class Manifest
		{
			public string Build = "";
			public Dictionary<string, string> Files = new Dictionary<string, string>();
		}

		// before the scene loads, so the skin host and scenecontrol host see the installed files
		[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
		private static void InstallAll()
		{
			if (!Application.isMobilePlatform) return;
			foreach (var folder in Folders)
			{
				try
				{
					Sync(Path.Combine(Application.streamingAssetsPath, folder), Path.Combine(AppFolders.UserDataRoot, folder));
				}
				catch (Exception ex)
				{
					Debug.LogWarning($"[bundled] installing {folder} failed: {ex.Message}");
				}
			}
		}

		public static void Sync(string source, string target)
		{
			if (!Directory.Exists(source)) return;
			string manifestPath = Path.Combine(target, ManifestName);
			Manifest manifest = null;
			if (File.Exists(manifestPath))
			{
				try { manifest = JsonConvert.DeserializeObject<Manifest>(File.ReadAllText(manifestPath)); }
				catch (Exception) { manifest = null; }
			}
			if (manifest == null) manifest = new Manifest();
			if (manifest.Files == null) manifest.Files = new Dictionary<string, string>();
			string build = Application.buildGUID + "/" + Application.version;
			if (manifest.Build == build) return;

			foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
			{
				if (file.EndsWith(".meta", StringComparison.OrdinalIgnoreCase)) continue;
				string relative = file.Substring(source.Length).TrimStart('/', '\\').Replace('\\', '/');
				string destination = Path.Combine(target, relative);
				string bundledHash = Hash(file);
				manifest.Files.TryGetValue(relative, out string installedHash);
				bool exists = File.Exists(destination);
				bool install;
				if (!exists) install = installedHash == null; // deleted by the user: keep it deleted
				else
				{
					string currentHash = Hash(destination);
					// unchanged since we installed it (or identical to the bundled file): ours to update
					install = currentHash != bundledHash && (installedHash == null ? false : currentHash == installedHash);
					if (installedHash == null && currentHash == bundledHash) manifest.Files[relative] = bundledHash;
				}
				if (install)
				{
					Directory.CreateDirectory(Path.GetDirectoryName(destination));
					File.Copy(file, destination, true);
					manifest.Files[relative] = bundledHash;
				}
			}
			manifest.Build = build;
			Directory.CreateDirectory(target);
			File.WriteAllText(manifestPath, JsonConvert.SerializeObject(manifest));
		}

		private static string Hash(string path)
		{
			using (var md5 = System.Security.Cryptography.MD5.Create())
			using (var stream = File.OpenRead(path))
			{
				return Convert.ToBase64String(md5.ComputeHash(stream));
			}
		}
	}
}
