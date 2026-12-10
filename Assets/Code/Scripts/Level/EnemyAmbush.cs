using System;
using System.Collections;
using UnityEngine;

/// <summary>
/// An ambush: each listed enemy prefab is spawned standing on its End waypoint, with its visuals waiting at its Start
/// waypoint, which can be anywhere in 3D, e.g. far back in the background where a watchful player can spot it
/// (Spawn At Level Start). When the player walks into this object's trigger Collider2D, the visuals fly in along an
/// arc from Start to End. The enemy itself (collider, movement) never leaves End, so platforms
/// between Start and End can't get in the way. During the fly-in the enemy can't be damaged, doesn't attack and
/// ignores the player (EnemyBehavior's Ambush state); afterwards it chases the player like any other enemy.
/// End snaps to the ground below it, like an EnemyLink point; Start is used exactly as placed.
/// The arcs are drawn in the Scene view when this object is selected.
/// Once the last enemy (delays included) has started its fly-in, the ambush destroys itself (Remove After Launch).
/// The enemies live on without it. With a DontRespawn on this object that is remembered, so the ambush doesn't come
/// back when the player returns to the level. Its enemies don't either: they were spawned at runtime, not saved.
/// </summary>
[RequireComponent(typeof(Collider2D))]
public class EnemyAmbush : MonoBehaviour
{
    [Serializable]
    private class AmbushEnemy
    {
        [Tooltip("Enemy prefab to spawn. Its root needs an EnemyBehavior.")]
        public EnemyBehavior prefab;
        [Tooltip("Where the enemy's visuals fly in from (its feet). Any position, including Z (depth): only the visuals " +
                 "are ever here, so it can be inside walls or far in the background.")]
        public Transform start;
        [Tooltip("Where the enemy spawns and lands (its feet). Snaps to the ground below.")]
        public Transform end;
        [Tooltip("How far above the higher of Start and End this enemy's arc peaks.")]
        [Min(0f)] public float arcHeight = 1.5f;
        [Tooltip("Seconds after the trigger before this enemy spawns, to stagger the ambush.")]
        [Min(0f)] public float delay;
        [Tooltip("Patrol between these two points (only X is used) once it loses the player. " +
                 "Leave both empty to patrol the landing platform around End (Default Patrol Half Width).")]
        public Transform patrolPointA;
        public Transform patrolPointB;
    }

    // Automatic patrol areas stay this far from the landing platform's edges, so the enemy doesn't walk off.
    private const float PatrolEdgeMargin = 0.5f;
    // Line segments per arc in the Scene view.
    private const int ArcSegments = 24;

    [Tooltip("The enemies of this ambush, each with its own start and landing waypoint.")]
    [SerializeField] private AmbushEnemy[] enemies = Array.Empty<AmbushEnemy>();
    [Tooltip("Spawn the enemies when the level starts, lying in wait with their sprites at Start, so a watchful player " +
             "can spot them and prepare; the trigger then sets off their fly-in. They are dormant and can't be hurt until " +
             "they land. Off = they only appear at Start when the trigger fires.")]
    [SerializeField] private bool spawnAtLevelStart = true;
    [Tooltip("For enemies without patrol points: how far to each side of End they patrol, kept on the landing platform. " +
             "0 = stand guard at End.")]
    [SerializeField, Min(0f)] private float defaultPatrolHalfWidth = 3f;
    [Tooltip("Layers End snaps to. Defaults to \"Environment\" if left empty.")]
    [SerializeField] private LayerMask groundLayers;
    [Tooltip("Spawned enemies are parented under this object. Empty = scene root.")]
    [SerializeField] private Transform spawnParent;
    [Tooltip("Destroy this ambush once every enemy has jumped in (after the longest delay); the enemies stay. With a " +
             "DontRespawn on this object it then stays gone, enemies included, when the player comes back to the level " +
             "(when exactly is set by the DontRespawn's Persistence).")]
    [SerializeField] private bool removeAfterLaunch = true;

    private bool triggered;
    // Entries set off by the trigger whose launch (delay) hasn't happened yet.
    private int launchesPending;
    // The enemy spawned for each entry (same index), or null if not spawned (yet).
    private EnemyBehavior[] spawned;

    /// <summary>Raised when the player sets off the ambush, before the first enemy launches.</summary>
    public event Action Triggered;
    /// <summary>Raised for each enemy as it spawns (at level start, or on the trigger with Spawn At Level Start off).</summary>
    public event Action<EnemyBehavior> EnemySpawned;
    /// <summary>Raised for each enemy as its fly-in starts.</summary>
    public event Action<EnemyBehavior> EnemyLaunched;
    /// <summary>Raised once the last enemy has started its fly-in, just before the ambush removes itself.</summary>
    public event Action AllLaunched;

    public bool HasTriggered => triggered;

