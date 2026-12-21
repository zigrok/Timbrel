using System.Text.Json;

namespace Timbrel;

public sealed partial class AdaptiveScore
{
    // Only tonal sends persist across sections. Never pull another onset from the old loop.
    private sealed class ReleaseMixer
    {
        private readonly struct Voice(double attack, double level, double duck, double send,
            double left, double right, int control, double min, double range, int channels)
        {
            public readonly double Attack = attack, Level = level, Duck = duck, Send = send;
            public readonly double Left = left, Right = right, Min = min, Range = range;
            public readonly int Control = control, Channels = channels;
        }

        private readonly Voice[] voices;
        private readonly double[][] entry;
        private readonly double[] bed, targets, levels;
        private readonly float[] delayL, delayR, tone;
        private readonly double slew, gateRate, bedRate, filter;
        private int l, r, phase;
        private double history, historyR, gate, warmth;

        public ReleaseMixer(AdaptiveScore score, JsonElement profile)
        {
            static double[] Vector(JsonElement data, int count, double min = 0, double max = 1)
            {
                if (data.GetArrayLength() != count) throw new InvalidDataException("Wrong envelope size");
                var a = data.EnumerateArray().Select(v => v.GetDouble()).ToArray();
                if (a.Any(x => !(x >= min && x <= max))) throw new InvalidDataException("Invalid envelope value");
                return a;
            }
            int beat = score.FramesPerBeat, n = score.layers.Length;
            var attack = Vector(profile.GetProperty("attack"), n, .01, 16);
            var level = Vector(profile.GetProperty("level"), n);
            var duck = Vector(profile.GetProperty("duck"), n);
            var send = Vector(profile.GetProperty("send"), n);
            bed = Vector(profile.GetProperty("bed"), score.sections.Length, 0, 2);
            var entries = profile.GetProperty("entry");
            if (entries.GetArrayLength() != bed.Length) throw new InvalidDataException("Missing section entry");
            entry = entries.EnumerateArray().Select(x => Vector(x, n)).ToArray();
            voices = new Voice[n];
            targets = new double[n];
            levels = new double[n];
            for (int i = 0; i < n; i++)
            {
                var lane = score.layers[i];
                voices[i] = new(1 / (attack[i] * beat), level[i], duck[i], send[i], lane.Left, lane.Right, lane.Control, lane.Min, lane.Max - lane.Min, lane.Channels);
            }
            double ratio = 32000d / score.SampleRate;
            slew = 1 - Math.Exp(-1d / (.21 * score.SampleRate));
            gateRate = 1 - Math.Pow(1 - .00014, ratio);
            bedRate = 1 - Math.Pow(1 - .00019, ratio);
            filter = 1 - Math.Pow(.66, ratio);
            delayL = new float[beat * 3 / 4];
            delayR = new float[beat * 5 / 4];
            tone = new float[beat * 2];
            var tones = profile.GetProperty("tones");
            if (tones.GetArrayLength() > 12) throw new InvalidDataException("Too many oscillators");
            foreach (var pair in tones.EnumerateArray())
            {
                int cycles = pair[0].GetInt32();
                double gain = pair[1].GetDouble();
                if (cycles < 1 || cycles >= beat || gain is < 0 or > .25 || pair.GetArrayLength() != 2)
                    throw new InvalidDataException("Invalid oscillator");
                for (int k = 0; k < tone.Length; k++)
                    tone[k] += (float)(32768 * gain * Math.Sin(Math.Tau * k * cycles / tone.Length));
            }
        }

        public void Enter() => history = historyR = 0;

        public void Reset()
        {
            Array.Clear(delayL);
            Array.Clear(delayR);
            history = historyR = gate = warmth = 0;
            l = r = phase = 0;
        }

        public void Mix(AdaptiveScore score, Span<short> output, int count)
        {
            if (score.width == voices.Length) MixMono(score, output, count);
            else MixStereo(score, output, count);
        }

