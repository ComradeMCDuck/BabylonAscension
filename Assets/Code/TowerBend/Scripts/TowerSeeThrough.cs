using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Cuts a soft see-through circle into TowerBend/Lit geometry that sits between the camera and the
/// player, so the avatar stays visible behind walls. Drives the global shader values read by
/// TowerSeeThrough.hlsl. Put one in the scene (the GameManager prefab, next to TowerBendController).
///
/// The walls stay opaque: "opacity" inside the hole is a dither pattern, so it works with depth,
/// lighting and shadows like any other opaque surface. Shadows are not cut.
/// </summary>
[ExecuteAlways]
[DisallowMultipleComponent]
public class TowerSeeThrough : MonoBehaviour
{
    [Header("Target")]
    [Tooltip("What to keep visible. Empty = the object tagged Player (looked up when needed).")]
    [SerializeField] private Transform target;
    [Tooltip("Offset from the target's pivot to the centre of the hole (pivot is usually at the feet).")]
    [SerializeField] private Vector3 targetOffset = new Vector3(0f, 1f, 0f);

    [Header("Hole")]
    [Tooltip("Radius of the hole as a fraction of the screen height.")]
    [SerializeField, Range(0.01f, 1f)] private float radius = 0.15f;
    [Tooltip("How soft the edge is, as a fraction of the radius. 0 = hard edge, 1 = fades all the way from the centre.")]
    [SerializeField, Range(0f, 1f)] private float edgeSoftness = 0.5f;
    [Tooltip("How visible the wall stays inside the hole. 0 = fully see-through, 1 = no hole.")]
    [SerializeField, Range(0f, 1f)] private float wallOpacity = 0.2f;
    [Tooltip("Only surfaces at least this much closer to the camera than the target are cut (world units). " +
             "Raise it if the front faces of the floor the player stands on get cut.")]
    [SerializeField, Min(0f)] private float depthOffset = 1f;
    [Tooltip("Breaks up the regular dither grid with per-pixel noise. 0 = clean ordered pattern, " +
             "1 = pure noise (grainier). The average opacity is the same either way.")]
    [SerializeField, Range(0f, 1f)] private float ditherNoise = 0.5f;

    [Header("When")]
    [Tooltip("Only open the hole when something blocks the camera's view of the target (3D colliders on the Occluder Layers). " +
             "Turn off if your walls have no 3D colliders: the hole is then always open.")]
    [SerializeField] private bool onlyWhenOccluded = true;
    [Tooltip("3D collider layers that count as blocking the view. Empty = Environment.")]
    [SerializeField] private LayerMask occluderLayers;
    [Tooltip("Radius of the sphere cast from the camera to the target used to detect blocking walls.")]
    [SerializeField, Min(0f)] private float occlusionProbeRadius = 0.3f;
    [Tooltip("How fast the hole opens and closes (strength per second).")]
    [SerializeField, Min(0.01f)] private float fadeSpeed = 4f;
    [Tooltip("Also show the hole in the Scene view (always fully open there, centred on the target).")]
    [SerializeField] private bool showInSceneView = false;

    static readonly int TargetId = Shader.PropertyToID("_TowerSeeThroughTarget");
    static readonly int ShapeId = Shader.PropertyToID("_TowerSeeThroughShape");
    static readonly int NoiseId = Shader.PropertyToID("_TowerSeeThroughNoise");

    // How often to retry finding the player by tag while it is missing (seconds), so a player that
    // spawns later is picked up without searching every frame.
    private const float TargetSearchInterval = 1f;

    private Transform foundTarget;
    private float nextTargetSearchTime;
    private float strength;

    public Transform Target => target ? target : foundTarget;
    /// <summary>Current hole strength, 0 (closed) to 1 (fully open).</summary>
    public float Strength => strength;

    private void Awake()
    {
        if (occluderLayers.value == 0)
            occluderLayers = LayerMask.GetMask("Environment");
    }

    private void OnEnable()
    {
        RenderPipelineManager.beginCameraRendering += OnBeginCameraRendering;
    }

    private void OnDisable()
    {
        RenderPipelineManager.beginCameraRendering -= OnBeginCameraRendering;
        Shader.SetGlobalVector(TargetId, Vector4.zero);
    }

    private void Update()
    {
        Transform t = ResolveTarget();
        float goal = 0f;
        if (t && Application.isPlaying)
            goal = !onlyWhenOccluded || IsOccluded(t.position + targetOffset) ? 1f : 0f;

        // Unscaled so the hole still fades while paused (timeScale = 0).
        strength = Mathf.MoveTowards(strength, goal, fadeSpeed * Time.unscaledDeltaTime);
    }

    private Transform ResolveTarget()
    {
        if (target) return target;
        if (!foundTarget && Time.realtimeSinceStartup >= nextTargetSearchTime)
        {
            nextTargetSearchTime = Time.realtimeSinceStartup + TargetSearchInterval;
            GameObject player = GameObject.FindGameObjectWithTag("Player");
            if (player) foundTarget = player.transform;
        }
        return foundTarget;
    }

    /// <summary>True when a 3D collider on the occluder layers lies between the game camera and the point.</summary>
    private bool IsOccluded(Vector3 point)
    {
        Camera cam = GameCamera();
        if (!cam) return false;

        Vector3 from = cam.transform.position;
        Vector3 toPoint = point - from;
        float distance = toPoint.magnitude - occlusionProbeRadius;
        if (distance <= 0f) return false;

        return Physics.SphereCast(from, occlusionProbeRadius, toPoint.normalized, out _, distance,
                                  occluderLayers, QueryTriggerInteraction.Ignore);
    }

    private static Camera GameCamera()
    {
        TowerBendController bend = TowerBendController.Active;
        return bend && bend.GameCamera ? bend.GameCamera : Camera.main;
    }

    private void OnBeginCameraRendering(ScriptableRenderContext context, Camera cam)
    {
        Transform t = Target;
        float camStrength;
        switch (cam.cameraType)
        {
            case CameraType.Game: camStrength = strength; break;
            case CameraType.SceneView: camStrength = showInSceneView ? 1f : 0f; break;
            default: camStrength = 0f; break; // previews, reflection probes, ...
        }

        if (!t || camStrength <= 0f)
        {
            Shader.SetGlobalVector(TargetId, Vector4.zero);
            return;
        }

        // The player is drawn bent, so the hole is centred on its bent position.
        Vector3 point = t.position + targetOffset;
        TowerBendController bend = TowerBendController.Active;
        if (bend && (cam.cameraType == CameraType.Game || bend.bendInSceneView))
            point = bend.Params.Bend(point);

        Shader.SetGlobalVector(TargetId, new Vector4(point.x, point.y, point.z, camStrength));
        Shader.SetGlobalVector(ShapeId, new Vector4(radius, edgeSoftness, wallOpacity, depthOffset));
        Shader.SetGlobalVector(NoiseId, new Vector4(ditherNoise, 0f, 0f, 0f));
    }
}
