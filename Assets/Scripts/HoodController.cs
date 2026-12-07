using UnityEngine;
using System.Collections;

public class HoodController : MonoBehaviour
{
    public Transform door;
    public float openAngle = -45f;

    [Header("Door Speed")]
    public float rotationSpeed = 45f; // Degrees per second

    [Header("Door Sounds")]
    public AudioSource audioSource;
    public AudioClip openSound;
    public AudioClip closeSound;

    private bool isOpen = false;
    private Quaternion closedRotation;
    private Quaternion openRotation;
    private Coroutine doorCoroutine;

    void Start()
    {
        closedRotation = door.localRotation;
        openRotation = closedRotation * Quaternion.Euler(openAngle, 0, 0);
    }

    public void ToggleDoor()
    {
        isOpen = !isOpen;

        if (doorCoroutine != null)
            StopCoroutine(doorCoroutine);

        if (isOpen)
        {
            if (openSound != null)
                audioSource.PlayOneShot(openSound);

            doorCoroutine = StartCoroutine(RotateDoor(openRotation));
        }
        else
        {
            if (closeSound != null)
                audioSource.PlayOneShot(closeSound);

            doorCoroutine = StartCoroutine(RotateDoor(closedRotation));
        }
    }

    IEnumerator RotateDoor(Quaternion targetRotation)
    {
        while (Quaternion.Angle(door.localRotation, targetRotation) > 0.1f)
        {
            door.localRotation = Quaternion.RotateTowards(
                door.localRotation,
                targetRotation,
                rotationSpeed * Time.deltaTime
            );

            yield return null;
        }

        door.localRotation = targetRotation;
        doorCoroutine = null;
    }
}
