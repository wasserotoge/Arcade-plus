using System;
using UnityEngine;

namespace Arcade.Gameplay.Judge
{
	public enum JudgeResult { Pure = 0, Far = 1, Lost = 2 }
	public enum JudgeNoteKind { Tap, Hold, Arc, ArcTap }

	// One judgement of one note (or one hold/arc tick).
	public struct JudgeEvent
	{
		public JudgeResult Result;
		public JudgeNoteKind Kind;
		// chart time of the note or tick, in ms
		public int Timing;
		// hit time minus note time, in ms: negative = early, positive = late; 0 for auto play
		public int Offset;
		// where the judgement text appears, in gameplay world space
		public Vector3 WorldPosition;

		public bool Early => Offset < 0;
		public bool Late => Offset > 0;
	}

	// Something that decides judgements. Auto play is the default source; a playtest mode with real input
	// judging would implement this and set ArcJudgement.LiveSource while it is active, which stops auto play
	// from reporting.
	public interface IJudgeSource
	{
		string Name { get; }
	}

	// A judge source that keeps its own score and combo (shown instead of the timing-based ones).
	public interface IScoreSource
	{
		int Score { get; }
		int Combo { get; }
	}

	// Hub between whatever decides judgements and whatever shows them (judge text, FR/PM indicator,
	// result counts). Sources call Report; displays subscribe to Judged.
	public static class ArcJudgement
	{
		// Arcaea timing windows (tap notes), for an input-judging source
		public const int MaxPureWindow = 25;
		public const int PureWindow = 50;
		public const int FarWindow = 100;
		public const int LostWindow = 120; // an early press beyond this hits nothing

		public static JudgeResult Classify(int offsetMs)
		{
			int abs = Math.Abs(offsetMs);
			if (abs <= PureWindow) return JudgeResult.Pure;
			if (abs <= FarWindow) return JudgeResult.Far;
			return JudgeResult.Lost;
		}

		// null: auto play judges (every note PURE when it reaches the judgement line)
		public static IJudgeSource LiveSource;
		public static bool AutoPlay => LiveSource == null;

		public static event Action<JudgeEvent> Judged;
		// counts were cleared (playback started or jumped)
		public static event Action Cleared;

		public static bool HasListeners => Judged != null;

		public static int Pure { get; private set; }
		public static int MaxPure { get; private set; }
		public static int Far { get; private set; }
		public static int Lost { get; private set; }
		public static int Early { get; private set; }
		public static int Late { get; private set; }
		public static int Total => Pure + Far + Lost;
		public static bool IsPureMemory => Far == 0 && Lost == 0;
		public static bool IsFullRecall => Lost == 0;

		public static void Report(JudgeEvent judgement)
		{
			switch (judgement.Result)
			{
				case JudgeResult.Pure:
					Pure++;
					if (Math.Abs(judgement.Offset) <= MaxPureWindow) MaxPure++;
					break;
				case JudgeResult.Far: Far++; break;
				default: Lost++; break;
			}
			if (judgement.Result != JudgeResult.Lost)
			{
				if (judgement.Early) Early++;
				else if (judgement.Late) Late++;
			}
			try
			{
				Judged?.Invoke(judgement);
			}
			catch (Exception ex)
			{
				Debug.LogWarning($"[judge] listener failed: {ex.Message}");
			}
		}

		public static void Clear()
		{
			Pure = MaxPure = Far = Lost = Early = Late = 0;
			Cleared?.Invoke();
		}
	}
}
