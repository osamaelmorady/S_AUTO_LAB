using System;
using UnityEngine;

namespace AIInstructor
{
    /// <summary>
    /// Real-time lip-sync from whatever the AudioSource is playing (TTS clips or streamed audio).
    /// Loudness drives mouth opening, a coarse spectral analysis picks the viseme shape
    /// (open aa / E / I / rounded O / U, sibilants SS / CH, fricative FF, closures PP / nn / DD).
    /// Drives the 15 Meta/Oculus viseme blendshapes on the Head mesh.
    /// </summary>
    [DisallowMultipleComponent]
    public class AvatarLipSync : MonoBehaviour
    {
        public AudioSource source;
        public SkinnedMeshRenderer face;

        [Header("Response")]
        [Range(0f, 2f)] public float intensity = 1f;
        [Tooltip("How fast the mouth opens (1/s).")] public float attack = 22f;
        [Tooltip("How fast the mouth closes (1/s).")] public float release = 12f;
        [Tooltip("RMS below this is treated as silence.")] public float noiseFloor = 0.003f;
        [Tooltip("Analyse the spectrum to pick vowel shapes. Off = loudness only (jaw flap).")]
        public bool useSpectrum = true;
        [Tooltip("Global cap on how wide the mouth may open (0..1).")]
        [Range(0f, 1f)] public float maxMouthOpen = 1f;

        [Header("Blendshape names (Meta/Oculus viseme order)")]
        public string[] visemeNames =
        {
            "viseme_sil", "viseme_PP", "viseme_FF", "viseme_TH", "viseme_DD", "viseme_kk", "viseme_CH",
            "viseme_SS", "viseme_nn", "viseme_RR", "viseme_aa", "viseme_E", "viseme_I", "viseme_O", "viseme_U"
        };

        const int SIL = 0, PP = 1, FF = 2, TH = 3, DD = 4, KK = 5, CH = 6, SS = 7, NN = 8, RR = 9, AA = 10, E = 11, I = 12, O = 13, U = 14;

        /// <summary>Normalized speech loudness 0..1 (useful for gestures).</summary>
        public float Volume { get; private set; }
        public bool IsSpeaking => speakHold > 0f && (externalLevel >= 0f || (source != null && source.isPlaying));
        public event Action OnSpeechStarted, OnSpeechFinished;

        int[] index;
        readonly float[] weights = new float[15];
        readonly float[] targets = new float[15];
        readonly float[] samples = new float[1024];
        readonly float[] spectrum = new float[1024];
        float peak = 0.05f, prevVol, closureTimer, speakHold;
        bool wasPlaying;
        float externalLevel = -1f;

        void Awake()
        {
            if (source == null) source = GetComponentInChildren<AudioSource>();
            ResolveIndices();
        }

        /// <summary>Re-read blendshape indices (call after changing the face renderer at runtime).</summary>
        public void ResolveIndices()
        {
            index = new int[visemeNames.Length];
            for (int i = 0; i < index.Length; i++)
                index[i] = (face != null && face.sharedMesh != null) ? face.sharedMesh.GetBlendShapeIndex(visemeNames[i]) : -1;
        }

        // ------------------------------------------------------------------ public API
        /// <summary>Play a TTS clip through the avatar's AudioSource.</summary>
        public void Speak(AudioClip clip, float volume = 1f)
        {
            if (source == null || clip == null) return;
            source.Stop();
            source.clip = clip;
            source.volume = volume;
            source.loop = false;
            source.Play();
        }

        public void StopSpeaking()
        {
            if (source != null) source.Stop();
        }

        /// <summary>
        /// Optional: if your TTS audio does NOT go through this AudioSource, push a loudness value (0..1)
        /// every frame instead. Pass a negative value to go back to AudioSource analysis.
        /// </summary>
        public void SetExternalLevel(float level01) => externalLevel = level01;

        // ------------------------------------------------------------------ update
        void Update()
        {
            float dt = Time.deltaTime;
            Array.Clear(targets, 0, targets.Length);
            bool playing = source != null && source.isPlaying;

            if (externalLevel >= 0f) AnalyzeLevel(Mathf.Clamp01(externalLevel), dt);
            else if (playing) Analyze(dt);
            else { Volume = AvatarMath.Damp(Volume, 0f, release, dt); targets[SIL] = 1f; speakHold = 0f; }

            if (playing && !wasPlaying) OnSpeechStarted?.Invoke();
            if (!playing && wasPlaying) OnSpeechFinished?.Invoke();
            wasPlaying = playing;

            for (int i = 0; i < weights.Length; i++)
            {
                float k = targets[i] > weights[i] ? attack : release;
                weights[i] = AvatarMath.Damp(weights[i], targets[i], k, dt);
                if (face != null && index != null && i < index.Length && index[i] >= 0)
                {
                    float w = i == SIL ? 0f : Mathf.Clamp01(weights[i] * intensity) * maxMouthOpen;
                    face.SetBlendShapeWeight(index[i], w * 100f);
                }
            }
        }

