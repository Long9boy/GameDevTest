using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Nakroth15010
{
    /// <summary>
    /// Smooth MOBA / 3rd-person follow camera for Nakroth Battle mode.
    /// Scroll wheel zooms in/out; hold Right Mouse Button to orbit yaw.
    /// </summary>
    public class NakrothFollowCamera : MonoBehaviour
    {
        public Transform target;

        [Header("Follow Offset")]
        public Vector3 lookOffset = new Vector3(0f, 1.2f, 0f);
        public float distance = 11.5f;
        public float pitchAngle = 42f;
        public float yawAngle = 0f;
        public float followSmooth = 10f;

        [Header("Zoom & Orbit")]
        public float minDistance = 5f;
        public float maxDistance = 20f;
        public float zoomSpeed = 2.0f;
        public float orbitSensitivity = 0.25f;

        private void LateUpdate()
        {
            if (target == null) return;

            HandleCameraInput();

            Quaternion rot = Quaternion.Euler(pitchAngle, yawAngle, 0f);
            Vector3 focusPoint = target.position + lookOffset;
            Vector3 desiredPos = focusPoint - (rot * Vector3.forward * distance);

            transform.position = Vector3.Lerp(transform.position, desiredPos, 1f - Mathf.Exp(-followSmooth * Time.deltaTime));
            transform.LookAt(focusPoint);
        }

        private void HandleCameraInput()
        {
#if ENABLE_INPUT_SYSTEM
            Mouse m = Mouse.current;
            if (m == null) return;

            float scrollY = m.scroll.ReadValue().y;
            if (Mathf.Abs(scrollY) > 0.01f)
            {
                distance = Mathf.Clamp(distance - Mathf.Sign(scrollY) * zoomSpeed, minDistance, maxDistance);
            }

            if (m.rightButton.isPressed)
            {
                Vector2 delta = m.delta.ReadValue();
                yawAngle += delta.x * orbitSensitivity;
                pitchAngle = Mathf.Clamp(pitchAngle - delta.y * orbitSensitivity * 0.6f, 18f, 70f);
            }
#else
            float scrollY = Input.mouseScrollDelta.y;
            if (Mathf.Abs(scrollY) > 0.01f)
            {
                distance = Mathf.Clamp(distance - Mathf.Sign(scrollY) * zoomSpeed, minDistance, maxDistance);
            }
            if (Input.GetMouseButton(1))
            {
                yawAngle += Input.GetAxis("Mouse X") * 3.5f;
                pitchAngle = Mathf.Clamp(pitchAngle - Input.GetAxis("Mouse Y") * 2.0f, 18f, 70f);
            }
#endif
        }
    }
}
