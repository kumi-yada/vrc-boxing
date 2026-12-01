
using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;

public class UiShapeFix : UdonSharpBehaviour
{
    void Start()
    {
        GetComponent<BoxCollider>().isTrigger = true;
    }
}