        void Analyze(float dt)
        {
            source.GetOutputData(samples, 0);
            float sum = 0f;
            for (int i = 0; i < samples.Length; i++) sum += samples[i] * samples[i];
            float rms = Mathf.Sqrt(sum / samples.Length);

            // automatic gain: follow the loudest recent level, decay slowly
            peak = Mathf.Max(rms, Mathf.Lerp(peak, rms, 0.25f * dt));
            peak = Mathf.Max(peak, 0.02f);
            float vol = Mathf.Clamp01((rms - noiseFloor) / Mathf.Max(peak * 0.8f - noiseFloor, 1e-4f));
            vol = Mathf.Pow(vol, 0.75f);
            AnalyzeShape(vol, dt, useSpectrum);
        }

        void AnalyzeLevel(float vol, float dt) => AnalyzeShape(vol, dt, false);

        void AnalyzeShape(float vol, float dt, bool spectral)
        {
            Volume = vol;
            speakHold = vol > 0.06f ? 0.35f : Mathf.Max(0f, speakHold - dt);

            // short closure (P/B/M) when loudness collapses between syllables
            if (prevVol > 0.45f && vol < prevVol * 0.45f) closureTimer = 0.07f;
            prevVol = Mathf.Lerp(prevVol, vol, 0.5f);
            if (closureTimer > 0f)
            {
                closureTimer -= dt;
                targets[PP] = 1f;
                return;
            }

            if (vol < 0.06f) { targets[SIL] = 1f; return; }

            float aa = 1f, e = 0f, ii = 0f, o = 0f, u = 0f, ss = 0f, ch = 0f, ff = 0f;
            if (spectral && source != null && externalLevel < 0f)
            {
                source.GetSpectrumData(spectrum, 0, FFTWindow.BlackmanHarris);
                float binHz = AudioSettings.outputSampleRate * 0.5f / spectrum.Length;
                float b1 = Band(150f, 700f, binHz);     // F1 region (open vowels)
                float b2 = Band(700f, 1300f, binHz);    // low F2 (back / rounded vowels)
                float b3 = Band(1300f, 2800f, binHz);   // high F2 (front vowels E / I)
                float b4 = Band(2800f, 8000f, binHz);   // fricatives
                float tot = b1 + b2 + b3 + b4 + 1e-9f;
                float low = b1 / tot, mid = b2 / tot, high = b3 / tot, fric = b4 / tot;

                ss = AvatarMath.SmoothStep01(Mathf.InverseLerp(0.30f, 0.55f, fric));
                ch = ss * Mathf.Clamp01(mid * 3f);
                ff = AvatarMath.SmoothStep01(Mathf.InverseLerp(0.20f, 0.35f, fric)) * (1f - ss);

                aa = low * (1f - high) * 1.5f;
                o = mid * (1f - high) * 1.6f;
                u = low * low * (1f - mid) * 1.2f;
                e = high * 1.3f;
                ii = high * (1f - low) * 0.9f;
                float vs = aa + o + u + e + ii + 1e-6f;
                aa /= vs; o /= vs; u /= vs; e /= vs; ii /= vs;
            }

            float voiced = 1f - Mathf.Max(ss, ff * 0.7f);
            float open = Mathf.Clamp01(vol * 1.15f);
            targets[AA] = aa * open * voiced;
            targets[O] = o * open * voiced;
            targets[U] = u * open * voiced;
            targets[E] = e * open * voiced;
            targets[I] = ii * open * voiced;
            targets[SS] = ss * Mathf.Clamp01(vol * 1.5f) * (1f - ch);
            targets[CH] = ch * Mathf.Clamp01(vol * 1.5f);
            targets[FF] = ff * Mathf.Clamp01(vol * 1.5f);
            // soft consonant texture on quiet parts of syllables
            float soft = 1f - Mathf.InverseLerp(0.06f, 0.35f, vol);
            targets[NN] = 0.35f * soft;
            targets[DD] = 0.25f * soft * (1f - ss);
        }

        float Band(float f0, float f1, float binHz)
        {
            int i0 = Mathf.Clamp(Mathf.FloorToInt(f0 / binHz), 0, spectrum.Length - 1);
            int i1 = Mathf.Clamp(Mathf.CeilToInt(f1 / binHz), i0 + 1, spectrum.Length);
            float s = 0f;
            for (int i = i0; i < i1; i++) s += spectrum[i];
            return s;
        }

        void OnDisable()
        {
            if (face == null || index == null) return;
            for (int i = 0; i < index.Length; i++)
                if (index[i] >= 0) face.SetBlendShapeWeight(index[i], 0f);
        }
    }
}
