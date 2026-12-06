#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TMPro;
using UdonSharp;
using UdonSharp.Compiler;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

// Generates the Reaction station prefab (Assets/Scenes/ReactionStation.prefab): the idle sparring dummy with
// its hit spots, the START button and the scoreboard, and drops one instance into the world scene if it is
// missing. Rerunnable: the prefab is rebuilt from scratch and the scene instance keeps its overrides.
//
// Headless:
// Unity -batchmode -nographics -quit -projectPath <project> \
//   -executeMethod ReactionStationBuilder.BuildFromCommandLine -logFile /tmp/reaction-build.log
public static class ReactionStationBuilder
{
    private const string PrefabPath = "Assets/Scenes/ReactionStation.prefab";
    private const string MaterialDir = "Assets/Materials/ReactionStation";
    private const string ControllerPath = "Assets/Animations/ReactionStation/ReactionDummy.controller";
    private const string ScenePath = "Assets/VRCDefaultWorldScene.unity";
    private static readonly Vector3 ScenePosition = new Vector3(5f, 0f, 0f);

    private const float TargetRadius = 0.07f;
    private const float MarkerSize = 0.16f;
    private static readonly Color MarkerColor = new Color(1f, 0.55f, 0.15f, 1f);

    private static readonly string[] HeadBones = { DummyModel.Head };
    private static readonly string[] BodyBones = { DummyModel.Hips, DummyModel.Spine, DummyModel.Spine1, DummyModel.Spine2 };

    private struct Spot
    {
        public string Name;
        public string Bone;
        public Vector3 Point;
        public Vector3 BoneLocal;
        public float BoneScale;
    }

    [MenuItem("Tools/Reaction Station/Build Prefab")]
    public static void BuildMenu()
    {
        EnsureProgramAssets();
        Build(true);
    }

    public static void BuildFromCommandLine()
    {
        try
        {
            EnsureProgramAssets();
            UdonSharpCompilerV1.CompileSync();
            Build(true);
            AssetDatabase.SaveAssets();
            Debug.Log("[ReactionStationBuilder] Build finished.");
            EditorApplication.Exit(0);
        }
        catch (Exception ex)
        {
            Debug.LogError($"[ReactionStationBuilder] Build failed.\n{ex}");
            EditorApplication.Exit(1);
        }
    }

    private static void EnsureProgramAssets()
    {
        Type[] types = { typeof(ReactionStationManager), typeof(ReactionStationPad) };
        bool created = false;
        foreach (Type t in types)
        {
            if (UdonSharpEditorUtility.GetUdonSharpProgramAsset(t) != null) continue;
            string scriptPath = $"Assets/Scripts/ReactionStation/{t.Name}.cs";
            MonoScript script = AssetDatabase.LoadAssetAtPath<MonoScript>(scriptPath);
            if (script == null) throw new Exception("Missing script " + scriptPath);
            UdonSharpProgramAsset asset = ScriptableObject.CreateInstance<UdonSharpProgramAsset>();
            asset.sourceCsScript = script;
            AssetDatabase.CreateAsset(asset, Path.ChangeExtension(scriptPath, ".asset"));
            created = true;
        }
        if (created) AssetDatabase.Refresh();
    }

