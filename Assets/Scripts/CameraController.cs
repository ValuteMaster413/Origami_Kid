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
    private float MinimumPitch => allowBelowPaper ? -89f : Mathf.Clamp(minPitch, -89f, 89f);
    private float MaximumPitch => Mathf.Clamp(maxPitch, MinimumPitch, 89f);

    private void OnEnable()
    {
        pitch = Mathf.Clamp(pitch, MinimumPitch, MaximumPitch);
        distance = Mathf.Clamp(distance, minDistance, maxDistance);
        if (!defaultsCaptured)
        {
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
            if (mouse.middleButton.isPressed && !mouse.middleButton.wasPressedThisFrame)
            {
                Vector2 delta = mouse.delta.ReadValue();
                yaw += delta.x * rotationSensitivity;
                pitch = Mathf.Clamp(pitch - delta.y * rotationSensitivity, MinimumPitch, MaximumPitch);
            }
            float scroll = mouse.scroll.ReadValue().y;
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
        yaw = defaultYaw;
        pitch = Mathf.Clamp(defaultPitch, MinimumPitch, MaximumPitch);
        distance = Mathf.Clamp(defaultDistance, minDistance, maxDistance);
    }

    private void ApplyPose()
    {
        Vector3 center = target ? target.position : Vector3.zero;
        Quaternion rotation = Quaternion.Euler(currentPitch, currentYaw, 0f);
        transform.SetPositionAndRotation(center - rotation * Vector3.forward * currentDistance, rotation);
    }
}
