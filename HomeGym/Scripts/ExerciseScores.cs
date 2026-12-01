
using System.Runtime.InteropServices;
using UdonSharp;
using UnityEngine;
using VRC.SDK3.Data;
using VRC.SDK3.Persistence;
using VRC.SDKBase;
using VRC.Udon;

public class ExerciseScores : UdonSharpBehaviour
{

    private bool restored = false;

    void Start()
    {

    }

    public void SetExerciseScore(int exerciseId, int score)
    {
        if (!restored)
        {
            Debug.LogWarning("Setting exercise score before player data is restored.", this);
            return;
        }

        var previousScore = GetExerciseScore(exerciseId);
        if (score <= previousScore)
        {
            Debug.Log($"New score {score} is not higher than previous score {previousScore} for exercise {exerciseId}, not updating.", this);
            return;
        }

        PlayerData.SetInt("Exercise" + exerciseId, score);
        Debug.Log($"Set score for exercise {exerciseId} to {score}", this);
    }

    public int GetExerciseScore(int exerciseId)
    {
        if (PlayerData.TryGetInt(Networking.LocalPlayer, "Exercise" + exerciseId, out int score))
        {
            return score;
        }

        return 0;
    }

    public override void OnPlayerRestored(VRCPlayerApi player)
    {
        if (!player.isLocal) return;
        restored = true;
        Debug.Log("Player restored, exercise scores", this);
    }

}
