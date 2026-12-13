using System;
using System.Collections.Generic;
using Arcade.Gameplay.Chart;
using UnityEngine;

namespace Arcade.Gameplay.Judge
{
	// One finger in one frame: a touch, the mouse button, or a lane key.
	public struct PlaytestPointer
	{
		public int Id;
		// Unity screen position, in pixels
		public Vector2 Screen;
		// pressed this frame
		public bool Began;
		// lifted this frame (still reported once so arcs can tell a lift from a slide-off)
		public bool Ended;
		// lane keys stand on one track (-1: work it out from the position)
		public int FixedTrack;
	}

	// What the judge made of one finger: for the touch feedback.
	public struct PlaytestFingerInfo
	{
		public int Track;        // ground lane (-1: none)
		public Vector2 Vertical; // world x/y where the finger meets the judgement plane
		public bool Held;
		public bool Keyboard;
	}

	// Real input judging for playtest mode, following Arcaea's rules as community players (ArcCreate) reproduce them.
	// Written from those rules, not from ArcCreate's code (GPL-3.0; this project is MIT).
	//
	// Timing windows (ms, input time minus note time): |d| <= 25 max PURE, <= 50 PURE, <= 100 FAR, < 120 LOST;
	// a press more than 120 ms early touches nothing.
	// Taps / arctaps: one press judges the earliest note it touches; untouched notes are LOST 120 ms late.
	// Holds: locked until pressed (any time from 120 ms before the head to 100 ms after the end); then every tick
	// is PURE while a finger is on the lane, LOST when no finger was there within two tick intervals.
	// Arcs: ticks like holds, but each arc colour takes one finger. Lifting that finger while its colour has an arc
	// on the line locks the colour (red arc) for 4 tick intervals (max 1 s); a second finger on an assigned colour
	// flashes red. Where arcs of two colours meet, every finger counts for 600 ms (grace).
	public class ArcPlaytestJudge : IJudgeSource, IScoreSource
	{
		public string Name => "Playtest";

		public const int ArcLockMax = 1000;
		public const int ArcGraceDuration = 600;
		public const int TickWindowMax = 250;

		// hitboxes in world units (lane width 4.25)
		private const float LaneWidth = 4.25f;
		private const float ArcHitboxX = 1.9f;
		private const float ArcHitboxY = 2.5f;
		private const float ArcTapHitboxX = 3.02f;
		private const float ArcTapHitboxYDown = 3.1f;
		private const float ArcTapHitboxYUp = 2.5f;
		private const float SkyY = 5.5f; // ArcYToWorld(1)

		private class HoldState
		{
			public ArcHold Hold;
			public int[] Ticks;
			public bool[] Done;
			public int Interval;
			public bool Unlocked;
			public bool Held;
		}

		private class ArcState
		{
			public ArcArc Arc;
			public int[] Ticks;
			public bool[] Done;
			public int Interval;
			public bool Held;
			public bool SoundPlayed;
		}

		private class ColorState
		{
			public int Finger = NoFinger;
			public int LockUntil = int.MinValue;
			public float Red;
			public float RedDuration = 1;
			public bool HasArc;
		}

		private struct Candidate
		{
			public int Timing;
			public float Distance;
			public bool IsArcTap;
			public ArcTap Tap;
			public ArcArcTap ArcTap;
			public HoldState Hold;
		}

		private struct Finger
		{
			public PlaytestPointer Pointer;
			public Vector2 Screen;  // pixels
			public int Track;       // ground lane under the finger (-1: none)
			public Vector2 Vertical; // where the camera ray meets the judgement plane (z = 0), world x/y
		}

		private const int NoFinger = int.MinValue;

		private readonly List<ArcTap> taps = new List<ArcTap>();
		private readonly List<ArcArcTap> arcTaps = new List<ArcArcTap>();
		private readonly List<HoldState> holds = new List<HoldState>();
		private readonly List<ArcState> arcs = new List<ArcState>();
		private readonly Dictionary<int, ColorState> colors = new Dictionary<int, ColorState>();
		private readonly List<Finger> fingers = new List<Finger>();
		private readonly List<Candidate> candidates = new List<Candidate>();
		private readonly HashSet<int> fingersInFrame = new HashSet<int>();

