using System;
using System.Collections.Generic;
using System.Linq;

namespace Arcade.Compose.OneFeatures
{
	// BPM 自动测定: tempo estimate for a whole song, assuming the tempo doesn't change.
	//  1. onset strength envelope: spectral flux of log-magnitude spectra (mono, ~11.6 ms hop)
	//  2. autocorrelation of the envelope over 60-300 BPM, weighted towards common rhythm game tempos
	//  3. the best candidates are refined to 0.01 BPM with a comb filter over the whole song,
	//     which also gives the phase of the first beat
	public static class BpmDetector
	{
		public struct Candidate
		{
			public double Bpm;
			public double Score;      // relative, best = 1
			public double FirstBeatMs; // audio time of the first beat of the grid
		}

		public const double MinBpm = 60, MaxBpm = 300;
		private const int FftSize = 1024;
		private const int Hop = 256;

		public static List<Candidate> Detect(float[] interleaved, int channels, int sampleRate, Action<float> progress = null)
		{
			// mono, decimated to ~22 kHz
			int decimate = sampleRate >= 32000 ? 2 : 1;
			int rate = sampleRate / decimate;
			int frames = interleaved.Length / channels / decimate;
			var mono = new float[frames];
			for (int i = 0; i < frames; i++)
			{
				float sum = 0;
				int baseIndex = i * decimate * channels;
				for (int d = 0; d < decimate; d++)
					for (int c = 0; c < channels; c++)
						sum += interleaved[baseIndex + d * channels + c];
				mono[i] = sum / (channels * decimate);
			}

			double frameRate = (double)rate / Hop;
			float[] envelope = OnsetEnvelope(mono, progress, out float[] lowEnvelope, rate);
			if (envelope.Length < frameRate * 4) return new List<Candidate>();

			// autocorrelation over the tempo range
			int minLag = (int)Math.Floor(60.0 * frameRate / MaxBpm);
			int maxLag = (int)Math.Ceiling(60.0 * frameRate / MinBpm);
			double mean = envelope.Average();
			var centered = envelope.Select(v => v - mean).ToArray();
			var scores = new double[maxLag + 2];
			for (int lag = minLag; lag <= maxLag + 1 && lag < centered.Length; lag++)
			{
				double s = 0;
				for (int i = lag; i < centered.Length; i++) s += centered[i] * centered[i - lag];
				scores[lag] = s / (centered.Length - lag);
			}

			// local maxima, weighted by a log-normal prior centered on 150 BPM
			var peaks = new List<(double bpm, double score)>();
			for (int lag = minLag + 1; lag <= maxLag; lag++)
			{
				if (scores[lag] <= 0 || scores[lag] < scores[lag - 1] || scores[lag] < scores[lag + 1]) continue;
				// parabolic interpolation of the peak
				double a = scores[lag - 1], b = scores[lag], c = scores[lag + 1];
				double denominator = a - 2 * b + c;
				double offset = Math.Abs(denominator) < 1e-12 ? 0 : 0.5 * (a - c) / denominator;
				double bpm = 60.0 * frameRate / (lag + offset);
				peaks.Add((bpm, b * Prior(bpm)));
			}
			if (peaks.Count == 0) return new List<Candidate>();

			// refine the strongest few with a comb filter across the whole song
			var refined = new List<Candidate>();
			foreach (var peak in peaks.OrderByDescending(p => p.score).Take(5))
			{
				var (bpm, comb, phase) = Refine(envelope, frameRate, peak.bpm);
				// on-beat or off-beat? the grid where the kick drum (low band) hits harder is the beat
				double period = 60.0 * frameRate / bpm;
				double half = phase + period / 2;
				if (half >= period) half -= period;
				if (GridSum(lowEnvelope, period, half) > GridSum(lowEnvelope, period, phase)) phase = half;
				// the prior again: a half-tempo grid collects about as much onset strength as the real one
				refined.Add(new Candidate { Bpm = bpm, Score = comb * Prior(bpm), FirstBeatMs = phase * 1000.0 / frameRate + (FftSize / 2.0) * 1000.0 / rate });
			}
			// merge near-duplicates, normalize scores
			var result = new List<Candidate>();
			foreach (var c in refined.OrderByDescending(c => c.Score))
			{
				if (result.Any(r => Math.Abs(r.Bpm - c.Bpm) < 0.5)) continue;
				result.Add(c);
			}
			double best = result[0].Score;
			for (int i = 0; i < result.Count; i++)
			{
				var c = result[i];
				c.Score = best > 0 ? c.Score / best : 0;
				result[i] = c;
			}
			return result;
		}

		// log-normal tempo prior centered on 150 BPM (rhythm game music sits around 120-220)
		private static double Prior(double bpm)
		{
			return Math.Exp(-0.5 * Math.Pow(Math.Log(bpm / 165.0, 2) / 0.7, 2));
		}

