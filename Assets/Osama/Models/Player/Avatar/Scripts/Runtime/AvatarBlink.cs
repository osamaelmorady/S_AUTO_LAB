using System.Collections;
using UnityEngine;

namespace AIInstructor
{
    /// <summary>Natural random blinking (with occasional double blinks) using eyeBlinkLeft / eyeBlinkRight.</summary>
    [DisallowMultipleComponent]
    public class AvatarBlink : MonoBehaviour
    {
        public SkinnedMeshRenderer face;
        public string blinkLeft = "eyeBlinkLeft";
        public string blinkRight = "eyeBlinkRight";
        public Vector2 interval = new Vector2(2.0f, 5.5f);
        [Range(0f, 1f)] public float doubleBlinkChance = 0.15f;
        public float closeTime = 0.06f, holdTime = 0.04f, openTime = 0.10f;

        int iL = -1, iR = -1;
        float extraClose;           // 0..1 persistent closing (e.g. eyes shut while lying down)

        void Awake()
        {
            if (face != null && face.sharedMesh != null)
            {
                iL = face.sharedMesh.GetBlendShapeIndex(blinkLeft);
                iR = face.sharedMesh.GetBlendShapeIndex(blinkRight);
            }
        }

        void OnEnable() => StartCoroutine(Loop());

        /// <summary>Keep the eyes partly/fully closed (0..1), e.g. while knocked down.</summary>
        public void SetEyesClosed(float amount) { extraClose = Mathf.Clamp01(amount); Apply(0f); }

        public void BlinkNow() { StopAllCoroutines(); StartCoroutine(Loop(true)); }

        IEnumerator Loop(bool immediate = false)
        {
            while (true)
            {
                if (!immediate) yield return new WaitForSeconds(Random.Range(interval.x, interval.y));
                immediate = false;
                yield return BlinkOnce();
                if (Random.value < doubleBlinkChance) { yield return new WaitForSeconds(0.12f); yield return BlinkOnce(); }
            }
        }

        IEnumerator BlinkOnce()
        {
            for (float t = 0f; t < closeTime; t += Time.deltaTime) { Apply(t / closeTime); yield return null; }
            Apply(1f);
            yield return new WaitForSeconds(holdTime);
            for (float t = 0f; t < openTime; t += Time.deltaTime) { Apply(1f - t / openTime); yield return null; }
            Apply(0f);
        }

        void Apply(float w)
        {
            if (face == null) return;
            float v = Mathf.Max(w, extraClose) * 100f;
            if (iL >= 0) face.SetBlendShapeWeight(iL, v);
            if (iR >= 0) face.SetBlendShapeWeight(iR, v);
        }
    }
}
