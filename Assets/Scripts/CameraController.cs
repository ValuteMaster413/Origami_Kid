using UnityEngine;
using UnityEngine.InputSystem;

[RequireComponent(typeof(Camera))]
public sealed class CameraController : MonoBehaviour
{
    [SerializeField] private Transform target;
    [SerializeField] private float yaw = 0f, pitch = 65f, distance = 4f;
    [SerializeField] private float rotationSensitivity = 0.25f;
    [SerializeField] private float zoomSensitivity = 0.15f;
    [SerializeField, Min(0.1f)] private float zoomMultiplier = 3f;
    [SerializeField] private float minDistance = 1.5f, maxDistance = 8f;
    [SerializeField] private float minPitch = -89f, maxPitch = 89f;
    [SerializeField] private bool allowBelowPaper = true;
    [SerializeField, Min(0.01f)] private float smoothing = 18f;
    [Header("Keyboard camera")]
    // Fractions of the visible half-viewport, so the small pan remains
    // useful at every zoom and the sheet cannot be panned far off-screen.
    [SerializeField, Min(.01f)] private float keyboardPanSpeed = .60f;
    [SerializeField, Range(.05f, .8f)] private float keyboardPanLimit = .40f;
    [SerializeField, Min(1f)] private float keyboardOrbitSpeed = 55f;
    private Vector2 keyboardPan;
    private PaperController paperController;
    private PaperInstructionPlayer instructionPlayer;
    private float currentYaw, currentPitch, currentDistance;
    private float defaultYaw, defaultPitch, defaultDistance;
    private bool defaultsCaptured;
    [SerializeField, Min(.01f)] private float paperRotationSensitivity = .35f;
    private bool rotatingPaper;
    private bool blockedMiddle;
    private Quaternion defaultPaperRotation;
    private Vector3 defaultPaperPosition;
    // The camera must not follow the paper transform translation introduced
    // by rotating around a center that is not its original origin.
    private Vector3 orbitCenter;
    private Vector3 paperPivotLocal;
    private MeshFilter paperMesh;
    private Camera viewCamera;

    private bool HitsPaper(Vector2 cursor)
    {
        if (!paperMesh || !paperMesh.sharedMesh) return false;
        Ray ray = viewCamera.ScreenPointToRay(cursor);
        var mesh = paperMesh.sharedMesh;
        var vertices = mesh.vertices;
        Vector3 o = target.InverseTransformPoint(ray.origin);
        Vector3 d = target.InverseTransformVector(ray.direction);
        // Test actual rendered surfaces, not the rectangular bounds.
        for (int sub = 0; sub < Mathf.Min(2, mesh.subMeshCount); sub++)
        {
            var triangles = mesh.GetTriangles(sub);
            for (int i = 0; i < triangles.Length; i += 3)
            {
                Vector3 a = vertices[triangles[i]], e1 = vertices[triangles[i+1]]-a, e2 = vertices[triangles[i+2]]-a;
                Vector3 h = Vector3.Cross(d,e2);
                float det = Vector3.Dot(e1,h);
                if (Mathf.Abs(det)<1e-10f) continue;
                Vector3 s = o-a;
                float u = Vector3.Dot(s,h)/det;
                if (u<0 || u>1) continue;
                Vector3 q = Vector3.Cross(s,e1);
                float v = Vector3.Dot(d,q)/det;
                if (v>=0 && u+v<=1 && Vector3.Dot(e2,q)/det>0) return true;
            }
        }
        return false;
    }
    private float MinimumPitch => allowBelowPaper ? -89f : Mathf.Clamp(minPitch, -89f, 89f);
    private float MaximumPitch => Mathf.Clamp(maxPitch, MinimumPitch, 89f);

    private void OnEnable()
    {
        viewCamera = GetComponent<Camera>();
        paperMesh = target ? target.GetComponent<MeshFilter>() : null;
        paperController = target ? target.GetComponent<PaperController>() : null;
        instructionPlayer = target ? target.GetComponent<PaperInstructionPlayer>() : null;
        rotatingPaper = false;
        pitch = Mathf.Clamp(pitch, MinimumPitch, MaximumPitch);
        distance = Mathf.Clamp(distance, minDistance, maxDistance);
        if (!defaultsCaptured)
        {
            defaultPaperRotation = target ? target.rotation : Quaternion.identity;
            defaultPaperPosition = target ? target.position : Vector3.zero;
            orbitCenter = defaultPaperPosition;
            defaultYaw = yaw;
            defaultPitch = pitch;
            defaultDistance = distance;
            defaultsCaptured = true;
        }
        currentYaw = yaw; currentPitch = pitch; currentDistance = distance;
        ApplyPose();
    }

