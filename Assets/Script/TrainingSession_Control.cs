using UnityEngine;
using System.Collections;

public class TrainingSession_Control : MonoBehaviour
{
    public AudioSource TrainerAudio;
    public AudioClip TrainerSound;
    public SpeechMotionController BodyMotion;

    [Header("Audio Settings")]
    public float TimeToStart = 1f;
    public float VoiceSpeed = 1f;

    public void StartTraining()
    {
        StartCoroutine(PlayTrainerVoice());
    }

    private IEnumerator PlayTrainerVoice()
    {
        yield return new WaitForSeconds(TimeToStart);

        TrainerAudio.pitch = VoiceSpeed;
        TrainerAudio.PlayOneShot(TrainerSound);

        BodyMotion.StartMotion();

        while (TrainerAudio.isPlaying)
        {
            yield return null;
        }

        BodyMotion.StopMotion();
    }
}