		private Camera camera;
		private float[] lanes;
		private int graceUntil = int.MinValue;
		private int lastTiming;
		private float laneHalfScreen = 1;   // half a lane's width at the judgement line, in pixels
		private float laneScreenHeight = 1; // ArcTapHitboxYUp world units of height at the judgement line, in pixels

		public int StartTiming { get; private set; }
		public int TotalNotes { get; private set; }
		public int Combo { get; private set; }
		public int MaxCombo { get; private set; }
		public int LastNoteTiming { get; private set; }
		public int Judged => ArcJudgement.Total;
		public bool Finished => TotalNotes > 0 && Judged >= TotalNotes;

		public int Score
		{
			get
			{
				if (TotalNotes == 0) return 0;
				double unit = 10_000_000d / TotalNotes;
				return (int)Math.Floor(unit * ArcJudgement.Pure + unit * 0.5 * ArcJudgement.Far) + ArcJudgement.MaxPure;
			}
		}

		// Notes before startTiming are skipped and not counted.
		public void Begin(Camera gameplayCamera, int startTiming)
		{
			camera = gameplayCamera;
			StartTiming = startTiming;
			lastTiming = startTiming;
			lanes = ArcTapNoteManager.Instance.Lanes;
			taps.Clear(); arcTaps.Clear(); holds.Clear(); arcs.Clear(); colors.Clear();
			graceUntil = int.MinValue;
			Combo = MaxCombo = 0;
			int total = 0;
			int last = startTiming;
			var gameplay = ArcGameplayManager.Instance;
			gameplay.ResetJudge();

			foreach (var tap in ArcTapNoteManager.Instance.Taps)
			{
				if (tap.NoInput()) continue;
				if (tap.Timing < startTiming) { tap.Judged = true; continue; }
				taps.Add(tap);
				total++;
				last = Math.Max(last, tap.Timing);
			}
			foreach (var hold in ArcHoldNoteManager.Instance.Holds)
			{
				if (hold.NoInput()) continue;
				if (hold.EndTiming < startTiming) { hold.Judged = true; continue; }
				var state = new HoldState
				{
					Hold = hold,
					Ticks = hold.JudgeTimings.ToArray(),
					Interval = TickInterval(hold.Timing, hold.TimingGroup, hold.EndTiming - hold.Timing),
					// a hold already running at the start point needs no press
					Unlocked = hold.Timing < startTiming,
				};
				state.Done = new bool[state.Ticks.Length];
				for (int i = 0; i < state.Ticks.Length; i++)
				{
					if (state.Ticks[i] < startTiming) state.Done[i] = true;
					else total++;
				}
				holds.Add(state);
				last = Math.Max(last, hold.EndTiming);
			}
			foreach (var arc in ArcArcManager.Instance.Arcs)
			{
				if (arc.NoInput() || arc.Designant) continue;
				foreach (var arctap in arc.ArcTaps) AddArcTap(arctap, startTiming, ref total, ref last);
				if (arc.ConvertedVariousSizedArctap != null) AddArcTap(arc.ConvertedVariousSizedArctap, startTiming, ref total, ref last);
				if (arc.IsVoid || arc.EndTiming <= arc.Timing) continue;
				if (arc.EndTiming < startTiming) { arc.Judged = true; continue; }
				var state = new ArcState
				{
					Arc = arc,
					Ticks = arc.JudgeTimings.ToArray(),
					Interval = TickInterval(arc.Timing, arc.TimingGroup, arc.EndTiming - arc.Timing),
				};
				state.Done = new bool[state.Ticks.Length];
				for (int i = 0; i < state.Ticks.Length; i++)
				{
					if (state.Ticks[i] < startTiming) state.Done[i] = true;
					else total++;
				}
				arcs.Add(state);
				last = Math.Max(last, arc.EndTiming);
				ColorFor(arc.Color);
			}
			TotalNotes = total;
			LastNoteTiming = last;
			ArcJudgement.Clear();
		}

