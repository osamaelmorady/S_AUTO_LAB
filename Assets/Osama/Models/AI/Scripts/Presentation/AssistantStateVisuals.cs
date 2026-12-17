using System;
using UnityEngine;
using UnityEngine.Events;

namespace AIAssistant
{
    /// <summary>
    /// Simple per-state look for the avatar: optional material swap, emission color/intensity
    /// (with optional pulse), an optional indicator GameObject, and an optional UnityEvent.
    /// Kept separate from AI_Server_Controller so you can replace it with hologram
    /// effects later without touching the interaction logic.
    /// </summary>
    [DisallowMultipleComponent]
    public class AssistantStateVisuals : MonoBehaviour
    {
        [Serializable]
        public class StateVisual
        {
            [Tooltip("Optional. Replaces every material slot while in this state. Empty = keep the original materials.")]
            public Material material;

            public bool setEmission = true;
            [ColorUsage(false, true)] public Color emissionColor = Color.cyan;
            [Min(0f)] public float emissionIntensity = 1f;

            [Tooltip("0 = steady. 0.5 = intensity swings ±50%.")]
            [Range(0f, 1f)] public float pulseAmount = 0f;
            public float pulseSpeed = 3f;

            [Tooltip("Optional object shown only in this state (icon, particles, ring...).")]
            public GameObject indicator;

            public UnityEvent onEnter = new UnityEvent();

            [NonSerialized] public Material runtimeMaterial;
        }

        [Tooltip("The AI_Server_Controller to follow. Empty = searched on this GameObject.")]
        [SerializeField] private AI_Server_Controller controller;

        [Tooltip("Empty = all Renderers under this GameObject.")]
        [SerializeField] private Renderer[] targetRenderers;

        [Tooltip("Built-in / URP: _EmissionColor. HDRP: _EmissiveColor.")]
        [SerializeField] private string emissionProperty = "_EmissionColor";

        [SerializeField] private StateVisual idle = new StateVisual
            { emissionColor = new Color(0.2f, 0.8f, 1f), emissionIntensity = 0.5f };
        [SerializeField] private StateVisual listening = new StateVisual
            { emissionColor = new Color(0.2f, 1f, 0.4f), emissionIntensity = 2f, pulseAmount = 0.3f, pulseSpeed = 4f };
        [SerializeField] private StateVisual processing = new StateVisual
            { emissionColor = new Color(1f, 0.7f, 0.1f), emissionIntensity = 1.5f, pulseAmount = 0.6f, pulseSpeed = 6f };
        [SerializeField] private StateVisual speaking = new StateVisual
            { emissionColor = new Color(0.3f, 0.6f, 1f), emissionIntensity = 3f, pulseAmount = 0.2f, pulseSpeed = 8f };

        private Material[][] defaultMaterials;
        private MaterialPropertyBlock block;
        private int emissionId;
        private StateVisual current;

        private void Awake()
        {
            if (controller == null) controller = GetComponent<AI_Server_Controller>();
            if (controller == null)
                Debug.LogError("[Visuals] Assign the AI_Server_Controller.", this);
            if (targetRenderers == null || targetRenderers.Length == 0)
                targetRenderers = GetComponentsInChildren<Renderer>();

            emissionId = Shader.PropertyToID(emissionProperty);
            block = new MaterialPropertyBlock();

            // Per-renderer material instances with emission enabled (the shared assets are not modified).
            defaultMaterials = new Material[targetRenderers.Length][];
            for (int i = 0; i < targetRenderers.Length; i++)
            {
                if (targetRenderers[i] == null) continue;
                Material[] mats = targetRenderers[i].materials; // instantiates copies
                foreach (Material m in mats) EnableEmission(m);
                defaultMaterials[i] = mats;
            }
        }

        private void OnEnable()
        {
            if (controller != null)
            {
                controller.StateChanged += Apply;
                Apply(controller.State);
            }
        }

        private void OnDisable()
        {
            if (controller != null) controller.StateChanged -= Apply;
        }

        private void Update()
        {
            if (current != null && current.setEmission && current.pulseAmount > 0f)
                SetEmission(current);
        }

        private void OnDestroy()
        {
            if (defaultMaterials != null)
                foreach (Material[] mats in defaultMaterials)
                    if (mats != null) foreach (Material m in mats) if (m != null) Destroy(m);
            foreach (StateVisual v in new[] { idle, listening, processing, speaking })
                if (v != null && v.runtimeMaterial != null) Destroy(v.runtimeMaterial);
        }

        public void Apply(AssistantState state)
        {
            StateVisual v = Get(state);
            current = v;

            // Indicators: only the current state's object is active.
            foreach (StateVisual s in new[] { idle, listening, processing, speaking })
                if (s.indicator != null) s.indicator.SetActive(s == v);

            // Materials.
            Material swap = GetRuntimeMaterial(v);
            for (int i = 0; i < targetRenderers.Length; i++)
            {
                Renderer r = targetRenderers[i];
                if (r == null || defaultMaterials[i] == null) continue;

                if (swap != null)
                {
                    Material[] arr = new Material[defaultMaterials[i].Length];
                    for (int k = 0; k < arr.Length; k++) arr[k] = swap;
                    r.sharedMaterials = arr;
                }
                else
                {
                    r.sharedMaterials = defaultMaterials[i];
                }
            }

            // Emission.
            if (v.setEmission) SetEmission(v);
            else ClearEmission();

            v.onEnter.Invoke();
        }

        private StateVisual Get(AssistantState s)
        {
            switch (s)
            {
                case AssistantState.Listening:  return listening;
                case AssistantState.Processing: return processing;
                case AssistantState.Speaking:   return speaking;
                default:                     return idle;
            }
        }

        private void SetEmission(StateVisual v)
        {
            float k = v.emissionIntensity;
            if (v.pulseAmount > 0f)
                k *= 1f + v.pulseAmount * Mathf.Sin(Time.time * v.pulseSpeed);

            Color c = v.emissionColor * Mathf.Max(0f, k);
            foreach (Renderer r in targetRenderers)
            {
                if (r == null) continue;
                r.GetPropertyBlock(block);
                block.SetColor(emissionId, c);
                r.SetPropertyBlock(block);
            }
        }

        private void ClearEmission()
        {
            foreach (Renderer r in targetRenderers)
                if (r != null) r.SetPropertyBlock(null);
        }

        private Material GetRuntimeMaterial(StateVisual v)
        {
            if (v.material == null) return null;
            if (v.runtimeMaterial == null)
            {
                v.runtimeMaterial = new Material(v.material);
                EnableEmission(v.runtimeMaterial);
            }
            return v.runtimeMaterial;
        }

        private static void EnableEmission(Material m)
        {
            if (m == null) return;
            m.EnableKeyword("_EMISSION");
            m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
        }
    }
}
