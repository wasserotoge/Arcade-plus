using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Arcade.Compose.Command;
using Arcade.Compose.Dialog;
using Arcade.Compose.Editing;
using Arcade.Gameplay;
using UnityEngine;
using G = Arcade.Gameplay.Chart;

// Script-facing API of the external tools ("外置工具").
// Names and semantics follow Arcade-One so that its Tools/*.lua and Tools/*.js scripts run unchanged:
//   NewArcEvent(EventType.X), AddArcEvent(e), RemoveArcEvent(e), GetSelectedNotes(),
//   GetNotesInRange(a, b), GetEventsInRange(a, b), GetCurrentProject(), GetCurrentProjectFolder(),
//   GetSideFromTrack(track), Ease.Easing/Linear, Flat.ToFloat/Rand/GetRandomSeed/ReadFile/WriteFile/Easing/pow/sqrt
// Note that, as in Arcade-One, an arc's LineType is its curve shape (ArcLineType.B/S/Si/...) and IsVoid is separate.
namespace Arcade.Compose.ExternalTools.Api
{
	public static class EventType
	{
		public const int Timing = 0;
		public const int Tap = 1;
		public const int Hold = 2;
		public const int Arc = 3;
		public const int ArcTap = 4;
		public const int Camera = 5;
		public const int SceneControl = 6;

		public static readonly string[] Names = { "Timing", "Tap", "Hold", "Arc", "ArcTap", "Camera", "SceneControl" };
	}

	public static class ArcLineType
	{
		// Same order as Arcade.Gameplay.Chart.ArcCurveType, so values convert by cast
		public static readonly string[] Names = Enum.GetNames(typeof(G.ArcCurveType));
	}

	public abstract class ArcEvent
	{
		public int Timing { get; set; }
		public int TimingGroup { get; set; }
		public abstract int Type { get; }
		public string TypeName { get => EventType.Names[Type]; }

		internal G.ArcEvent Original;
		internal bool Removed;
		internal bool Added;
	}

	public class ArcTap : ArcEvent
	{
		public override int Type => EventType.Tap;
		public int Track { get; set; } = 1;
	}

	public class ArcHold : ArcEvent
	{
		public override int Type => EventType.Hold;
		public int EndTiming { get; set; }
		public int Track { get; set; } = 1;
	}

	public class ArcArc : ArcEvent
	{
		public override int Type => EventType.Arc;
		public int EndTiming { get; set; }
		public float XStart { get; set; }
		public float XEnd { get; set; }
		public float YStart { get; set; }
		public float YEnd { get; set; }
		public int Color { get; set; }
		public int LineType { get; set; } = (int)G.ArcCurveType.S;
		public bool IsVoid { get; set; }
		public bool Designant { get; set; }
		public string Effect { get; set; } = "none";
		public List<ArcArcTap> ArcTaps { get; set; } = new List<ArcArcTap>();

		public ArcArcTap AddArcTap(int timing)
		{
			var arctap = new ArcArcTap { Timing = timing, Arc = this };
			ArcTaps.Add(arctap);
			return arctap;
		}
	}

	public class ArcArcTap : ArcEvent
	{
		public override int Type => EventType.ArcTap;
		// The arc it sits on. If it is null when the arctap is added, a standalone arctap is
		// created at (X, Y) on a 1ms void arc, the same as the SingleArcTap click-to-create mode.
		public ArcArc Arc { get; set; }
		public float X { get; set; }
		public float Y { get; set; } = 1;
	}

	public class ArcTiming : ArcEvent
	{
		public override int Type => EventType.Timing;
		public float Bpm { get; set; }
		public float BeatsPerLine { get; set; } = 4;
	}

	public class ArcCamera : ArcEvent
	{
		public override int Type => EventType.Camera;
		public float MoveX { get; set; }
		public float MoveY { get; set; }
		public float MoveZ { get; set; }
		public float RotateX { get; set; }
		public float RotateY { get; set; }
		public float RotateZ { get; set; }
		// l, qi, qo, reset, s
		public string CameraType { get; set; } = "l";
		public int Duration { get; set; }
	}

	public class ArcSceneControl : ArcEvent
	{
		public override int Type => EventType.SceneControl;
	}