		private void AddArcTap(ArcArcTap arctap, int startTiming, ref int total, ref int last)
		{
			if (arctap.Timing < startTiming) { arctap.Judged = true; return; }
			arcTaps.Add(arctap);
			total++;
			last = Math.Max(last, arctap.Timing);
		}

		// time between ticks, as ArcLongNote.CalculateJudgeTimings works it out
		private static int TickInterval(int timing, ArcTimingGroup group, int duration)
		{
			double bpm = Math.Abs(ArcTimingManager.Instance.CalculateBpmByTiming(timing, group));
			if (bpm <= 0) return Math.Max(1, duration);
			double interval = 60000d / bpm / (bpm >= 255 ? 1 : 2) / ArcGameplayManager.Instance.TimingPointDensityFactor;
			return Math.Max(1, (int)Math.Round(interval));
		}

		private ColorState ColorFor(int color)
		{
			if (!colors.TryGetValue(color, out var state))
			{
				state = new ColorState();
				colors[color] = state;
			}
			return state;
		}

		// Call once per frame while the chart plays.
		public void Step(int now, IList<PlaytestPointer> pointers)
		{
			if (camera == null) return;
			float deltaMs = Mathf.Max(0, now - lastTiming);
			lastTiming = now;
			MeasureScreen();
			ReadFingers(pointers);
			JudgeTaps(now);
			ExpireTaps(now);
			JudgeHolds(now);
			JudgeArcs(now, deltaMs);
		}

		// Visual state off (on leaving playtest).
		public void End()
		{
			foreach (var arc in arcs)
			{
				if (arc.Arc.arcRenderer != null) arc.Arc.arcRenderer.RedMix = 0;
			}
			ArcEffectManager.Instance?.ResetHoldNoteEffect();
		}

		// the gameplay camera covers camera.rect of the screen (the whole screen in player mode)
		private Vector3 ToScreen(Vector3 world)
		{
			Vector3 v = camera.WorldToViewportPoint(world);
			Rect r = camera.rect;
			return new Vector3((r.x + v.x * r.width) * UnityEngine.Screen.width, (r.y + v.y * r.height) * UnityEngine.Screen.height, v.z);
		}

		private Vector2 ToViewport(Vector2 screen)
		{
			Rect r = camera.rect;
			return new Vector2(
				(screen.x / Mathf.Max(1, UnityEngine.Screen.width) - r.x) / Mathf.Max(1e-4f, r.width),
				(screen.y / Mathf.Max(1, UnityEngine.Screen.height) - r.y) / Mathf.Max(1e-4f, r.height));
		}

		private void MeasureScreen()
		{
			Vector3 a = ToScreen(Vector3.zero);
			Vector3 b = ToScreen(new Vector3(LaneWidth, 0, 0));
			Vector3 c = ToScreen(new Vector3(0, ArcTapHitboxYUp, 0));
			laneHalfScreen = Mathf.Max(1, Mathf.Abs(b.x - a.x) / 2);
			laneScreenHeight = Mathf.Max(1, Mathf.Abs(c.y - a.y));
		}

		private void ReadFingers(IList<PlaytestPointer> pointers)
		{
			fingers.Clear();
			fingersInFrame.Clear();
			if (pointers == null) return;
			foreach (var p in pointers)
			{
				var finger = new Finger
				{
					Pointer = p,
					Screen = p.Screen,
					Track = p.FixedTrack,
				};
				Vector2 viewport = ToViewport(p.Screen);
				Ray ray = camera.ViewportPointToRay(new Vector3(viewport.x, viewport.y, 0));
				// judgement plane (z = 0)
				if (Mathf.Abs(ray.direction.z) > 1e-5f)
				{
					float k = -ray.origin.z / ray.direction.z;
					finger.Vertical = new Vector2(ray.origin.x + ray.direction.x * k, ray.origin.y + ray.direction.y * k);
				}
				else finger.Vertical = new Vector2(float.MaxValue, float.MaxValue);
				// ground (y = 0): which lane, if the finger is on the track
				if (finger.Track < 0 && ray.direction.y < -1e-5f)
				{
					float k = -ray.origin.y / ray.direction.y;
					float x = ray.origin.x + ray.direction.x * k;
					float z = ray.origin.z + ray.direction.z * k;
					if (z > -60f && z < 12f) finger.Track = NearestTrack(x);
				}
				if (p.FixedTrack >= 0 && p.FixedTrack < lanes.Length) finger.Vertical = new Vector2(lanes[p.FixedTrack], 0);
				fingers.Add(finger);
				if (!p.Ended) fingersInFrame.Add(p.Id);
			}
		}

