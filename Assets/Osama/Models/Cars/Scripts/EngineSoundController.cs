
using UnityEngine;
using System.Collections;

public class EngineSoundController : MonoBehaviour
{
    [Header("One-Shot Sound")]
    public AudioSource engineStartAudio;
    public AudioClip engineStartSound;

    [Header("Periodic Sound")]
    public AudioSource engineLoopAudio;
    public AudioClip engineLoopSound;

    [Header("One-Shot Timing (Milliseconds)")]
    [Range(0, 1000000)]
    public int OneShotStartDelay = 200;

    [Header("Periodic Timing (Milliseconds)")]
    [Range(0, 1000000)]
    public int PeriodicStartDelay = 1500;

    [Range(1, 1000000)]
    public int PeriodicInterval = 3000;

    private bool engineOn = false;

    private Coroutine oneShotCoroutine;
    private Coroutine periodicCoroutine;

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
        if (engineOn)
            return;

        engineOn = true;

        // Start both routines independently
        oneShotCoroutine = StartCoroutine(OneShotRoutine());
        periodicCoroutine = StartCoroutine(PeriodicRoutine());
    }

    private IEnumerator OneShotRoutine()
    {
        // Independent One-Shot Start Delay
        yield return new WaitForSeconds(
            OneShotStartDelay / 1000f
        );

        if (!engineOn)
            yield break;

        // Play One-Shot sound once
        engineStartAudio.PlayOneShot(engineStartSound);

        oneShotCoroutine = null;
    }

    private IEnumerator PeriodicRoutine()
    {
        // Independent Periodic Start Delay
        yield return new WaitForSeconds(
            PeriodicStartDelay / 1000f
        );

        if (!engineOn)
            yield break;

        // Periodic sound execution
        while (engineOn)
        {
            engineLoopAudio.PlayOneShot(engineLoopSound);

            yield return new WaitForSeconds(
                PeriodicInterval / 1000f
            );
        }

        periodicCoroutine = null;
    }

    public void StopEngine()
    {
        engineOn = false;

        if (oneShotCoroutine != null)
        {
            StopCoroutine(oneShotCoroutine);
            oneShotCoroutine = null;
        }

        if (periodicCoroutine != null)
        {
            StopCoroutine(periodicCoroutine);
            periodicCoroutine = null;
        }

        engineStartAudio.Stop();
        engineLoopAudio.Stop();
    }
}
