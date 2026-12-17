using System;
using System.IO;
using System.Text;
using UnityEngine;

namespace AIAssistant
{
    /// <summary>
    /// Converts a Unity AudioClip into a 16-bit PCM mono WAV byte array suitable for
    /// speech-to-text APIs. Also trims the silent padding Unity's Microphone leaves at the
    /// end of a clip, resamples to a lower rate (smaller upload), and reports basic stats
    /// so empty recordings can be rejected before any network call.
    /// </summary>
    public static class WavUtility
    {
        public struct AudioStats
        {
            public float DurationSeconds;
            public float Rms;
            public float Peak;
        }

        /// <summary>
        /// Reads the clip, downmixes to mono, and trims leading/trailing samples whose absolute
        /// value is below <paramref name="trimThreshold"/>.
        /// Returns null if the clip cannot be read.
        /// </summary>
        public static float[] ExtractMonoSamples(AudioClip clip, float trimThreshold)
        {
            if (clip == null || clip.samples <= 0 || clip.channels <= 0)
                return null;

            int channels = clip.channels;
            float[] interleaved = new float[clip.samples * channels];

            try
            {
                if (!clip.GetData(interleaved, 0))
                    return null;
            }
            catch (Exception e)
            {
                Debug.LogError($"[WavUtility] AudioClip.GetData failed: {e.Message}");
                return null;
            }

            // Downmix to mono.
            float[] mono;
            if (channels == 1)
            {
                mono = interleaved;
            }
            else
            {
                mono = new float[clip.samples];
                for (int i = 0; i < clip.samples; i++)
                {
                    float sum = 0f;
                    int baseIndex = i * channels;
                    for (int c = 0; c < channels; c++)
                        sum += interleaved[baseIndex + c];
                    mono[i] = sum / channels;
                }
            }

            // Trim. Microphone.Start() allocates the full clip length, so stopping early
            // leaves zero-filled samples at the end; this removes them.
            int start = 0;
            int end = mono.Length - 1;
            while (start <= end && Mathf.Abs(mono[start]) < trimThreshold) start++;
            while (end >= start && Mathf.Abs(mono[end]) < trimThreshold) end--;

            int length = end - start + 1;
            if (length <= 0)
                return new float[0];

            if (start == 0 && length == mono.Length)
                return mono;

            float[] trimmed = new float[length];
            Array.Copy(mono, start, trimmed, 0, length);
            return trimmed;
        }

        public static AudioStats Analyze(float[] samples, int sampleRate)
        {
            AudioStats stats = new AudioStats();
            if (samples == null || samples.Length == 0 || sampleRate <= 0)
                return stats;

            double sumSquares = 0;
            float peak = 0f;
            for (int i = 0; i < samples.Length; i++)
            {
                float v = samples[i];
                sumSquares += v * v;
                float a = Mathf.Abs(v);
                if (a > peak) peak = a;
            }

            stats.DurationSeconds = (float)samples.Length / sampleRate;
            stats.Rms = (float)Math.Sqrt(sumSquares / samples.Length);
            stats.Peak = peak;
            return stats;
        }

        /// <summary>
        /// Downsamples using a box (averaging) filter, which also acts as a simple low-pass
        /// filter to reduce aliasing. Upsampling is never done: if dstRate >= srcRate the
        /// input is returned unchanged.
        /// </summary>
        public static float[] Downsample(float[] src, int srcRate, int dstRate)
        {
            if (src == null || src.Length == 0 || dstRate <= 0 || dstRate >= srcRate)
                return src;

            double ratio = (double)srcRate / dstRate;
            int dstLength = (int)(src.Length / ratio);
            if (dstLength <= 0)
                return new float[0];

            float[] dst = new float[dstLength];
            for (int i = 0; i < dstLength; i++)
            {
                int from = (int)(i * ratio);
                int to = Math.Min((int)((i + 1) * ratio), src.Length);
                if (to <= from) to = Math.Min(from + 1, src.Length);

                float sum = 0f;
                for (int j = from; j < to; j++)
                    sum += src[j];
                dst[i] = sum / (to - from);
            }
            return dst;
        }

