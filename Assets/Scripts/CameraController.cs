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
        if (keyboard != null && keyboard.rKey.wasPressedThisFrame)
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
        float t = 1f - Mathf.Exp(-smoothing * Time.unscaledDeltaTime);
        currentYaw = Mathf.LerpAngle(currentYaw, yaw, t);
        currentPitch = Mathf.Lerp(currentPitch, pitch, t);
        currentDistance = Mathf.Lerp(currentDistance, distance, t);
        ApplyPose();
    }

    public void ResetView()
    {
        if (!defaultsCaptured) return;
        if (target) target.SetPositionAndRotation(defaultPaperPosition,defaultPaperRotation);
        orbitCenter=defaultPaperPosition;
        rotatingPaper = false;
        yaw = defaultYaw;
        pitch = Mathf.Clamp(defaultPitch, MinimumPitch, MaximumPitch);
        distance = Mathf.Clamp(defaultDistance, minDistance, maxDistance);
    }

    private void ApplyPose()
    {
        Vector3 center = orbitCenter;
        Quaternion rotation = Quaternion.Euler(currentPitch, currentYaw, 0f);
        transform.SetPositionAndRotation(center - rotation * Vector3.forward * currentDistance, rotation);
    }
}
