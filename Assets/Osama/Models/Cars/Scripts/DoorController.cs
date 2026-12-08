
using UnityEngine;
using System.Collections;

public class DoorController : MonoBehaviour
{
    public Transform door;
    public float openAngle = 65f;

    [Header("Door Speed")]
    public float rotationSpeed = 65f;

    [Header("Door Sounds")]
    public AudioSource audioSource;
    public AudioClip openSound;
    public AudioClip closeSound;

    [Header("Sound Start Delay (Milliseconds)")]
    [Range(0, 1000000)]
    public int OpenSoundStartDelay = 0;

    [Range(0, 1000000)]
    public int CloseSoundStartDelay = 0;

    private bool isOpen = false;
    private Quaternion closedRotation;
    private Quaternion openRotation;

    private Coroutine doorCoroutine;
    private Coroutine soundCoroutine;

    void Start()
    {
        closedRotation = door.localRotation;
        openRotation = closedRotation * Quaternion.Euler(0, openAngle, 0);
    }

    public void ToggleDoor()
    {
        isOpen = !isOpen;

        if (doorCoroutine != null)
            StopCoroutine(doorCoroutine);

        if (soundCoroutine != null)
            StopCoroutine(soundCoroutine);

        if (isOpen)
        {
            // Open door movement starts immediately
            doorCoroutine = StartCoroutine(RotateDoor(openRotation));

            // Open sound has its own delay
            if (openSound != null)
            {
                soundCoroutine = StartCoroutine(
                    PlaySoundWithDelay(openSound, OpenSoundStartDelay)
                );
            }
        }
        else
        {
            // Close door movement starts immediately
            doorCoroutine = StartCoroutine(RotateDoor(closedRotation));

            // Close sound has its own delay
            if (closeSound != null)
            {
                soundCoroutine = StartCoroutine(
                    PlaySoundWithDelay(closeSound, CloseSoundStartDelay)
                );
            }
        }
    }

    IEnumerator PlaySoundWithDelay(AudioClip clip, int delayMilliseconds)
    {
        yield return new WaitForSeconds(delayMilliseconds / 1000f);

        audioSource.PlayOneShot(clip);

        soundCoroutine = null;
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