        /// <summary>
        /// Decodes a WAV file (PCM 8/16/24/32-bit or 32-bit float) into an AudioClip.
        /// Tolerates streaming WAV headers whose data size is unknown (0 or 0xFFFFFFFF).
        /// Returns null and sets <paramref name="error"/> on failure.
        /// </summary>
        public static AudioClip ToAudioClip(byte[] wav, string clipName, out string error)
        {
            error = null;
            if (wav == null || wav.Length < 12 ||
                Encoding.ASCII.GetString(wav, 0, 4) != "RIFF" ||
                Encoding.ASCII.GetString(wav, 8, 4) != "WAVE")
            {
                error = "Response is not a WAV file.";
                return null;
            }

            int format = 0, channels = 0, sampleRate = 0, bitsPerSample = 0;
            int dataStart = -1, dataLength = 0;
            int pos = 12;

            while (pos + 8 <= wav.Length)
            {
                string chunkId = Encoding.ASCII.GetString(wav, pos, 4);
                int chunkSize = BitConverter.ToInt32(wav, pos + 4);
                pos += 8;

                if (chunkId == "fmt " && pos + 16 <= wav.Length)
                {
                    format = BitConverter.ToInt16(wav, pos);
                    channels = BitConverter.ToInt16(wav, pos + 2);
                    sampleRate = BitConverter.ToInt32(wav, pos + 4);
                    bitsPerSample = BitConverter.ToInt16(wav, pos + 14);
                    // WAVE_FORMAT_EXTENSIBLE: the real format is in the sub-format GUID.
                    if ((format & 0xFFFF) == 0xFFFE && chunkSize >= 26 && pos + 26 <= wav.Length)
                        format = BitConverter.ToInt16(wav, pos + 24);
                }
                else if (chunkId == "data")
                {
                    dataStart = pos;
                    int remaining = wav.Length - pos;
                    dataLength = (chunkSize <= 0 || chunkSize > remaining) ? remaining : chunkSize;
                    break;
                }

                if (chunkSize < 0 || (long)pos + chunkSize > wav.Length)
                    break;
                pos += chunkSize + (chunkSize & 1); // chunks are word-aligned
            }

            if (dataStart < 0 || channels <= 0 || sampleRate <= 0 || bitsPerSample <= 0)
            {
                error = "WAV file has no valid 'fmt ' or 'data' chunk.";
                return null;
            }

            int bytesPerSample = bitsPerSample / 8;
            bool isFloat = format == 3;
            if (!(format == 1 && (bitsPerSample == 8 || bitsPerSample == 16 || bitsPerSample == 24 || bitsPerSample == 32)) &&
                !(isFloat && bitsPerSample == 32))
            {
                error = $"Unsupported WAV encoding (format {format}, {bitsPerSample}-bit).";
                return null;
            }

            int frameCount = dataLength / (bytesPerSample * channels);
            if (frameCount <= 0)
            {
                error = "WAV file contains no audio samples.";
                return null;
            }

            float[] samples = new float[frameCount * channels];
            int p = dataStart;
            for (int i = 0; i < samples.Length; i++, p += bytesPerSample)
            {
                switch (bitsPerSample)
                {
                    case 8:
                        samples[i] = (wav[p] - 128) / 128f;
                        break;
                    case 16:
                        samples[i] = BitConverter.ToInt16(wav, p) / 32768f;
                        break;
                    case 24:
                        int v24 = (wav[p] | (wav[p + 1] << 8) | (wav[p + 2] << 16)) << 8 >> 8; // sign-extend
                        samples[i] = v24 / 8388608f;
                        break;
                    default: // 32
                        samples[i] = isFloat
                            ? BitConverter.ToSingle(wav, p)
                            : BitConverter.ToInt32(wav, p) / 2147483648f;
                        break;
                }
            }

            AudioClip clip = AudioClip.Create(clipName, frameCount, channels, sampleRate, false);
            clip.SetData(samples, 0);
            return clip;
        }

        /// <summary>Encodes mono float samples as a 16-bit PCM WAV file.</summary>
        public static byte[] EncodeWav16(float[] samples, int sampleRate)
        {
            const short channels = 1;
            const short bitsPerSample = 16;
            int dataBytes = samples.Length * 2;

            using (MemoryStream stream = new MemoryStream(44 + dataBytes))
            using (BinaryWriter writer = new BinaryWriter(stream))
            {
                writer.Write(Encoding.ASCII.GetBytes("RIFF"));
                writer.Write(36 + dataBytes);
                writer.Write(Encoding.ASCII.GetBytes("WAVE"));

                writer.Write(Encoding.ASCII.GetBytes("fmt "));
                writer.Write(16);                                         // PCM header size
                writer.Write((short)1);                                   // PCM format
                writer.Write(channels);
                writer.Write(sampleRate);
                writer.Write(sampleRate * channels * bitsPerSample / 8);  // byte rate
                writer.Write((short)(channels * bitsPerSample / 8));      // block align
                writer.Write(bitsPerSample);

                writer.Write(Encoding.ASCII.GetBytes("data"));
                writer.Write(dataBytes);

                for (int i = 0; i < samples.Length; i++)
                {
                    float v = Mathf.Clamp(samples[i], -1f, 1f);
                    writer.Write((short)Mathf.RoundToInt(v * short.MaxValue));
                }

                writer.Flush();
                return stream.ToArray();
            }
        }
    }
}
