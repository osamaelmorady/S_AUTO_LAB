
using UnityEngine;

public class HonkController : MonoBehaviour
{
    public AudioSource honkAudio;
    public AudioClip honkSound;

    public void PlayHonk()
    {
        honkAudio.PlayOneShot(honkSound);
    }
}
