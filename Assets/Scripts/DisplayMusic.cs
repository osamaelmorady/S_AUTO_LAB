using UnityEngine;

public class DisplayMusic : MonoBehaviour
{
    [Header("Display Sounds")]
    public AudioSource DisplayAudio;

    public AudioClip DisplaySound;

    private bool DisplayOn = false;

    public void ToggleDisplay()
    {
        if (DisplayOn)
        {
            StopDisplay();
        }
        else
        {
            StartDisplay();
        }
    }

    public void StartDisplay()
    {
        DisplayOn = true;

        // Start continuous Display sound
        DisplayAudio.clip = DisplaySound;
        DisplayAudio.loop = true;
        DisplayAudio.Play();
    }

    public void StopDisplay()
    {
        DisplayOn = false;

        DisplayAudio.Stop();
    }
}