		// for the touch feedback (lane highlight, sky height line): the fingers of the last Step
		public void GetFingers(List<PlaytestFingerInfo> result)
		{
			result.Clear();
			foreach (var finger in fingers)
			{
				result.Add(new PlaytestFingerInfo
				{
					Track = finger.Track,
					Vertical = finger.Vertical,
					Held = !finger.Pointer.Ended,
					Keyboard = finger.Pointer.FixedTrack >= 0,
				});
			}
		}

		private int NearestTrack(float x)
		{
			int best = -1;
			float bestDistance = LaneWidth / 2 + 0.01f;
			for (int track = 1; track <= 4; track++)
			{
				float d = Mathf.Abs(lanes[track] - x);
				if (d < bestDistance) { bestDistance = d; best = track; }
			}
			return best;
		}

		private bool LaneHit(in Finger finger, int track)
		{
			if (finger.Track == track) return true;
			if (finger.Pointer.FixedTrack >= 0 || track < 0 || track >= lanes.Length) return false;
			Vector3 s = ToScreen(new Vector3(lanes[track], 0, 0));
			return Mathf.Abs(finger.Screen.x - s.x) <= laneHalfScreen && Mathf.Abs(finger.Screen.y - s.y) <= laneScreenHeight;
		}

		private static Vector2 ClampToSky(Vector2 vertical, float targetY)
		{
			// anything above the sky line counts as on it for notes at or below it
			if (targetY <= SkyY && vertical.y > SkyY) vertical.y = SkyY;
			return vertical;
		}

		private bool ArcHit(in Finger finger, Vector2 arcPosition)
		{
			Vector2 v = ClampToSky(finger.Vertical, arcPosition.y);
			if (Mathf.Abs(v.x - arcPosition.x) <= ArcHitboxX && Mathf.Abs(v.y - arcPosition.y) <= ArcHitboxY) return true;
			Vector3 s = ToScreen(arcPosition);
			Vector3 f = ToScreen(v);
			return Mathf.Abs(f.x - s.x) <= laneHalfScreen * 2 * ArcHitboxX / LaneWidth
				&& Mathf.Abs(f.y - s.y) <= laneScreenHeight * 2 * ArcHitboxY / LaneWidth;
		}

		private bool ArcTapHit(in Finger finger, Vector2 position, float widthInLanes)
		{
			float hitboxX = ArcTapHitboxX + LaneWidth / 2 * (widthInLanes - 1);
			Vector2 v = ClampToSky(finger.Vertical, position.y);
			float dy = v.y - position.y;
			if (Mathf.Abs(v.x - position.x) <= hitboxX && dy >= -ArcTapHitboxYDown && dy <= ArcTapHitboxYUp) return true;
			Vector3 s = ToScreen(position);
			float sdx = Mathf.Abs(finger.Screen.x - s.x);
			float sdy = finger.Screen.y - s.y;
			return sdx <= laneHalfScreen * 2 * hitboxX / LaneWidth
				&& sdy >= -laneScreenHeight * 2 * ArcTapHitboxYDown / LaneWidth
				&& sdy <= laneScreenHeight * 2 * ArcTapHitboxYUp / LaneWidth;
		}

		private static Vector2 ArcTapPosition(ArcArcTap arctap)
		{
			Vector3 p = arctap.LocalPosition;
			return new Vector2(p.x, p.y);
		}

		private static float ArcTapWidth(ArcArcTap arctap)
		{
			if (!arctap.IsConvertedVariousSizedArctap || arctap.Arc == null) return 1;
			return Mathf.Max(1, Mathf.Abs(arctap.Arc.XEnd - arctap.Arc.XStart) * 2);
		}

