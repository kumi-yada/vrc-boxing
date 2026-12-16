using System.Reflection;
using UdonSharpEditor;
using UnityEditor;
using UnityEngine;
using UnityEngine.Assertions;
using VRC.SDKBase;

// Editor-only checks, independent of the Unity Test Framework package.
public static class ExerciseCatalogChecks
{
    [MenuItem("Tools/Home Gym/Validate Exercise Catalog")]
    public static void Run()
    {
        GameObject host = new GameObject("Exercise Catalog Checks");
        try
        {
            ExcerciseTracker tracker = host.AddUdonSharpComponent<ExcerciseTracker>();
            Invoke(tracker, "InitExercises");
            CheckCatalog(tracker);
            CheckSideLunges(tracker);
            CheckPikePitch(tracker);
            Debug.Log("Exercise catalog, side-lunge and pike-pitch checks passed.");
        }
        finally
        {
            Object.DestroyImmediate(host);
        }
    }

    private static void CheckCatalog(ExcerciseTracker tracker)
    {
        string[] names = { "Push", "Pike Push", "Pull-Up", "Squats", "Side Lunges", "Calf Raises",
            "Sit ups", "Russian Twist", "Plank", "Superman", "Jumping Jacks", "Burpees" };
        string[] groups = { "Upper", "Upper", "Upper", "Lower", "Lower", "Lower",
            "Core", "Core", "Core", "Core", "Cardio", "Cardio" };
        // Literal IDs guard persistence compatibility, including the new ID appended after all old IDs.
        int[] ids = { 0, 6, 8, 1, 18, 10, 2, 12, 4, 13, 15, 17 };
        Assert.AreEqual(names.Length, tracker.GetAvailableExerciseCount());
        for (int i = 0; i < ids.Length; i++)
        {
            Assert.AreEqual(ids[i], tracker.GetAvailableExercise(i));
            Assert.AreEqual(names[i], tracker.GetExerciseName(ids[i]));
            Assert.AreEqual(groups[i], tracker.GetExerciseGroup(ids[i]));
            Assert.AreEqual(ids[i] == 4 || ids[i] == 13, tracker.IsHoldExercise(ids[i]));
        }
        Assert.AreEqual(ExcerciseTracker.EXERCISE_NONE, tracker.GetAvailableExercise(-1));
        Assert.AreEqual(ExcerciseTracker.EXERCISE_NONE, tracker.GetAvailableExercise(ids.Length));
        for (int id = 0; id < ExcerciseTracker.EXERCISE_COUNT; id++)
        {
            tracker.ResetExercise();
            tracker.SelectExercise(id);
            Assert.AreEqual(tracker.IsAvailableExercise(id) ? id : ExcerciseTracker.EXERCISE_NONE,
                tracker.GetSelectedExercise());
        }
        Assert.IsTrue(ExcerciseTracker.EXERCISE_COUNT > 18);
    }

    private static void CheckSideLunges(ExcerciseTracker tracker)
    {
        tracker.SelectExercise(ExcerciseTracker.EXERCISE_SIDE_LUNGE);
        Set(tracker, "_calibratedHeight", 1.65f);
        Set(tracker, "_calibratedYaw", 0f);
        Set(tracker, "_lungeOrigin", Vector3.zero);
        Set(tracker, "minRepInterval", 0f);
        Set(tracker, "_lastRepTime", -1f);

        Sample(tracker, 0.4f, 0.7f); // Starting low is not a rep: first stand centred.
        Sample(tracker, 0f, 1f);
        Assert.AreEqual(0, tracker.GetRepCount());
        Sample(tracker, 0f, 0.7f); // Squat in place.
        Sample(tracker, 0f, 1f);
        Sample(tracker, 0.4f, 1f); // Side step without lowering.
        Sample(tracker, 0f, 1f);
        Assert.AreEqual(0, tracker.GetRepCount());

        Sample(tracker, -0.4f, 0.7f);
        Sample(tracker, -0.4f, 0.7f); // Holding low does not repeat.
        Sample(tracker, -0.4f, 1f); // Must also return to the centre.
        Assert.AreEqual(0, tracker.GetRepCount());
        Sample(tracker, 0f, 1f);
        Assert.AreEqual(1, tracker.GetRepCount());
        Sample(tracker, 0f, 1f);
        Assert.AreEqual(1, tracker.GetRepCount());
        Sample(tracker, 0.4f, 0.7f);
        Sample(tracker, 0f, 1f);
        Assert.AreEqual(2, tracker.GetRepCount());

        tracker.ResetReps();
        Sample(tracker, 0.4f, 0.7f);
        Sample(tracker, 0f, 1f);
        Assert.AreEqual(0, tracker.GetRepCount());
    }

    private static void CheckPikePitch(ExcerciseTracker tracker)
    {
        int exercise = ExcerciseTracker.EXERCISE_PIKE_PUSHUP;
        tracker.SelectExercise(exercise);
        Assert.AreEqual(50f, tracker.GetExercisePitch(exercise));
        Assert.AreEqual(80f, tracker.GetExerciseMaxPitch(exercise));
        Set(tracker, "_handGateOk", true);

        float[] pitches = { 49f, 50f, 65f, 80f, 81f };
        for (int i = 0; i < pitches.Length; i++)
        {
            tracker.ResetReps();
            Set(tracker, "_headPitch", pitches[i]);
            Invoke(tracker, "TrackRatioRep", 0.2f, 0.22f, 0.35f,
                tracker.GetExercisePitch(exercise), tracker.GetExerciseMaxPitch(exercise),
                ExcerciseTracker.MIN_PITCH, ExcerciseTracker.MIN_PITCH);
            Assert.AreEqual(pitches[i] >= 50f && pitches[i] <= 80f, tracker.GetIsInDownPhase());
        }

        tracker.SetExercisePitch(exercise, 55f);
        tracker.SetExerciseMaxPitch(exercise, 75f);
        tracker.ResetExerciseTuning(exercise);
        Assert.AreEqual(50f, tracker.GetExercisePitch(exercise));
        Assert.AreEqual(80f, tracker.GetExerciseMaxPitch(exercise));
    }

    private static void Sample(ExcerciseTracker tracker, float side, float ratio)
    {
        VRCPlayerApi.TrackingData head = new VRCPlayerApi.TrackingData();
        head.position = new Vector3(side, ratio * 1.65f, 0f);
        Invoke(tracker, "TrackSideLunge", head, ratio, 0.8f, 0.9f);
    }

    private static void Set(ExcerciseTracker tracker, string field, object value)
    {
        typeof(ExcerciseTracker).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)
            .SetValue(tracker, value);
    }

    private static void Invoke(ExcerciseTracker tracker, string method, params object[] args)
    {
        typeof(ExcerciseTracker).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)
            .Invoke(tracker, args);
    }
}
