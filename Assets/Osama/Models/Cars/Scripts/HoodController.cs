
using UnityEngine;
using System.Collections;

public class HoodController : MonoBehaviour
{
    public Transform door;
    public float openAngle = -45f;

    [Header("Hood Speed (Degrees per Second)")]
    public float openingSpeed = 22.5f;
    public float closingSpeed = 45f;

    [Header("Door Sounds")]
    public AudioSource audioSource;
    public AudioClip openSound;
    public AudioClip closeSound;

    [Header("Action Start Delay (Milliseconds)")]
    [Range(0, 1000000)]
    public int OpenActionStartDelay = 500;

    [Range(0, 1000000)]
    public int CloseActionStartDelay = 0;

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
        openRotation = closedRotation * Quaternion.Euler(openAngle, 0, 0);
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
            // Opening action with independent delay
            doorCoroutine = StartCoroutine(
                RotateDoorWithDelay(
                    openRotation,
                    openingSpeed,
                    OpenActionStartDelay
                )
            );

            // Opening sound with independent delay
            if (openSound != null)
            {
                soundCoroutine = StartCoroutine(
                    PlaySoundWithDelay(
                        openSound,
                        OpenSoundStartDelay
                    )
                );
            }
        }
        else
        {
            // Closing action with independent delay
            doorCoroutine = StartCoroutine(
                RotateDoorWithDelay(
                    closedRotation,
                    closingSpeed,
                    CloseActionStartDelay
                )
            );

            // Closing sound with independent delay
            if (closeSound != null)
            {
                soundCoroutine = StartCoroutine(
                    PlaySoundWithDelay(
                        closeSound,
                        CloseSoundStartDelay
                    )
                );
            }
        }
    }

    IEnumerator RotateDoorWithDelay(
        Quaternion targetRotation,
        float speed,
        int delayMilliseconds)
    {
        // Wait before starting the hood rotation
        yield return new WaitForSeconds(delayMilliseconds / 1000f);

        while (Quaternion.Angle(door.localRotation, targetRotation) > 0.1f)
        {
            door.localRotation = Quaternion.RotateTowards(
                door.localRotation,
                targetRotation,
                speed * Time.deltaTime
            );

            yield return null;
        }

        door.localRotation = targetRotation;
        doorCoroutine = null;
    }

    IEnumerator PlaySoundWithDelay(AudioClip clip, int delayMilliseconds)
    {
        // Wait before starting the sound
        yield return new WaitForSeconds(delayMilliseconds / 1000f);

        audioSource.PlayOneShot(clip);

        soundCoroutine = null;
    }
}