		private static Vector2 ArcPositionAt(ArcArc arc, int timing)
		{
			float t = arc.EndTiming > arc.Timing ? Mathf.Clamp01((float)(timing - arc.Timing) / (arc.EndTiming - arc.Timing)) : 0;
			return new Vector2(
				ArcAlgorithm.ArcXToWorld(ArcAlgorithm.X(arc.XStart, arc.XEnd, t, arc.CurveType)),
				ArcAlgorithm.ArcYToWorld(ArcAlgorithm.Y(arc.YStart, arc.YEnd, t, arc.CurveType)));
		}

		// ---- taps, arctaps and hold heads ----

		private void JudgeTaps(int now)
		{
			foreach (var finger in fingers)
			{
				if (!finger.Pointer.Began) continue;
				candidates.Clear();
				foreach (var tap in taps)
				{
					if (tap.Judged || !InTapWindow(now, tap.Timing, tap.Timing)) continue;
					if (tap.Track < 0 || tap.Track >= lanes.Length || !LaneHit(finger, tap.Track)) continue;
					candidates.Add(new Candidate { Timing = tap.Timing, Tap = tap, Distance = ScreenDistance(finger, new Vector3(lanes[tap.Track], 0, 0)) });
				}
				foreach (var hold in holds)
				{
					var h = hold.Hold;
					if (hold.Unlocked || h.Judged) continue;
					if (now < h.Timing - ArcJudgement.LostWindow || now > h.EndTiming + ArcJudgement.FarWindow) continue;
					if (h.Track < 0 || h.Track >= lanes.Length || !LaneHit(finger, h.Track)) continue;
					candidates.Add(new Candidate { Timing = h.Timing, Hold = hold, Distance = ScreenDistance(finger, new Vector3(lanes[h.Track], 0, 0)) });
				}
				foreach (var arctap in arcTaps)
				{
					if (arctap.Judged || !InTapWindow(now, arctap.Timing, arctap.Timing)) continue;
					Vector2 p = ArcTapPosition(arctap);
					if (!ArcTapHit(finger, p, ArcTapWidth(arctap))) continue;
					candidates.Add(new Candidate { Timing = arctap.Timing, ArcTap = arctap, IsArcTap = true, Distance = ScreenDistance(finger, p) });
				}
				if (candidates.Count == 0) continue;
				// the earliest note; at equal times an arctap before a floor note, then the nearest
				Candidate best = candidates[0];
				for (int i = 1; i < candidates.Count; i++)
				{
					var c = candidates[i];
					if (c.Timing < best.Timing
						|| (c.Timing == best.Timing && c.IsArcTap && !best.IsArcTap)
						|| (c.Timing == best.Timing && c.IsArcTap == best.IsArcTap && c.Distance < best.Distance)) best = c;
				}
				int offset = now - best.Timing;
				if (best.Tap != null) HitTap(best.Tap, offset);
				else if (best.ArcTap != null) HitArcTap(best.ArcTap, offset);
				else if (best.Hold != null) UnlockHold(best.Hold);
			}
		}

		private static bool InTapWindow(int now, int timing, int lastTiming)
		{
			return now >= timing - ArcJudgement.LostWindow && now < lastTiming + ArcJudgement.LostWindow;
		}

		private float ScreenDistance(in Finger finger, Vector3 world)
		{
			Vector3 s = ToScreen(world);
			return (finger.Screen - new Vector2(s.x, s.y)).sqrMagnitude;
		}

		private void HitTap(ArcTap tap, int offset)
		{
			tap.Judged = true;
			var result = ArcJudgement.Classify(offset);
			if (result != JudgeResult.Lost) ArcEffectManager.Instance.PlayTapNoteEffectAt(new Vector2(lanes[tap.Track], 0));
			Report(result, JudgeNoteKind.Tap, tap.Timing, offset, new Vector3(lanes[tap.Track], ArcAlgorithm.ArcYToWorld(0.1f), 0));
		}