		// Best tempo within ±1.5% of `bpm` (0.01 steps): the period whose beat grid collects the most onset strength.
		private static (double bpm, double score, double phase) Refine(float[] envelope, double frameRate, double bpm)
		{
			double bestBpm = bpm, bestScore = double.MinValue, bestPhase = 0;
			double low = Math.Round(bpm * 0.985, 2), high = Math.Round(bpm * 1.015, 2);
			for (double candidate = low; candidate <= high; candidate += 0.01)
			{
				double period = 60.0 * frameRate / candidate;
				var (score, phase) = Comb(envelope, period);
				if (score > bestScore)
				{
					bestScore = score;
					bestBpm = candidate;
					bestPhase = phase;
				}
			}
			return (Math.Round(bestBpm, 2), bestScore, bestPhase);
		}

		// Sum of the envelope along a beat grid, for the best of 24 phases.
		private static (double score, double phase) Comb(float[] envelope, double period)
		{
			const int phases = 48;
			double bestScore = double.MinValue, bestPhase = 0;
			for (int p = 0; p < phases; p++)
			{
				double phase = period * p / phases;
				double sum = 0;
				int count = 0;
				for (double t = phase; t < envelope.Length - 1; t += period)
				{
					int i = (int)t;
					double f = t - i;
					sum += envelope[i] * (1 - f) + envelope[i + 1] * f;
					count++;
				}
				double score = count > 0 ? sum / count : 0;
				if (score > bestScore)
				{
					bestScore = score;
					bestPhase = phase;
				}
			}
			return (bestScore, bestPhase);
		}

		private static double GridSum(float[] envelope, double period, double phase)
		{
			double sum = 0;
			int count = 0;
			for (double t = phase; t < envelope.Length - 1; t += period)
			{
				int i = (int)t;
				double f = t - i;
				sum += envelope[i] * (1 - f) + envelope[i + 1] * f;
				count++;
			}
			return count > 0 ? sum / count : 0;
		}

		private static float[] OnsetEnvelope(float[] mono, Action<float> progress, out float[] low, int rate)
		{
			int count = Math.Max(0, (mono.Length - FftSize) / Hop);
			var envelope = new float[count];
			low = new float[count];
			int lowBins = Math.Max(2, (int)(150.0 * FftSize / rate)); // below ~150 Hz
			var window = new double[FftSize];
			for (int i = 0; i < FftSize; i++) window[i] = 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (FftSize - 1));
			var re = new double[FftSize];
			var im = new double[FftSize];
			var previous = new double[FftSize / 2];
			var current = new double[FftSize / 2];
			for (int frame = 0; frame < count; frame++)
			{
				int start = frame * Hop;
				for (int i = 0; i < FftSize; i++)
				{
					re[i] = mono[start + i] * window[i];
					im[i] = 0;
				}
				Fft(re, im);
				double flux = 0, lowFlux = 0;
				for (int k = 1; k < FftSize / 2; k++)
				{
					current[k] = Math.Log(1 + 100 * Math.Sqrt(re[k] * re[k] + im[k] * im[k]));
					double diff = current[k] - previous[k];
					if (diff > 0)
					{
						flux += diff;
						if (k <= lowBins) lowFlux += diff;
					}
				}
				envelope[frame] = (float)flux;
				low[frame] = (float)lowFlux;
				var swap = previous; previous = current; current = swap;
				if (progress != null && (frame & 1023) == 0) progress((float)frame / count);
			}
			// remove the slowly varying part so loud sections don't dominate
			int radius = 32; // ~370 ms
			var smoothed = new float[count];
			double running = 0;
			for (int i = 0; i < count; i++)
			{
				running += envelope[i];
				if (i - 2 * radius - 1 >= 0) running -= envelope[i - 2 * radius - 1];
				int center = i - radius;
				if (center >= 0) smoothed[center] = (float)(running / Math.Min(i + 1, 2 * radius + 1));
			}
			for (int i = 0; i < count; i++) envelope[i] = Math.Max(0, envelope[i] - smoothed[i]);
			return envelope;
		}

		// in-place iterative radix-2 FFT
		private static void Fft(double[] re, double[] im)
		{
			int n = re.Length;
			for (int i = 1, j = 0; i < n; i++)
			{
				int bit = n >> 1;
				for (; (j & bit) != 0; bit >>= 1) j ^= bit;
				j ^= bit;
				if (i < j)
				{
					(re[i], re[j]) = (re[j], re[i]);
					(im[i], im[j]) = (im[j], im[i]);
				}
			}
			for (int length = 2; length <= n; length <<= 1)
			{
				double angle = -2 * Math.PI / length;
				double wRe = Math.Cos(angle), wIm = Math.Sin(angle);
				for (int i = 0; i < n; i += length)
				{
					double curRe = 1, curIm = 0;
					for (int j = 0; j < length / 2; j++)
					{
						int a = i + j, b = i + j + length / 2;
						double tRe = re[b] * curRe - im[b] * curIm;
						double tIm = re[b] * curIm + im[b] * curRe;
						re[b] = re[a] - tRe;
						im[b] = im[a] - tIm;
						re[a] += tRe;
						im[a] += tIm;
						double nextRe = curRe * wRe - curIm * wIm;
						curIm = curRe * wIm + curIm * wRe;
						curRe = nextRe;
					}
				}
			}
		}
	}
}