        private void MixMono(AdaptiveScore score, Span<short> output, int count)
        {
            var section = score.sections[score.active];
            var initial = entry[score.active];
            var gains = score.gains;
            var lanes = voices;
            var level = levels;
            var target = targets;
            var data = score.current;
            int beat = score.FramesPerBeat;
            long until = score.requested != score.active ? score.due : score.anticipate;
            long end = section.Length - score.position;
            if (until > score.Frame) end = Math.Min(end, until - score.Frame);
            double decay = Math.Exp(-1 / (beat * 1.25));
            double edge = Math.Exp(-score.position / (beat * 1.25));
            double releaseScale = 1 / (beat * 1.6);
            double bedLevel = bed[score.active];
            int accent = section.Accent;
            long age = score.Frame - score.entered;
            long position = score.position;
            for (int i = 0; i < lanes.Length; i++)
            {
                ref readonly var v = ref lanes[i];
                level[i] = v.Level * section.Gains[i];
                target[i] = v.Min + v.Range * score.values[v.Control];
            }
            for (int j = 0, k = 0; j < count; j++)
            {
                double tail = 1 - (end - j) * releaseScale;
                if (tail < 0) tail = 0;
                double squared = tail * tail;
                double local = position + j;
                gate += (Math.Max(squared * (3 - 2 * tail), edge) - gate) * gateRate;
                edge *= decay;
                warmth += (bedLevel - warmth) * bedRate;
                double left = 0, right = 0, send = 0;
                for (int i = 0; i < lanes.Length; i++, k++)
                {
                    ref readonly var v = ref lanes[i];
                    gains[i] = (float)(gains[i] + (target[i] - gains[i]) * slew);
                    if (i == accent && age + j >= beat) continue;
                    double sample = data[k] * level[i] * gains[i] * (1 - squared * v.Duck);
                    double u = local * v.Attack;
                    if (u < 1) sample *= initial[i] + (1 - initial[i]) * u * u * (3 - 2 * u);
                    send += sample * v.Send;
                    left += sample * v.Left;
                    right += sample * v.Right;
                }
                float a = delayL[l], b = delayR[r];
                history += filter * (send - history);
                delayL[l] = (float)(history + b * .39);
                delayR[r] = (float)(history + a * .43);
                double wet = .2 + .22 * gate;
                double sustain = tone[phase] * warmth * (.27 + 1.34 * gate);
                output[j * 2] = (short)Math.Clamp(left + sustain + wet * a, -32768, 32767);
                output[j * 2 + 1] = (short)Math.Clamp(right + sustain + wet * b, -32768, 32767);
                if (++l == delayL.Length) l = 0;
                if (++r == delayR.Length) r = 0;
                if (++phase == tone.Length) phase = 0;
            }
        }

        private void MixStereo(AdaptiveScore score, Span<short> output, int count)
        {
            var section = score.sections[score.active];
            var initial = entry[score.active];
            var gains = score.gains;
            var lanes = voices;
            var level = levels;
            var target = targets;
            var data = score.current;
            int beat = score.FramesPerBeat;
            long until = score.requested != score.active ? score.due : score.anticipate;
            long end = section.Length - score.position;
            if (until > score.Frame) end = Math.Min(end, until - score.Frame);
            double decay = Math.Exp(-1 / (beat * 1.25));
            double edge = Math.Exp(-score.position / (beat * 1.25));
            double releaseScale = 1 / (beat * 1.6);
            double bedLevel = bed[score.active];
            int accent = section.Accent;
            long age = score.Frame - score.entered;
            long position = score.position;
            for (int i = 0; i < lanes.Length; i++)
            {
                ref readonly var v = ref lanes[i];
                level[i] = v.Level * section.Gains[i];
                target[i] = v.Min + v.Range * score.values[v.Control];
            }
            for (int j = 0, k = 0; j < count; j++)
            {
                double tail = 1 - (end - j) * releaseScale;
                if (tail < 0) tail = 0;
                double squared = tail * tail;
                double local = position + j;
                gate += (Math.Max(squared * (3 - 2 * tail), edge) - gate) * gateRate;
                edge *= decay;
                warmth += (bedLevel - warmth) * bedRate;
                double left = 0, right = 0, send = 0, sendR = 0;
                for (int i = 0; i < lanes.Length; i++)
                {
                    ref readonly var v = ref lanes[i];
                    gains[i] = (float)(gains[i] + (target[i] - gains[i]) * slew);
                    int start = k;
                    k += v.Channels;
                    if (i == accent && age + j >= beat) continue;
                    double scale = level[i] * gains[i] * (1 - squared * v.Duck);
                    double u = local * v.Attack;
                    if (u < 1) scale *= initial[i] + (1 - initial[i]) * u * u * (3 - 2 * u);
                    double x = data[start] * scale, y = data[k - 1] * scale;
                    send += x * v.Send;
                    sendR += y * v.Send;
                    left += x * v.Left;
                    right += y * v.Right;
                }
                float a = delayL[l], b = delayR[r];
                history += filter * (send - history);
                historyR += filter * (sendR - historyR);
                delayL[l] = (float)(history + b * .39);
                delayR[r] = (float)(historyR + a * .43);
                double wet = .2 + .22 * gate;
                double sustain = tone[phase] * warmth * (.27 + 1.34 * gate);
                output[j * 2] = (short)Math.Clamp(left + sustain + wet * a, -32768, 32767);
                output[j * 2 + 1] = (short)Math.Clamp(right + sustain + wet * b, -32768, 32767);
                if (++l == delayL.Length) l = 0;
                if (++r == delayR.Length) r = 0;
                if (++phase == tone.Length) phase = 0;
            }
        }
    }
}
