using System.IO;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;

namespace AIInstructor.EditorTools
{
    /// <summary>Tools ▸ AI Instructor ▸ Avatar Setup — creates the Animator Controller and wires all components.</summary>
    public class AvatarSetupWindow : EditorWindow
    {
        GameObject avatarRoot;
        AnimationClip idle, walk, run, getUpBack, getUpFront;
        float walkClipSpeed = 1.3f, runClipSpeed = 3.2f;
        string controllerPath = "Assets/AIInstructor/AIInstructorAnimator.controller";
        Vector2 scroll;

        [MenuItem("Tools/AI Instructor/Avatar Setup")]
        static void Open() => GetWindow<AvatarSetupWindow>("AI Instructor Setup");

        void OnEnable()
        {
            var sel = Selection.activeGameObject;
            if (sel != null && avatarRoot == null && !EditorUtility.IsPersistent(sel)) avatarRoot = sel;
        }

        void OnGUI()
        {
            scroll = EditorGUILayout.BeginScrollView(scroll);
            EditorGUILayout.HelpBox(
                "1. Drag the AI_Instructor model (Humanoid rig) into the scene and select it here.\n" +
                "2. Assign clips (Idle is inside AI_Instructor.fbx; Walk/Run/GetUp can come from Mixamo, 'In Place' for walk/run).\n" +
                "3. Create the controller, then add components.\n" +
                "4. Bake a NavMesh for the lab floor (AI Navigation package › NavMeshSurface).", MessageType.Info);

            avatarRoot = (GameObject)EditorGUILayout.ObjectField("Avatar (scene object)", avatarRoot, typeof(GameObject), true);
            if (avatarRoot != null && EditorUtility.IsPersistent(avatarRoot))
                EditorGUILayout.HelpBox("This is the FBX/prefab ASSET from the Project window. Drag the model into the scene " +
                                        "and pick the copy from the Hierarchy instead.", MessageType.Error);
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Animation clips", EditorStyles.boldLabel);
            idle = Clip("Idle (required)", idle);
            walk = Clip("Walk (in place)", walk);
            walkClipSpeed = EditorGUILayout.FloatField("  Walk clip speed (m/s)", walkClipSpeed);
            run = Clip("Run (in place, optional)", run);
            runClipSpeed = EditorGUILayout.FloatField("  Run clip speed (m/s)", runClipSpeed);
            getUpBack = Clip("Get up from back (optional)", getUpBack);
            getUpFront = Clip("Get up from front (optional)", getUpFront);
            controllerPath = EditorGUILayout.TextField("Controller path", controllerPath);

            EditorGUILayout.Space();
            using (new EditorGUI.DisabledScope(idle == null))
                if (GUILayout.Button("1) Create Animator Controller", GUILayout.Height(28))) CreateController();
            using (new EditorGUI.DisabledScope(avatarRoot == null || EditorUtility.IsPersistent(avatarRoot)))
                if (GUILayout.Button("2) Add & wire avatar components", GUILayout.Height(28))) SetupComponents();
            EditorGUILayout.EndScrollView();
        }

        static AnimationClip Clip(string label, AnimationClip c)
            => (AnimationClip)EditorGUILayout.ObjectField(label, c, typeof(AnimationClip), false);

        // ------------------------------------------------------------------ controller
        void CreateController()
        {
            EnsureFolder(Path.GetDirectoryName(controllerPath).Replace('\\', '/'));
            var ctrl = AnimatorController.CreateAnimatorControllerAtPath(controllerPath);
            ctrl.AddParameter("Speed", AnimatorControllerParameterType.Float);
            ctrl.AddParameter("Turn", AnimatorControllerParameterType.Float);
            ctrl.AddParameter(new AnimatorControllerParameter
            {
                name = "MotionSpeed", type = AnimatorControllerParameterType.Float, defaultFloat = 1f
            });

            AnimatorState loco = ctrl.CreateBlendTreeInController("Locomotion", out BlendTree tree, 0);
            tree.blendType = BlendTreeType.Simple1D;
            tree.blendParameter = "Speed";
            tree.useAutomaticThresholds = false;
            tree.AddChild(idle, 0f);
            if (walk != null) tree.AddChild(walk, Mathf.Max(0.1f, walkClipSpeed));
            if (run != null) tree.AddChild(run, Mathf.Max(walkClipSpeed + 0.1f, runClipSpeed));
            loco.speedParameterActive = true;
            loco.speedParameter = "MotionSpeed";

            AnimatorStateMachine sm = ctrl.layers[0].stateMachine;
            sm.defaultState = loco;
            AddGetUp(sm, loco, "GetUpBack", getUpBack);
            AddGetUp(sm, loco, "GetUpFront", getUpFront);
            EditorUtility.SetDirty(ctrl);
            AssetDatabase.SaveAssets();

            if (avatarRoot != null)
            {
                var an = avatarRoot.GetComponentInChildren<Animator>();
                if (an != null)
                {
                    Undo.RecordObject(an, "Assign controller");
                    an.runtimeAnimatorController = ctrl;
                    an.applyRootMotion = false;
                    EditorUtility.SetDirty(an);
                }
            }
            EditorGUIUtility.PingObject(ctrl);
            Debug.Log("[AI Instructor] Animator Controller created at " + controllerPath);
        }

