using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Arcade.Compose.Command;
using Arcade.Compose.Editing;
using Arcade.Gameplay;
using Arcade.Gameplay.Chart;
using Arcade.Util.UniTaskHelper;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Arcade.Compose.OneFeatures
{
	// Editing features ported from Arcade-One:
	// - 段落选择 (Ctrl+R): pick a start and an end timing on the track, select everything between
	// - 跳转到选中物件的时间 (Ctrl+J)
	// - arc switches for the selected arcs: void, color, type swap (S<->B, i<->o), type cycle
	// - 中键拖曳: with the middle mouse button, drag the start or end (timing or position) of a selected note
	public static class OneEditing
	{
		public static void Update()
		{
			var input = AdeInputManager.Instance;
			var hotkeys = input.Hotkeys;
			if (input.CheckHotkeyActionPressed(hotkeys.RangeSelectGuided)) RangeSelect();
			if (input.CheckHotkeyActionPressed(hotkeys.JumpToSelection)) JumpToSelection();
			if (input.CheckHotkeyActionPressed(hotkeys.SelectedArcVoid)) SwitchSelectedArcs(ArcSwitch.Void);
			if (input.CheckHotkeyActionPressed(hotkeys.SelectedArcColor)) SwitchSelectedArcs(ArcSwitch.Color);
			if (input.CheckHotkeyActionPressed(hotkeys.SelectedArcTypeSwap)) SwitchSelectedArcs(ArcSwitch.TypeSwap);
			if (input.CheckHotkeyActionPressed(hotkeys.SelectedArcTypeCycle)) SwitchSelectedArcs(ArcSwitch.TypeCycle);
			if (input.CheckHotkeyActionPressed(hotkeys.MiddleDragMode)) CycleMiddleDragMode();
			CheckMiddleDrag();
		}

		private static bool CanEdit(bool needSelection)
		{
			if (!ArcGameplayManager.Instance.IsLoaded)
			{
				AdeToast.Instance.Show("请先加载谱面");
				return false;
			}
			if (!ArcadeComposeManager.Instance.IsEditorMode) return false;
			if (AdeOperationManager.Instance.HasOngoingOperation)
			{
				AdeToast.Instance.Show("有正在进行的操作，不能执行其他操作");
				return false;
			}
			if (needSelection && AdeSelectionManager.Instance.SelectedNotes.Count == 0)
			{
				AdeToast.Instance.Show("请先选中物件");
				return false;
			}
			return true;
		}

		// ---- 段落选择

		public static void RangeSelect()
		{
			if (!CanEdit(false)) return;
			AdeOperationManager.Instance.TryExecuteOperation(() =>
			{
				var cancellation = new CancellationTokenSource();
				return new AdeOngoingOperation
				{
					task = RangeSelectTask(cancellation.Token).WithExceptionLogger(),
					cancellation = cancellation,
				};
			});
		}

		private static async UniTask RangeSelectTask(CancellationToken token)
		{
			AdeToast.Instance.Show("段落选择：请选择起始时间");
			int start = await AdeCursorManager.Instance.SelectTiming(Progress.Create<int>(_ => { }), token);
			AdeToast.Instance.Show($"段落选择：起始时间 {start}，请选择结束时间");
			int end = await AdeCursorManager.Instance.SelectTiming(Progress.Create<int>(_ => { }), token);
			if (!AdeInputManager.Instance.Inputs.MultipleSelection.IsPressed())
			{
				AdeSelectionManager.Instance.DeselectAllNotes();
			}
			AdeSelectionManager.Instance.RangeSelectNote(start, end);
			AdeToast.Instance.Show($"段落选中完成：{Mathf.Min(start, end)} - {Mathf.Max(start, end)}，共 {AdeSelectionManager.Instance.SelectedNotes.Count} 个物件");
		}

		// ---- 跳转

		public static void JumpToSelection()
		{
			if (!CanEdit(true)) return;
			int timing = AdeSelectionManager.Instance.SelectedNotes.Min(n => n.Timing);
			ArcGameplayManager.Instance.ChartTiming = Mathf.Clamp(timing, ArcGameplayManager.Instance.AllBeginChartTiming, ArcGameplayManager.Instance.AllEndChartTiming);
			ArcGameplayManager.Instance.ResetJudge();
			AdeToast.Instance.Show($"已跳转到 {timing}");
		}

		// ---- arc switches

		private enum ArcSwitch { Void, Color, TypeSwap, TypeCycle }

		private static readonly Dictionary<ArcCurveType, ArcCurveType> SwapTypes = new Dictionary<ArcCurveType, ArcCurveType>
		{
			[ArcCurveType.S] = ArcCurveType.B,
			[ArcCurveType.B] = ArcCurveType.S,
			[ArcCurveType.Si] = ArcCurveType.So,
			[ArcCurveType.So] = ArcCurveType.Si,
			[ArcCurveType.SiSi] = ArcCurveType.SoSo,
			[ArcCurveType.SoSo] = ArcCurveType.SiSi,
			[ArcCurveType.SiSo] = ArcCurveType.SoSi,
			[ArcCurveType.SoSi] = ArcCurveType.SiSo,
		};

		// same order as click-to-create's curve type switch
		private static readonly ArcCurveType[] CycleTypes =
		{
			ArcCurveType.S, ArcCurveType.B, ArcCurveType.Si, ArcCurveType.So,
			ArcCurveType.SiSi, ArcCurveType.SoSo, ArcCurveType.SiSo, ArcCurveType.SoSi,
		};

		private static void SwitchSelectedArcs(ArcSwitch kind)
		{
			if (!CanEdit(true)) return;
			var arcs = AdeSelectionManager.Instance.SelectedNotes.OfType<ArcArc>().ToList();
			if (arcs.Count == 0)
			{
				AdeToast.Instance.Show("只对 Arc 有效");
				return;
			}
			var commands = new List<ICommand>();
			int skipped = 0;
			foreach (var arc in arcs)
			{
				var edited = (ArcArc)arc.Clone();
				switch (kind)
				{
					case ArcSwitch.Void:
						if (arc.Designant) { skipped++; continue; }
						if (arc.LineType == ArcLineType.TrueIsVoid)
						{
							if (arc.ArcTaps.Count > 0) { skipped++; continue; }
							edited.LineType = ArcLineType.FalseNotVoid;
						}
						else
						{
							edited.LineType = ArcLineType.TrueIsVoid;
						}
						break;
					case ArcSwitch.Color:
						edited.Color = arc.Color == 0 ? 1 : 0;
						break;
					case ArcSwitch.TypeSwap:
						edited.CurveType = SwapTypes[arc.CurveType];
						break;
					case ArcSwitch.TypeCycle:
						edited.CurveType = CycleTypes[(Array.IndexOf(CycleTypes, arc.CurveType) + 1) % CycleTypes.Length];
						break;
				}
				commands.Add(new EditArcEventCommand(arc, edited));
			}
			if (commands.Count > 0)
			{
				AdeCommandManager.Instance.Add(commands.Count == 1 ? commands[0] : new BatchCommand(commands.ToArray(), "切换 Arc 属性"));
			}
			string what = kind == ArcSwitch.Void ? "虚实" : kind == ArcSwitch.Color ? "颜色" : "类型";
			string message = $"已切换 {commands.Count} 条 Arc 的{what}";
			if (kind == ArcSwitch.TypeSwap || kind == ArcSwitch.TypeCycle)
			{
				var types = arcs.Select(a => Aff.ArcaeaFileFormat.ArcCurveTypeStrings[a.CurveType]).Distinct().ToList();
				message += $"（{string.Join("/", types)}）";
			}
			if (skipped > 0) message += kind == ArcSwitch.Void ? $"\n{skipped} 条带有 ArcTap 或为 designant，无法切换为实" : $"\n跳过 {skipped} 条";
			AdeToast.Instance.Show(message);
		}

		// ---- 中键拖曳

		public static void CycleMiddleDragMode()
		{
			var p = OnePreferences.Current;
			p.MiddleDrag = p.MiddleDrag == MiddleDragMode.Timing ? MiddleDragMode.Position : MiddleDragMode.Timing;
			OnePreferences.Save();
			AdeToast.Instance.Show("中键编辑模式：" + MiddleDragName(p.MiddleDrag));
		}

		public static string MiddleDragName(MiddleDragMode mode)
		{
			return mode == MiddleDragMode.Position ? "位置" : "时间";
		}

		private static bool MiddlePressedThisFrame => Mouse.current.middleButton.wasPressedThisFrame;
		private static bool MiddleHeld => Mouse.current.middleButton.isPressed;

		private static void CheckMiddleDrag()
		{
			var mode = OnePreferences.Current.MiddleDrag;
			if (Mouse.current == null) return;
			if (!MiddlePressedThisFrame) return;
			if (!AdeGameplayContentInputHandler.InputActive) return;
			if (!ArcGameplayManager.Instance.IsLoaded || !ArcadeComposeManager.Instance.IsEditorMode || ArcGameplayManager.Instance.IsPlaying) return;
			if (AdeOperationManager.Instance.HasOngoingOperation) return;
			if (AdeSelectionManager.Instance.SelectedNotes.Count == 0) return;
			AdeOperationManager.Instance.TryExecuteOperation(() =>
			{
				var cancellation = new CancellationTokenSource();
				return new AdeOngoingOperation
				{
					task = DragTask(mode, cancellation.Token).WithExceptionLogger(),
					cancellation = cancellation,
				};
			});
		}

		// Middle drag edits ONE end of ONE note (whole-note moves are what cut/paste is for):
		// on press, the selected note end drawn nearest to the mouse on screen is grabbed.
		// - 拖时间: that end's timing (tap/arctap: its timing; hold/arc: start or end timing)
		// - 拖位置: arc → that end's coordinate; tap/hold → track; arctaps follow their arc
		// The track and the coordinate wall are treated as unbounded planes, so the drag keeps
		// working when the mouse leaves them. While a hold/arc END timing is held, Q (play) does
		// not cancel the drag: the chart scrolls under the still mouse and the end follows it.
		private static async UniTask DragTask(MiddleDragMode mode, CancellationToken token)
		{
			var selection = AdeSelectionManager.Instance.SelectedNotes.ToList();
			var cursor = AdeCursorManager.Instance;
			var commands = AdeCommandManager.Instance;
			var operations = AdeOperationManager.Instance;
			if (!PickEnd(selection, mode, cursor, out var note, out bool atEnd))
			{
				AdeToast.Instance.Show(mode == MiddleDragMode.Position ? "选中的物件没有可以拖动的位置（arctap 跟随 arc）" : "没有可以拖动的物件");
				return;
			}
			string endName = note is ArcHold || note is ArcArc ? (atEnd ? "终点" : "起点") : "";
			var edited = (ArcNote)note.Clone();
			commands.Prepare(new EditArcEventCommand(note, edited));
			AdeSelectionManager.Instance.DeselectAllNotes();
			bool changed = false;
			string last = null;
			try
			{
				if (mode == MiddleDragMode.Timing)
				{
					cursor.ForceTrackCursor = true;
					operations.KeepOngoingOperationOnPlay = atEnd;
					while (MiddleHeld)
					{
						if (cursor.TryGetUnboundedTrackHit(out int timing, out _))
						{
							string key = timing.ToString();
							if (key != last && (atEnd ? IsValidEndTiming(note, timing) : IsValidStartTiming(note, timing)))
							{
								SetTiming(note, edited, timing, atEnd);
								changed = true;
								AdeToast.Instance.Show($"{endName}时间 {timing} ms");
								last = key;
							}
						}
						await UniTask.NextFrame(token);
					}
				}
				else if (note is ArcArc arc)
				{
					cursor.SetOverriddenCursorTiming(atEnd ? arc.EndTiming : arc.Timing);
					cursor.ForceWallCursor = true;
					var editedArc = (ArcArc)edited;
					while (MiddleHeld)
					{
						if (cursor.TryGetUnboundedCoordinate(out Vector2 c))
						{
							string key = $"{c.x:F3}|{c.y:F3}";
							if (key != last)
							{
								if (atEnd) { arc.XEnd = editedArc.XEnd = c.x; arc.YEnd = editedArc.YEnd = c.y; }
								else { arc.XStart = editedArc.XStart = c.x; arc.YStart = editedArc.YStart = c.y; }
								arc.Rebuild();
								arc.CalculateJudgeTimings();
								ArcArcManager.Instance.CalculateArcRelationship();
								changed = true;
								AdeToast.Instance.Show($"{endName}坐标 ({c.x:0.00}, {c.y:0.00})");
								last = key;
							}
						}
						await UniTask.NextFrame(token);
					}
				}
				else
				{
					cursor.ForceTrackCursor = true;
					int minTrack = ArcTimingManager.Instance.BeatlineEnwidenRatio > 0 ? 0 : 1;
					int maxTrack = ArcTimingManager.Instance.BeatlineEnwidenRatio > 0 ? 5 : 4;
					while (MiddleHeld)
					{
						if (cursor.TryGetUnboundedTrackHit(out _, out int rawTrack))
						{
							int track = Mathf.Clamp(rawTrack, minTrack, maxTrack);
							string key = track.ToString();
							if (key != last)
							{
								if (note is ArcTap tap) { tap.Track = ((ArcTap)edited).Track = track; tap.SetupArcTapConnection(); }
								else if (note is ArcHold hold) { hold.Track = ((ArcHold)edited).Track = track; hold.CalculateJudgeTimings(); }
								ArcGameplayManager.Instance.ResetJudge();
								changed = true;
								AdeToast.Instance.Show($"轨道 {track}");
								last = key;
							}
						}
						await UniTask.NextFrame(token);
					}
				}
				if (changed) commands.Commit(); else commands.Cancel();
			}
			catch (OperationCanceledException)
			{
				commands.Cancel();
				throw;
			}
			finally
			{
				operations.KeepOngoingOperationOnPlay = false;
				cursor.ForceTrackCursor = false;
				cursor.ForceWallCursor = false;
				cursor.SetOverriddenCursorTiming(null);
				foreach (var n in selection) AdeSelectionManager.Instance.SelectNote(n);
			}
		}

		// The selected note end drawn closest to the mouse on screen (start wins ties, e.g. zero-length arcs).
		private static bool PickEnd(List<ArcNote> notes, MiddleDragMode mode, AdeCursorManager cursor, out ArcNote picked, out bool atEnd)
		{
			picked = null;
			atEnd = false;
			var camera = cursor.GameplayCamera;
			Vector2 mouse = Mouse.current.position.ReadValue();
			float best = float.MaxValue;
			ArcNote fallback = null;
			void Consider(ArcNote n, Vector3 world, bool end, ref ArcNote pick, ref bool pickEnd)
			{
				Vector3 screen = camera.WorldToScreenPoint(world);
				if (screen.z <= 0) return; // behind the camera
				float distance = ((Vector2)screen - mouse).sqrMagnitude;
				if (distance < best) { best = distance; pick = n; pickEnd = end; }
			}
			foreach (var n in notes)
			{
				if (mode == MiddleDragMode.Position && n is ArcArcTap) continue;
				fallback = fallback ?? n;
				switch (n)
				{
					case ArcArc arc:
						Consider(arc, cursor.ChartToWorld(ArcAlgorithm.ArcXToWorld(arc.XStart), ArcAlgorithm.ArcYToWorld(arc.YStart), arc.Timing, arc.TimingGroup), false, ref picked, ref atEnd);
						Consider(arc, cursor.ChartToWorld(ArcAlgorithm.ArcXToWorld(arc.XEnd), ArcAlgorithm.ArcYToWorld(arc.YEnd), arc.EndTiming, arc.TimingGroup), true, ref picked, ref atEnd);
						break;
					case ArcHold hold:
						Consider(hold, cursor.ChartToWorld(AdeCursorManager.TrackToWorldX(hold.Track), 0, hold.Timing, hold.TimingGroup), false, ref picked, ref atEnd);
						Consider(hold, cursor.ChartToWorld(AdeCursorManager.TrackToWorldX(hold.Track), 0, hold.EndTiming, hold.TimingGroup), true, ref picked, ref atEnd);
						break;
					case ArcTap tap:
						Consider(tap, cursor.ChartToWorld(AdeCursorManager.TrackToWorldX(tap.Track), 0, tap.Timing, tap.TimingGroup), false, ref picked, ref atEnd);
						break;
					case ArcArcTap arctap:
						if (arctap.Instance != null) Consider(arctap, arctap.Instance.transform.position, false, ref picked, ref atEnd);
						else Consider(arctap, cursor.ChartToWorld(ArcAlgorithm.ArcXToWorld(arctap.Arc.XStart), ArcAlgorithm.ArcYToWorld(arctap.Arc.YStart), arctap.Timing, arctap.Arc.TimingGroup), false, ref picked, ref atEnd);
						break;
				}
			}
			if (picked == null && fallback != null) { picked = fallback; atEnd = false; }
			return picked != null;
		}

		private static bool IsValidStartTiming(ArcNote note, int timing)
		{
			if (timing < ArcGameplayManager.Instance.AllBeginChartTiming) return false;
			switch (note)
			{
				case ArcArc arc: return timing <= arc.EndTiming && arc.ArcTaps.All(t => timing <= t.Timing);
				case ArcHold hold: return timing < hold.EndTiming;
				case ArcArcTap arctap: return timing >= arctap.Arc.Timing && timing <= arctap.Arc.EndTiming;
				default: return true;
			}
		}

		private static bool IsValidEndTiming(ArcNote note, int timing)
		{
			switch (note)
			{
				case ArcArc arc: return timing >= arc.Timing && arc.ArcTaps.All(t => timing >= t.Timing);
				case ArcHold hold: return timing > hold.Timing;
				default: return false;
			}
		}

		// Same live update the property panel's timing pickers do.
		private static void SetTiming(ArcNote note, ArcNote edited, int timing, bool atEnd)
		{
			if (atEnd)
			{
				if (note is ArcArc arc) arc.EndTiming = ((ArcArc)edited).EndTiming = timing;
				else if (note is ArcHold hold) hold.EndTiming = ((ArcHold)edited).EndTiming = timing;
			}
			else
			{
				(note as ArcArcTap)?.RemoveArcTapConnection();
				note.Timing = edited.Timing = timing;
				(note as ArcArcTap)?.Relocate();
				(note as ArcTap)?.SetupArcTapConnection();
			}
			(note as ArcArc)?.Rebuild();
			(note as ArcArc)?.CalculateJudgeTimings();
			(note as ArcHold)?.CalculateJudgeTimings();
			if (note is ArcArc) ArcArcManager.Instance.CalculateArcRelationship();
			ArcGameplayManager.Instance.ResetJudge();
		}
	}
}
