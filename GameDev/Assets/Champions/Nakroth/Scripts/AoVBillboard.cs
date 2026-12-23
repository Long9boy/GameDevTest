using UnityEngine;

namespace Nakroth15010
{
    /// <summary>
    /// Lightweight camera-facing billboard helper replacing AoV's stripped Billboard MonoBehaviour
    /// (used on impact/hurt VFX such as Hanxin_hurt_02 / Hanxin_hurt_03).
    /// </summary>
    public class AoVBillboard : MonoBehaviour
    {
        public bool lockYAxis;

        private void LateUpdate()
        {
            Camera cam = Camera.main;
            if (cam == null) return;

            if (lockYAxis)
            {
                Vector3 dir = cam.transform.position - transform.position;
                dir.y = 0f;
                if (dir.sqrMagnitude > 0.0001f)
                    transform.rotation = Quaternion.LookRotation(dir.normalized, Vector3.up);
            }
            else
            {
                transform.rotation = cam.transform.rotation;
            }
        }
    }
}