    private static void Build(bool placeInScene)
    {
        Directory.CreateDirectory(MaterialDir);
        Material stance = LoadOrCreate("StanceMat", "Standard");
        stance.color = new Color(0.06f, 0.06f, 0.1f);
        stance.EnableKeyword("_EMISSION");
        stance.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
        stance.SetColor("_EmissionColor", new Color(0.05f, 0.25f, 0.3f));
        EditorUtility.SetDirty(stance);
        Material markerMat = LoadOrCreate("HitMarker", "HomeGym/HitMarker");
        markerMat.color = MarkerColor;
        EditorUtility.SetDirty(markerMat);

        GameObject model = DummyModel.LoadModel();
        AnimationClip idleClip = DummyModel.LoadClip(DummyModel.IdleClip);
        AnimatorController controller = IdleController(idleClip);
        DummyModel.StationPlacement(out float scale, out Quaternion yaw, out Vector3 rootPos);
        Spot[] spots = MeasureSpots(idleClip, scale, yaw, rootPos);

        GameObject root = new GameObject("ReactionStation");
        try
        {
            ReactionStationManager manager = UdonSharpUndo.AddComponent<ReactionStationManager>(root);

            GameObject mat = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            mat.name = "StanceMat";
            UnityEngine.Object.DestroyImmediate(mat.GetComponent<Collider>());
            mat.transform.SetParent(root.transform, false);
            mat.transform.localPosition = new Vector3(0f, 0.005f, 0f);
            mat.transform.localScale = new Vector3(StationLayout.StanceMatDiameter, 0.005f, StationLayout.StanceMatDiameter);
            Renderer matRenderer = mat.GetComponent<Renderer>();
            matRenderer.sharedMaterial = stance;
            matRenderer.shadowCastingMode = ShadowCastingMode.Off;

            GameObject dummy = new GameObject("Dummy");
            dummy.transform.SetParent(root.transform, false);
            dummy.transform.localPosition = rootPos;
            dummy.transform.localRotation = yaw;
            GameObject modelGo = (GameObject)PrefabUtility.InstantiatePrefab(model);
            modelGo.name = "Model";
            modelGo.transform.SetParent(dummy.transform, false);
            modelGo.transform.localPosition = Vector3.zero;
            modelGo.transform.localRotation = Quaternion.identity;
            modelGo.transform.localScale = Vector3.one * scale;
            StationLayout.ApplyHolo(modelGo);
            Animator animator = modelGo.GetComponent<Animator>();
            if (animator == null) animator = modelGo.AddComponent<Animator>();
            animator.runtimeAnimatorController = controller;
            animator.applyRootMotion = false;
            // the hit spots ride the bones, so the pose must stay live even when the dummy is off screen
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

            manager.pads = spots.Select(s => BuildTarget(modelGo.transform, s, manager, markerMat)).ToArray();

            HoloUi.HoloKit kit = HoloUi.LoadKit();
            GameObject startGo = StationLayout.StartButton(kit, root.transform, "StartPad", HoloUi.Cyan, out Image fill, out Image frame);
            PunchTarget startPunch = UdonSharpUndo.AddComponent<PunchTarget>(startGo);
            ReactionStationPad startPad = UdonSharpUndo.AddComponent<ReactionStationPad>(startGo);
            startPad.isStartPad = true;
            startPad.manager = manager;
            startPad.tintFill = fill;
            startPad.tintFrame = frame;
            startPad.litColor = HoloUi.WithAlpha(HoloUi.GoColor, 0.9f);
            startPad.darkColor = HoloUi.WithAlpha(HoloUi.Cyan, 0.2f);
            startPunch.hitEventReceiver = startPad;
            startPunch.hitEventName = "OnPadHit";

            StationLayout.Board(kit, root.transform, "HUD", "REACTION", "STATION 01 // REFLEX LINK", out TextMeshProUGUI hud);
            hud.text = "PUNCH START";

            manager.startPad = startPad;
            manager.hud = hud;
            manager.playArea = StationPlayAreaInstaller.Install(root.transform, Vector3.zero, StationPlayAreaInstaller.ReactionAreaSize);

            PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(root);
        }

        if (placeInScene) PlaceInScene();
    }