    private void Awake()
    {
        Collider2D trigger = GetComponent<Collider2D>();
        if (trigger == null || !trigger.isTrigger)
            Debug.LogError($"{name}: EnemyAmbush needs a trigger Collider2D on the same object, or the player can't set it off.", this);

        if (groundLayers.value == 0) groundLayers = LayerMask.GetMask("Environment");

        spawned = new EnemyBehavior[enemies.Length];
        for (int i = 0; i < enemies.Length; i++)
        {
            if (!IsValid(enemies[i]))
                Debug.LogError($"{name}: Ambush enemy {i} is missing its prefab, Start or End, and will be skipped.", this);
        }

        if (removeAfterLaunch && GetComponent<DontRespawn>() == null)
            Debug.LogWarning($"{name}: EnemyAmbush has no DontRespawn, so after it is set off it comes back the next time the level loads.", this);
    }

    // In Start, not Awake: by then every platform in the scene is set up, so End can snap to the ground.
    private void Start()
    {
        if (!spawnAtLevelStart) return;

        for (int i = 0; i < enemies.Length; i++)
        {
            if (IsValid(enemies[i])) spawned[i] = Spawn(enemies[i], false);
        }
    }

    private void OnTriggerEnter2D(Collider2D other)
    {
        if (triggered || !IsPlayer(other)) return;
        triggered = true;
        Triggered?.Invoke();

        // Counted before any launch, so an entry without delay can't bring the count to 0 while others are still to come.
        foreach (AmbushEnemy entry in enemies)
        {
            if (IsValid(entry)) launchesPending++;
        }

        if (launchesPending == 0)
        {
            FinishLaunching();
            return;
        }

        for (int i = 0; i < enemies.Length; i++)
        {
            if (!IsValid(enemies[i])) continue;

            if (enemies[i].delay > 0f) StartCoroutine(LaunchAfter(i, enemies[i].delay));
            else Launch(i);
        }
    }

    private IEnumerator LaunchAfter(int index, float delay)
    {
        yield return new WaitForSeconds(delay);
        Launch(index);
    }

    /// <summary>Sets off the enemy lying in wait for this entry, or spawns it already flying in if there is none.</summary>
    private void Launch(int index)
    {
        EnemyBehavior enemy = spawned[index];
        if (enemy != null) enemy.LaunchAmbush();
        else enemy = spawned[index] = Spawn(enemies[index], true);

        EnemyLaunched?.Invoke(enemy);

        launchesPending--;
        if (launchesPending == 0) FinishLaunching();
    }

    /// <summary>
    /// Every enemy is on its way, so the ambush has done its job and removes itself; DontRespawn (if present) notes the
    /// destruction, so it stays gone on later loads. Safe mid-flight: enemies only keep copies of the waypoint positions.
    /// </summary>
    private void FinishLaunching()
    {
        AllLaunched?.Invoke();
        if (!removeAfterLaunch) return;

        // Spawn Parent may be this object or one of its children: move the enemies out so they survive.
        foreach (EnemyBehavior enemy in spawned)
        {
            if (enemy != null && enemy.transform.IsChildOf(transform)) enemy.transform.SetParent(null, true);
        }

        Destroy(gameObject);
    }

    private static bool IsValid(AmbushEnemy entry) =>
        entry != null && entry.prefab != null && entry.start != null && entry.end != null;

    private EnemyBehavior Spawn(AmbushEnemy entry, bool launch)
    {
        Vector2 end = EnemyLink.SnapToGround(entry.end.position, groundLayers, out Collider2D endGround);
        // At the prefab's own depth: where the enemy normally lives (the level's plane).
        var spawnPosition = new Vector3(end.x, end.y, entry.prefab.transform.position.z);

        EnemyBehavior enemy = Instantiate(entry.prefab, spawnPosition, Quaternion.identity, spawnParent);
        PlaceFeetAt(enemy, end);
        GetPatrolArea(entry, end, endGround, out float minX, out float maxX);
        enemy.SetPatrolArea(minX, maxX);
        enemy.BeginAmbush(entry.start.position, entry.arcHeight, launch);
        EnemySpawned?.Invoke(enemy);
        return enemy;
    }

    /// <summary>
    /// Point on the arc from one point to the other that peaks arcHeight above the higher one, at progress
    /// (0 = from, 1 = to). Moves evenly in X and Z and like a thrown object in Y, so it looks like a jump.
    /// The shape doesn't depend on gravity; only the duration does (GetArcDuration).
    /// </summary>
    public static Vector3 GetArcPoint(Vector3 from, Vector3 to, float arcHeight, float progress)
    {
        GetArcShape(from, to, arcHeight, out float riseSpeed, out float airTime);
        float t = airTime * progress;
        return new Vector3(
            Mathf.Lerp(from.x, to.x, progress),
            from.y + riseSpeed * t - 0.5f * t * t,
            Mathf.Lerp(from.z, to.z, progress));
    }

