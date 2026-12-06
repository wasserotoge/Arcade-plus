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
	// - 中键拖曳: drag the selection with the middle mouse button, in timing or position mode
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
			p.MiddleDrag = (MiddleDragMode)(((int)p.MiddleDrag + 1) % 3);
			OnePreferences.Save();
			AdeToast.Instance.Show("中键编辑模式：" + MiddleDragName(p.MiddleDrag));
		}

		public static string MiddleDragName(MiddleDragMode mode)
		{
			return mode == MiddleDragMode.Timing ? "时间" : mode == MiddleDragMode.Position ? "位置" : "关闭";
		}

		private static void CheckMiddleDrag()
		{
			var mode = OnePreferences.Current.MiddleDrag;
			if (mode == MiddleDragMode.Off || Mouse.current == null) return;
			if (!Mouse.current.middleButton.wasPressedThisFrame) return;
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

		private static async UniTask DragTask(MiddleDragMode mode, CancellationToken token)
		{
			var notes = AdeSelectionManager.Instance.SelectedNotes.ToList();
			var cursor = AdeCursorManager.Instance;
			var commands = AdeCommandManager.Instance;
			int startTiming = cursor.AttachedTiming;
			int startTrack = cursor.AttachedTrack;
			bool hasArcs = notes.Any(n => n is ArcArc);
			if (mode == MiddleDragMode.Position && hasArcs)
			{
				// put the coordinate wall where the first arc starts, so the cursor maps to arc coordinates there
				cursor.SetOverriddenCursorTiming(notes.OfType<ArcArc>().Min(a => a.Timing));
				await UniTask.NextFrame(token);
			}
			Vector2 startCoordinate = cursor.AttachedCoordinate;
			bool prepared = false;
			string lastKey = null;
			try
			{
				while (Mouse.current.middleButton.isPressed)
				{
					string key = null;
					ICommand command = null;
					if (mode == MiddleDragMode.Timing)
					{
						if (cursor.IsTrackHit)
						{
							int delta = ClampTimingDelta(notes, cursor.AttachedTiming - startTiming);
							key = delta.ToString();
							if (key != lastKey) command = delta == 0 ? null : BuildTimingCommand(notes, delta);
							if (key != lastKey) AdeToast.Instance.Show($"时间偏移 {(delta >= 0 ? "+" : "")}{delta} ms");
						}
					}
					else
					{
						int trackDelta = cursor.IsTrackHit ? cursor.AttachedTrack - startTrack : 0;
						Vector2 coordinateDelta = hasArcs && cursor.IsWallHit ? (Vector2)cursor.AttachedCoordinate - startCoordinate : Vector2.zero;
						key = $"{trackDelta}|{coordinateDelta.x:F3}|{coordinateDelta.y:F3}";
						if (key != lastKey)
						{
							command = trackDelta == 0 && coordinateDelta == Vector2.zero ? null : BuildPositionCommand(notes, trackDelta, coordinateDelta);
							AdeToast.Instance.Show($"轨道 {(trackDelta >= 0 ? "+" : "")}{trackDelta}，Arc 坐标 ({coordinateDelta.x:+0.00;-0.00;0},{coordinateDelta.y:+0.00;-0.00;0})");
						}
					}
					if (key != null && key != lastKey)
					{
						if (prepared) { commands.Cancel(); prepared = false; }
						if (command != null) { commands.Prepare(command); prepared = true; }
						lastKey = key;
					}
					await UniTask.NextFrame(token);
				}
				if (prepared) commands.Commit();
			}
			catch (OperationCanceledException)
			{
				if (prepared) commands.Cancel();
				throw;
			}
			finally
			{
				cursor.SetOverriddenCursorTiming(null);
				foreach (var note in notes) AdeSelectionManager.Instance.SelectNote(note);
			}
		}

		private static int ClampTimingDelta(List<ArcNote> notes, int delta)
		{
			int min = notes.Min(n => n.Timing);
			int lowest = ArcGameplayManager.Instance.AllBeginChartTiming;
			if (min + delta < lowest) delta = lowest - min;
			return delta;
		}

		private static ICommand BuildTimingCommand(List<ArcNote> notes, int delta)
		{
			var list = new List<ICommand>();
			var selectedArcs = new HashSet<ArcArc>(notes.OfType<ArcArc>());
			foreach (var note in notes)
			{
				switch (note)
				{
					case ArcArc arc:
						{
							var edited = (ArcArc)arc.Clone();
							edited.Timing += delta;
							edited.EndTiming += delta;
							list.Add(new EditArcEventCommand(arc, edited));
							foreach (var arctap in arc.ArcTaps)
							{
								var tapEdited = (ArcArcTap)arctap.Clone();
								tapEdited.Timing += delta;
								list.Add(new EditArcEventCommand(arctap, tapEdited));
							}
							break;
						}
					case ArcArcTap arctap:
						{
							if (selectedArcs.Contains(arctap.Arc)) break; // moves with its arc
							var edited = (ArcArcTap)arctap.Clone();
							edited.Timing = Mathf.Clamp(arctap.Timing + delta, arctap.Arc.Timing, arctap.Arc.EndTiming);
							list.Add(new EditArcEventCommand(arctap, edited));
							break;
						}
					case ArcHold hold:
						{
							var edited = (ArcHold)hold.Clone();
							edited.Timing += delta;
							edited.EndTiming += delta;
							list.Add(new EditArcEventCommand(hold, edited));
							break;
						}
					case ArcTap tap:
						{
							var edited = (ArcTap)tap.Clone();
							edited.Timing += delta;
							list.Add(new EditArcEventCommand(tap, edited));
							break;
						}
				}
			}
			return list.Count == 0 ? null : new BatchCommand(list.ToArray(), "中键拖动时间");
		}

		private static ICommand BuildPositionCommand(List<ArcNote> notes, int trackDelta, Vector2 coordinateDelta)
		{
			var list = new List<ICommand>();
			int minTrack = ArcTimingManager.Instance.BeatlineEnwidenRatio > 0 ? 0 : 1;
			int maxTrack = ArcTimingManager.Instance.BeatlineEnwidenRatio > 0 ? 5 : 4;
			foreach (var note in notes)
			{
				switch (note)
				{
					case ArcArc arc:
						{
							if (coordinateDelta == Vector2.zero) break;
							var edited = (ArcArc)arc.Clone();
							edited.XStart += coordinateDelta.x;
							edited.XEnd += coordinateDelta.x;
							edited.YStart += coordinateDelta.y;
							edited.YEnd += coordinateDelta.y;
							list.Add(new EditArcEventCommand(arc, edited));
							break;
						}
					case ArcHold hold:
						{
							if (trackDelta == 0) break;
							var edited = (ArcHold)hold.Clone();
							edited.Track = Mathf.Clamp(hold.Track + trackDelta, minTrack, maxTrack);
							list.Add(new EditArcEventCommand(hold, edited));
							break;
						}
					case ArcTap tap:
						{
							if (trackDelta == 0) break;
							var edited = (ArcTap)tap.Clone();
							edited.Track = Mathf.Clamp(tap.Track + trackDelta, minTrack, maxTrack);
							list.Add(new EditArcEventCommand(tap, edited));
							break;
						}
				}
			}
			return list.Count == 0 ? null : new BatchCommand(list.ToArray(), "中键拖动位置");
		}
	}
}
