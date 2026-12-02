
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
    private DataDictionary pendingScores = new DataDictionary();

    void Start()
    {

    }

    public void SetExerciseScore(int exerciseId, int score)
    {
        if (!restored)
        {
            if (!pendingScores.TryGetValue(exerciseId, out DataToken pending) || score > pending.Int)
            {
                pendingScores[exerciseId] = score;
            }
            Debug.LogWarning($"Player data not restored yet, queued score {score} for exercise {exerciseId}.", this);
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

        DataList pendingIds = pendingScores.GetKeys();
        for (int i = 0; i < pendingIds.Count; i++)
        {
            int exerciseId = pendingIds[i].Int;
            SetExerciseScore(exerciseId, pendingScores[exerciseId].Int);
        }
        pendingScores.Clear();
    }

}