	public class AdeChartDifficulty
	{
		public string Rating { get; set; }
		public string Title { get; set; }
		public string ChartDesign { get; set; }
		public string Illustration { get; set; }
		public float BaseBpm { get; set; }
	}

	public class AdeProject
	{
		public string Title { get; set; }
		public string Artist { get; set; }
		public float BaseBpm { get; set; }
		public int CurrentDifficulty { get; set; }
		public AdeChartDifficulty[] Difficulties2 { get; set; }
		public Dictionary<string, string> SkinValues { get; set; } = new Dictionary<string, string>();
		public string SkinBackground { get; set; }
	}

	public static class Ease
	{
		public static float Linear(float start, float end, float p)
		{
			return start + (end - start) * p;
		}

		// Returns -1 when the easing type does not exist (Arcade-One behaviour; scripts test with Easing(type,0,1,1) == -1).
		// Type names follow https://easings.net/, e.g. Linear, InSine, OutQuad, InOutBack; "ease" prefix and case are ignored.
		public static float Easing(string type, float start, float end, float p)
		{
			var f = Get(type);
			if (f == null) return -1;
			return start + (end - start) * f(p);
		}

		public static bool Exists(string type) => Get(type) != null;

		private static Func<float, float> Get(string type)
		{
			if (type == null) return null;
			string key = type.Trim().ToLowerInvariant().Replace(" ", "").Replace("_", "").Replace("-", "");
			if (key.StartsWith("ease")) key = key.Substring(4);
			return Functions.TryGetValue(key, out var f) ? f : null;
		}

		private const float C1 = 1.70158f;
		private const float C2 = C1 * 1.525f;
		private const float C3 = C1 + 1;
		private const float C4 = 2 * Mathf.PI / 3;
		private const float C5 = 2 * Mathf.PI / 4.5f;

		private static float OutBounce(float x)
		{
			const float n1 = 7.5625f, d1 = 2.75f;
			if (x < 1 / d1) return n1 * x * x;
			if (x < 2 / d1) return n1 * (x -= 1.5f / d1) * x + 0.75f;
			if (x < 2.5 / d1) return n1 * (x -= 2.25f / d1) * x + 0.9375f;
			return n1 * (x -= 2.625f / d1) * x + 0.984375f;
		}

