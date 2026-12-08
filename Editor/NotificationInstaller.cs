#if UNITY_EDITOR
using System;
using TMPro;
using UdonSharpEditor;
using UnityEditor;
using UnityEngine;
using static HoloUi;

// Builds the message UI of the shared Notification prefab: the holo panel chrome (HoloUi.AddPanelChrome, the same frame
// as every other panel) and one centred message label, on the Canvas child of the prefab's head-follow rig. Uses the
// overlay kit because the popup is head-locked and must show through walls and the player's avatar.
// Rerunnable: the canvas children are replaced each time; the rest of the prefab is left as it is.
public static class NotificationInstaller
{
    private const string PrefabPath = "Assets/Shared/Notification/Notification.prefab";

    // hand-menu units; 0.003 m per unit makes the popup 0.6 m wide at the rig's scale
    private static readonly Vector2 CanvasSize = new Vector2(200f, 40f);
    private const float CanvasScale = 0.003f;
    private const float MessageSize = 12f;

    [MenuItem("Tools/Progress/Build Notification UI")]
    public static void Build()
    {
        HoloKit kit = OverlayKit(LoadKit());
        GameObject root = PrefabUtility.LoadPrefabContents(PrefabPath);
        try
        {
            Notification notification = root.GetComponent<Notification>();
            if (notification == null) throw new Exception(PrefabPath + " has no Notification");
            Canvas canvasComponent = root.GetComponentInChildren<Canvas>(true);
            if (canvasComponent == null) throw new Exception(PrefabPath + " has no Canvas");

            RectTransform canvas = (RectTransform)canvasComponent.transform;
            for (int i = canvas.childCount - 1; i >= 0; i--) UnityEngine.Object.DestroyImmediate(canvas.GetChild(i).gameObject);
            canvas.sizeDelta = CanvasSize;
            canvas.localScale = Vector3.one * CanvasScale;

            AddPanelChrome(kit, canvas);
            TextMeshProUGUI message = AddLabel(kit, Inset(NewUi("Message", canvas), 12f), MessageSize, TextColor, TextAlignmentOptions.Center);
            message.enableWordWrapping = true;
            message.richText = true;

            // messageText is a private serialized field
            SerializedObject so = new SerializedObject(notification);
            so.FindProperty("messageText").objectReferenceValue = message;
            so.ApplyModifiedPropertiesWithoutUndo();
            UdonSharpEditorUtility.CopyProxyToUdon(notification);
            PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }
}
#endif
