using System;
using UnityEngine;

namespace AIInstructor
{
    /// <summary>Which hand a gesture uses. Auto picks the hand on the side of the target.</summary>
    public enum HandSide { Auto, Left, Right, Both }

    /// <summary>Result passed to completion callbacks.</summary>
    public enum ActionResult { Completed, Interrupted, Failed }

    /// <summary>Small math helpers shared by the avatar components.</summary>
    public static class AvatarMath
    {
        /// <summary>Frame-rate independent exponential smoothing.</summary>
        public static float Damp(float current, float target, float speed, float dt)
            => Mathf.Lerp(current, target, 1f - Mathf.Exp(-speed * dt));

        public static Vector3 Damp(Vector3 current, Vector3 target, float speed, float dt)
            => Vector3.Lerp(current, target, 1f - Mathf.Exp(-speed * dt));

        public static Vector4 Damp(Vector4 current, Vector4 target, float speed, float dt)
            => Vector4.Lerp(current, target, 1f - Mathf.Exp(-speed * dt));

        public static Quaternion Damp(Quaternion current, Quaternion target, float speed, float dt)
            => Quaternion.Slerp(current, target, 1f - Mathf.Exp(-speed * dt));

        public static float SmoothStep01(float t)
        {
            t = Mathf.Clamp01(t);
            return t * t * (3f - 2f * t);
        }

        public static Vector3 ToVector3(float[] a, Vector3 fallback)
            => (a != null && a.Length >= 3) ? new Vector3(a[0], a[1], a[2]) : fallback;

        /// <summary>
        /// Analytic two-bone IK (shoulder-elbow-wrist or hip-knee-ankle).
        /// Moves <paramref name="end"/> toward <paramref name="target"/>, bending toward <paramref name="hint"/>.
        /// </summary>
        public static void SolveTwoBone(Transform upper, Transform lower, Transform end,
                                        Vector3 target, Vector3 hint, float weight)
        {
            if (weight <= 0.0001f || upper == null || lower == null || end == null) return;

            Vector3 a = upper.position;
            Vector3 endPos = end.position;
            Vector3 t = Vector3.Lerp(endPos, target, weight);
            float l1 = Vector3.Distance(a, lower.position);
            float l2 = Vector3.Distance(lower.position, endPos);
            if (l1 < 1e-5f || l2 < 1e-5f) return;

            Vector3 toT = t - a;
            float d = Mathf.Clamp(toT.magnitude, 0.001f, (l1 + l2) * 0.9995f);
            Vector3 dir = toT.sqrMagnitude > 1e-10f ? toT.normalized : (endPos - a).normalized;

            Vector3 n = Vector3.Cross(dir, hint - a);
            if (n.sqrMagnitude < 1e-10f) n = Vector3.Cross(dir, lower.position - a);
            if (n.sqrMagnitude < 1e-10f) return;
            n.Normalize();

            float cosA = (l1 * l1 + d * d - l2 * l2) / (2f * l1 * d);
            float angA = Mathf.Acos(Mathf.Clamp(cosA, -1f, 1f)) * Mathf.Rad2Deg;
            Vector3 elbow = a + (Quaternion.AngleAxis(angA, n) * dir) * l1;

            upper.rotation = Quaternion.FromToRotation(lower.position - a, elbow - a) * upper.rotation;
            lower.rotation = Quaternion.FromToRotation(end.position - lower.position, t - lower.position) * lower.rotation;
        }

        /// <summary>Rotate bone b so that its local axis <paramref name="axisLocal"/> points toward dir (weighted).</summary>
        public static void AimBone(Transform b, Vector3 axisLocal, Vector3 dir, float weight)
        {
            if (b == null || weight <= 0.0001f || dir.sqrMagnitude < 1e-10f) return;
            Vector3 cur = b.rotation * axisLocal;
            Quaternion q = Quaternion.FromToRotation(cur, dir);
            b.rotation = Quaternion.Slerp(Quaternion.identity, q, Mathf.Clamp01(weight)) * b.rotation;
        }

        /// <summary>Signed yaw (degrees) from a to b around up.</summary>
        public static float SignedYaw(Vector3 a, Vector3 b)
        {
            a.y = 0f; b.y = 0f;
            if (a.sqrMagnitude < 1e-8f || b.sqrMagnitude < 1e-8f) return 0f;
            return Vector3.SignedAngle(a, b, Vector3.up);
        }
    }

    /// <summary>Character-space frame of a humanoid (works whatever axis convention the FBX used).</summary>
    [Serializable]
    public class CharacterFrame
    {
        /// <summary>Character forward expressed in the root's local space.</summary>
        public Vector3 forwardLocal = Vector3.forward;

        public void Calibrate(Transform root, Animator animator)
        {
            if (root == null || animator == null || !animator.isHuman) return;
            Transform l = animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
            Transform r = animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
            if (l == null || r == null) return;
            Vector3 right = r.position - l.position;
            right.y = 0f;
            if (right.sqrMagnitude < 1e-6f) return;
            Vector3 fwd = Vector3.Cross(right.normalized, Vector3.up).normalized;
            forwardLocal = root.InverseTransformDirection(fwd);
            forwardLocal.y = 0f;
            forwardLocal.Normalize();
        }

        public Vector3 Forward(Transform root)
        {
            Vector3 f = root.TransformDirection(forwardLocal);
            f.y = 0f;
            return f.sqrMagnitude > 1e-8f ? f.normalized : Vector3.forward;
        }

        public Vector3 Right(Transform root) => Vector3.Cross(Vector3.up, Forward(root)).normalized;

        /// <summary>World yaw (degrees, 0 = +Z) the character is facing.</summary>
        public float Yaw(Transform root)
        {
            Vector3 f = Forward(root);
            return Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg;
        }

        /// <summary>Rotate the root around Y so the character faces the given world yaw.</summary>
        public void SetYaw(Transform root, float yaw)
        {
            float delta = Mathf.DeltaAngle(Yaw(root), yaw);
            root.rotation = Quaternion.AngleAxis(delta, Vector3.up) * root.rotation;
        }

        /// <summary>Character-space (x right, y up, z forward, origin at the root) to world.</summary>
        public Vector3 LocalToWorld(Transform root, Vector3 local)
        {
            Vector3 f = Forward(root), r = Right(root);
            return root.position + r * local.x + Vector3.up * local.y + f * local.z;
        }

        public Vector3 WorldToLocal(Transform root, Vector3 world)
        {
            Vector3 d = world - root.position;
            return new Vector3(Vector3.Dot(d, Right(root)), d.y, Vector3.Dot(d, Forward(root)));
        }

        public Vector3 DirToWorld(Transform root, Vector3 localDir)
        {
            Vector3 f = Forward(root), r = Right(root);
            return (r * localDir.x + Vector3.up * localDir.y + f * localDir.z).normalized;
        }
    }
}