    private void LateUpdate()
    {
        var mouse = Mouse.current;
        var keyboard = Keyboard.current;
        bool resetting = keyboard != null && keyboard.rKey.wasPressedThisFrame;
        if (resetting)
        {
            ResetView();
        }
        else if (mouse != null)
        {
            var player=target?target.GetComponent<PaperInstructionPlayer>():null;
            bool overUI=player&&player.UsesCanvas?player.BlocksCameraPointer(mouse.position.ReadValue()):
                (UnityEngine.EventSystems.EventSystem.current&&UnityEngine.EventSystems.EventSystem.current.IsPointerOverGameObject());
            if (mouse.middleButton.wasPressedThisFrame)
            {
                blockedMiddle=overUI;
                rotatingPaper=!blockedMiddle&&HitsPaper(mouse.position.ReadValue());
                // Mesh bounds are already recalculated whenever the paper is
                // rendered. Cache the local bounds center once per gesture.
                if(rotatingPaper)
                    paperPivotLocal=paperMesh&&paperMesh.sharedMesh?
                        paperMesh.sharedMesh.bounds.center:Vector3.zero;
            }
            if (!mouse.middleButton.isPressed){rotatingPaper=false;blockedMiddle=false;}
            if (mouse.middleButton.isPressed && !mouse.middleButton.wasPressedThisFrame && !blockedMiddle)
            {
                Vector2 delta = mouse.delta.ReadValue();
                if (rotatingPaper && target)
                {
                    Quaternion horizontal = Quaternion.AngleAxis(-delta.x * paperRotationSensitivity, transform.up);
                    Quaternion vertical = Quaternion.AngleAxis(delta.y * paperRotationSensitivity, transform.right);
                    // Preserve the actual folded figure's center in world
                    // space instead of orbiting the original square's origin.
                    Vector3 pivotWorld=target.TransformPoint(paperPivotLocal);
                    target.rotation = horizontal * vertical * target.rotation;
                    target.position += pivotWorld-target.TransformPoint(paperPivotLocal);
                }
                else
                {
                    yaw += delta.x * rotationSensitivity;
                    pitch = Mathf.Clamp(pitch - delta.y * rotationSensitivity, MinimumPitch, MaximumPitch);
                }
            }
            float scroll = overUI ? 0f : mouse.scroll.ReadValue().y;
            distance = Mathf.Clamp(distance * Mathf.Exp(-scroll / 120f * zoomSensitivity * zoomMultiplier), minDistance, maxDistance);
        }
        if (!resetting) UpdateKeyboardCamera(keyboard, mouse);
        float t = 1f - Mathf.Exp(-smoothing * Time.unscaledDeltaTime);
        currentYaw = Mathf.LerpAngle(currentYaw, yaw, t);
        currentPitch = Mathf.Lerp(currentPitch, pitch, t);
        currentDistance = Mathf.Lerp(currentDistance, distance, t);
        ApplyPose();
    }

    private void UpdateKeyboardCamera(Keyboard keyboard, Mouse mouse)
    {
        if (keyboard == null || !Application.isFocused) return;
        // Do not change the projection plane during a paper gesture, or
        // consume keyboard controls while a menu/confirmation is active.
        if (instructionPlayer && instructionPlayer.LocksPaperInput) return;
        if (paperController && paperController.InstructionBusy) return;
        if (mouse != null && (mouse.leftButton.isPressed || mouse.middleButton.isPressed)) return;
        if (keyboard.leftAltKey.isPressed || keyboard.rightAltKey.isPressed ||
            keyboard.leftCtrlKey.isPressed || keyboard.rightCtrlKey.isPressed) return;

        var movement = new Vector2(
            (keyboard.dKey.isPressed ? 1f : 0f) - (keyboard.aKey.isPressed ? 1f : 0f),
            (keyboard.wKey.isPressed ? 1f : 0f) - (keyboard.sKey.isPressed ? 1f : 0f));
        movement = Vector2.ClampMagnitude(movement, 1f);
        // Cap the time step after a stalled/background WebGL tab.
        float dt = Mathf.Min(Time.unscaledDeltaTime, .05f);
        keyboardPan = Vector2.ClampMagnitude(keyboardPan + movement * (keyboardPanSpeed * dt), keyboardPanLimit);
        float turn = ((keyboard.eKey.isPressed ? 1f : 0f) - (keyboard.qKey.isPressed ? 1f : 0f)) * keyboardOrbitSpeed * dt;
        // Continuous key movement is already smooth. Move the current and
        // target yaw together so Q/E does not drift after key release.
        yaw += turn;
        currentYaw += turn;
    }

    public void ResetView()
    {
        if (!defaultsCaptured) return;
        if (target) target.SetPositionAndRotation(defaultPaperPosition,defaultPaperRotation);
        orbitCenter=defaultPaperPosition;
        keyboardPan=Vector2.zero;
        rotatingPaper = false;
        yaw = defaultYaw;
        pitch = Mathf.Clamp(defaultPitch, MinimumPitch, MaximumPitch);
        distance = Mathf.Clamp(defaultDistance, minDistance, maxDistance);
    }

    private void ApplyPose()
    {
        Vector3 center = orbitCenter;
        Quaternion rotation = Quaternion.Euler(currentPitch, currentYaw, 0f);
        // Shift the camera parallel to its image plane without changing the
        // paper transform or the actual orbit pivot. Q/E keeps this framing.
        float halfHeight=viewCamera.orthographic ? viewCamera.orthographicSize :
            currentDistance * Mathf.Tan(viewCamera.fieldOfView * .5f * Mathf.Deg2Rad);
        float halfWidth=halfHeight * Mathf.Max(.01f,viewCamera.aspect);
        Vector3 pan=rotation*new Vector3(keyboardPan.x*halfWidth,keyboardPan.y*halfHeight,0f);
        transform.SetPositionAndRotation(center - rotation * Vector3.forward * currentDistance + pan, rotation);
    }
}