        static void AddGetUp(AnimatorStateMachine sm, AnimatorState loco, string name, AnimationClip clip)
        {
            if (clip == null) return;
            AnimatorState s = sm.AddState(name);
            s.motion = clip;
            AnimatorStateTransition tr = s.AddTransition(loco);
            tr.hasExitTime = true;
            tr.exitTime = 0.92f;
            tr.duration = 0.25f;
            tr.hasFixedDuration = true;
        }

        static void EnsureFolder(string path)
        {
            if (string.IsNullOrEmpty(path) || AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }

        // ------------------------------------------------------------------ components
        static T GetOrAdd<T>(GameObject go) where T : Component
        {
            if (go.TryGetComponent(out T c)) return c;
            c = Undo.AddComponent<T>(go);
            if (c == null) c = go.AddComponent<T>();
            if (c == null)
                throw new System.InvalidOperationException("[AI Instructor] Unity refused to add " + typeof(T).Name + " to '" + go.name +
                    "'. Use the scene copy of the avatar (Hierarchy), not the FBX asset,.");
            return c;
        }

        void SetupComponents()
        {
            GameObject root = avatarRoot;
            if (root == null || EditorUtility.IsPersistent(root))
            {
                EditorUtility.DisplayDialog("AI Instructor", "Select the avatar in the scene (Hierarchy), not the FBX file in the Project window.", "OK");
                return;
            }
            Animator anim = root.GetComponentInChildren<Animator>();
            if (anim == null || !anim.isHuman)
            {
                EditorUtility.DisplayDialog("AI Instructor", "The avatar needs an Animator with a Humanoid avatar (Rig tab ▸ Humanoid).", "OK");
                return;
            }
            anim.applyRootMotion = false;

            var agent = GetOrAdd<NavMeshAgent>(root);
            agent.radius = 0.28f;
            agent.height = 1.85f;
            agent.baseOffset = 0f;
            agent.speed = 1.3f;
            agent.angularSpeed = 360f;
            agent.acceleration = 6f;
            agent.stoppingDistance = 0.35f;
            agent.autoBraking = true;

            // voice source on the head bone (spatial audio comes from the mouth)
            Transform headBone = anim.GetBoneTransform(HumanBodyBones.Head);
            Transform voice = headBone != null ? headBone.Find("Voice") : null;
            if (voice == null)
            {
                var go = new GameObject("Voice");
                Undo.RegisterCreatedObjectUndo(go, "Voice");
                go.transform.SetParent(headBone != null ? headBone : root.transform, false);
                go.transform.localPosition = Vector3.zero;
                voice = go.transform;
            }
            var src = GetOrAdd<AudioSource>(voice.gameObject);
            src.playOnAwake = false;
            src.spatialBlend = 1f;
            src.minDistance = 1f;
            src.maxDistance = 15f;
            src.rolloffMode = AudioRolloffMode.Logarithmic;

            SkinnedMeshRenderer face = null;
            foreach (var smr in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                if (smr.sharedMesh != null && smr.sharedMesh.GetBlendShapeIndex("viseme_aa") >= 0) { face = smr; break; }
            if (face == null) Debug.LogWarning("[AI Instructor] No mesh with 'viseme_aa' blendshape found — assign the face renderer manually.");

            var loco = GetOrAdd<AvatarLocomotion>(root); loco.animator = anim;
            var rig = GetOrAdd<AvatarProceduralRig>(root); rig.animator = anim; rig.root = root.transform;
            var lip = GetOrAdd<AvatarLipSync>(root); lip.source = src; lip.face = face;
            var blink = GetOrAdd<AvatarBlink>(root); blink.face = face;
            var gest = GetOrAdd<AvatarGestures>(root); gest.rig = rig; gest.lipSync = lip;
            var rag = GetOrAdd<AvatarRagdoll>(root); rag.animator = anim; rag.root = root.transform; rag.locomotion = loco; rag.rig = rig; rag.blink = blink;
            var reg = GetOrAdd<AvatarTargetRegistry>(root);
            var ctl = GetOrAdd<AvatarController>(root);
            ctl.animator = anim; ctl.locomotion = loco; ctl.rig = rig; ctl.gestures = gest; ctl.lipSync = lip;
            ctl.blink = blink; ctl.ragdoll = rag; ctl.targets = reg;
            var grab = GetOrAdd<AvatarGrab>(root); grab.avatar = ctl; ctl.grab = grab;
            var disp = GetOrAdd<AvatarCommandDispatcher>(root); disp.avatar = ctl;
            var bridge = GetOrAdd<AvatarAIBridge>(root); bridge.avatar = ctl; bridge.dispatcher = disp;

            foreach (var c in root.GetComponents<Component>()) EditorUtility.SetDirty(c);
            EditorSceneManager.MarkSceneDirty(root.scene);
            Selection.activeGameObject = root;
            Debug.Log("[AI Instructor] Avatar components added and wired. Bake a NavMesh, press Play, and try the dispatcher's 'Run Test JSON' context menu.");
        }
    }
}