    /// <summary>Seconds a jump along that arc takes under the given gravity, so the fly-in feels like the enemy's own jump.</summary>
    public static float GetArcDuration(Vector3 from, Vector3 to, float arcHeight, float gravity)
    {
        if (gravity <= 0f) return 0f;
        GetArcShape(from, to, arcHeight, out _, out float airTime);
        // With gravity 1 the flight takes airTime; stronger gravity makes the same arc faster by its square root.
        return airTime / Mathf.Sqrt(gravity);
    }

    /// <summary>Rise speed and air time of the arc with gravity 1.</summary>
    private static void GetArcShape(Vector3 from, Vector3 to, float arcHeight, out float riseSpeed, out float airTime)
    {
        float apex = Mathf.Max(from.y, to.y) + Mathf.Max(arcHeight, 0f);
        riseSpeed = Mathf.Sqrt(2f * (apex - from.y));
        airTime = riseSpeed + Mathf.Sqrt(2f * (apex - to.y));
    }

    /// <summary>
    /// The entry's patrol points if both are set. Otherwise Default Patrol Half Width to each side of the landing
    /// point, clamped to the landing platform's collider bounds (minus PatrolEdgeMargin) so it stays on it.
    /// </summary>
    private void GetPatrolArea(AmbushEnemy entry, Vector2 end, Collider2D endGround, out float minX, out float maxX)
    {
        if (entry.patrolPointA != null && entry.patrolPointB != null)
        {
            minX = Mathf.Min(entry.patrolPointA.position.x, entry.patrolPointB.position.x);
            maxX = Mathf.Max(entry.patrolPointA.position.x, entry.patrolPointB.position.x);
            return;
        }

        minX = end.x - defaultPatrolHalfWidth;
        maxX = end.x + defaultPatrolHalfWidth;

        if (endGround == null) return;
        Bounds platform = endGround.bounds;
        // A platform narrower than two margins: just keep the landing point.
        minX = Mathf.Min(Mathf.Max(minX, platform.min.x + PatrolEdgeMargin), end.x);
        maxX = Mathf.Max(Mathf.Min(maxX, platform.max.x - PatrolEdgeMargin), end.x);
    }

    /// <summary>
    /// Moves the enemy so the bottom center of its collider is on point (the prefab's pivot may not be at its feet),
    /// then syncs physics and the visual interpolation so nothing sees or draws the old position.
    /// </summary>
    private static void PlaceFeetAt(EnemyBehavior enemy, Vector2 point)
    {
        Collider2D body = enemy.GetComponent<Collider2D>();
        if (body == null) return;

        Physics2D.SyncTransforms();
        Bounds bounds = body.bounds;
        Vector3 offset = new Vector3(point.x - bounds.center.x, point.y - bounds.min.y, 0f);
        enemy.transform.position += offset;
        Physics2D.SyncTransforms();

        MotionInterpolator interpolator = enemy.GetComponent<MotionInterpolator>();
        if (interpolator != null) interpolator.Snap();
    }

    private static bool IsPlayer(Collider2D other)
    {
        return other.CompareTag("Player")
            || (other.attachedRigidbody != null && other.attachedRigidbody.CompareTag("Player"));
    }

    private void OnDrawGizmosSelected()
    {
        if (enemies == null) return;

        foreach (AmbushEnemy entry in enemies)
        {
            if (entry == null || entry.start == null || entry.end == null) continue;

            Vector3 start = entry.start.position;
            Vector2 end2D = EnemyLink.SnapToGround(entry.end.position, groundLayers, out Collider2D endGround);
            float endZ = entry.prefab != null ? entry.prefab.transform.position.z : 0f;
            var end = new Vector3(end2D.x, end2D.y, endZ);

            Gizmos.color = new Color(1f, 0.25f, 0.25f);
            Gizmos.DrawWireSphere(start, 0.2f);
            Vector3 previous = start;
            for (int i = 1; i <= ArcSegments; i++)
            {
                Vector3 point = GetArcPoint(start, end, entry.arcHeight, (float)i / ArcSegments);
                Gizmos.DrawLine(previous, point);
                previous = point;
            }

            Gizmos.color = endGround != null ? Color.cyan : Color.red;
            Gizmos.DrawWireSphere(end, 0.2f);

            // Patrol area after the ambush, drawn just above the landing point (cyan, like EnemyBehavior's).
            GetPatrolArea(entry, end2D, endGround, out float minX, out float maxX);
            Gizmos.color = Color.cyan;
            float y = end.y + 0.1f;
            Gizmos.DrawLine(new Vector3(minX, y, endZ), new Vector3(maxX, y, endZ));
            Gizmos.DrawLine(new Vector3(minX, y - 0.15f, endZ), new Vector3(minX, y + 0.15f, endZ));
            Gizmos.DrawLine(new Vector3(maxX, y - 0.15f, endZ), new Vector3(maxX, y + 0.15f, endZ));
        }
    }
}