		private static readonly Dictionary<string, Func<float, float>> Functions = new Dictionary<string, Func<float, float>>
		{
			{ "linear", x => x },
			{ "insine", x => 1 - Mathf.Cos(x * Mathf.PI / 2) },
			{ "outsine", x => Mathf.Sin(x * Mathf.PI / 2) },
			{ "inoutsine", x => -(Mathf.Cos(Mathf.PI * x) - 1) / 2 },
			{ "inquad", x => x * x },
			{ "outquad", x => 1 - (1 - x) * (1 - x) },
			{ "inoutquad", x => x < 0.5f ? 2 * x * x : 1 - Mathf.Pow(-2 * x + 2, 2) / 2 },
			{ "incubic", x => x * x * x },
			{ "outcubic", x => 1 - Mathf.Pow(1 - x, 3) },
			{ "inoutcubic", x => x < 0.5f ? 4 * x * x * x : 1 - Mathf.Pow(-2 * x + 2, 3) / 2 },
			{ "inquart", x => x * x * x * x },
			{ "outquart", x => 1 - Mathf.Pow(1 - x, 4) },
			{ "inoutquart", x => x < 0.5f ? 8 * x * x * x * x : 1 - Mathf.Pow(-2 * x + 2, 4) / 2 },
			{ "inquint", x => x * x * x * x * x },
			{ "outquint", x => 1 - Mathf.Pow(1 - x, 5) },
			{ "inoutquint", x => x < 0.5f ? 16 * x * x * x * x * x : 1 - Mathf.Pow(-2 * x + 2, 5) / 2 },
			{ "inexpo", x => x == 0 ? 0 : Mathf.Pow(2, 10 * x - 10) },
			{ "outexpo", x => x == 1 ? 1 : 1 - Mathf.Pow(2, -10 * x) },
			{ "inoutexpo", x => x == 0 ? 0 : x == 1 ? 1 : x < 0.5f ? Mathf.Pow(2, 20 * x - 10) / 2 : (2 - Mathf.Pow(2, -20 * x + 10)) / 2 },
			{ "incirc", x => 1 - Mathf.Sqrt(1 - Mathf.Pow(x, 2)) },
			{ "outcirc", x => Mathf.Sqrt(1 - Mathf.Pow(x - 1, 2)) },
			{ "inoutcirc", x => x < 0.5f ? (1 - Mathf.Sqrt(1 - Mathf.Pow(2 * x, 2))) / 2 : (Mathf.Sqrt(1 - Mathf.Pow(-2 * x + 2, 2)) + 1) / 2 },
			{ "inback", x => C3 * x * x * x - C1 * x * x },
			{ "outback", x => 1 + C3 * Mathf.Pow(x - 1, 3) + C1 * Mathf.Pow(x - 1, 2) },
			{ "inoutback", x => x < 0.5f ? (Mathf.Pow(2 * x, 2) * ((C2 + 1) * 2 * x - C2)) / 2 : (Mathf.Pow(2 * x - 2, 2) * ((C2 + 1) * (x * 2 - 2) + C2) + 2) / 2 },
			{ "inelastic", x => x == 0 ? 0 : x == 1 ? 1 : -Mathf.Pow(2, 10 * x - 10) * Mathf.Sin((x * 10 - 10.75f) * C4) },
			{ "outelastic", x => x == 0 ? 0 : x == 1 ? 1 : Mathf.Pow(2, -10 * x) * Mathf.Sin((x * 10 - 0.75f) * C4) + 1 },
			{ "inoutelastic", x => x == 0 ? 0 : x == 1 ? 1 : x < 0.5f ? -(Mathf.Pow(2, 20 * x - 10) * Mathf.Sin((20 * x - 11.125f) * C5)) / 2 : (Mathf.Pow(2, -20 * x + 10) * Mathf.Sin((20 * x - 11.125f) * C5)) / 2 + 1 },
			{ "inbounce", x => 1 - OutBounce(1 - x) },
			{ "outbounce", OutBounce },
			{ "inoutbounce", x => x < 0.5f ? (1 - OutBounce(1 - 2 * x)) / 2 : (1 + OutBounce(2 * x - 1)) / 2 },
		};
	}

	public static class Flat
	{
		private static int seed = Environment.TickCount;
		private static System.Random random = new System.Random(seed);

		public static float ToFloat(object value)
		{
			switch (value)
			{
				case null: return 0;
				case double d: return (float)d;
				case float f: return f;
				case int i: return i;
				case long l: return l;
				case bool b: return b ? 1 : 0;
			}
			string s = value.ToString().Trim();
			if (float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float result)) return result;
			return 0;
		}
		// Random integer in [a, b]
		public static int Rand(int a, int b)
		{
			if (b < a) (a, b) = (b, a);
			return random.Next(a, b + 1);
		}
		public static int GetRandomSeed()
		{
			return seed;
		}
		public static void SetRandomSeed(int newSeed)
		{
			seed = newSeed;
			random = new System.Random(seed);
		}
		public static string ReadFile(string path)
		{
			path = ResolvePath(path);
			return File.Exists(path) ? File.ReadAllText(path) : null;
		}
		public static void WriteFile(string path, string content)
		{
			path = ResolvePath(path);
			string dir = Path.GetDirectoryName(path);
			if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
			File.WriteAllText(path, content ?? "");
		}
		public static float Easing(string type, float start, float end, float p) => Ease.Easing(type, start, end, p);
		public static float pow(float x, float y) => Mathf.Pow(x, y);
		public static float sqrt(float x) => Mathf.Sqrt(x);

