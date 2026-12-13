using UnityEngine;

public class SpeechMotionController : MonoBehaviour
{
    [System.Serializable]
    public class MotionObject
    {
        public Transform ObjectToMove;

        public Vector3 PositionAmount;
        public Vector3 RotationAmount;

        public float MotionSpeed = 4f;

        [HideInInspector] public Vector3 OriginalPosition;
        [HideInInspector] public Quaternion OriginalRotation;
    }

    public MotionObject[] Objects;

    private bool IsSpeaking = false;

    void Start()
    {
        foreach (MotionObject obj in Objects)
        {
            obj.OriginalPosition = obj.ObjectToMove.localPosition;
            obj.OriginalRotation = obj.ObjectToMove.localRotation;
        }
    }

    void Update()
    {
        foreach (MotionObject obj in Objects)
        {
            if (IsSpeaking)
            {
                float motion = Mathf.Sin(Time.time * obj.MotionSpeed);

                obj.ObjectToMove.localPosition =
                    obj.OriginalPosition + obj.PositionAmount * motion;

                obj.ObjectToMove.localRotation =
                    obj.OriginalRotation *
                    Quaternion.Euler(obj.RotationAmount * motion);
            }
            else
            {
                obj.ObjectToMove.localPosition = obj.OriginalPosition;
                obj.ObjectToMove.localRotation = obj.OriginalRotation;
            }
        }
    }

    public void StartMotion()
    {
        IsSpeaking = true;
    }

    public void StopMotion()
    {
        IsSpeaking = false;
    }
}