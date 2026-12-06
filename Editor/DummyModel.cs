#if UNITY_EDITOR
using System;
using System.Linq;
using UnityEditor;
using UnityEngine;

// The Mixamo-rigged sparring dummy shared by the Slip Gate and Combo stations.
// Orthodox stance: the lead hand is the left one.
public static class DummyModel
{
    public const string Path = "Assets/Models/dummy_target.fbx";
    public const string IdleClip = "BoxIdle";
    public const string LeadHand = "mixamorig:LeftHand";
    public const string RearHand = "mixamorig:RightHand";
    public const string Hips = "mixamorig:Hips";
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
}
#endif
