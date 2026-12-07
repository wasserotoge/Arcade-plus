using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;

namespace Arcade.Util.Platform
{
	// Importing an Arcade-plus skin (the layout of the external Skin folder: Arcade-editor-skin.json, Playfield/, UI/, Sound/)
	// from a folder or a .zip. The current skin folder is replaced as a whole; the replaced one is kept as
	// ".Skin.previous" next to it until the next import, so one mistake can be undone by hand.
	public static class SkinPackage
	{
		private static readonly string[] Markers = { "Arcade-editor-skin.json", "Playfield", "UI", "Sound" };

		public static bool IsSkinFolder(string folder)
		{
			if (!Directory.Exists(folder)) return false;
			if (File.Exists(Path.Combine(folder, "Arcade-editor-skin.json"))) return true;
			// without the json, require two of the folders so a chart folder is never taken for a skin
			return Markers.Skip(1).Count(m => Directory.Exists(Path.Combine(folder, m))) >= 2;
		}

		// Folder inside a zip that holds the skin ("" for the zip root), or null if the zip is not a skin.
		public static string FindSkinRoot(ZipArchive zip)
		{
			// score every folder that has a marker directly inside it; the json counts more than a folder
			var candidates = new Dictionary<string, int>();
			foreach (var entry in zip.Entries)
			{
				string path = entry.FullName.Replace('\\', '/');
				foreach (var marker in Markers)
				{
					bool json = marker.EndsWith(".json");
					string needle = json ? marker : marker + "/";
					string root = null;
					if (json ? path.Equals(needle, StringComparison.OrdinalIgnoreCase) : path.StartsWith(needle, StringComparison.OrdinalIgnoreCase)) root = "";
					else
					{
						int at = path.IndexOf("/" + needle, StringComparison.OrdinalIgnoreCase);
						if (at >= 0 && (!json || at + 1 + needle.Length == path.Length)) root = path.Substring(0, at + 1);
					}
					if (root == null) continue;
					candidates.TryGetValue(root, out int score);
					candidates[root] = score + (json ? 10 : 1);
				}
			}
			// skip __MACOSX/ copies that macOS adds to zips
			var best = candidates.Where(c => !c.Key.StartsWith("__MACOSX", StringComparison.OrdinalIgnoreCase))
				.OrderByDescending(c => c.Value).ThenBy(c => c.Key.Length).FirstOrDefault();
			return best.Key != null && best.Value >= 2 ? best.Key : null;
		}

		public static bool IsSkinZip(string file)
		{
			if (!file.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) || !File.Exists(file)) return false;
			try
			{
				using (var zip = ZipFile.OpenRead(file)) return FindSkinRoot(zip) != null;
			}
			catch (Exception)
			{
				return false;
			}
		}

		// Folders and zips under `searchRoots` (one level deep) that look like skins.
		public static List<string> FindCandidates(IEnumerable<string> searchRoots, Func<string, bool> excludeFolder)
		{
			var result = new List<string>();
			foreach (var root in searchRoots)
			{
				if (!Directory.Exists(root)) continue;
				result.AddRange(Directory.GetDirectories(root).Where(d => !excludeFolder(d) && IsSkinFolder(d)));
				result.AddRange(Directory.GetFiles(root, "*.zip").Where(IsSkinZip));
			}
			return result.OrderBy(p => Path.GetFileName(p), StringComparer.OrdinalIgnoreCase).ToList();
		}

		// Replaces `skinFolder` with the skin in `source` (a folder or a .zip). Throws on failure, in which case
		// the current skin is left untouched.
		public static void Import(string source, string skinFolder)
		{
			string parent = Path.GetDirectoryName(skinFolder);
			string staging = Path.Combine(parent, ".Skin.importing");
			string previous = Path.Combine(parent, ".Skin.previous");
			DeleteDirectory(staging);
			try
			{
				if (Directory.Exists(source))
				{
					if (!IsSkinFolder(source)) throw new InvalidDataException("这个文件夹不是 Arcade-plus 皮肤");
					CopyDirectory(source, staging);
				}
				else
				{
					using (var zip = ZipFile.OpenRead(source))
					{
						string root = FindSkinRoot(zip) ?? throw new InvalidDataException("这个 zip 里没有 Arcade-plus 皮肤");
						Extract(zip, root, staging);
					}
				}
				if (Directory.Exists(skinFolder))
				{
					DeleteDirectory(previous);
					Directory.Move(skinFolder, previous);
				}
				Directory.Move(staging, skinFolder);
			}
			finally
			{
				DeleteDirectory(staging);
			}
		}

		// Removes the skin folder (the built-in skin is used again); it is kept as ".Skin.previous".
		public static void RemoveSkin(string skinFolder)
		{
			if (!Directory.Exists(skinFolder)) return;
			string previous = Path.Combine(Path.GetDirectoryName(skinFolder), ".Skin.previous");
			DeleteDirectory(previous);
			Directory.Move(skinFolder, previous);
		}

		private static void Extract(ZipArchive zip, string root, string destination)
		{
			string fullDestination = Path.GetFullPath(destination) + Path.DirectorySeparatorChar;
			foreach (var entry in zip.Entries)
			{
				string path = entry.FullName.Replace('\\', '/');
				if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue;
				string relative = path.Substring(root.Length);
				if (relative.Length == 0) continue;
				string target = Path.GetFullPath(Path.Combine(destination, relative));
				// refuse entries that would land outside the destination ("../")
				if (!target.StartsWith(fullDestination, StringComparison.Ordinal)) continue;
				if (path.EndsWith("/"))
				{
					Directory.CreateDirectory(target);
					continue;
				}
				Directory.CreateDirectory(Path.GetDirectoryName(target));
				entry.ExtractToFile(target, true);
			}
		}

		private static void CopyDirectory(string source, string destination)
		{
			Directory.CreateDirectory(destination);
			foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
			{
				string relative = file.Substring(source.Length).TrimStart('/', '\\');
				string target = Path.Combine(destination, relative);
				Directory.CreateDirectory(Path.GetDirectoryName(target));
				File.Copy(file, target, true);
			}
		}

		private static void DeleteDirectory(string folder)
		{
			if (Directory.Exists(folder)) Directory.Delete(folder, true);
		}
	}
}