    private static ReactionStationPad BuildTarget(Transform model, Spot spot, ReactionStationManager manager, Material markerMat)
    {
        GameObject go = new GameObject(spot.Name);
        go.transform.SetParent(DummyModel.FindBone(model, spot.Bone), false);
        go.transform.localPosition = spot.BoneLocal;
        go.transform.localRotation = Quaternion.identity;
        // undo the bone's import scale so the collider and marker are sized in metres
        go.transform.localScale = Vector3.one / spot.BoneScale;

        SphereCollider sphere = go.AddComponent<SphereCollider>();
        sphere.isTrigger = true;
        sphere.radius = TargetRadius;

        GameObject markerGo = GameObject.CreatePrimitive(PrimitiveType.Quad);
        markerGo.name = "Marker";
        UnityEngine.Object.DestroyImmediate(markerGo.GetComponent<Collider>());
        markerGo.transform.SetParent(go.transform, false);
        markerGo.transform.localScale = Vector3.one * MarkerSize;
        markerGo.transform.rotation = go.transform.root.rotation;
        Renderer marker = markerGo.GetComponent<Renderer>();
        marker.sharedMaterial = markerMat;
        marker.shadowCastingMode = ShadowCastingMode.Off;
        marker.receiveShadows = false;
        marker.enabled = false;

        PunchTarget punch = UdonSharpUndo.AddComponent<PunchTarget>(go);
        ReactionStationPad pad = UdonSharpUndo.AddComponent<ReactionStationPad>(go);
        pad.manager = manager;
        pad.marker = marker;
        punch.hitEventReceiver = pad;
        punch.hitEventName = "OnPadHit";
        return pad;
    }

    // Finds the hit spots on the skin of the idle pose, in station space, in ring order so the manager's
    // never-a-neighbour rule keeps consecutive spots apart: head left to right, then body right to left.
    private static Spot[] MeasureSpots(AnimationClip idleClip, float scale, Quaternion yaw, Vector3 rootPos)
    {
        GameObject probe = DummyModel.Probe();
        try
        {
            probe.transform.localScale = Vector3.one * scale;
            idleClip.SampleAnimation(probe, 0f);
            probe.transform.SetPositionAndRotation(rootPos, yaw);

            Transform t = probe.transform;
            Vector3 head = DummyModel.FindBone(t, DummyModel.Head).position;
            Vector3 hips = DummyModel.FindBone(t, DummyModel.Hips).position;
            float spine1Y = DummyModel.FindBone(t, DummyModel.Spine1).position.y;
            float spine2Y = DummyModel.FindBone(t, DummyModel.Spine2).position.y;

            List<(Vector3 pos, string bone)> skin = BakeSkin(probe);
            Vector3[] headSkin = skin.Where(v => HeadBones.Contains(v.bone)).Select(v => v.pos).ToArray();
            Vector3[] bodySkin = skin.Where(v => BodyBones.Contains(v.bone)).Select(v => v.pos).ToArray();
            if (headSkin.Length == 0 || bodySkin.Length == 0) throw new Exception("The dummy mesh has no skin weighted to the head or the spine");
            float headTopY = headSkin.Max(v => v.y);

            float faceY = Mathf.Lerp(head.y, headTopY, 0.35f);
            float templeY = Mathf.Lerp(head.y, headTopY, 0.5f);
            float templeX = 0.75f * HalfWidth(headSkin, head.x, templeY);
            float plexusY = spine2Y;
            float ribY = spine1Y;
            float ribX = 0.7f * HalfWidth(bodySkin, hips.x, ribY);

            // -x is the player's left
            Spot[] spots =
            {
                MakeSpot(t, "TargetTempleLeft", DummyModel.Head, Front(headSkin, head.x - templeX, templeY)),
                MakeSpot(t, "TargetFace", DummyModel.Head, Front(headSkin, head.x, faceY)),
                MakeSpot(t, "TargetTempleRight", DummyModel.Head, Front(headSkin, head.x + templeX, templeY)),
                MakeSpot(t, "TargetRibsRight", DummyModel.Spine1, Front(bodySkin, hips.x + ribX, ribY)),
                MakeSpot(t, "TargetPlexus", DummyModel.Spine2, Front(bodySkin, hips.x, plexusY)),
                MakeSpot(t, "TargetRibsLeft", DummyModel.Spine1, Front(bodySkin, hips.x - ribX, ribY)),
            };

            Debug.Log($"[ReactionStationBuilder] Dummy scale {scale:0.000}, root {rootPos}, yaw {yaw.eulerAngles.y:0}, " +
                $"skin verts head {headSkin.Length} body {bodySkin.Length}, head {head.y:0.00}..{headTopY:0.00}");
            foreach (Spot s in spots)
                Debug.Log($"[ReactionStationBuilder] {s.Name} on {s.Bone} at {s.Point}");
            return spots;
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(probe);
        }
    }