		private void HitArcTap(ArcArcTap arctap, int offset)
		{
			arctap.Judged = true;
			var result = ArcJudgement.Classify(offset);
			Vector3 p = arctap.LocalPosition;
			if (result != JudgeResult.Lost) ArcEffectManager.Instance.PlayTapNoteEffectAt(new Vector2(p.x, p.y + 0.5f), true, arctap.Arc?.Effect ?? "none");
			Report(result, JudgeNoteKind.ArcTap, arctap.Timing, offset, new Vector3(p.x, ArcAlgorithm.ArcYToWorld(ArcAlgorithm.WorldYToArc(p.y) + 0.3f), 0));
		}

		private void UnlockHold(HoldState hold)
		{
			hold.Unlocked = true;
			ArcEffectManager.Instance.PlayTapSound();
		}

		private void ExpireTaps(int now)
		{
			foreach (var tap in taps)
			{
				if (tap.Judged || now < tap.Timing + ArcJudgement.LostWindow) continue;
				tap.Judged = true;
				Report(JudgeResult.Lost, JudgeNoteKind.Tap, tap.Timing, ArcJudgement.LostWindow, new Vector3(lanes[tap.Track], ArcAlgorithm.ArcYToWorld(0.1f), 0));
			}
			foreach (var arctap in arcTaps)
			{
				if (arctap.Judged || now < arctap.Timing + ArcJudgement.LostWindow) continue;
				arctap.Judged = true;
				Vector3 p = arctap.LocalPosition;
				Report(JudgeResult.Lost, JudgeNoteKind.ArcTap, arctap.Timing, ArcJudgement.LostWindow, new Vector3(p.x, ArcAlgorithm.ArcYToWorld(ArcAlgorithm.WorldYToArc(p.y) + 0.3f), 0));
			}
		}

		// ---- holds ----

		private void JudgeHolds(int now)
		{
			var effects = ArcEffectManager.Instance;
			effects.ResetHoldNoteEffect();
			foreach (var hold in holds)
			{
				var h = hold.Hold;
				if (h.Judged) continue;
				bool onLane = false;
				if (hold.Unlocked && h.Track >= 0 && h.Track < lanes.Length)
				{
					foreach (var finger in fingers)
					{
						if (!finger.Pointer.Ended && LaneHit(finger, h.Track)) { onLane = true; break; }
					}
				}
				hold.Held = onLane;
				Vector3 textPosition = new Vector3(h.Track >= 0 && h.Track < lanes.Length ? lanes[h.Track] : 0, 1.45f, 0);
				int window = 2 * Math.Min(hold.Interval, TickWindowMax);
				bool single = hold.Ticks.Length == 1;
				for (int i = 0; i < hold.Ticks.Length; i++)
				{
					if (hold.Done[i]) continue;
					int tick = hold.Ticks[i];
					int start = single ? h.Timing - hold.Interval : tick;
					int expire = single ? Math.Max(tick, h.Timing + ArcJudgement.FarWindow) : tick + window;
					if (now < start) break;
					if (onLane)
					{
						hold.Done[i] = true;
						Report(JudgeResult.Pure, JudgeNoteKind.Hold, tick, 0, textPosition);
					}
					else if (now >= expire)
					{
						hold.Done[i] = true;
						Report(JudgeResult.Lost, JudgeNoteKind.Hold, tick, 0, textPosition);
					}
				}
				bool running = now >= h.Timing && now <= h.EndTiming;
				h.Judging = running && onLane;
				if (h.Judging && h.Track >= 0 && h.Track < 6) effects.SetHoldNoteEffect(h.Track, true);
				if (now > h.EndTiming && AllDone(hold.Done))
				{
					h.Judging = false;
					h.Judged = true;
				}
			}
		}

		private static bool AllDone(bool[] done)
		{
			foreach (bool d in done) if (!d) return false;
			return true;
		}

		// ---- arcs ----

