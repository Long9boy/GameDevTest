using UnityEngine;

public class IKFoodSolver : MonoBehaviour
{
    [Header("References")]
    public Transform body; // Reference to the character's body/hips

    [Header("Settings")]
    public float footSpacing = 0.2f;  // Offset spacing for the foot
    public LayerMask terrainLayer;   // Layer mask for the ground/terrain
    public float stepDistance = 0.5f;  // Distance threshold before stepping
    public float stepHeight = 0.2f;    // Height the foot lifts during a step
    public float speed = 5f;           // Speed of the step animation

    private Vector3 currentPosition;
    private Vector3 newPosition;
    private Vector3 oldPosition;
    private float lerp = 1f;

    void Start()
    {
        // Initialize all position references
        currentPosition = transform.position;
        newPosition = transform.position;
        oldPosition = transform.position;
    }

    void Update()
    {
        if (body == null) return;

        // Apply the current foot position
        transform.position = currentPosition;

        // Cast a ray down from the body offset by foot spacing
        Ray ray = new Ray(body.position + (body.right * footSpacing), Vector3.down);
        if (Physics.Raycast(ray, out RaycastHit info, 10, terrainLayer))
        {
            // Check if the distance to the new ground point exceeds the step threshold
            if (Vector3.Distance(newPosition, info.point) > stepDistance)
            {
                lerp = 0;
                oldPosition = currentPosition;
                newPosition = info.point;
            }
        }

        // Interpolate the step movement if the foot is currently moving
        if (lerp < 1)
        {
            Vector3 footPosition = Vector3.Lerp(oldPosition, newPosition, lerp);
            footPosition.y += Mathf.Sin(lerp * Mathf.PI) * stepHeight; // Adds arc/lift to the step

            currentPosition = footPosition;
            lerp += Time.deltaTime * speed;
        }
        else
        {
            oldPosition = newPosition;
        }
    }

    private void OnDrawGizmos()
    {
        // Visualize the target foot position in the Scene view
        Gizmos.color = Color.red;
        Gizmos.DrawSphere(newPosition, 0.05f);
    }
}
