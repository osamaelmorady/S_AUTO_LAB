using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

public class DeskFlipController : MonoBehaviour
{
    [Header("Desk Parts")]
    public Transform leverPivot;
    public Transform tableTop;

    [Header("Slot Lever Settings")]
    public float pullTriggerAngle = 35f; // Angle lever must reach to trigger flip
    public float resetAngle = 10f;       // Must return below this angle before next pull
    public float leverReturnSpeed = 90f; // Degrees per second lever glides back up

    [Header("Tabletop Flip Settings")]
    public float flipSpeed = 360f;
    public Vector3 flipAxis = Vector3.forward; // (0,0,1) = cartwheel; (1,0,0) = front-to-back

    private bool isSideB = false;        // False = Side A, True = Side B
    private bool canTrigger = true;
    private float lastFlipTime = -10f;
    private Quaternion sideARotation;
    private Quaternion sideBRotation;
    private XRGrabInteractable leverGrab;
    private Rigidbody leverRb;

    void Start()
    {
        sideARotation = tableTop.localRotation;
        sideBRotation = sideARotation * Quaternion.AngleAxis(180f, flipAxis.normalized);

        leverGrab = leverPivot.GetComponent<XRGrabInteractable>();
        leverRb = leverPivot.GetComponent<Rigidbody>();

        // Prevent lever from hitting desk or tabletop
        Collider[] deskColliders = GetComponentsInChildren<Collider>();
        Collider[] leverColliders = leverPivot.GetComponentsInChildren<Collider>();
        foreach (var dc in deskColliders)
        {
            foreach (var lc in leverColliders)
            {
                if (dc != lc) Physics.IgnoreCollision(dc, lc);
            }
        }
    }

    void Update()
    {
        // Measure total angle away from upright (works regardless of X, Y, or Z hinge axis!)
        float currentAngle = Quaternion.Angle(Quaternion.identity, leverPivot.localRotation);

        // 1. Trigger once when pulled past pullTriggerAngle (with 0.5s anti-bounce cooldown)
        if (canTrigger && currentAngle >= pullTriggerAngle && Time.time - lastFlipTime > 0.5f)
        {
            canTrigger = false;
            lastFlipTime = Time.time;
            isSideB = !isSideB;
            Debug.Log("Lever Pulled! Switching to: " + (isSideB ? "SIDE B (180°)" : "SIDE A (0°)"));
        }
        // 2. Re-arm only after lever returns near upright
        else if (!canTrigger && currentAngle <= resetAngle)
        {
            canTrigger = true;
        }

        // 3. Smoothly rotate tabletop toward target side
        Quaternion targetRot = isSideB ? sideBRotation : sideARotation;
        tableTop.localRotation = Quaternion.RotateTowards(
            tableTop.localRotation,
            targetRot,
            flipSpeed * Time.deltaTime
        );
    }

    void FixedUpdate()
    {
        // 4. Slowly return lever to upright when released
        bool isHeld = leverGrab != null && leverGrab.isSelected;
        if (!isHeld && leverRb != null)
        {
            Quaternion nextLocal = Quaternion.RotateTowards(
                leverPivot.localRotation,
                Quaternion.identity,
                leverReturnSpeed * Time.fixedDeltaTime
            );
            leverRb.MoveRotation(transform.rotation * nextLocal);
        }
    }
}