		private void JudgeArcs(int now, float deltaMs)
		{
			// which colours have an arc on the line, and arc highlight off until a finger proves otherwise
			foreach (var color in colors.Values) color.HasArc = false;
			foreach (var arc in arcs)
			{
				arc.Held = false;
				if (now >= arc.Arc.Timing && now <= arc.Arc.EndTiming) ColorFor(arc.Arc.Color).HasArc = true;
			}
			foreach (var color in colors.Values)
			{
				// red fades out over the lock time
				if (color.Red > 0) color.Red = Mathf.Max(0, color.Red - deltaMs / Mathf.Max(1, color.RedDuration));
				if (!color.HasArc)
				{
					color.LockUntil = int.MinValue;
					color.Red = 0;
				}
			}

			// a lifted (or vanished) assigned finger locks its colour while that colour has an arc on the line
			foreach (var color in colors.Values)
			{
				if (color.Finger == NoFinger || fingersInFrame.Contains(color.Finger)) continue;
				color.Finger = NoFinger;
				if (color.HasArc) Lock(color, now, CurrentInterval(now, color));
			}

			// arcs of different colours meeting: every finger counts for a while
			for (int i = 0; i < arcs.Count; i++)
			{
				var a = arcs[i].Arc;
				if (now < a.Timing || now > a.EndTiming) continue;
				Vector2 pa = ArcPositionAt(a, now);
				for (int j = i + 1; j < arcs.Count; j++)
				{
					var b = arcs[j].Arc;
					if (b.Color == a.Color || now < b.Timing || now > b.EndTiming) continue;
					Vector2 pb = ArcPositionAt(b, now);
					if (Mathf.Abs(pa.x - pb.x) <= ArcHitboxX && Mathf.Abs(pa.y - pb.y) <= ArcHitboxY)
					{
						graceUntil = now + ArcGraceDuration;
						foreach (var color in colors.Values)
						{
							color.Finger = NoFinger;
							color.LockUntil = int.MinValue;
						}
					}
				}
			}
			bool grace = now <= graceUntil;

			foreach (var pair in colors)
			{
				int colorId = pair.Key;
				var color = pair.Value;
				if (!color.HasArc) continue;
				bool locked = now <= color.LockUntil;
				int interval = CurrentInterval(now, color);

				// fingers touching an arc of this colour now, and the nearest of them
				int nearest = NoFinger;
				float nearestDistance = float.MaxValue;
				bool assignedTouches = false;
				bool otherTouches = false;
				bool touchedByOtherColorsFinger = false;
				foreach (var finger in fingers)
				{
					if (finger.Pointer.Ended) continue;
					if (!TouchesColor(finger, colorId, now, out float distance)) continue;
					if (finger.Pointer.Id == color.Finger) assignedTouches = true;
					else otherTouches = true;
					if (!grace && AssignedElsewhere(finger.Pointer.Id, color))
					{
						touchedByOtherColorsFinger = true;
						continue;
					}
					if (distance < nearestDistance) { nearestDistance = distance; nearest = finger.Pointer.Id; }
				}

				int accepted = NoFinger;
				bool acceptAll = false;
				if (grace) acceptAll = true;
				else if (locked)
				{
					if (assignedTouches || otherTouches) Flash(color, interval);
				}
				else if (color.Finger != NoFinger)
				{
					if (assignedTouches)
					{
						accepted = color.Finger;
						color.Red = 0;
					}
					else if (otherTouches) Flash(color, interval);
				}
				else if (nearest != NoFinger)
				{
					color.Finger = nearest;
					accepted = nearest;
					color.Red = 0;
				}
				else if (touchedByOtherColorsFinger) color.Red = 1;

				if (accepted == NoFinger && !acceptAll) continue;
				foreach (var arc in arcs)
				{
					if (arc.Arc.Color != colorId) continue;
					foreach (var finger in fingers)
					{
						if (finger.Pointer.Ended) continue;
						if (!acceptAll && finger.Pointer.Id != accepted) continue;
						if (now < arc.Arc.Timing || now > arc.Arc.EndTiming + TickWindowMax) continue;
						if (ArcHit(finger, ArcPositionAt(arc.Arc, now))) { arc.Held = true; break; }
					}
				}
			}

			// ticks, highlight, sound
			foreach (var arc in arcs)
			{
				var a = arc.Arc;
				if (a.Judged) continue;
				Vector3 textPosition = Vector3.zero;
				bool textReady = false;
				for (int i = 0; i < arc.Ticks.Length; i++)
				{
					if (arc.Done[i]) continue;
					int tick = arc.Ticks[i];
					if (now < tick) break;
					int increment = Math.Min(arc.Interval, TickWindowMax);
					if (i == 0 && !Mathf.Approximately(a.XStart, a.XEnd)) increment = Math.Min(Mathf.RoundToInt(arc.Interval * 0.25f), TickWindowMax);
					int expire = tick + 2 * Math.Max(1, increment);
					if (!textReady)
					{
						Vector2 p = ArcPositionAt(a, Math.Min(now, a.EndTiming));
						textPosition = new Vector3(p.x, p.y + 1f, 0);
						textReady = true;
					}
					if (arc.Held)
					{
						arc.Done[i] = true;
						Report(JudgeResult.Pure, JudgeNoteKind.Arc, tick, 0, textPosition);
					}
					else if (now >= expire)
					{
						arc.Done[i] = true;
						Report(JudgeResult.Lost, JudgeNoteKind.Arc, tick, 0, textPosition);
					}
				}
				if (arc.Held && !arc.SoundPlayed && now >= a.Timing)
				{
					arc.SoundPlayed = true;
					ArcEffectManager.Instance.PlayArcSound();
				}
				if (now > a.EndTiming && AllDone(arc.Done)) a.Judged = true;
			}
			// connected arcs light up together
			foreach (var arc in arcs)
			{
				foreach (var a in arc.Arc.ArcGroup ?? (IEnumerable<ArcArc>)Array.Empty<ArcArc>()) a.Judging = false;
			}
			foreach (var arc in arcs)
			{
				if (!arc.Held) continue;
				if (arc.Arc.ArcGroup == null) arc.Arc.Judging = true;
				else foreach (var a in arc.Arc.ArcGroup) a.Judging = true;
			}
			foreach (var arc in arcs)
			{
				if (arc.Arc.arcRenderer == null) continue;
				arc.Arc.arcRenderer.RedMix = colors.TryGetValue(arc.Arc.Color, out var color) ? color.Red : 0;
			}
		}

