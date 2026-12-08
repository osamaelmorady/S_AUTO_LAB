
using UnityEngine;

public class EngineSoundController : MonoBehaviour
{
    [Header("Engine Sounds")]
    public AudioSource engineStartAudio;
    public AudioSource engineLoopAudio;

    public AudioClip engineStartSound;
    public AudioClip engineLoopSound;

    private bool engineOn = false;

    public void ToggleEngine()
    {
        if (engineOn)
        {
            StopEngine();
        }
        else
        {
            StartEngine();
        }
    }

    public void StartEngine()
    {
        engineOn = true;

        // Play engine start sound
        engineStartAudio.PlayOneShot(engineStartSound);

        // Start continuous engine sound
        engineLoopAudio.clip = engineLoopSound;
        engineLoopAudio.loop = true;
        engineLoopAudio.Play();
    }

    public void StopEngine()
    {
        engineOn = false;

        engineStartAudio.Stop();
        engineLoopAudio.Stop();
    }
}