		// Relative paths are taken relative to the current project folder
		private static string ResolvePath(string path)
		{
			if (Path.IsPathRooted(path)) return path;
			string root = AdeProjectManager.Instance?.CurrentProjectFolder ?? AdeExternalTools.ToolsFolder;
			return Path.Combine(root, path);
		}
	}

	public class ScriptException : Exception
	{
		public ScriptException(string message) : base(message) { }
	}

	// One instance per tool run. Collects what the script did and turns it into one undoable command.
	public class ToolContext
	{
		private readonly Dictionary<G.ArcEvent, ArcEvent> wrapped = new Dictionary<G.ArcEvent, ArcEvent>();
		private readonly Dictionary<G.ArcTiming, G.ArcTimingGroup> timingOwner = new Dictionary<G.ArcTiming, G.ArcTimingGroup>();
		private readonly List<ArcEvent> added = new List<ArcEvent>();
		private readonly List<ArcEvent> removed = new List<ArcEvent>();
		private AdeProject project;

		public bool HasChanges { get => added.Count > 0 || removed.Count > 0 || wrapped.Count > 0; }

		public ArcEvent NewArcEvent(int type)
		{
			switch (type)
			{
				case EventType.Timing: return new ArcTiming();
				case EventType.Tap: return new ArcTap();
				case EventType.Hold: return new ArcHold();
				case EventType.Arc: return new ArcArc();
				case EventType.ArcTap: return new ArcArcTap();
				case EventType.Camera: return new ArcCamera();
				case EventType.SceneControl: return new ArcSceneControl();
			}
			throw new ScriptException($"未知的事件类型 {type}");
		}

		public void AddArcEvent(ArcEvent e)
		{
			if (e == null) throw new ScriptException("AddArcEvent: 事件为空");
			if (e.Original != null && !e.Removed) throw new ScriptException("AddArcEvent: 该事件已在谱面中");
			if (e is ArcSceneControl) throw new ScriptException("Arcade-plus 不支持用外置工具添加 SceneControl");
			if (e.Added) return;
			e.Added = true;
			added.Add(e);
		}

		public void RemoveArcEvent(ArcEvent e)
		{
			if (e == null) return;
			if (e.Added)
			{
				e.Added = false;
				added.Remove(e);
				return;
			}
			if (e.Original == null || e.Removed) return;
			e.Removed = true;
			removed.Add(e);
		}

		public List<ArcEvent> GetSelectedNotes()
		{
			return AdeSelectionManager.Instance.SelectedNotes.Select(n => Wrap(n)).ToList();
		}

		// Notes (tap, hold, arc, arctap) that overlap [start, end]
		public List<ArcEvent> GetNotesInRange(int start, int end)
		{
			var result = new List<ArcEvent>();
			foreach (var tap in ArcTapNoteManager.Instance.Taps)
				if (tap.Timing >= start && tap.Timing <= end) result.Add(Wrap(tap));
			foreach (var hold in ArcHoldNoteManager.Instance.Holds)
				if (hold.EndTiming >= start && hold.Timing <= end) result.Add(Wrap(hold));
			foreach (var arc in ArcArcManager.Instance.Arcs)
			{
				if (arc.EndTiming >= start && arc.Timing <= end) result.Add(Wrap(arc));
				foreach (var arctap in arc.ArcTaps)
					if (arctap.Timing >= start && arctap.Timing <= end) result.Add(Wrap(arctap));
			}
			return result.OrderBy(e => e.Timing).ToList();
		}

		// Notes plus timings and cameras in [start, end]
		public List<ArcEvent> GetEventsInRange(int start, int end)
		{
			var result = GetNotesInRange(start, end);
			foreach (var (group, timing) in AllTimings())
				if (timing.Timing >= start && timing.Timing <= end) result.Add(WrapTiming(timing, group));
			foreach (var camera in ArcCameraManager.Instance.Cameras)
				if (camera.Timing >= start && camera.Timing <= end) result.Add(Wrap(camera));
			return result.OrderBy(e => e.Timing).ToList();
		}

		public AdeProject GetCurrentProject()
		{
			if (project != null) return project;
			var meta = AdeProjectManager.Instance.CurrentProjectMetadata;
			project = new AdeProject();
			if (meta != null)
			{
				project.Title = meta.Title;
				project.Artist = meta.Artist;
				project.BaseBpm = meta.BaseBpm;
				project.Difficulties2 = NewDifficulties();
				for (int i = 0; i < project.Difficulties2.Length && i < meta.Difficulties.Length; i++)
				{
					var d = meta.Difficulties[i];
					if (d == null) continue;
					project.Difficulties2[i].Rating = d.Rating;
					project.Difficulties2[i].BaseBpm = d.BaseBpm;
				}
			}
			else
			{
				project.Difficulties2 = NewDifficulties();
			}
			project.CurrentDifficulty = AdeProjectManager.Instance.CurrentDifficulty;
			var skin = AdeSkinDialogContent.Instance?.Preference;
			if (skin != null)
			{
				project.SkinValues["Side"] = skin.SelectedSide;
				project.SkinValues["Track"] = skin.SelectedSide?.ToLowerInvariant();
				project.SkinValues["Theme"] = skin.SelectedTheme;
				project.SkinValues["Note"] = skin.SelectedNote;
				project.SkinBackground = skin.SelectedBackground;
			}
			return project;
		}

		// Never null entries: JS cannot replace elements of a CLR array, and a difficulty
		// that does not exist is recognisable by its null Rating.
		private static AdeChartDifficulty[] NewDifficulties()
		{
			return Enumerable.Range(0, AdeProjectManager.DIFFICULTY_COUNT).Select(_ => new AdeChartDifficulty()).ToArray();
		}

		public string GetCurrentProjectFolder()
		{
			return AdeProjectManager.Instance.CurrentProjectFolder;
		}

		// 0 light, 1 conflict, 2 colorless, 3 lephon (Arcaea songlist "side")
		public int GetSideFromTrack(string track)
		{
			string t = (track ?? "").ToLowerInvariant();
			if (t.Contains("conflict") || t.Contains("dark")) return 1;
			if (t.Contains("colorless")) return 2;
			if (t.Contains("lephon")) return 3;
			return 0;
		}

		private IEnumerable<(G.ArcTimingGroup, G.ArcTiming)> AllTimings()
		{
			foreach (var timing in ArcTimingManager.Instance.Timings) yield return (null, timing);
			foreach (var group in ArcTimingManager.Instance.timingGroups)
				foreach (var timing in group.Timings) yield return (group, timing);
		}

		private static int GroupId(G.ArcTimingGroup group) => group?.Id ?? 0;

		private static G.ArcTimingGroup Group(int id)
		{
			if (id == 0) return null;
			var group = ArcTimingManager.Instance.timingGroups.FirstOrDefault(g => g.Id == id);
			if (group == null) throw new ScriptException($"时间组 {id} 不存在");
			return group;
		}

		private ArcEvent WrapTiming(G.ArcTiming timing, G.ArcTimingGroup group)
		{
			timingOwner[timing] = group;
			return Wrap(timing);
		}

		private ArcEvent Wrap(G.ArcEvent e)
		{
			if (wrapped.TryGetValue(e, out var existing)) return existing;
			ArcEvent proxy;
			switch (e)
			{
				case G.ArcTap tap:
					proxy = new ArcTap { Track = tap.Track, TimingGroup = GroupId(tap.TimingGroup) };
					break;
				case G.ArcHold hold:
					proxy = new ArcHold { EndTiming = hold.EndTiming, Track = hold.Track, TimingGroup = GroupId(hold.TimingGroup) };
					break;
				case G.ArcArc arc:
					var a = new ArcArc
					{
						EndTiming = arc.EndTiming,
						XStart = arc.XStart,
						XEnd = arc.XEnd,
						YStart = arc.YStart,
						YEnd = arc.YEnd,
						Color = arc.Color,
						LineType = (int)arc.CurveType,
						IsVoid = arc.IsVoid,
						Designant = arc.Designant,
						Effect = arc.Effect,
						TimingGroup = GroupId(arc.TimingGroup),
					};
					proxy = a;
					wrapped[e] = proxy;
					a.Timing = e.Timing;
					a.Original = e;
					foreach (var arctap in arc.ArcTaps) a.ArcTaps.Add((ArcArcTap)Wrap(arctap));
					return proxy;
				case G.ArcArcTap arctap:
					proxy = new ArcArcTap { Arc = (ArcArc)Wrap(arctap.Arc), TimingGroup = GroupId(arctap.Arc.TimingGroup) };
					break;
				case G.ArcTiming timing:
					proxy = new ArcTiming { Bpm = timing.Bpm, BeatsPerLine = timing.BeatsPerLine, TimingGroup = GroupId(timingOwner.TryGetValue(timing, out var g) ? g : null) };
					break;
				case G.ArcCamera camera:
					proxy = new ArcCamera
					{
						MoveX = camera.Move.x,
						MoveY = camera.Move.y,
						MoveZ = camera.Move.z,
						RotateX = camera.Rotate.x,
						RotateY = camera.Rotate.y,
						RotateZ = camera.Rotate.z,
						CameraType = camera.CameraType.ToString().ToLowerInvariant(),
						Duration = camera.Duration,
						TimingGroup = GroupId(camera.TimingGroup),
					};
					break;
				default:
					proxy = new ArcSceneControl();
					break;
			}
			proxy.Timing = e.Timing;
			proxy.Original = e;
			wrapped[e] = proxy;
			return proxy;
		}

		// ---- turning the script's work into commands

		public ICommand BuildCommand(string name, out int addedCount, out int removedCount, out int editedCount)
		{
			var commands = new List<ICommand>();
			var removedOriginals = new HashSet<G.ArcEvent>();
			addedCount = removedCount = editedCount = 0;

			// removals
			foreach (var e in removed)
			{
				switch (e.Original)
				{
					case G.ArcArcTap arctap:
						if (removedOriginals.Contains(arctap.Arc)) break;
						commands.Add(new RemoveArcTapCommand(arctap.Arc, arctap));
						break;
					case G.ArcTiming timing:
						commands.Add(new RemoveTimingEvent(timingOwner.TryGetValue(timing, out var g) ? g : null, timing));
						break;
					case G.ArcCamera camera:
						commands.Add(new RemoveCameraCommand(camera));
						break;
					case G.ArcSceneControl _:
						throw new ScriptException("Arcade-plus 不支持用外置工具删除 SceneControl");
					default:
						commands.Add(new RemoveArcEventCommand(e.Original));
						break;
				}
				removedOriginals.Add(e.Original);
				removedCount++;
			}

			// edits of existing events the script got through GetSelectedNotes / Get*InRange
			foreach (var pair in wrapped)
			{
				var original = pair.Key;
				var proxy = pair.Value;
				if (proxy.Removed) continue;
				if (original is G.ArcArcTap ot && removedOriginals.Contains(ot.Arc)) continue;
				if (original is G.ArcTiming timing)
				{
					var oldGroup = timingOwner.TryGetValue(timing, out var g) ? g : null;
					var t = (ArcTiming)proxy;
					var newGroup = Group(t.TimingGroup);
					if (newGroup != oldGroup)
					{
						commands.Add(new RemoveTimingEvent(oldGroup, timing));
						commands.Add(new AddTimingEvent(newGroup, new G.ArcTiming { Timing = t.Timing, Bpm = t.Bpm, BeatsPerLine = t.BeatsPerLine }));
						editedCount++;
					}
					else if (timing.Timing != t.Timing || timing.Bpm != t.Bpm || timing.BeatsPerLine != t.BeatsPerLine)
					{
						commands.Add(new EditTimingEvent(oldGroup, timing, new G.ArcTiming { Timing = t.Timing, Bpm = t.Bpm, BeatsPerLine = t.BeatsPerLine }));
						editedCount++;
					}
					continue;
				}
				if (original is G.ArcCamera camera)
				{
					var newCamera = BuildCamera((ArcCamera)proxy);
					if (!SameCamera(camera, newCamera))
					{
						commands.Add(new RemoveCameraCommand(camera));
						commands.Add(new AddCameraCommand(newCamera));
						editedCount++;
					}
					continue;
				}
				if (original is G.ArcSceneControl) continue;
				var newValues = original.Clone();
				Apply(proxy, newValues);
				if (!SameValues(original, newValues))
				{
					commands.Add(new EditArcEventCommand(original, newValues));
					editedCount++;
				}
				// arctaps the script appended to an existing arc's ArcTaps list
				if (proxy is ArcArc arcProxy && original is G.ArcArc originalArc)
				{
					foreach (var arctap in arcProxy.ArcTaps)
					{
						if (arctap.Original != null || arctap.Added) continue;
						CheckArcTapRange(arctap.Timing, originalArc);
						commands.Add(new AddArcTapCommand(originalArc, new G.ArcArcTap { Timing = arctap.Timing }));
						addedCount++;
					}
				}
			}

			// additions
			var createdArcs = new Dictionary<ArcArc, G.ArcArc>();
			foreach (var e in added.Where(e => !(e is ArcArcTap)))
			{
				switch (e)
				{
					case ArcTap tap:
						commands.Add(new AddArcEventCommand(new G.ArcTap { Timing = tap.Timing, Track = tap.Track, TimingGroup = Group(tap.TimingGroup) }));
						break;
					case ArcHold hold:
						if (hold.EndTiming <= hold.Timing) throw new ScriptException($"Hold 的结束时间 ({hold.EndTiming}) 必须大于开始时间 ({hold.Timing})");
						commands.Add(new AddArcEventCommand(new G.ArcHold { Timing = hold.Timing, EndTiming = hold.EndTiming, Track = hold.Track, TimingGroup = Group(hold.TimingGroup) }));
						break;
					case ArcArc arc:
						if (arc.EndTiming < arc.Timing) throw new ScriptException($"Arc 的结束时间 ({arc.EndTiming}) 不能小于开始时间 ({arc.Timing})");
						var newArc = new G.ArcArc();
						Apply(arc, newArc);
						commands.Add(new AddArcEventCommand(newArc));
						createdArcs[arc] = newArc;
						foreach (var arctap in arc.ArcTaps)
						{
							if (arctap.Added) continue;
							CheckArcTapRange(arctap.Timing, newArc);
							commands.Add(new AddArcTapCommand(newArc, new G.ArcArcTap { Timing = arctap.Timing }));
							addedCount++;
						}
						break;
					case ArcTiming timing:
						commands.Add(new AddTimingEvent(Group(timing.TimingGroup), new G.ArcTiming { Timing = timing.Timing, Bpm = timing.Bpm, BeatsPerLine = timing.BeatsPerLine }));
						break;
					case ArcCamera camera:
						commands.Add(new AddCameraCommand(BuildCamera(camera)));
						break;
				}
				addedCount++;
			}
			foreach (var e in added.OfType<ArcArcTap>())
			{
				G.ArcArc target = null;
				if (e.Arc != null)
				{
					if (e.Arc.Original is G.ArcArc existingArc && !e.Arc.Removed) target = existingArc;
					else if (createdArcs.TryGetValue(e.Arc, out var created)) target = created;
					else throw new ScriptException("ArcTap 所在的 Arc 不在谱面中，请先 AddArcEvent 该 Arc");
				}
				else
				{
					// standalone arctap
					target = new G.ArcArc
					{
						Timing = e.Timing,
						EndTiming = e.Timing + 1,
						XStart = e.X,
						XEnd = e.X,
						YStart = e.Y,
						YEnd = e.Y,
						Color = 0,
						Effect = "none",
						LineType = G.ArcLineType.TrueIsVoid,
						CurveType = G.ArcCurveType.S,
						TimingGroup = Group(e.TimingGroup),
					};
					commands.Add(new AddArcEventCommand(target));
				}
				CheckArcTapRange(e.Timing, target);
				commands.Add(new AddArcTapCommand(target, new G.ArcArcTap { Timing = e.Timing }));
				addedCount++;
			}

			if (commands.Count == 0) return null;
			return new BatchCommand(commands.ToArray(), name);
		}

		private static void CheckArcTapRange(int timing, G.ArcArc arc)
		{
			if (timing < arc.Timing || timing > arc.EndTiming)
				throw new ScriptException($"ArcTap 时间 {timing} 不在 Arc 范围 [{arc.Timing}, {arc.EndTiming}] 内");
		}

		private void Apply(ArcEvent proxy, G.ArcEvent target)
		{
			target.Timing = proxy.Timing;
			switch (target)
			{
				case G.ArcTap tap:
					var pt = (ArcTap)proxy;
					tap.Track = pt.Track;
					tap.TimingGroup = Group(pt.TimingGroup);
					break;
				case G.ArcHold hold:
					var ph = (ArcHold)proxy;
					hold.EndTiming = ph.EndTiming;
					hold.Track = ph.Track;
					hold.TimingGroup = Group(ph.TimingGroup);
					break;
				case G.ArcArc arc:
					var pa = (ArcArc)proxy;
					arc.EndTiming = pa.EndTiming;
					arc.XStart = pa.XStart;
					arc.XEnd = pa.XEnd;
					arc.YStart = pa.YStart;
					arc.YEnd = pa.YEnd;
					arc.Color = pa.Color;
					if (pa.LineType < 0 || pa.LineType >= ArcLineType.Names.Length) throw new ScriptException($"无效的 Arc 形状 {pa.LineType}");
					arc.CurveType = (G.ArcCurveType)pa.LineType;
					arc.LineType = pa.Designant ? G.ArcLineType.Designant : pa.IsVoid ? G.ArcLineType.TrueIsVoid : G.ArcLineType.FalseNotVoid;
					arc.Effect = string.IsNullOrEmpty(pa.Effect) ? "none" : pa.Effect;
					arc.TimingGroup = Group(pa.TimingGroup);
					break;
			}
		}

		private static bool SameValues(G.ArcEvent a, G.ArcEvent b)
		{
			if (a.Timing != b.Timing) return false;
			switch (a)
			{
				case G.ArcTap ta when b is G.ArcTap tb:
					return ta.Track == tb.Track && ta.TimingGroup == tb.TimingGroup;
				case G.ArcHold ha when b is G.ArcHold hb:
					return ha.EndTiming == hb.EndTiming && ha.Track == hb.Track && ha.TimingGroup == hb.TimingGroup;
				case G.ArcArc aa when b is G.ArcArc ab:
					return aa.EndTiming == ab.EndTiming && aa.XStart == ab.XStart && aa.XEnd == ab.XEnd && aa.YStart == ab.YStart && aa.YEnd == ab.YEnd
						&& aa.Color == ab.Color && aa.CurveType == ab.CurveType && aa.LineType == ab.LineType && aa.Effect == ab.Effect && aa.TimingGroup == ab.TimingGroup;
			}
			return true;
		}

		private G.ArcCamera BuildCamera(ArcCamera c)
		{
			G.CameraEaseType type;
			switch ((c.CameraType ?? "l").Trim().ToLowerInvariant())
			{
				case "l": type = G.CameraEaseType.L; break;
				case "qi": type = G.CameraEaseType.Qi; break;
				case "qo": type = G.CameraEaseType.Qo; break;
				case "s": type = G.CameraEaseType.S; break;
				case "reset": type = G.CameraEaseType.Reset; break;
				default: throw new ScriptException($"无效的 Camera 类型 {c.CameraType}");
			}
			return new G.ArcCamera
			{
				Timing = c.Timing,
				Move = new Vector3(c.MoveX, c.MoveY, c.MoveZ),
				Rotate = new Vector3(c.RotateX, c.RotateY, c.RotateZ),
				CameraType = type,
				Duration = c.Duration,
				TimingGroup = Group(c.TimingGroup),
			};
		}

		private static bool SameCamera(G.ArcCamera a, G.ArcCamera b)
		{
			return a.Timing == b.Timing && a.Move == b.Move && a.Rotate == b.Rotate && a.CameraType == b.CameraType && a.Duration == b.Duration && a.TimingGroup == b.TimingGroup;
		}
	}

	public class AddCameraCommand : ICommand
	{
		private readonly G.ArcCamera camera;
		public AddCameraCommand(G.ArcCamera camera) { this.camera = camera; }
		public string Name => "添加 Camera";
		public void Do()
		{
			var cameras = ArcCameraManager.Instance.Cameras;
			int index = cameras.FindLastIndex(c => c.Timing <= camera.Timing) + 1;
			cameras.Insert(index, camera);
		}
		public void Undo()
		{
			ArcCameraManager.Instance.Cameras.Remove(camera);
		}
	}

	public class RemoveCameraCommand : ICommand
	{
		private readonly G.ArcCamera camera;
		private int index;
		public RemoveCameraCommand(G.ArcCamera camera) { this.camera = camera; }
		public string Name => "删除 Camera";
		public void Do()
		{
			var cameras = ArcCameraManager.Instance.Cameras;
			index = cameras.IndexOf(camera);
			cameras.Remove(camera);
		}
		public void Undo()
		{
			var cameras = ArcCameraManager.Instance.Cameras;
			cameras.Insert(Mathf.Clamp(index, 0, cameras.Count), camera);
		}
	}
}