    private static Spot MakeSpot(Transform model, string name, string boneName, Vector3 point)
    {
        Transform bone = DummyModel.FindBone(model, boneName);
        return new Spot
        {
            Name = name,
            Bone = boneName,
            Point = point,
            BoneLocal = bone.InverseTransformPoint(point),
            BoneScale = Mathf.Max(bone.lossyScale.x, 0.0001f),
        };
    }

    // world-space skin vertices of the posed probe, each tagged with the bone that moves it most
    private static List<(Vector3, string)> BakeSkin(GameObject probe)
    {
        var skin = new List<(Vector3, string)>();
        foreach (SkinnedMeshRenderer smr in probe.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            Mesh baked = new Mesh();
            try
            {
                smr.BakeMesh(baked, true);
                Vector3[] verts = baked.vertices;
                BoneWeight[] weights = smr.sharedMesh.boneWeights;
                Transform[] bones = smr.bones;
                Matrix4x4 toWorld = smr.transform.localToWorldMatrix;
                for (int i = 0; i < verts.Length && i < weights.Length; i++)
                {
                    Transform bone = bones[weights[i].boneIndex0];
                    if (bone != null) skin.Add((toWorld.MultiplyPoint3x4(verts[i]), bone.name));
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(baked);
            }
        }
        return skin;
    }

    private static float HalfWidth(Vector3[] skin, float centerX, float y)
    {
        Vector3[] band = skin.Where(v => Mathf.Abs(v.y - y) < 0.03f).ToArray();
        if (band.Length == 0) throw new Exception($"No dummy skin at height {y:0.00}");
        return band.Max(v => Mathf.Abs(v.x - centerX));
    }

    // the skin point facing the player (smallest z) closest to (x, y)
    private static Vector3 Front(Vector3[] skin, float x, float y)
    {
        foreach (float r in new[] { 0.03f, 0.06f, 0.1f })
        {
            Vector3[] near = skin.Where(v => Mathf.Abs(v.x - x) < r && Mathf.Abs(v.y - y) < r).ToArray();
            if (near.Length > 0) return new Vector3(x, y, near.Min(v => v.z));
        }
        throw new Exception($"No dummy skin near ({x:0.00}, {y:0.00})");
    }

    // kept across rebuilds so the prefab's controller reference never breaks
    private static AnimatorController IdleController(AnimationClip idleClip)
    {
        AnimatorController controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
        if (controller == null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ControllerPath));
            controller = AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);
        }
        AnimatorStateMachine sm = controller.layers[0].stateMachine;
        AnimatorState idle = sm.states.Select(s => s.state).FirstOrDefault(s => s.name == "Idle") ?? sm.AddState("Idle");
        idle.motion = idleClip;
        sm.defaultState = idle;
        EditorUtility.SetDirty(controller);
        return controller;
    }

    private static void PlaceInScene()
    {
        var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        foreach (GameObject go in scene.GetRootGameObjects())
            if (go.name == "ReactionStation") return;
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
        instance.transform.position = ScenePosition;
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
    }

    private static Material LoadOrCreate(string name, string shaderName)
    {
        Shader shader = Shader.Find(shaderName);
        if (shader == null) throw new Exception("Missing shader " + shaderName);
        string path = $"{MaterialDir}/Reaction{name}.mat";
        Material m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null)
        {
            m = new Material(shader);
            AssetDatabase.CreateAsset(m, path);
        }
        m.shader = shader;
        return m;
    }
}
#endif
