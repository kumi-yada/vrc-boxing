#if UNITY_EDITOR
using System;
using System.Linq;
using UnityEditor;
using UnityEngine;

// The Mixamo-rigged sparring dummy shared by all three training stations.
// Orthodox stance: the lead hand is the left one.
public static class DummyModel
{
    public const string Path = "Assets/Models/dummy_target.fbx";
    public const string IdleClip = "BoxIdle";
    public const string JabClip = "LeadJab";
    public const string LeadHand = "mixamorig:LeftHand";
    public const string RearHand = "mixamorig:RightHand";
    public const string Hips = "mixamorig:Hips";
    public const string Spine = "mixamorig:Spine";
    public const string Spine1 = "mixamorig:Spine1";
    public const string Spine2 = "mixamorig:Spine2";
    public const string Neck = "mixamorig:Neck";
    public const string Head = "mixamorig:Head";
    public static GameObject LoadModel()
    {
        GameObject model = AssetDatabase.LoadAssetAtPath<GameObject>(Path);
        if (model == null) throw new Exception("Missing " + Path);
        return model;
    }

    public static Transform FindBone(Transform root, string name)
    {
        Transform found = root.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == name);
        if (found == null) throw new Exception($"Bone {name} not found under {root.name}");
        return found;
    }

    public static AnimationClip LoadClip(string name)
    {
        AnimationClip clip = AssetDatabase.LoadAllAssetsAtPath(Path).OfType<AnimationClip>()
            .FirstOrDefault(c => c.name == name || c.name.EndsWith("|" + name));
        if (clip == null) throw new Exception($"{Path} has no '{name}' take; re-export it with every action");
        return clip;
    }

    // A throwaway copy at the origin, so sampling poses never leaves bone overrides on a saved prefab instance.
    public static GameObject Probe()
    {
        GameObject probe = UnityEngine.Object.Instantiate(LoadModel());
        probe.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        probe.transform.localScale = Vector3.one;
        return probe;
    }

    // the hand bone is the wrist, so stopping it this far short of the eyes puts the glove on the face
    public const float JabWristGap = 0.12f;

    // Every station sizes and places the dummy the same way: its jab at full extension stops on the eyes of a
    // player standing at the station origin, so it is the player's size and at the same sparring distance.
    // rootPos/yaw are for the model's own root in station space; the model is scaled by `scale`.
    public static void StationPlacement(out float scale, out Quaternion yaw, out Vector3 rootPos)
    {
        GameObject probe = Probe();
        try
        {
            AnimationClip jab = LoadClip(JabClip);
            Transform hand = FindBone(probe.transform, LeadHand);
            Transform hips = FindBone(probe.transform, Hips);
            jab.SampleAnimation(probe, ContactTime(probe, jab, hand, hips));
            Vector3 wrist = hand.position;
            Vector3 facing = wrist - hips.position;
            facing.y = 0f;
            yaw = Quaternion.Euler(0f, Vector3.SignedAngle(facing, Vector3.back, Vector3.up), 0f);
            scale = StationPlayArea.PLAY_EYE_HEIGHT / Mathf.Max(wrist.y, 0.1f);
            rootPos = new Vector3(0f, StationPlayArea.PLAY_EYE_HEIGHT, JabWristGap) - yaw * (wrist * scale);
            rootPos.y = 0f;
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(probe);
        }
    }

    // the dummy's head bone in station space, in its idle guard at the station placement
    public static Vector3 StationHeadPosition()
    {
        StationPlacement(out float scale, out Quaternion yaw, out Vector3 rootPos);
        GameObject probe = Probe();
        try
        {
            probe.transform.localScale = Vector3.one * scale;
            LoadClip(IdleClip).SampleAnimation(probe, 0f);
            probe.transform.SetPositionAndRotation(rootPos, yaw);
            return FindBone(probe.transform, Head).position;
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(probe);
        }
    }

    // contact = the frame the punching hand is farthest from the hips, i.e. full extension
    public static float ContactTime(GameObject probe, AnimationClip clip, Transform hand, Transform hips)
    {
        int steps = Mathf.Max(1, Mathf.CeilToInt(clip.length * 120f));
        float best = -1f;
        float bestT = 0f;
        for (int s = 0; s <= steps; s++)
        {
            float t = clip.length * s / steps;
            clip.SampleAnimation(probe, t);
            float d = (hand.position - hips.position).sqrMagnitude;
            if (d <= best) continue;
            best = d;
            bestT = t;
        }
        return bestT;
    }
}
#endif