		private bool TouchesColor(in Finger finger, int colorId, int now, out float distance)
		{
			distance = float.MaxValue;
			bool any = false;
			foreach (var arc in arcs)
			{
				var a = arc.Arc;
				if (a.Color != colorId || now < a.Timing || now > a.EndTiming) continue;
				Vector2 p = ArcPositionAt(a, now);
				if (!ArcHit(finger, p)) continue;
				any = true;
				distance = Mathf.Min(distance, ScreenDistance(finger, p));
			}
			return any;
		}

		private bool AssignedElsewhere(int fingerId, ColorState self)
		{
			foreach (var color in colors.Values)
			{
				if (color != self && color.Finger == fingerId) return true;
			}
			return false;
		}

		private int CurrentInterval(int now, ColorState color)
		{
			foreach (var pair in colors)
			{
				if (pair.Value != color) continue;
				foreach (var arc in arcs)
				{
					if (arc.Arc.Color == pair.Key && now >= arc.Arc.Timing && now <= arc.Arc.EndTiming) return arc.Interval;
				}
			}
			return 250;
		}

		private static void Lock(ColorState color, int now, int interval)
		{
			int duration = Math.Min(interval * 4, ArcLockMax);
			color.LockUntil = now + duration;
			color.Red = 1;
			color.RedDuration = duration;
		}

		private static void Flash(ColorState color, int interval)
		{
			if (color.Red > 0) return;
			color.Red = 1;
			color.RedDuration = Math.Min(interval * 4, ArcLockMax);
		}

		// ---- results ----

		private void Report(JudgeResult result, JudgeNoteKind kind, int timing, int offset, Vector3 position)
		{
			if (result == JudgeResult.Lost) Combo = 0;
			else
			{
				Combo++;
				MaxCombo = Math.Max(MaxCombo, Combo);
			}
			ArcJudgement.Report(new JudgeEvent
			{
				Result = result,
				Kind = kind,
				Timing = timing,
				// a LOST shows no EARLY/LATE
				Offset = result == JudgeResult.Lost ? 0 : offset,
				WorldPosition = position,
			});
		}
	}
}
