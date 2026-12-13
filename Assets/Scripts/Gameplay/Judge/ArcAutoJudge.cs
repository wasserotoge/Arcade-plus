using System;
using Arcade.Gameplay.Chart;
using UnityEngine;

namespace Arcade.Gameplay.Judge
{
	// Auto play judging: while the chart plays forward, every note (and every hold/arc tick) that reaches the
	// judgement line this frame is reported as a PURE with no offset. Uses the same "crossed this frame"
	// condition as the gameplay managers and the combo count. Counts are cleared when playback starts or jumps.
	// Stays quiet while another source (ArcJudgement.LiveSource) is judging.
	public class ArcAutoJudge : MonoBehaviour
	{
		private const int MaxFrameStep = 1000; // a bigger jump is a seek, not playback

		private int previousTiming;
		private bool previousPlaying;

		private void LateUpdate()
		{
			var gameplay = ArcGameplayManager.Instance;
			if (gameplay == null || !gameplay.IsLoaded)
			{
				previousPlaying = false;
				return;
			}
			int now = gameplay.ChartTiming;
			bool playing = gameplay.IsPlaying;
			bool continuous = playing && previousPlaying && now >= previousTiming && now - previousTiming < MaxFrameStep;
			// a live source (playtest) clears the counts itself
			if (playing && !continuous && ArcJudgement.AutoPlay) ArcJudgement.Clear();
			else if (continuous && now > previousTiming && ArcJudgement.AutoPlay)
			{
				try
				{
					Scan(previousTiming, now);
				}
				catch (Exception ex)
				{
					Debug.LogWarning($"[judge] auto play scan failed: {ex.Message}");
				}
			}
			previousTiming = now;
			previousPlaying = playing;
		}

		private static bool Crossed(int previous, int now, int timing) => previous <= timing && timing < now;

		private static void Report(JudgeNoteKind kind, int timing, Vector3 position)
		{
			ArcJudgement.Report(new JudgeEvent { Result = JudgeResult.Pure, Kind = kind, Timing = timing, WorldPosition = position });
		}

		// positions follow where Arcaea shows its judgement text
		private static void Scan(int previous, int now)
		{
			var tapManager = ArcTapNoteManager.Instance;
			float[] lanes = tapManager != null ? tapManager.Lanes : null;

			if (tapManager != null)
			{
				float y = ArcAlgorithm.ArcYToWorld(0.1f);
				foreach (ArcTap tap in tapManager.Taps)
				{
					if (!Crossed(previous, now, tap.Timing) || tap.NoInput()) continue;
					if (tap.Track >= 0 && tap.Track < lanes.Length) Report(JudgeNoteKind.Tap, tap.Timing, new Vector3(lanes[tap.Track], y, 0));
				}
			}

			var holdManager = ArcHoldNoteManager.Instance;
			if (holdManager != null && lanes != null)
			{
				foreach (ArcHold hold in holdManager.Holds)
				{
					if (hold.EndTiming < previous || hold.Timing > now) continue;
					if (hold.Track < 0 || hold.Track >= lanes.Length || hold.NoInput()) continue;
					foreach (int tick in hold.JudgeTimings)
					{
						if (Crossed(previous, now, tick)) Report(JudgeNoteKind.Hold, tick, new Vector3(lanes[hold.Track], 1.45f, 0));
					}
				}
			}

			var arcManager = ArcArcManager.Instance;
			if (arcManager == null) return;
			foreach (ArcArc arc in arcManager.Arcs)
			{
				// arctaps lie within the arc's time span
				if (arc.EndTiming < previous || arc.Timing > now) continue;
				if (arc.NoInput() || arc.Designant) continue;
				foreach (ArcArcTap arctap in arc.ArcTaps) ReportArcTap(previous, now, arctap);
				if (arc.ConvertedVariousSizedArctap != null) ReportArcTap(previous, now, arc.ConvertedVariousSizedArctap);
				if (arc.IsVoid || arc.EndTiming <= arc.Timing) continue;
				foreach (int tick in arc.JudgeTimings)
				{
					if (!Crossed(previous, now, tick)) continue;
					// at the arc cap, a little above the arc
					float t = (float)(tick - arc.Timing) / (arc.EndTiming - arc.Timing);
					float x = ArcAlgorithm.ArcXToWorld(ArcAlgorithm.X(arc.XStart, arc.XEnd, t, arc.CurveType));
					float y = ArcAlgorithm.ArcYToWorld(ArcAlgorithm.Y(arc.YStart, arc.YEnd, t, arc.CurveType)) + 1f;
					Report(JudgeNoteKind.Arc, tick, new Vector3(x, y, 0));
				}
			}
		}

		private static void ReportArcTap(int previous, int now, ArcArcTap arctap)
		{
			if (!Crossed(previous, now, arctap.Timing)) return;
			Vector3 p = arctap.LocalPosition;
			Report(JudgeNoteKind.ArcTap, arctap.Timing, new Vector3(p.x, ArcAlgorithm.ArcYToWorld(ArcAlgorithm.WorldYToArc(p.y) + 0.3f), 0));
		}
	}
}
